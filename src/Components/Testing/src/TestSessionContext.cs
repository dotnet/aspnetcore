// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// The test that the app's current work is for: the test that sent the request, or whose page the circuit belongs to.
/// Inject it into the services that a test overrides (see <see cref="AppStartOptions.ConfigureTestServices(Action{Microsoft.Extensions.DependencyInjection.IServiceCollection})"/>)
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
/// <see cref="UITest.GetServerLock(AppInstance, string)"/>.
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

    // The test that a dedicated app instance belongs to (AppStartOptions.Dedicated).
    internal const string DedicatedTestSessionVariable = "E2E_DEDICATED_TEST_SESSION";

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

    /// <summary>
    /// Gets the identifier of the test that the app instance is dedicated to (see <see cref="AppStartOptions.Dedicated"/>),
    /// or <see langword="null"/> if tests share the instance.
    /// </summary>
    /// <remarks>
    /// Everything that a dedicated instance does is for its test, including work outside of the test's requests, such
    /// as background work and finalizers, so the app can attribute that work to the test.
    /// </remarks>
    public static string? DedicatedTestSession { get; } = Environment.GetEnvironmentVariable(DedicatedTestSessionVariable) is { Length: > 0 } session
        ? session
        : null;

    internal static string? CurrentSession
    {
        get => s_currentSession.Value;
        set => s_currentSession.Value = value;
    }

    /// <summary>
    /// Waits until the test releases the lock named <paramref name="name"/>. The test holds each of its locks until it
    /// releases it (see <see cref="ServerLock"/>), so the code after the wait runs when the test says so.
    /// </summary>
    /// <remarks>
    /// Returns a completed task if no test sent the work. Each test has its own locks, so tests that share the app
    /// don't release each other's code.
    /// </remarks>
    /// <param name="name">The name of the lock, which the test uses to release it.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    public Task WaitForLockAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);

        return Id is null
            ? Task.CompletedTask
            : _locks.WaitOn(GetLockKey(Id, name)).WaitAsync(cancellationToken);
    }

    internal static string GetLockKey(string session, string name) => $"{session}:{name}";
}