using Microsoft.JSInterop;

namespace Company.WebWorker1;

public sealed class WebWorkerClient(IJSObjectReference worker) : IAsyncDisposable
{
    private const int DefaultTimeoutMs = 60000;
    private static readonly string DefaultAssemblyName = typeof(WebWorkerClient).Assembly.GetName().Name!;

    public static async Task<WebWorkerClient> CreateAsync(IJSRuntime jsRuntime, int timeoutMs = DefaultTimeoutMs, string? assemblyName = null, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var module = await jsRuntime.InvokeAsync<IJSObjectReference>(
                "import", cancellationToken, "./_content/Company.WebWorker1/dotnet-web-worker-client.js");

            var resolvedName = assemblyName ?? DefaultAssemblyName;
            var options = new { assemblyName = resolvedName };
            // Not cancellable, so that we always get a reference to the started worker and can terminate it.
            var workerRef = await module.InvokeAsync<IJSObjectReference>("create", options);
            var client = new WebWorkerClient(workerRef);

            try
            {
                await workerRef.InvokeVoidAsync("waitForReady", cancellationToken, timeoutMs);
            }
            catch
            {
                await client.DisposeAsync();
                throw;
            }

            return client;
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException($"Unable to create the web worker JavaScript object: {ex.Message}", ex);
        }
    }

    // Invokes a [JSExport] method from the web worker.
    // The method string is the fully qualified path: "AssemblyName.ClassName.MethodName".
    // Arguments and return values must be primitive types or strings.
    public async Task<TResult> InvokeAsync<TResult>(string method, object[] args, int timeoutMs = DefaultTimeoutMs, CancellationToken cancellationToken = default)
    {
        try
        {
            return await worker.InvokeAsync<TResult>("invoke", cancellationToken, [method, args, timeoutMs]);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException($"Unable to invoke the web worker JavaScript function: {ex.Message}", ex);
        }
    }

    public async Task InvokeVoidAsync(string method, object[] args, int timeoutMs = DefaultTimeoutMs, CancellationToken cancellationToken = default)
    {
        try
        {
            await worker.InvokeVoidAsync("invoke", cancellationToken, [method, args, timeoutMs]);
        }
        catch (JSException ex)
        {
            throw new InvalidOperationException($"Unable to invoke the web worker JavaScript function: {ex.Message}", ex);
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await worker.InvokeVoidAsync("terminate");
        }
        catch (JSDisconnectedException)
        {
            // JS interop disconnected, worker is already gone
        }

        await worker.DisposeAsync();
    }
}
