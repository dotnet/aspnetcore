// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Abstractions;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Connections.Features;
using Microsoft.AspNetCore.Http.Connections.Internal.Transports;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Microsoft.AspNetCore.Http.Connections.Internal;

internal sealed partial class HttpConnectionContext : ConnectionContext,
                                     IConnectionIdFeature,
                                     IConnectionItemsFeature,
                                     IConnectionTransportFeature,
                                     IConnectionUserFeature,
                                     IConnectionAuthenticationRefreshFeature,
                                     IConnectionHeartbeatFeature,
                                     ITransferFormatFeature,
                                     IHttpContextFeature,
                                     IHttpTransportFeature,
                                     IConnectionInherentKeepAliveFeature,
                                     IConnectionLifetimeFeature,
                                     IConnectionLifetimeNotificationFeature,
#pragma warning disable CA2252 // This API requires opting into preview features
                                     IStatefulReconnectFeature
#pragma warning restore CA2252 // This API requires opting into preview features
{
    private readonly HttpConnectionDispatcherOptions _options;

    private readonly object _stateLock = new object();
    private readonly object _itemsLock = new object();
    private readonly object _heartbeatLock = new object();
    private List<(Action<object> handler, object state)>? _heartbeatHandlers;
    private readonly ILogger _logger;
    private PipeWriterStream _applicationStream;
    private IDuplexPipe _application;
    private IDictionary<object, object?>? _items;
    private readonly CancellationTokenSource _connectionClosedTokenSource;
    private readonly CancellationTokenSource _connectionCloseRequested;

    private CancellationTokenSource? _sendCts;
    private bool _activeSend;
    private TimeSpan _startedSendTime;
    private bool _useStatefulReconnect;
    // Snapshot of the negotiate principal's identity, captured while that principal is still intact so that
    // identity types deciding IsAuthenticated for themselves are evaluated with their own behavior.
    private UserIdentitySnapshot? _negotiatedUserIdentity;
    // The negotiate principal itself, surfaced as AuthenticationRefreshContext.PreviousUser until the first
    // transport request establishes User.
    private ClaimsPrincipal? _negotiatedUser;
    // Tracks whether this connection was negotiated independently of whether that negotiate principal was null.
    private bool _hasNegotiatedUser;
    // True only when _negotiatedUser is a clone this connection must dispose.
    private bool _ownsNegotiatedUserIdentities;
    // Guards User swaps in UpdateUserAsync so concurrent /refresh requests (or long-polling polls racing
    // explicit /refresh requests) can't roll the connection back to an older identity.
    private readonly object _userLock = new object();
    private Func<AuthenticationRefreshContext, Task<bool>> _onAuthenticationRefresh = DefaultOnAuthenticationRefreshAsync;
    // True only for the WindowsIdentity user clone created by the first long-polling request.
    private bool _ownsUserIdentities;
    private readonly object _userRefreshCallbackLock = new object();
    private List<UserRefreshedCallbackRegistration>? _userRefreshedCallbacks;
    private readonly object _sendingLock = new object();
    internal CancellationToken SendingToken { get; private set; }

    // This tcs exists so that multiple calls to DisposeAsync all wait asynchronously
    // on the same task
    private readonly TaskCompletionSource _disposeTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    internal Func<PipeWriter, Task>? NotifyOnReconnect { get; set; }

    /// <summary>
    /// Creates the DefaultConnectionContext without Pipes to avoid upfront allocations.
    /// The caller is expected to set the <see cref="Transport"/> and <see cref="Application"/> pipes manually.
    /// </summary>
    public HttpConnectionContext(string connectionId, string connectionToken, ILogger logger, MetricsContext metricsContext,
        IDuplexPipe transport, IDuplexPipe application, HttpConnectionDispatcherOptions options, bool useStatefulReconnect,
        ClaimsPrincipal? negotiatedUser = null, bool hasNegotiatedUser = false)
    {
        Transport = transport;
        _applicationStream = new PipeWriterStream(application.Output);
        _application = application;
        _hasNegotiatedUser = hasNegotiatedUser || negotiatedUser is not null;
        _negotiatedUser = negotiatedUser is null ? null : CloneUserIfNeeded(negotiatedUser, out _ownsNegotiatedUserIdentities);
        _negotiatedUserIdentity = UserIdentitySnapshot.Capture(negotiatedUser);

        ConnectionId = connectionId;
        ConnectionToken = connectionToken;
        LastSeenTicks = TimeSpan.FromMilliseconds(Environment.TickCount64);
        _options = options;

        // The default behavior is that both formats are supported.
        SupportedFormats = TransferFormat.Binary | TransferFormat.Text;
        ActiveFormat = TransferFormat.Text;

        _logger = logger ?? NullLogger.Instance;
        MetricsContext = metricsContext;

        // PERF: This type could just implement IFeatureCollection
        Features = new FeatureCollection();
        Features.Set<IConnectionUserFeature>(this);
        Features.Set<IConnectionAuthenticationRefreshFeature>(this);
        Features.Set<IConnectionItemsFeature>(this);
        Features.Set<IConnectionIdFeature>(this);
        Features.Set<IConnectionTransportFeature>(this);
        Features.Set<IConnectionHeartbeatFeature>(this);
        Features.Set<ITransferFormatFeature>(this);
        Features.Set<IHttpContextFeature>(this);
        Features.Set<IHttpTransportFeature>(this);
        Features.Set<IConnectionInherentKeepAliveFeature>(this);
        Features.Set<IConnectionLifetimeFeature>(this);
        Features.Set<IConnectionLifetimeNotificationFeature>(this);

        if (useStatefulReconnect)
        {
#pragma warning disable CA2252 // This API requires opting into preview features
            Features.Set<IStatefulReconnectFeature>(this);
#pragma warning restore CA2252 // This API requires opting into preview features
        }

        _connectionClosedTokenSource = new CancellationTokenSource();
        ConnectionClosed = _connectionClosedTokenSource.Token;

        _connectionCloseRequested = new CancellationTokenSource();
        ConnectionClosedRequested = _connectionCloseRequested.Token;
        AuthenticationExpiration = DateTimeOffset.MaxValue;
        _useStatefulReconnect = useStatefulReconnect;
    }

    public bool UseStatefulReconnect => _useStatefulReconnect;

    public CancellationTokenSource? Cancellation { get; set; }

    public HttpTransportType TransportType { get; set; }

    internal long StartTimestamp { get; set; }

    public SemaphoreSlim WriteLock { get; } = new SemaphoreSlim(1, 1);

    // Used for testing only
    internal Task? DisposeAndRemoveTask { get; set; }

    // Used for LongPolling because we need to create a scope that spans the lifetime of multiple requests on the cloned HttpContext
    internal AsyncServiceScope? ServiceScope { get; set; }

    internal HttpConnectionEndpointMetadata? EndpointMetadata { get; init; }

    internal DateTimeOffset AuthenticationExpiration { get; set; }

    internal bool IsAuthenticationExpirationEnabled => _options.CloseOnAuthenticationExpiration;

    public Task<bool>? TransportTask { get; set; }

    public Task PreviousPollTask { get; set; } = Task.CompletedTask;

    public Task? ApplicationTask { get; set; }

    public TimeSpan LastSeenTicks { get; set; }

    public TimeSpan? LastSeenTicksIfInactive
    {
        get
        {
            lock (_stateLock)
            {
                return Status == HttpConnectionStatus.Inactive ? LastSeenTicks : null;
            }
        }
    }

    public HttpConnectionStatus Status { get; set; } = HttpConnectionStatus.Inactive;

    public override string ConnectionId { get; set; }

    public MetricsContext MetricsContext { get; }

    internal string ConnectionToken { get; set; }

    public override IFeatureCollection Features { get; }

    public ClaimsPrincipal? User { get; set; }

    internal ClaimsPrincipal? UserForLogging => User ?? _negotiatedUser;

    public bool HasInherentKeepAlive { get; set; }

    public override IDictionary<object, object?> Items
    {
        get
        {
            if (_items == null)
            {
                lock (_itemsLock)
                {
                    if (_items == null)
                    {
                        _items = new ConnectionItems(new ConcurrentDictionary<object, object?>());
                    }
                }
            }
            return _items;
        }
        set => _items = value ?? throw new ArgumentNullException(nameof(value));
    }

    public IDuplexPipe Application
    {
        get => _application;
        set
        {
            _applicationStream = new PipeWriterStream(value.Output);
            _application = value;
        }
    }

    internal PipeWriterStream ApplicationStream => _applicationStream;

    public override IDuplexPipe Transport { get; set; }

    public TransferFormat SupportedFormats { get; set; }

    public TransferFormat ActiveFormat { get; set; }

    public HttpContext? HttpContext { get; set; }

    public override CancellationToken ConnectionClosed { get; set; }

    public CancellationToken ConnectionClosedRequested { get; set; }

    public override void Abort()
    {
        ThreadPool.UnsafeQueueUserWorkItem(cts => ((CancellationTokenSource)cts!).Cancel(), _connectionClosedTokenSource);

        HttpContext?.Abort();
    }

    public void OnHeartbeat(Action<object> action, object state)
    {
        lock (_heartbeatLock)
        {
            if (_heartbeatHandlers == null)
            {
                _heartbeatHandlers = new List<(Action<object> handler, object state)>();
            }
            _heartbeatHandlers.Add((action, state));
        }
    }

    public void TickHeartbeat()
    {
        lock (_heartbeatLock)
        {
            if (_heartbeatHandlers == null)
            {
                return;
            }

            foreach (var (handler, state) in _heartbeatHandlers)
            {
                handler(state);
            }
        }
    }

    public Func<AuthenticationRefreshContext, Task<bool>> OnAuthenticationRefresh
    {
        get
        {
            lock (_userLock)
            {
                return _onAuthenticationRefresh;
            }
        }
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            lock (_userLock)
            {
                _onAuthenticationRefresh = value;
            }
        }
    }

    public IDisposable OnAuthenticationRefreshed(Action<AuthenticationRefreshContext, object?> callback, object? state)
    {
        ArgumentNullException.ThrowIfNull(callback);

        var registration = new UserRefreshedCallbackRegistration(this, callback, state);
        lock (_userRefreshCallbackLock)
        {
            _userRefreshedCallbacks ??= new List<UserRefreshedCallbackRegistration>();
            _userRefreshedCallbacks.Add(registration);
        }

        return registration;
    }

    private void RemoveUserRefreshedCallback(UserRefreshedCallbackRegistration registration)
    {
        lock (_userRefreshCallbackLock)
        {
            _userRefreshedCallbacks?.Remove(registration);
        }
    }

    /// <summary>
    /// Updates the User/ClaimsPrincipal on this connection and refreshes the authentication expiration.
    /// </summary>
    /// <param name="user">The refreshed principal to apply to the connection.</param>
    /// <param name="authenticationExpiration">The expiration of the refreshed authentication.</param>
    /// <param name="userRefreshHttpContext">The request context exposed to <see cref="OnAuthenticationRefresh"/> while validating the refreshed principal.</param>
    /// <param name="additionalAuthenticationRefresh">An optional additional policy invoked after <see cref="OnAuthenticationRefresh"/> accepts the refresh.</param>
    /// <param name="replacementHttpContext">The request context to associate with the connection when publishing the refreshed principal.</param>
    /// <remarks>
    /// This uses a two-phase validate-then-publish strategy: <see cref="OnAuthenticationRefresh"/> is awaited
    /// without holding <see cref="_userLock"/> (it may run arbitrary, possibly slow, application code), and the
    /// staleness/identity checks are then re-validated atomically with the swap under the lock. This prevents a
    /// concurrent refresh (for example the /refresh endpoint racing a long-polling poll) that already published
    /// a newer or different identity while the callback was running from being rolled back by this update.
    /// The update is skipped as <see cref="UserUpdateResult.Stale"/> if <paramref name="authenticationExpiration"/>
    /// is older than the currently applied <see cref="AuthenticationExpiration"/>, or if the connection's user
    /// advanced past the snapshot this update's acceptance decision was based on.
    /// </remarks>
    internal Task<UserUpdateResult> UpdateUserAsync(
        ClaimsPrincipal user,
        DateTimeOffset authenticationExpiration,
        HttpContext? userRefreshHttpContext = null,
        Func<AuthenticationRefreshContext, Task<bool>>? additionalAuthenticationRefresh = null,
        HttpContext? replacementHttpContext = null)
        => UpdateUserAsync(user, authenticationExpiration, userRefreshHttpContext, additionalAuthenticationRefresh, replacementHttpContext, onRejected: null);

    internal async Task<UserUpdateResult> UpdateUserAsync(
        ClaimsPrincipal user,
        DateTimeOffset authenticationExpiration,
        HttpContext? userRefreshHttpContext,
        Func<AuthenticationRefreshContext, Task<bool>>? additionalAuthenticationRefresh,
        HttpContext? replacementHttpContext,
        Action<ClaimsPrincipal>? onRejected)
    {
        ClaimsPrincipal? previousUserReference;
        ClaimsPrincipal previousUserSnapshot;
        Func<AuthenticationRefreshContext, Task<bool>> callback;
        lock (_userLock)
        {
            // A concurrent refresh (for example the /refresh endpoint racing a long-polling poll) may have
            // already applied a newer token. Don't roll the connection back to an older one.
            if (IsStale(authenticationExpiration))
            {
                return UserUpdateResult.Stale;
            }

            previousUserReference = User;
            previousUserSnapshot = previousUserReference ?? _negotiatedUser ?? new ClaimsPrincipal(new ClaimsIdentity());
            callback = _onAuthenticationRefresh;
        }

        // Phase 1: validate without holding _userLock. The callback is application code and may be async/slow;
        // it must never run while the lock is held.
        var refreshContext = new AuthenticationRefreshContext
        {
            HttpContext = userRefreshHttpContext ?? HttpContext ?? throw new InvalidOperationException("An HttpContext is required to refresh authentication."),
            ConnectionId = ConnectionId,
            PreviousUser = previousUserSnapshot,
            NewUser = user,
            NewExpiration = authenticationExpiration == DateTimeOffset.MaxValue ? null : authenticationExpiration,
        };

        if (!await InvokeOnAuthenticationRefreshAsync(callback, refreshContext).ConfigureAwait(false))
        {
            var result = GetRejectionResult(
                authenticationExpiration,
                previousUserReference,
                callback,
                UserUpdateResult.Rejected);
            if (result == UserUpdateResult.Rejected)
            {
                onRejected?.Invoke(previousUserSnapshot);
            }

            return result;
        }

        if (additionalAuthenticationRefresh is not null
            && !await additionalAuthenticationRefresh(refreshContext).ConfigureAwait(false))
        {
            return GetRejectionResult(
                authenticationExpiration,
                previousUserReference,
                callback,
                UserUpdateResult.AdditionalPolicyRejected);
        }

        // Phase 2: revalidate and publish atomically under the lock. The acceptance decision above was made
        // against a snapshot; re-check it still reflects the connection's current state before swapping.
        ClaimsPrincipal? previouslyOwnedUser = null;

        lock (_userLock)
        {
            if (HasValidationStateChanged(authenticationExpiration, previousUserReference, callback))
            {
                return UserUpdateResult.Stale;
            }

            if (_ownsUserIdentities && !ReferenceEquals(User, user))
            {
                previouslyOwnedUser = User;
                _ownsUserIdentities = false;
            }

            User = user;
            AuthenticationExpiration = authenticationExpiration;

            if (replacementHttpContext is not null)
            {
                replacementHttpContext.User = user;
                HttpContext = replacementHttpContext;
            }
            else if (HttpContext is { } httpContext)
            {
                httpContext.User = user;
            }
        }

        // Notify callbacks (e.g., the SignalR Hub layer) that the user has been updated. Invoke
        // outside _userLock to avoid reentrancy/deadlock if a callback aborts/disposes the connection.
        UserRefreshedCallbackRegistration[]? callbacks = null;
        lock (_userRefreshCallbackLock)
        {
            if (_userRefreshedCallbacks is { Count: > 0 })
            {
                callbacks = _userRefreshedCallbacks.ToArray();
            }
        }

        if (callbacks is not null)
        {
            foreach (var registration in callbacks)
            {
                try
                {
                    registration.Invoke(refreshContext);
                }
                catch (Exception ex)
                {
                    Log.UserRefreshedCallbackFailed(_logger, ex);
                }
            }
        }

        if (previouslyOwnedUser is not null)
        {
            DisposeOwnedIdentities(previouslyOwnedUser);
        }

        return UserUpdateResult.Updated;
    }

    private bool IsStale(DateTimeOffset authenticationExpiration)
    {
        return authenticationExpiration != DateTimeOffset.MaxValue
            && AuthenticationExpiration != DateTimeOffset.MaxValue
            && authenticationExpiration < AuthenticationExpiration;
    }

    private UserUpdateResult GetRejectionResult(
        DateTimeOffset authenticationExpiration,
        ClaimsPrincipal? previousUser,
        Func<AuthenticationRefreshContext, Task<bool>> callback,
        UserUpdateResult rejectionResult)
    {
        lock (_userLock)
        {
            return HasValidationStateChanged(authenticationExpiration, previousUser, callback)
                ? UserUpdateResult.Stale
                : rejectionResult;
        }
    }

    private bool HasValidationStateChanged(
        DateTimeOffset authenticationExpiration,
        ClaimsPrincipal? previousUser,
        Func<AuthenticationRefreshContext, Task<bool>> callback)
        => IsStale(authenticationExpiration)
            || !ReferenceEquals(User, previousUser)
            || !ReferenceEquals(_onAuthenticationRefresh, callback);

    private async Task<bool> InvokeOnAuthenticationRefreshAsync(Func<AuthenticationRefreshContext, Task<bool>> callback, AuthenticationRefreshContext context)
    {
        try
        {
            return await callback(context).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.UserRefreshingCallbackFailed(_logger, ex);
            return false;
        }
    }

    internal bool IsUserAssociatedWithConnection(ClaimsPrincipal user)
        => IsUserAssociatedWithConnection(user, out _);

    internal bool IsUserAssociatedWithConnection(ClaimsPrincipal user, out ClaimsPrincipal? originalUser)
    {
        lock (_userLock)
        {
            originalUser = User ?? _negotiatedUser;
            if (User is not null)
            {
                return IsUserRefreshAcceptedByDefault(User, user);
            }

            if (!_hasNegotiatedUser)
            {
                // No identity has been associated with this connection yet.
                return true;
            }

            return UserIdentitySnapshot.Matches(_negotiatedUserIdentity, UserIdentitySnapshot.Capture(user));
        }
    }

    internal bool HasNegotiatedUser => _hasNegotiatedUser;

    // Before the first transport request, the negotiate principal is the connection identity. /refresh refuses
    // Windows identities, and this keeps that refusal from being bypassed pre-transport - which also means a
    // refresh callback can never hold the negotiate clone while a transport request disposes it.
    internal bool HasWindowsIdentityUser
    {
        get
        {
            lock (_userLock)
            {
                return HasWindowsIdentity(User) || HasWindowsIdentity(_negotiatedUser);
            }
        }
    }

    private static bool HasWindowsIdentity(ClaimsPrincipal? user)
    {
        if (user is null)
        {
            return false;
        }

        foreach (var identity in user.Identities)
        {
            if (identity is WindowsIdentity)
            {
                return true;
            }
        }

        return false;
    }

    internal void SetUserAndReleaseNegotiatedUser(ClaimsPrincipal? user)
    {
        ClaimsPrincipal? ownedNegotiatedUser;
        lock (_userLock)
        {
            User = user;
            ownedNegotiatedUser = ReleaseNegotiatedUser();
        }

        if (ownedNegotiatedUser is not null)
        {
            DisposeOwnedIdentities(ownedNegotiatedUser);
        }
    }

    // Must be called while holding _userLock. Returns the negotiate principal only when this connection owns
    // its identities and is therefore responsible for disposing them.
    private ClaimsPrincipal? ReleaseNegotiatedUser()
    {
        var owned = _ownsNegotiatedUserIdentities ? _negotiatedUser : null;
        _ownsNegotiatedUserIdentities = false;
        _hasNegotiatedUser = false;
        _negotiatedUser = null;
        _negotiatedUserIdentity = null;

        return owned;
    }

    /// <summary>
    /// Retains <paramref name="user"/> for longer than the request that produced it. Ordinary principals are
    /// returned as-is; only <see cref="WindowsIdentity"/> instances are cloned, because their SafeHandles are
    /// disposed when the request ends. <paramref name="ownsIdentities"/> is <see langword="true"/> when the
    /// caller is responsible for disposing the returned principal's identities.
    /// </summary>
    internal static ClaimsPrincipal CloneUserIfNeeded(ClaimsPrincipal user, out bool ownsIdentities)
    {
        if (user.Identity is not WindowsIdentity windowsIdentity)
        {
            ownsIdentities = false;
            return user;
        }

        ClaimsPrincipal clone;
        var skipFirstIdentity = false;
        if (OperatingSystem.IsWindows() && user is WindowsPrincipal)
        {
            // We want to explicitly create a WindowsPrincipal instead of a ClaimsPrincipal
            // so methods that WindowsPrincipal overrides like 'IsInRole', work as expected.
            clone = new WindowsPrincipal((WindowsIdentity)windowsIdentity.Clone());
            skipFirstIdentity = true;
        }
        else
        {
            clone = new ClaimsPrincipal();
        }

        foreach (var identity in user.Identities)
        {
            if (skipFirstIdentity)
            {
                skipFirstIdentity = false;
                continue;
            }
            clone.AddIdentity(identity.Clone());
        }

        ownsIdentities = true;
        return clone;
    }

    private static Task<bool> DefaultOnAuthenticationRefreshAsync(AuthenticationRefreshContext context)
        => IsUserRefreshAcceptedByDefault(context.PreviousUser, context.NewUser) ? TaskCache.True : TaskCache.False;

    private static bool IsUserRefreshAcceptedByDefault(ClaimsPrincipal? currentUser, ClaimsPrincipal user)
    {
        if (currentUser is null || ReferenceEquals(currentUser, user))
        {
            return true;
        }

        return UserIdentitySnapshot.Matches(
            UserIdentitySnapshot.Capture(currentUser),
            UserIdentitySnapshot.Capture(user));
    }

    internal static bool ClaimsPrincipalContentEquals(ClaimsPrincipal current, ClaimsPrincipal incoming)
    {
        return SequenceEqual(current.Identities, incoming.Identities, ClaimsIdentityContentEquals);
    }

    private static bool ClaimsIdentityContentEquals(ClaimsIdentity current, ClaimsIdentity incoming)
    {
        if (!string.Equals(current.AuthenticationType, incoming.AuthenticationType, StringComparison.Ordinal)
            || !string.Equals(current.NameClaimType, incoming.NameClaimType, StringComparison.Ordinal)
            || !string.Equals(current.RoleClaimType, incoming.RoleClaimType, StringComparison.Ordinal)
            || !string.Equals(current.Label, incoming.Label, StringComparison.Ordinal))
        {
            return false;
        }

        return SequenceEqual(current.Claims, incoming.Claims, ClaimContentEquals);
    }

    private static bool ClaimContentEquals(Claim current, Claim incoming)
    {
        return string.Equals(current.Type, incoming.Type, StringComparison.Ordinal)
            && string.Equals(current.Value, incoming.Value, StringComparison.Ordinal)
            && string.Equals(current.ValueType, incoming.ValueType, StringComparison.Ordinal)
            && string.Equals(current.Issuer, incoming.Issuer, StringComparison.Ordinal)
            && string.Equals(current.OriginalIssuer, incoming.OriginalIssuer, StringComparison.Ordinal);
    }

    private static bool SequenceEqual<T>(IEnumerable<T> current, IEnumerable<T> incoming, Func<T, T, bool> equals)
    {
        using var currentEnumerator = current.GetEnumerator();
        using var incomingEnumerator = incoming.GetEnumerator();

        while (true)
        {
            var currentHasValue = currentEnumerator.MoveNext();
            if (currentHasValue != incomingEnumerator.MoveNext())
            {
                return false;
            }

            if (!currentHasValue)
            {
                return true;
            }

            if (!equals(currentEnumerator.Current, incomingEnumerator.Current))
            {
                return false;
            }
        }
    }

    internal void MarkUserOwned()
    {
        lock (_userLock)
        {
            _ownsUserIdentities = true;
        }
    }

    public async Task DisposeAsync(bool closeGracefully = false)
    {
        Task disposeTask;

        try
        {
            lock (_stateLock)
            {
                if (Status == HttpConnectionStatus.Disposed)
                {
                    disposeTask = _disposeTcs.Task;
                }
                else
                {
                    Status = HttpConnectionStatus.Disposed;

                    Log.DisposingConnection(_logger, ConnectionId);

                    var applicationTask = ApplicationTask ?? Task.CompletedTask;
                    var transportTask = TransportTask ?? Task.CompletedTask;

                    disposeTask = WaitOnTasks(applicationTask, transportTask, closeGracefully);
                }
            }
        }
        finally
        {
            ClaimsPrincipal? ownedUser = null;
            ClaimsPrincipal? ownedNegotiatedUser;
            lock (_userLock)
            {
                if (_ownsUserIdentities)
                {
                    ownedUser = User;
                    _ownsUserIdentities = false;
                }

                // Covers a connection that negotiated but never established a transport, so
                // SetUserAndReleaseNegotiatedUser never ran.
                ownedNegotiatedUser = ReleaseNegotiatedUser();
            }

            if (ownedUser is not null)
            {
                DisposeOwnedIdentities(ownedUser);
            }

            if (ownedNegotiatedUser is not null)
            {
                DisposeOwnedIdentities(ownedNegotiatedUser);
            }

            Cancellation?.Dispose();

            Cancellation = null;

            ServiceScope?.Dispose();
        }

        await disposeTask;
    }

    private static void DisposeOwnedIdentities(ClaimsPrincipal user)
    {
        foreach (var identity in user.Identities)
        {
            (identity as IDisposable)?.Dispose();
        }
    }

    private async Task WaitOnTasks(Task applicationTask, Task transportTask, bool closeGracefully)
    {
        try
        {
            // Closing gracefully means we're only going to close the finished sides of the pipe
            // If the application finishes, that means it's done with the transport pipe
            // If the transport finishes, that means it's done with the application pipe
            if (!closeGracefully)
            {
                Application?.Output.CancelPendingFlush();

                if (TransportType == HttpTransportType.WebSockets)
                {
                    // The websocket transport will close the application output automatically when reading is canceled
                    Cancellation?.Cancel();
                }
                else
                {
                    // Normally it isn't safe to try and acquire this lock because the Send can hold onto it for a long time if there is backpressure
                    // It is safe to wait for this lock now because the Send will be in one of 4 states
                    // 1. In the middle of a write which is in the middle of being canceled by the CancelPendingFlush above, when it throws
                    //    an OperationCanceledException it will complete the PipeWriter which will make any other Send waiting on the lock
                    //    throw an InvalidOperationException if they call Write
                    // 2. About to write and see that there is a pending cancel from the CancelPendingFlush, go to 1 to see what happens
                    // 3. Enters the Send and sees the Dispose state from DisposeAndRemoveAsync and releases the lock
                    // 4. No Send in progress
                    await WriteLock.WaitAsync();
                    try
                    {
                        // Complete the applications read loop
                        Application?.Output.Complete();
                    }
                    finally
                    {
                        WriteLock.Release();
                    }

                    Application?.Input.CancelPendingRead();
                }
            }

            // Wait for either to finish
            var result = await Task.WhenAny(applicationTask, transportTask);

            // If the application is complete, complete the transport pipe (it's the pipe to the transport)
            if (result == applicationTask)
            {
                Transport?.Output.Complete(applicationTask.Exception?.InnerException);
                Transport?.Input.Complete();

                try
                {
                    Log.WaitingForTransport(_logger, TransportType);

                    // Transports are written by us and are well behaved, wait for them to drain
                    await transportTask;
                }
                finally
                {
                    Log.TransportComplete(_logger, TransportType);

                    // Now complete the application
                    Application?.Output.Complete();
                    Application?.Input.Complete();

                    // Trigger ConnectionClosed
                    ThreadPool.UnsafeQueueUserWorkItem(cts => ((CancellationTokenSource)cts!).Cancel(), _connectionClosedTokenSource);
                }
            }
            else
            {
                // If the transport is complete, complete the application pipes
                Application?.Output.Complete(transportTask.Exception?.InnerException);
                Application?.Input.Complete();

                // Trigger ConnectionClosed
                ThreadPool.UnsafeQueueUserWorkItem(cts => ((CancellationTokenSource)cts!).Cancel(), _connectionClosedTokenSource);

                try
                {
                    // A poorly written application *could* in theory get stuck forever and it'll show up as a memory leak
                    Log.WaitingForApplication(_logger);

                    await applicationTask;
                }
                finally
                {
                    Log.ApplicationComplete(_logger);

                    Transport?.Output.Complete();
                    Transport?.Input.Complete();
                }
            }

            // Notify all waiters that we're done disposing
            _disposeTcs.TrySetResult();
        }
        catch (OperationCanceledException)
        {
            _disposeTcs.TrySetCanceled();

            throw;
        }
        catch (Exception ex)
        {
            _disposeTcs.TrySetException(ex);

            throw;
        }
    }

    internal bool TryActivatePersistentConnection(
        ConnectionDelegate connectionDelegate,
        IHttpTransport transport,
        Task currentRequestTask,
        HttpContext context,
        ILogger dispatcherLogger)
    {
        lock (_stateLock)
        {
            if (Status == HttpConnectionStatus.Inactive)
            {
                Status = HttpConnectionStatus.Active;

                PreviousPollTask = currentRequestTask;

                // Call into the end point passing the connection
                ApplicationTask ??= ExecuteApplication(connectionDelegate);

                // Start the transport
                TransportTask = transport.ProcessRequestAsync(context, context.RequestAborted);

                context.Features.Get<IHttpRequestTimeoutFeature>()?.DisableTimeout();

                return true;
            }
            else
            {
                FailActivationUnsynchronized(context, dispatcherLogger);

                return false;
            }
        }
    }

    public bool TryActivateLongPollingConnection(
        ConnectionDelegate connectionDelegate,
        HttpContext nonClonedContext,
        TimeSpan pollTimeout,
        Task currentRequestTask,
        ILoggerFactory loggerFactory,
        ILogger dispatcherLogger)
    {
        lock (_stateLock)
        {
            if (Status == HttpConnectionStatus.Inactive)
            {
                Status = HttpConnectionStatus.Active;

                PreviousPollTask = currentRequestTask;

                // Raise OnConnected for new connections only since polls happen all the time
                if (ApplicationTask == null)
                {
                    HttpConnectionDispatcher.Log.EstablishedConnection(dispatcherLogger);

                    ApplicationTask = ExecuteApplication(connectionDelegate);

                    nonClonedContext.Response.ContentType = "application/octet-stream";

                    // This request has no content
                    nonClonedContext.Response.ContentLength = 0;

                    // On the first poll, we flush the response immediately to mark the poll as "initialized" so future
                    // requests can be made safely
                    TransportTask = Func();
                    async Task<bool> Func()
                    {
                        await nonClonedContext.Response.Body.FlushAsync();
                        return false;
                    };
                }
                else
                {
                    HttpConnectionDispatcher.Log.ResumingConnection(dispatcherLogger);

                    // REVIEW: Performance of this isn't great as this does a bunch of per request allocations
                    Cancellation = new CancellationTokenSource();

                    var timeoutSource = new CancellationTokenSource();
                    var tokenSource = CancellationTokenSource.CreateLinkedTokenSource(Cancellation.Token, nonClonedContext.RequestAborted, timeoutSource.Token);

                    // Dispose these tokens when the request is over
                    nonClonedContext.Response.RegisterForDispose(timeoutSource);
                    nonClonedContext.Response.RegisterForDispose(tokenSource);

                    var longPolling = new LongPollingServerTransport(timeoutSource.Token, Application.Input, loggerFactory, this);

                    // Start the transport
                    TransportTask = longPolling.ProcessRequestAsync(nonClonedContext, tokenSource.Token);

                    // Start the timeout after we return from creating the transport task
                    timeoutSource.CancelAfter(pollTimeout);
                }

                return true;
            }
            else
            {
                FailActivationUnsynchronized(nonClonedContext, dispatcherLogger);

                return false;
            }
        }
    }

    private void FailActivationUnsynchronized(HttpContext nonClonedContext, ILogger dispatcherLogger)
    {
        if (Status == HttpConnectionStatus.Active)
        {
            HttpConnectionDispatcher.Log.ConnectionAlreadyActive(dispatcherLogger, ConnectionId, HttpContext!.TraceIdentifier);

            // Reject the request with a 409 conflict
            nonClonedContext.Response.StatusCode = StatusCodes.Status409Conflict;
            nonClonedContext.Response.ContentType = "text/plain";
        }
        else
        {
            Debug.Assert(Status == HttpConnectionStatus.Disposed);

            HttpConnectionDispatcher.Log.ConnectionDisposed(dispatcherLogger, ConnectionId);

            // Connection was disposed
            nonClonedContext.Response.StatusCode = StatusCodes.Status404NotFound;
            nonClonedContext.Response.ContentType = "text/plain";
        }
    }

    internal async Task<bool> CancelPreviousPoll(HttpContext context)
    {
        CancellationTokenSource? cts;
        lock (_stateLock)
        {
            // Need to sync cts access with DisposeAsync as that will dispose the cts
            if (Status == HttpConnectionStatus.Disposed)
            {
                cts = null;
            }
            else
            {
                cts = Cancellation;
                Cancellation = null;
            }
        }

        using (cts)
        {
            // Cancel the previous request
            cts?.Cancel();

            // TODO: remove transport check once other transports support Stateful Reconnect
            if (UseStatefulReconnect && TransportType == HttpTransportType.WebSockets)
            {
                // Break transport send loop in case it's still waiting on reading from the application
                Application.Input.CancelPendingRead();
                if (!UpdateConnectionPair())
                {
                    context.Response.ContentType = "text/plain";
                    context.Response.StatusCode = StatusCodes.Status204NoContent;
                    return false;
                }
            }

            try
            {
                // Wait for the previous request to drain
                await PreviousPollTask;
            }
            catch (OperationCanceledException)
            {
                // Previous poll canceled due to connection closing, close this poll too
                context.Response.ContentType = "text/plain";
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                return false;
            }

            return true;
        }
    }

    internal SetTransportState TrySetTransport(HttpTransportType transportType, HttpConnectionsMetrics metrics)
    {
        lock (_stateLock)
        {
            if (TransportType == HttpTransportType.None)
            {
                TransportType = transportType;

                if (HttpConnectionsEventSource.Log.IsEnabled() || MetricsContext.ConnectionDurationEnabled)
                {
                    StartTimestamp = Stopwatch.GetTimestamp();
                }

                HttpConnectionsEventSource.Log.ConnectionStart(ConnectionId);

                metrics.ConnectionTransportStart(MetricsContext, transportType);
            }
            else if (TransportType != transportType)
            {
                return SetTransportState.CannotChange;
            }
            else if (!ClientReconnectExpected())
            {
                return SetTransportState.AlreadyActive;
            }

            return SetTransportState.Success;
        }
    }

    public void MarkInactive()
    {
        lock (_stateLock)
        {
            if (Status == HttpConnectionStatus.Active)
            {
                Status = HttpConnectionStatus.Inactive;
                LastSeenTicks = TimeSpan.FromMilliseconds(Environment.TickCount64);
            }
        }
    }

    private async Task ExecuteApplication(ConnectionDelegate connectionDelegate)
    {
        // Verify some initialization invariants
        Debug.Assert(TransportType != HttpTransportType.None, "Transport has not been initialized yet");

        // Jump onto the thread pool thread so blocking user code doesn't block the setup of the
        // connection and transport
        await Task.Yield();

        // Running this in an async method turns sync exceptions into async ones
        await connectionDelegate(this);
    }

    internal void StartSendCancellation()
    {
        if (!_options.TransportSendTimeoutEnabled)
        {
            return;
        }

        lock (_sendingLock)
        {
            if (_sendCts == null || _sendCts.IsCancellationRequested)
            {
                _sendCts = new CancellationTokenSource();
                SendingToken = _sendCts.Token;
            }
            _startedSendTime = TimeSpan.FromMilliseconds(Environment.TickCount64);
            _activeSend = true;
        }
    }

    internal void TryCancelSend(TimeSpan currentTicks)
    {
        if (!_options.TransportSendTimeoutEnabled)
        {
            return;
        }

        lock (_sendingLock)
        {
            if (_activeSend)
            {
                if (currentTicks - _startedSendTime > _options.TransportSendTimeout)
                {
                    _sendCts!.Cancel();

                    Log.TransportSendTimeout(_logger, _options.TransportSendTimeout, ConnectionId);
                }
            }
        }
    }

    internal void StopSendCancellation()
    {
        if (!_options.TransportSendTimeoutEnabled)
        {
            return;
        }

        lock (_sendingLock)
        {
            _activeSend = false;
        }
    }

    public void RequestClose()
    {
        ThreadPool.UnsafeQueueUserWorkItem(static cts => ((CancellationTokenSource)cts!).Cancel(), _connectionCloseRequested);
    }

    private bool UpdateConnectionPair()
    {
        lock (_stateLock)
        {
            // Lock and check _useStatefulReconnect, we want to swap the Pipe completely before DisableReconnect returns if there is contention there.
            // The calling code will start completing the transport after DisableReconnect
            // so we want to avoid any possibility of the new Pipe staying alive or even worse a new WebSocket connection being open when the transport
            // might think it's closed.
            if (!_useStatefulReconnect)
            {
                return false;
            }
            var input = new Pipe(_options.TransportPipeOptions);

            // Add new pipe for reading from and writing to transport from app code
            var transportToApplication = new DuplexPipe(Transport.Input, input.Writer);
            var applicationToTransport = new DuplexPipe(input.Reader, Application.Output);

            Application = applicationToTransport;
            Transport = transportToApplication;
        }

        return true;
    }

