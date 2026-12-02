// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.Extensions.Internal;

namespace Microsoft.AspNetCore.SignalR;

/// <summary>
/// Context for a Hub invocation.
/// </summary>
public class HubInvocationContext
{
    internal ObjectMethodExecutor ObjectMethodExecutor { get; } = default!;

    private readonly string _hubMethodName;

    /// <summary>
    /// Instantiates a new instance of the <see cref="HubInvocationContext"/> class.
    /// </summary>
    /// <param name="context">Context for the active Hub connection and caller.</param>
    /// <param name="serviceProvider">The <see cref="IServiceProvider"/> specific to the scope of this Hub method invocation.</param>
    /// <param name="hub">The instance of the Hub.</param>
    /// <param name="hubMethod">The <see cref="MethodInfo"/> for the Hub method being invoked.</param>
    /// <param name="hubMethodArguments">The arguments provided by the client.</param>
    public HubInvocationContext(HubCallerContext context, IServiceProvider serviceProvider, Hub hub, MethodInfo hubMethod, IReadOnlyList<object?> hubMethodArguments)
    {
        Hub = hub;
        ServiceProvider = serviceProvider;
        HubMethod = hubMethod;
        HubMethodArguments = hubMethodArguments;
        Context = context;
        _hubMethodName = hubMethod.GetCustomAttribute<HubMethodNameAttribute>()?.Name ?? hubMethod.Name;
    }

    internal HubInvocationContext(ObjectMethodExecutor objectMethodExecutor, string hubMethodName, HubCallerContext context, IServiceProvider serviceProvider, Hub hub, object?[] hubMethodArguments)
        : this(context, serviceProvider, hub, objectMethodExecutor.MethodInfo, hubMethodArguments)
    {
        ObjectMethodExecutor = objectMethodExecutor;
        _hubMethodName = hubMethodName;
    }

    /// <summary>
    /// Gets the context for the active Hub connection and caller.
    /// </summary>
    public HubCallerContext Context { get; }

    /// <summary>
    /// Gets the Hub instance.
    /// </summary>
    public Hub Hub { get; }

    /// <summary>
    /// Gets the name of the Hub method being invoked. This is the name specified by <see cref="HubMethodNameAttribute"/>
    /// if the method has one, otherwise it is the name of <see cref="HubMethod"/>.
    /// </summary>
    public string HubMethodName => _hubMethodName;

    /// <summary>
    /// Gets the arguments provided by the client.
    /// </summary>
    public IReadOnlyList<object?> HubMethodArguments { get; }

    /// <summary>
    /// The <see cref="IServiceProvider"/> specific to the scope of this Hub method invocation.
    /// </summary>
    public IServiceProvider ServiceProvider { get; }

    /// <summary>
    /// The <see cref="MethodInfo"/> for the Hub method being invoked.
    /// </summary>
    public MethodInfo HubMethod { get; }
}
