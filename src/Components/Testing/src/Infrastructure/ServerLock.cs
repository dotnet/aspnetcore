// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// A lock that a test holds on code in an app: the app's code waits at
/// <see cref="TestSessionContext.WaitForLockAsync(string, CancellationToken)"/> until the test releases the lock. Use it
/// to observe what the app shows while an operation is in progress, such as a loading state or streamed content.
/// </summary>
/// <remarks>
/// <para>
/// The test holds each of its locks from its start, so the app's code waits even if it reaches the lock before the test
/// asks for it. The test releases its locks when it ends. Get a lock with
/// <see cref="Playwright.UITest.GetServerLock(ServerInstance, string)"/> or
/// <see cref="Playwright.ContextTest{TApp}.GetServerLock(string)"/>.
/// </para>
/// <para>
/// The test infrastructure provides locks in apps that load its hosting startup, which apps that use
/// <c>WebApplication.CreateSlimBuilder</c> and compiled (Native AOT) harnesses don't.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// var products = GetServerLock("products");
/// await Page.GotoAsync("/products", new() { WaitUntil = WaitUntilState.Commit });
/// await products.WaitUntilReachedAsync();
/// await Expect(Page.GetByText("Loading...")).ToBeVisibleAsync();
///
/// await products.ReleaseAsync();
/// await Expect(Page.GetByRole(AriaRole.Listitem)).ToHaveCountAsync(2);
/// </code>
/// </example>
public sealed class ServerLock : IAsyncDisposable
{
    private readonly ServerInstance _server;
    private readonly string _key;
    private bool _released;

    internal ServerLock(ServerInstance server, string session, string name)
    {
        _server = server;
        _key = TestSessionContext.GetLockKey(session, name);
        Name = name;
    }

    /// <summary>Gets the name of the lock.</summary>
    public string Name { get; }

    /// <summary>
    /// Waits until the app's code reaches the lock, which it then waits on until the test releases it.
    /// </summary>
    /// <param name="timeout">How long to wait. The default is 30 seconds.</param>
    /// <exception cref="TimeoutException">The app's code didn't reach the lock in time.</exception>
    public async Task WaitUntilReachedAsync(TimeSpan? timeout = null)
    {
        var actualTimeout = timeout ?? TimeSpan.FromSeconds(30);
        if (!await _server.WaitUntilLockReachedAsync(_key, actualTimeout).ConfigureAwait(false))
        {
            throw new TimeoutException(
                $"The app '{_server.AppName}' didn't reach the lock '{Name}' within {actualTimeout.TotalSeconds:0.###} seconds. " +
                $"Check that the app's code waits on it with {nameof(TestSessionContext)}.{nameof(TestSessionContext.WaitForLockAsync)} " +
                "for the test's request.");
        }
    }

    /// <summary>
    /// Releases the lock, so the app's code that waits on it continues. Releasing it again does nothing.
    /// </summary>
    public async Task ReleaseAsync()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        await _server.ReleaseLockAsync(_key).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await ReleaseAsync().ConfigureAwait(false);
}