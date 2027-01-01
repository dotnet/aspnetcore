// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// The test that the app's current work is for: the test that sent the request, or whose page the circuit belongs to.
/// Inject it into the services that a test overrides (see <see cref="ServerStartOptions.ConfigureServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>)
/// to let the test control them.
/// </summary>
/// <remarks>
/// <para>
/// The service is scoped. It's available in every app that the test infrastructure starts with its startup hook. The browser
/// contexts that the test infrastructure creates identify the test on every request, so a request scope and a circuit
/// scope both know their test. Work that no test sent, such as the app's background work, has no test.
/// </para>
/// <para>
/// The app's calls through <c>IHttpClientFactory</c> clients to other apps on this machine, such as a backend API that
/// the test also started, carry the test too. So the test can hold the backend's code with
/// <see cref="UITest.GetRemoteLock(ServerInstance, string)"/>.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// sealed class GatedCatalog(TestSessionContext test) : IProductCatalog
/// {
///     public async Task&lt;IReadOnlyList&lt;Product&gt;&gt; GetProductsAsync()
///     {
///         await test.WaitForLockAsync("products");
///         return [new("Test product", 1m)];
///     }
/// }
/// </code>
/// </example>
public sealed class TestSessionContext
{
    // The cookie by which browser contexts identify their test, and the header by which an app's requests to other apps
    // identify it (see TestSessionForwardingFilter).
    internal const string SessionCookie = "e2e-test-session";
    internal const string SessionHeader = "X-Test-Session";

    // The test of the request that the middleware handles, which flows to the circuits that the request carries.
    private static readonly AsyncLocal<string?> s_currentSession = new();

    private readonly TestLockProvider _locks;

    internal TestSessionContext(string? id, TestLockProvider locks)
    {
        Id = id;
        _locks = locks;
    }

    /// <summary>
    /// Gets the identifier of the test, or <see langword="null"/> if no test sent the work.
    /// </summary>
    public string? Id { get; }

    internal static string? CurrentSession
    {
        get => s_currentSession.Value;
        set => s_currentSession.Value = value;
    }

    /// <summary>
    /// Waits until the test releases the lock named <paramref name="name"/>. The test holds each of its locks until it
    /// releases it (see <see cref="RemoteLock"/>), so the code after the wait runs when the test says so.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The code after the wait always runs after the code that reached the lock yields, through the current
    /// synchronization context, also when the test has released the lock already. So it runs at the same point whether
    /// the test released the lock before or after the code reached it, however fast the machine is: in a Blazor
    /// component, after the render batch that is in progress.
    /// </para>
    /// <para>
    /// Returns a completed task if no test sent the work. Each test has its own locks, so tests that share the app
    /// don't release each other's code.
    /// </para>
    /// </remarks>
    /// <param name="name">The name of the lock, which the test uses to release it.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public Task WaitForLockAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return Id is null
            ? Task.CompletedTask
            : WaitAsync(_locks.WaitOn(GetLockKey(Id, name)), cancellationToken);

        // The app's code reaches the lock before it awaits the task, so a test that releases the lock as soon as the code
        // reaches it can complete the task first. Without the yield, the code would then continue synchronously, inside
        // the work that reached the lock, but only when the machine is slow enough for the test to win that race.
        static async Task WaitAsync(Task released, CancellationToken cancellationToken)
        {
            await Task.Yield();
            await released.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal static string GetLockKey(string session, string name) => $"{session}:{name}";
}
