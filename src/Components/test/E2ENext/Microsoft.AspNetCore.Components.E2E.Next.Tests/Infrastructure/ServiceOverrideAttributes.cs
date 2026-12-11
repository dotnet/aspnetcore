// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Endpoints;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;

/// <summary>
/// Stores TempData in the session instead of a cookie (<see cref="TempDataProviderType.SessionStorage"/>), as a service
/// override of the Blazor Web App, when the value (or the test argument that <see cref="TestOptionAttribute.FromParameter"/>
/// names) is <see langword="true"/>.
/// </summary>
public sealed class SessionTempDataAttribute : TestOptionAttribute
{
    private readonly bool? _enabled;

    public SessionTempDataAttribute()
    {
    }

    public SessionTempDataAttribute(bool enabled) => _enabled = enabled;

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (GetValue(_enabled, testCase, "[SessionTempData]") is true)
        {
            options.App.ConfigureTestServices(UseSessionStorage);
        }
    }

    private static void UseSessionStorage(IServiceCollection services)
        => services.Configure<RazorComponentsServiceOptions>(options => options.TempDataProviderType = TempDataProviderType.SessionStorage);
}

/// <summary>
/// Registers HybridCache, which <c>CacheView</c> and circuit persistence then use instead of the memory cache, as a
/// service override of the Blazor Web App, when the value (or the test argument that
/// <see cref="TestOptionAttribute.FromParameter"/> names) is <see langword="true"/>.
/// </summary>
public sealed class HybridCacheStoreAttribute : TestOptionAttribute
{
    private readonly bool? _enabled;

    public HybridCacheStoreAttribute()
    {
    }

    public HybridCacheStoreAttribute(bool enabled) => _enabled = enabled;

    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (GetValue(_enabled, testCase, "[HybridCacheStore]") is true)
        {
            options.App.ConfigureTestServices(AddHybridCache);
        }
    }

    private static void AddHybridCache(IServiceCollection services) => services.AddHybridCache();
}

/// <summary>
/// Replaces the app's streaming control with <see cref="LockedStreamingControl"/>, as a service override of the Blazor Web
/// App, so that the test releases each step of the streaming scenarios with a server lock. Use it for single tests; a test
/// class can register the control in <c>ConfigureAppAsync</c>.
/// </summary>
public sealed class LockedStreamingAttribute : TestOptionAttribute
{
    public override void Apply(TestOptions options, UITestCase testCase)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.App.ConfigureTestServices(LockedStreamingControl.Register);
    }
}