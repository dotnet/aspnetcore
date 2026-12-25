// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Microsoft.AspNetCore.SignalR.Internal;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.SignalR;

/// <summary>
/// A default in-memory lifetime manager abstraction for <see cref="Hub"/> instances.
/// </summary>
public class DefaultHubLifetimeManager<THub> : HubLifetimeManager<THub> where THub : Hub
{
    private readonly HubConnectionStore _connections = new HubConnectionStore();
    private readonly HubGroupList _groups = new HubGroupList();
    // Connections by the user identifier they had when they connected, so sending to a user does not scan
    // every connection. Connections without a user identifier are not indexed.
    private readonly HubGroupList _users = new HubGroupList();
    // Serializes changes to _users; sends read it without the lock. HubGroupList compares an entry's connection
    // lists by count, so concurrent changes to one user can replace a recreated entry: a connection added while
    // the user's last connection disconnects could be lost from the index while it stays connected.
    private readonly object _usersLock = new();
    private readonly ILogger _logger;
    private readonly ClientResultsManager _clientResultsManager = new();
    private ulong _lastInvocationId;

    /// <summary>
    /// Initializes a new instance of the <see cref="DefaultHubLifetimeManager{THub}"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public DefaultHubLifetimeManager(ILogger<DefaultHubLifetimeManager<THub>> logger)
    {
        _logger = logger;
    }

