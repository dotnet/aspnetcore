// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.WebSockets;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Connections;

namespace TestServer;

public sealed class DelayedWebSocketServerStartup(IConfiguration configuration)
{
    private TaskCompletionSource? _incomingMessagesGate;
    private string? _longPollingConnectionToken;
    private LongPollingRequestDelay? _longPollingRequestDelay;

    public void ConfigureServices(IServiceCollection services)
    {
        new ServerStartup(configuration).ConfigureServices(services);
        services.AddSingleton(this);
    }

    public void Configure(IApplicationBuilder app)
    {
        app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(ResumeIncomingMessages);
        app.ApplicationServices.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.Register(ResumeLongPollingRequests);
        app.Map("/subdir", app =>
        {
            app.UseStaticFiles();
            app.UseRouting();
            app.UseWebSockets();
            app.Use(async (context, next) =>
            {
                if (context.Request.Path == "/_blazor" && !context.WebSockets.IsWebSocketRequest &&
                    context.Request.Query["id"].ToString() is { Length: > 0 } token)
                {
                    if (HttpMethods.IsGet(context.Request.Method))
                    {
                        Volatile.Write(ref _longPollingConnectionToken, token);
                    }

                    var delay = Volatile.Read(ref _longPollingRequestDelay);
                    if (delay is not null && delay.ConnectionToken == token)
                    {
                        await delay.ProcessRequestAsync(context, next);
                        return;
                    }
                }

                await next(context);
            });
            app.UseEndpoints(endpoints =>
            {
                 endpoints.MapBlazorHub(options => options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling)
                    .AddEndpointFilter(async (context, next) =>
                    {
                        if (context.HttpContext.WebSockets.IsWebSocketRequest)
                        {
                            var feature = context.HttpContext.Features.Get<IHttpWebSocketFeature>()!;
                            context.HttpContext.Features.Set<IHttpWebSocketFeature>(new DelayedSocketFeature(feature, this));
                        }
                        return await next(context);
                    });
                endpoints.MapFallbackToPage("/_ServerHost");
            });
        });
    }

    public void PauseIncomingMessages()
    {
        Volatile.Write(ref _incomingMessagesGate, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
    }

    public void ResumeIncomingMessages()
    {
        Interlocked.Exchange(ref _incomingMessagesGate, null)?.TrySetResult();
    }

    public LongPollingRequestDelay PauseLongPollingRequests()
    {
        var token = Volatile.Read(ref _longPollingConnectionToken)
            ?? throw new InvalidOperationException("No Long Polling connection has polled.");
        var delay = new LongPollingRequestDelay(token);
        if (Interlocked.CompareExchange(ref _longPollingRequestDelay, delay, null) is not null)
        {
            throw new InvalidOperationException("Long Polling requests are already paused.");
        }

        return delay;
    }

    public void ResumeLongPollingRequests()
    {
        Interlocked.Exchange(ref _longPollingRequestDelay, null)?.Release();
    }

    public sealed class LongPollingRequestDelay(string connectionToken)
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _postStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _deleteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _postCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _deleteCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string ConnectionToken { get; } = connectionToken;
        public Task PostStarted => _postStarted.Task;
        public Task DeleteStarted => _deleteStarted.Task;
        public Task PostCompleted => _postCompleted.Task;
        public Task DeleteCompleted => _deleteCompleted.Task;

        internal void Release() => _release.TrySetResult();

        internal async Task ProcessRequestAsync(HttpContext context, RequestDelegate next)
        {
            var isPost = HttpMethods.IsPost(context.Request.Method);
            if (isPost || HttpMethods.IsDelete(context.Request.Method))
            {
                var completed = isPost ? _postCompleted : _deleteCompleted;
                context.Response.OnCompleted(() =>
                {
                    completed.TrySetResult();
                    return Task.CompletedTask;
                });
                (isPost ? _postStarted : _deleteStarted).TrySetResult();
                // Do not observe RequestAborted: retirement must not release the test's gate.
                await _release.Task;
            }

            await next(context);
        }
    }

    private sealed class DelayedSocketFeature(IHttpWebSocketFeature original, DelayedWebSocketServerStartup startup) : IHttpWebSocketFeature
    {
        public bool IsWebSocketRequest => original.IsWebSocketRequest;

        public async Task<WebSocket> AcceptAsync(WebSocketAcceptContext context)
        {
            context.DangerousEnableCompression = true;
            return new DelayedSocket(await original.AcceptAsync(context), startup);
        }
    }

    private sealed class DelayedSocket(WebSocket inner, DelayedWebSocketServerStartup startup) : WebSocket
    {
        public override WebSocketCloseStatus? CloseStatus => inner.CloseStatus;
        public override string? CloseStatusDescription => inner.CloseStatusDescription;
        public override WebSocketState State => inner.State;
        public override string? SubProtocol => inner.SubProtocol;

        public override void Abort() => inner.Abort();
        public override void Dispose() => inner.Dispose();
        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => inner.CloseAsync(closeStatus, statusDescription, cancellationToken);
        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => inner.CloseOutputAsync(closeStatus, statusDescription, cancellationToken);
        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
            => inner.SendAsync(buffer, messageType, endOfMessage, cancellationToken);

        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
        {
            var result = await inner.ReceiveAsync(buffer, cancellationToken);
            var gate = Volatile.Read(ref startup._incomingMessagesGate);
            if (result.MessageType is not WebSocketMessageType.Close && gate is not null)
            {
                // Delay delivery after receiving so an already-pending read cannot bypass the gate.
                await gate.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
