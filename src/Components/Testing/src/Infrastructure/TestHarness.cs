// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Infrastructure;

/// <summary>
/// Adds the test infrastructure to the apps that tests start. The startup hook that the source generator emits into the
/// test assembly calls <see cref="Initialize(Assembly)"/> in the app's process, before the app's code runs.
/// </summary>
/// <remarks>
/// <para>
/// The infrastructure joins each host when the app builds it, through the <c>HostBuilding</c> event of the
/// <c>Microsoft.Extensions.Hosting</c> diagnostic listener, which <c>WebApplicationFactory</c> uses too. Every builder
/// raises it: <c>WebApplication.CreateBuilder</c>, <c>CreateSlimBuilder</c> and <c>CreateEmptyBuilder</c>, and the
/// generic host. The infrastructure registers its services after the app's own.
/// </para>
/// <para>In a web host, it registers:</para>
/// <list type="bullet">
///   <item>Readiness notification service that POSTs to the test harness when the app starts</item>
///   <item>Parent PID watcher for auto-termination on test crash</item>
///   <item><see cref="TestSessionContext"/>, the locks that tests hold on the app's code (see <see cref="ServerLock"/>), and the middleware that identifies the test of each request, before the middleware of the app's other startup filters</item>
///   <item>The server log that tests read with <see cref="ServerLog"/>, which includes unobserved task exceptions</item>
///   <item>The static web assets of the app's build output in every environment, not only in Development</item>
/// </list>
/// <para>In every host, it applies:</para>
/// <list type="bullet">
///   <item>Static method service overrides, in order (when <c>E2E_TEST_SERVICES_0_TYPE</c> + <c>E2E_TEST_SERVICES_0_METHOD</c>, and so on, are set)</item>
///   <item>The test's session on the app's <c>IHttpClientFactory</c> calls to other apps on this machine</item>
///   <item>In apps that use authentication, the users that tests sign browser contexts in as (see <see cref="TestSignInExtensions"/>)</item>
/// </list>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class TestHarness
{
    /// <summary>
    /// Adds the test infrastructure to the hosts that the process builds from now on.
    /// </summary>
    /// <param name="testAssembly">The test assembly, whose generated resolver resolves the test's service overrides.</param>
    public static void Initialize(Assembly testAssembly)
    {
        ArgumentNullException.ThrowIfNull(testAssembly);

        DiagnosticListener.AllListeners.Subscribe(new HostBuildingObserver(testAssembly));
    }

    // Runs after the app has registered its own services.
    internal static void ConfigureHost(HostBuilderContext context, IServiceCollection services, Assembly testAssembly)
    {
        // Web hosts register their environment as an instance.
        var webHostEnvironment = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(IWebHostEnvironment))
            ?.ImplementationInstance as IWebHostEnvironment;
        if (webHostEnvironment is not null)
        {
            AddWebHostInfrastructure(services, webHostEnvironment, context.Configuration);
        }

        foreach (var configureServices in ResolveServiceOverrides(testAssembly))
        {
            configureServices(services);
        }

        // The app's calls to other apps on this machine carry the test's session. Only apps that use
        // IHttpClientFactory have Microsoft.Extensions.Http, so the registration mustn't run in the others.
        if (TestSessionForwarding.IsUsedBy(services))
        {
            TestSessionForwarding.AddTo(services);
        }

        // Tests can sign browser contexts in as users of apps that use authentication (see TestSignInExtensions).
        if (TestSignIn.IsUsedBy(services))
        {
            TestSignIn.AddTo(services);
        }
    }

    static void AddWebHostInfrastructure(IServiceCollection services, IWebHostEnvironment environment, IConfiguration configuration)
    {
        // The test infrastructure runs apps from their build output, which serves the static web assets of the app's
        // packages and referenced projects, such as the Blazor script, only when the web defaults enable them, in
        // Development. Tests can run an app in another environment (see AppStartOptions.EnvironmentName).
        if (!environment.IsDevelopment())
        {
            StaticWebAssetsLoader.UseStaticWebAssets(environment, configuration);
        }

        services.AddHostedService<ReadinessNotificationService>();
        services.AddHostedService<ParentProcessWatcher>();

        // Test infrastructure: session context, lock provider, and middleware.
        // Always registered; no-op when tests don't use them. A scope belongs to the test of the request that creates
        // it, which for a circuit is the request that carries the circuit.
        services.AddScoped(services => new TestSessionContext(
            TestSessionContext.CurrentSession, services.GetRequiredService<TestLockProvider>()));
        services.AddSingleton<TestLockProvider>();

        // The first startup filter adds the first middleware, so the middleware identifies the test of each request
        // before the middleware of the app's startup filters runs.
        services.Insert(0, ServiceDescriptor.Transient<IStartupFilter, TestInfrastructureStartupFilter>());

        // The server log that tests read (see ServerLog). An app instance that is dedicated to a test attributes
        // everything it logs to that test.
        services.AddSingleton(_ => new ServerLogRecorder(
            Environment.GetEnvironmentVariable(ServerLogRecorder.DedicatedTestSessionVariable)));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, ServerLogProvider>());
        services.AddHostedService<UnobservedTaskExceptionLogger>();
    }

    // The service overrides that the env vars name, in order.
    static List<Action<IServiceCollection>> ResolveServiceOverrides(Assembly testAssembly)
    {
        var overrides = new List<Action<IServiceCollection>>();
        for (var i = 0; Environment.GetEnvironmentVariable(AppStartOptions.ServiceOverride.GetTypeVariable(i)) is { Length: > 0 } overrideTypeName; i++)
        {
            var overrideMethodName = Environment.GetEnvironmentVariable(AppStartOptions.ServiceOverride.GetMethodVariable(i))
                ?? throw new InvalidOperationException($"The service override of type '{overrideTypeName}' has no method.");
            overrides.Add(ResolveServiceOverride(testAssembly, overrideTypeName, overrideMethodName));
        }

        return overrides;
    }

    static Action<IServiceCollection> ResolveServiceOverride(Assembly testAssembly, string overrideTypeName, string overrideMethodName)
    {
        // Try the source-generated resolver first (no reflection on the target method)
        if (TryResolveViaGeneratedResolver(testAssembly, overrideTypeName, overrideMethodName) is { } configureServices)
        {
            return configureServices;
        }

        // Fall back to reflection if the resolver didn't handle it
        var type = Type.GetType(overrideTypeName)
            ?? throw new InvalidOperationException(
                $"Could not resolve service override type '{overrideTypeName}'. " +
                "Ensure the type name is assembly-qualified and the assembly is loadable.");

        // A static method, or the method that a lambda that captures nothing compiles to, which is an instance
        // method of a stateless class that the compiler emits.
        var method = type.GetMethod(overrideMethodName,
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null, [typeof(IServiceCollection)], null)
            ?? throw new InvalidOperationException(
                $"Could not find method '{overrideMethodName}(IServiceCollection)' on type '{type.FullName}'.");
        var target = method.IsStatic ? null : Activator.CreateInstance(type, nonPublic: true);

        return services =>
        {
            method.Invoke(target, [services]);
        };
    }

    static Action<IServiceCollection>? TryResolveViaGeneratedResolver(
        Assembly testAssembly, string overrideTypeName, string overrideMethodName)
    {
        try
        {
            // The source generator emits this well-known type in every test assembly
            var resolverType = testAssembly.GetType("Microsoft.AspNetCore.Components.Testing.Generated.ServiceOverrideResolver");
            if (resolverType is null)
            {
                return null;
            }

            var resolver = (IServiceOverrideResolver)Activator.CreateInstance(resolverType)!;
            return resolver.TryResolve(overrideTypeName, overrideMethodName);
        }
        catch
        {
            // If anything goes wrong with the generated resolver, fall back to reflection
            return null;
        }
    }
}