#pragma warning disable CA2252 // This API requires opting into preview features
    public void DisableReconnect()
#pragma warning restore CA2252 // This API requires opting into preview features
    {
        lock (_stateLock)
        {
            _useStatefulReconnect = false;
        }
    }

#pragma warning disable CA2252 // This API requires opting into preview features
    public void OnReconnected(Func<PipeWriter, Task> notifyOnReconnect)
#pragma warning restore CA2252 // This API requires opting into preview features
    {
        if (NotifyOnReconnect is null)
        {
            NotifyOnReconnect = notifyOnReconnect;
        }
        else
        {
            var localOnReconnect = NotifyOnReconnect;
            NotifyOnReconnect = async (writer) =>
            {
                await localOnReconnect(writer);
                await notifyOnReconnect(writer);
            };
        }
    }

    // If the connection is using the Stateful Reconnect feature or using LongPolling
    internal bool ClientReconnectExpected()
    {
        return UseStatefulReconnect == true || TransportType == HttpTransportType.LongPolling;
    }

    private sealed class UserRefreshedCallbackRegistration(
        HttpConnectionContext connection,
        Action<AuthenticationRefreshContext, object?> callback,
        object? state) : IDisposable
    {
        private HttpConnectionContext? _connection = connection;

        public void Invoke(AuthenticationRefreshContext context)
        {
            if (_connection is not null)
            {
                callback(context, state);
            }
        }

        public void Dispose()
        {
            var connection = Interlocked.Exchange(ref _connection, null);
            connection?.RemoveUserRefreshedCallback(this);
        }
    }

    internal enum SetTransportState
    {
        Success,
        AlreadyActive,
        CannotChange,
    }

    internal enum UserUpdateResult
    {
        Updated,
        Stale,
        Rejected,
        AdditionalPolicyRejected,
    }

    private static partial class Log
    {
        [LoggerMessage(1, LogLevel.Trace, "Disposing connection {TransportConnectionId}.", EventName = "DisposingConnection")]
        public static partial void DisposingConnection(ILogger logger, string transportConnectionId);

        [LoggerMessage(2, LogLevel.Trace, "Waiting for application to complete.", EventName = "WaitingForApplication")]
        public static partial void WaitingForApplication(ILogger logger);

        [LoggerMessage(3, LogLevel.Trace, "Application complete.", EventName = "ApplicationComplete")]
        public static partial void ApplicationComplete(ILogger logger);

        [LoggerMessage(4, LogLevel.Trace, "Waiting for {TransportType} transport to complete.", EventName = "WaitingForTransport")]
        public static partial void WaitingForTransport(ILogger logger, HttpTransportType transportType);

        [LoggerMessage(5, LogLevel.Trace, "{TransportType} transport complete.", EventName = "TransportComplete")]
        public static partial void TransportComplete(ILogger logger, HttpTransportType transportType);

        [LoggerMessage(6, LogLevel.Trace, "Shutting down both the application and the {TransportType} transport.", EventName = "ShuttingDownTransportAndApplication")]
        public static partial void ShuttingDownTransportAndApplication(ILogger logger, HttpTransportType transportType);

        [LoggerMessage(7, LogLevel.Trace, "Waiting for both the application and {TransportType} transport to complete.", EventName = "WaitingForTransportAndApplication")]
        public static partial void WaitingForTransportAndApplication(ILogger logger, HttpTransportType transportType);

        [LoggerMessage(8, LogLevel.Trace, "The application and {TransportType} transport are both complete.", EventName = "TransportAndApplicationComplete")]
        public static partial void TransportAndApplicationComplete(ILogger logger, HttpTransportType transportType);

        [LoggerMessage(9, LogLevel.Trace, "{Timeout}ms elapsed attempting to send a message to the transport. Closing connection {TransportConnectionId}.", EventName = "TransportSendTimeout")]
        public static partial void TransportSendTimeout(ILogger logger, TimeSpan timeout, string transportConnectionId);

        [LoggerMessage(10, LogLevel.Error, "An IConnectionAuthenticationRefreshFeature.OnAuthenticationRefreshed callback threw an exception.", EventName = "UserRefreshedCallbackFailed")]
        public static partial void UserRefreshedCallbackFailed(ILogger logger, Exception exception);

        [LoggerMessage(11, LogLevel.Error, "The IConnectionAuthenticationRefreshFeature.OnAuthenticationRefresh callback threw an exception. The user update was rejected.", EventName = "UserRefreshingCallbackFailed")]
        public static partial void UserRefreshingCallbackFailed(ILogger logger, Exception exception);
    }
}