    /// <inheritdoc />
    public override Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionId);
        ArgumentNullException.ThrowIfNull(groupName);

        var connection = _connections[connectionId];
        if (connection == null)
        {
            return Task.CompletedTask;
        }

        // Track groups in the connection object
        lock (connection.GroupNames)
        {
            if (!connection.GroupNames.Add(groupName))
            {
                // Connection already in group
                return Task.CompletedTask;
            }

            _groups.Add(connection, groupName);
        }

        // Connection disconnected while adding to group, remove it in case the Add was called after OnDisconnectedAsync removed items from the group
        if (connection.ConnectionAborted.IsCancellationRequested)
        {
            _groups.Remove(connection.ConnectionId, groupName);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionId);
        ArgumentNullException.ThrowIfNull(groupName);

        var connection = _connections[connectionId];
        if (connection == null)
        {
            return Task.CompletedTask;
        }

        // Remove from previously saved groups
        lock (connection.GroupNames)
        {
            if (!connection.GroupNames.Remove(groupName))
            {
                // Connection not in group
                return Task.CompletedTask;
            }

            _groups.Remove(connectionId, groupName);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task SendAllAsync(string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        return SendToAllConnections(methodName, args, include: null, state: null, cancellationToken);
    }

    private Task SendToAllConnections(string methodName, object?[] args, Func<HubConnectionContext, object?, bool>? include, object? state = null, CancellationToken cancellationToken = default)
    {
        List<Task>? tasks = null;
        SerializedHubMessage? message = null;

        // foreach over HubConnectionStore avoids allocating an enumerator
        foreach (var connection in _connections)
        {
            if (include != null && !include(connection, state))
            {
                continue;
            }

            if (message == null)
            {
                message = DefaultHubLifetimeManager<THub>.CreateSerializedInvocationMessage(methodName, args);
            }

            var task = connection.WriteAsync(message, cancellationToken);

            if (!task.IsCompletedSuccessfully)
            {
                if (tasks == null)
                {
                    tasks = new List<Task>();
                }

                tasks.Add(task.AsTask());
            }
            else
            {
                // If it's a IValueTaskSource backed ValueTask,
                // inform it its result has been read so it can reset
                task.GetAwaiter().GetResult();
            }
        }

        if (tasks == null)
        {
            return Task.CompletedTask;
        }

        // Some connections are slow
        return Task.WhenAll(tasks);
    }

    // Tasks and message are passed by ref so they can be lazily created inside the method post-filtering,
    // while still being re-usable when sending to multiple groups
    private static void SendToGroupConnections(string methodName, object?[] args, ConcurrentDictionary<string, HubConnectionContext> connections, Func<HubConnectionContext, object?, bool>? include, object? state, ref List<Task>? tasks, ref SerializedHubMessage? message, CancellationToken cancellationToken)
    {
        // foreach over ConcurrentDictionary avoids allocating an enumerator
        foreach (var connection in connections)
        {
            if (include != null && !include(connection.Value, state))
            {
                continue;
            }

            if (message == null)
            {
                message = DefaultHubLifetimeManager<THub>.CreateSerializedInvocationMessage(methodName, args);
            }

            var task = connection.Value.WriteAsync(message, cancellationToken);

            if (!task.IsCompletedSuccessfully)
            {
                if (tasks == null)
                {
                    tasks = new List<Task>();
                }

                tasks.Add(task.AsTask());
            }
            else
            {
                // If it's a IValueTaskSource backed ValueTask,
                // inform it its result has been read so it can reset
                task.GetAwaiter().GetResult();
            }
        }
    }

    /// <inheritdoc />
    public override Task SendConnectionAsync(string connectionId, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionId);

        var connection = _connections[connectionId];

        if (connection == null)
        {
            return Task.CompletedTask;
        }

        // We're sending to a single connection
        // Write message directly to connection without caching it in memory
        var message = CreateInvocationMessage(methodName, args);

        return connection.WriteAsync(message, cancellationToken).AsTask();
    }

    /// <inheritdoc />
    public override Task SendGroupAsync(string groupName, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var group = _groups[groupName];
        if (group != null)
        {
            // Can't optimize for sending to a single connection in a group because
            // group might be modified inbetween checking and sending
            List<Task>? tasks = null;
            SerializedHubMessage? message = null;
            DefaultHubLifetimeManager<THub>.SendToGroupConnections(methodName, args, group, null, null, ref tasks, ref message, cancellationToken);

            if (tasks != null)
            {
                return Task.WhenAll(tasks);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task SendGroupsAsync(IReadOnlyList<string> groupNames, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        // Each task represents the list of tasks for each of the writes within a group
        List<Task>? tasks = null;
        SerializedHubMessage? message = null;

        foreach (var groupName in groupNames)
        {
            if (string.IsNullOrEmpty(groupName))
            {
                throw new InvalidOperationException("Cannot send to an empty group name.");
            }

            var group = _groups[groupName];
            if (group != null)
            {
                DefaultHubLifetimeManager<THub>.SendToGroupConnections(methodName, args, group, null, null, ref tasks, ref message, cancellationToken);
            }
        }

        if (tasks != null)
        {
            return Task.WhenAll(tasks);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task SendGroupExceptAsync(string groupName, string methodName, object?[] args, IReadOnlyList<string> excludedConnectionIds, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(groupName);

        var group = _groups[groupName];
        if (group != null)
        {
            List<Task>? tasks = null;
            SerializedHubMessage? message = null;

            DefaultHubLifetimeManager<THub>.SendToGroupConnections(methodName, args, group, (connection, state) => !((IReadOnlyList<string>)state!).Contains(connection.ConnectionId), excludedConnectionIds, ref tasks, ref message, cancellationToken);

            if (tasks != null)
            {
                return Task.WhenAll(tasks);
            }
        }

        return Task.CompletedTask;
    }

    private static SerializedHubMessage CreateSerializedInvocationMessage(string methodName, object?[] args)
    {
        return new SerializedHubMessage(CreateInvocationMessage(methodName, args));
    }

    private static HubMessage CreateInvocationMessage(string methodName, object?[] args)
    {
        return new InvocationMessage(methodName, args);
    }

    /// <inheritdoc />
    public override Task SendUserAsync(string userId, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        // A null userId matches the connections without a user identifier, which are not indexed.
        if (userId is null)
        {
            return SendToAllConnections(methodName, args, IsUser, userId, cancellationToken);
        }

        var connections = _users[userId];
        if (connections is null)
        {
            return Task.CompletedTask;
        }

        List<Task>? tasks = null;
        SerializedHubMessage? message = null;
        DefaultHubLifetimeManager<THub>.SendToGroupConnections(methodName, args, connections, IsUser, userId, ref tasks, ref message, cancellationToken);

        return tasks is null ? Task.CompletedTask : Task.WhenAll(tasks);
    }

    // Also applied to indexed connections: one whose UserIdentifier was reassigned after it connected
    // is not sent messages for the user it was indexed under.
    private static bool IsUser(HubConnectionContext connection, object? userId)
    {
        return string.Equals(connection.UserIdentifier, (string?)userId, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override Task OnConnectedAsync(HubConnectionContext connection)
    {
        _connections.Add(connection);

        var userId = connection.UserIdentifier;
        if (userId is not null)
        {
            connection.IndexedUserIdentifier = userId;
            lock (_usersLock)
            {
                _users.Add(connection, userId);
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task OnDisconnectedAsync(HubConnectionContext connection)
    {
        lock (connection.GroupNames)
        {
            // Remove from tracked groups one by one
            foreach (var groupName in connection.GroupNames)
            {
                _groups.Remove(connection.ConnectionId, groupName);
            }
        }

        if (connection.IndexedUserIdentifier is { } userId)
        {
            lock (_usersLock)
            {
                _users.Remove(connection.ConnectionId, userId);
            }
        }

        _connections.Remove(connection);

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public override Task SendAllExceptAsync(string methodName, object?[] args, IReadOnlyList<string> excludedConnectionIds, CancellationToken cancellationToken = default)
    {
        return SendToAllConnections(methodName, args, (connection, state) => !((IReadOnlyList<string>)state!).Contains(connection.ConnectionId), excludedConnectionIds, cancellationToken);
    }

    /// <inheritdoc />
    public override Task SendConnectionsAsync(IReadOnlyList<string> connectionIds, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        // Bound deduplication costs. Large lists retain the original scan without target-sized allocations.
        if (connectionIds.Count > 16)
        {
            return SendToAllConnections(methodName, args, (connection, state) => ((IReadOnlyList<string>)state!).Contains(connection.ConnectionId), connectionIds, cancellationToken);
        }

        List<Task>? tasks = null;
        SerializedHubMessage? message = null;

        for (var i = 0; i < connectionIds.Count; i++)
        {
            var connectionId = connectionIds[i];
            if (IsDuplicateId(connectionIds, i, connectionId))
            {
                continue;
            }

            var connection = _connections[connectionId];
            if (connection is null)
            {
                continue;
            }

            message ??= CreateSerializedInvocationMessage(methodName, args);

            var task = connection.WriteAsync(message, cancellationToken);
            if (!task.IsCompletedSuccessfully)
            {
                tasks ??= new List<Task>();
                tasks.Add(task.AsTask());
            }
            else
            {
                // Consume IValueTaskSource-backed writes so their sources can be reset.
                task.GetAwaiter().GetResult();
            }
        }

        return tasks is null ? Task.CompletedTask : Task.WhenAll(tasks);
    }

    private static bool IsDuplicateId(IReadOnlyList<string> ids, int count, string id)
    {
        if (ids is string[] array)
        {
            return array.AsSpan(0, count).Contains(id);
        }

        for (var i = 0; i < count; i++)
        {
            if (string.Equals(ids[i], id, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public override Task SendUsersAsync(IReadOnlyList<string> userIds, string methodName, object?[] args, CancellationToken cancellationToken = default)
    {
        // As in SendConnectionsAsync, large lists keep the scan to bound deduplication costs; so do lists
        // containing null, which matches the connections without a user identifier (not indexed). Other
        // collection types also keep the scan: Contains uses their own comparer (e.g. the keys of a
        // case-insensitive dictionary), while the index compares user identifiers ordinally.
        if (userIds.Count > 16 || !(userIds is string[] || userIds.GetType() == typeof(List<string>)) || ContainsNull(userIds))
        {
            return SendToAllConnections(methodName, args, (connection, state) => ((IReadOnlyList<string>)state!).Contains(connection.UserIdentifier), userIds, cancellationToken);
        }

        List<Task>? tasks = null;
        SerializedHubMessage? message = null;

        // A connection has one user identifier, so skipping repeated user IDs writes each connection once.
        for (var i = 0; i < userIds.Count; i++)
        {
            var userId = userIds[i];
            if (IsDuplicateId(userIds, i, userId))
            {
                continue;
            }

            var connections = _users[userId];
            if (connections is not null)
            {
                DefaultHubLifetimeManager<THub>.SendToGroupConnections(methodName, args, connections, IsUser, userId, ref tasks, ref message, cancellationToken);
            }
        }

        return tasks is null ? Task.CompletedTask : Task.WhenAll(tasks);
    }

    private static bool ContainsNull(IReadOnlyList<string> ids)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            if (ids[i] is null)
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public override async Task<T> InvokeConnectionAsync<T>(string connectionId, string methodName, object?[] args, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionId);

        var connection = _connections[connectionId];

        if (connection == null)
        {
            throw new IOException($"Connection '{connectionId}' does not exist.");
        }

        var id = Interlocked.Increment(ref _lastInvocationId);
        // prefix the client result ID with 's' for server, so that it won't conflict with other CompletionMessage's from the client
        // e.g. Stream IDs when completing
        var invocationId = $"s{id}";

        using var _ = CancellationTokenUtils.CreateLinkedToken(cancellationToken,
            connection.ConnectionAborted, out var linkedToken);
        var task = _clientResultsManager.AddInvocation<T>(connectionId, invocationId, linkedToken);

        try
        {
            // We're sending to a single connection
            // Write message directly to connection without caching it in memory
            var message = new InvocationMessage(invocationId, methodName, args);

            await connection.WriteAsync(message, cancellationToken);
        }
        catch
        {
            _clientResultsManager.RemoveInvocation(invocationId);
            throw;
        }

        try
        {
            return await task;
        }
        catch
        {
            // ConnectionAborted will trigger a generic "Canceled" exception from the task, let's convert it into a more specific message.
            if (connection.ConnectionAborted.IsCancellationRequested)
            {
                throw new IOException($"Connection '{connectionId}' disconnected.");
            }
            throw;
        }
    }

    /// <inheritdoc/>
    public override Task SetConnectionResultAsync(string connectionId, CompletionMessage result)
    {
        _clientResultsManager.TryCompleteResult(connectionId, result);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public override bool TryGetReturnType(string invocationId, [NotNullWhen(true)] out Type? type)
    {
        if (_clientResultsManager.TryGetType(invocationId, out type))
        {
            return true;
        }
        type = null;
        return false;
    }
}
