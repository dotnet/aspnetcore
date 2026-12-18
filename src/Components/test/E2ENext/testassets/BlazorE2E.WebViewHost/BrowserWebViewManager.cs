// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using BlazorE2E.Scenarios;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebView;
using Microsoft.Extensions.FileProviders;

namespace BlazorE2E.WebViewHost;

/// <summary>
/// A <see cref="WebViewManager"/> whose web view is a browser page. Like a native web view host, it serves the app's
/// files to the page and relays messages between the page and the app, but over HTTP and a WebSocket.
/// </summary>
internal sealed class BrowserWebViewManager : WebViewManager
{
    public const string HostPage = "index.html";

    // Messages that the host page's bridge handles itself rather than passing them to blazor.webview.js.
    private const string NavigateMessagePrefix = "__e2e:navigate:";

    // Native hosts use a private origin for the app. The page never sees it: it uses the URL that the browser loaded.
    private static readonly Uri AppBaseUri = new("https://0.0.0.0/");

    // The components that the scenarios add from JavaScript, like a native host's RootComponents.RegisterForJavaScript.
    private static readonly JSComponentConfigurationStore JSComponents = CreateJSComponents();

    private readonly WebSocket? _socket;
    private readonly Channel<string> _outgoingMessages = Channel.CreateUnbounded<string>(new() { SingleReader = true });

    private BrowserWebViewManager(IServiceProvider services, IFileProvider fileProvider, WebSocket? socket)
        : base(services, Dispatcher.CreateDefault(), AppBaseUri, fileProvider, JSComponents, HostPage)
    {
        _socket = socket;
    }

    /// <summary>
    /// Creates a manager for one page, which is one web view.
    /// </summary>
    public static BrowserWebViewManager ForPage(IServiceProvider services, IFileProvider fileProvider, WebSocket socket)
        => new(services, fileProvider, socket);

    /// <summary>
    /// Creates a manager that only serves the app's files, the way a native host answers the web view's requests.
    /// </summary>
    public static BrowserWebViewManager ForContent(IServiceProvider services, IFileProvider fileProvider)
        => new(services, fileProvider, socket: null);

    /// <summary>
    /// Writes the response for a request from the page.
    /// </summary>
    public async Task WriteContentAsync(HttpContext context)
    {
        var request = context.Request;
        var relativeUrl = $"{request.Path.Value!.TrimStart('/')}{request.QueryString}";

        // Like the native hosts, answer requests for paths without a file extension with the host page, so that
        // deep links reach the app's router.
        var lastSegment = request.Path.Value!.Split('/')[^1];
        var allowFallbackOnHostPage = !lastSegment.Contains('.');

        TryGetResponseContent(new Uri(AppBaseUri, relativeUrl).AbsoluteUri, allowFallbackOnHostPage, out var statusCode, out _, out var content, out var headers);

        context.Response.StatusCode = statusCode;
        foreach (var (name, value) in headers)
        {
            context.Response.Headers[name] = value;
        }

        await using (content)
        {
            await content.CopyToAsync(context.Response.Body, context.RequestAborted);
        }
    }

    /// <summary>
    /// Relays messages between the page and the app until the page goes away.
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var socket = _socket ?? throw new InvalidOperationException("This manager only serves content.");
        var sendLoop = SendMessagesAsync(socket, cancellationToken);
        try
        {
            await ReceiveMessagesAsync(socket, cancellationToken);
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // The page went away.
        }
        finally
        {
            _outgoingMessages.Writer.TryComplete();
        }

        await sendLoop;
    }

    private static JSComponentConfigurationStore CreateJSComponents()
    {
        var configuration = new JSComponentConfiguration();
        configuration.RegisterScenarioJSComponents();
        return configuration.JSComponents;
    }

    protected override void NavigateCore(Uri absoluteUri)
        => _outgoingMessages.Writer.TryWrite(NavigateMessagePrefix + AppBaseUri.MakeRelativeUri(absoluteUri));

    protected override void SendMessage(string message)
        => _outgoingMessages.Writer.TryWrite(message);

    private async Task ReceiveMessagesAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        var message = new ArrayBufferWriter<byte>();
        try
        {
            while (true)
            {
                var result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType is WebSocketMessageType.Close)
                {
                    return;
                }

                message.Write(buffer.AsSpan(0, result.Count));
                if (result.EndOfMessage)
                {
                    // The host passes its own origin, because the page is the app's only web view.
                    MessageReceived(AppBaseUri, Encoding.UTF8.GetString(message.WrittenSpan));
                    message.ResetWrittenCount();
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    // A native web view delivers messages in the order the host sends them, so a single loop sends them one at a time.
    private async Task SendMessagesAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var message in _outgoingMessages.Reader.ReadAllAsync(cancellationToken))
            {
                await socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, endOfMessage: true, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            // The page went away.
        }
    }

    private sealed class JSComponentConfiguration : IJSComponentConfiguration
    {
        public JSComponentConfigurationStore JSComponents { get; } = new();
    }
}
