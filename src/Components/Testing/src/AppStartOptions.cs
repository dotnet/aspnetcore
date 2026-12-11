// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Options for starting an app under test. Tests that start the same app with the same options share an instance (see
/// <see cref="AppInstance"/>).
/// </summary>
public sealed class AppStartOptions
{
    private static readonly TimeSpan s_defaultStartupTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Additional environment variables to pass to the app process.
    /// Applied on top of manifest-defined variables (overrides them).
    /// </summary>
    public IDictionary<string, string> EnvironmentVariables { get; } = new Dictionary<string, string>();

    /// <summary>
    /// Gets or sets the name of the app's hosting environment, such as <c>Testing</c>, or <see langword="null"/> for the
    /// default, <c>Development</c>.
    /// </summary>
    /// <remarks>
    /// The app reads its environment's settings, for example <c>appsettings.Testing.json</c>. Set either this property or
    /// the <c>ASPNETCORE_ENVIRONMENT</c> variable in <see cref="EnvironmentVariables"/>, not both.
    /// </remarks>
    public string? EnvironmentName { get; set; }

    /// <summary>
    /// Configuration values for the app, by configuration key (for example <c>Section:Key</c>).
    /// </summary>
    /// <remarks>
    /// The app reads them through its environment variables configuration source, so they override the values in the
    /// app's <c>appsettings.json</c> files.
    /// </remarks>
    public IDictionary<string, string> Configuration { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <see cref="AppContext"/> switches to set in the app process before its entry point runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The startup hook that the test infrastructure adds to the app process sets the switches, so they take effect
    /// before any framework code reads them. That matters for switches that the framework caches the first time it
    /// reads them. Each app process has its own switches, so tests that need different values get different instances
    /// and never affect each other.
    /// </para>
    /// <para>
    /// Settings that the runtime reads before managed code starts, such as garbage collector settings, need the app's
    /// <c>runtimeconfig.json</c> instead. A compiled (Native AOT) harness doesn't support this option.
    /// </para>
    /// </remarks>
    public IDictionary<string, bool> AppContextSwitches { get; } = new Dictionary<string, bool>(StringComparer.Ordinal);

    /// <summary>
    /// The minimum levels of the entries that the app records for <see cref="ServerLog"/>, by log category. The key
    /// <c>Default</c> applies to every category without its own level.
    /// </summary>
    /// <remarks>
    /// Without levels here, the server log records what the app's general log levels allow, usually
    /// <see cref="LogLevel.Information"/> and above. Raise the level of a category to observe its debug events, for
    /// example <c>ServerLogLevels["Microsoft.AspNetCore.Components.Server"] = LogLevel.Debug</c>. The levels only affect
    /// the server log, not the app's other logging. A compiled (Native AOT) harness doesn't support this option.
    /// </remarks>
    public IDictionary<string, LogLevel> ServerLogLevels { get; } = new Dictionary<string, LogLevel>(StringComparer.Ordinal);

    /// <summary>
    /// Gets or sets whether the test gets an instance of the app that no other test uses. The instance starts for the
    /// test and stops when the test ends.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use a dedicated instance for a test that observes the app process as a whole: what the app logs outside of the
    /// test's requests, such as in background work or finalizers, or what happens when the app collects garbage (see
    /// <see cref="AppInstance.CollectGarbageAsync(CancellationToken)"/>). Everything that a dedicated instance logs
    /// belongs to its test, so the test's <see cref="ServerLog"/> contains it, and the check for unexpected errors at the
    /// end of the test covers it. That check runs after a garbage collection, so its result doesn't depend on when the
    /// runtime collects garbage.
    /// </para>
    /// <para>
    /// Each dedicated instance costs an app start, so shared instances are the default.
    /// </para>
    /// </remarks>
    public bool Dedicated { get; set; }

    // The test session that a dedicated instance attributes everything it logs to. Part of the deduplication key, so
    // that each test gets its own instance.
    internal string? DedicatedTestSession { get; set; }

    /// <summary>
    /// Gets or sets how long to wait for the app to start and report that it's ready. The default is 60 seconds.
    /// </summary>
    public TimeSpan StartupTimeout { get; set; } = s_defaultStartupTimeout;

    private readonly List<ServiceOverride> _serviceOverrides = [];

    // The service overrides, in the order that the app applies them.
    internal IReadOnlyList<ServiceOverride> ServiceOverrides => _serviceOverrides;

    /// <summary>
    /// Adds a static method that overrides DI services in the app process.
    /// The method must have signature: <c>static void MethodName(IServiceCollection services)</c>.
    /// This is the cross-process equivalent of WAF's <c>ConfigureTestServices</c>.
    /// </summary>
    /// <remarks>
    /// The app applies the overrides after it has registered its own services, in the order that they're added: the
    /// overrides that the attributes of the test assembly, the test class, and the test method add (see
    /// <see cref="TestOptionAttribute"/>), then those of <see cref="ContextTest{TApp}.ConfigureAppAsync(TestOptions)"/>.
    /// If two overrides register the same service, the later one wins. Adding an override again has no effect. The
    /// overrides that one assembly, class, or method declares shouldn't depend on each other's order.
    /// </remarks>
    /// <param name="type">The type containing the static override method.</param>
    /// <param name="methodName">The name of the static method.</param>
    public void ConfigureTestServices(Type type, string methodName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(methodName);
        AddServiceOverride(new(type.AssemblyQualifiedName!, methodName));
    }

    /// <summary>
    /// Adds code that overrides DI services in the app process, after the app has registered its own services.
    /// This is the cross-process equivalent of <c>WebApplicationFactory</c>'s <c>ConfigureTestServices</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The app runs in its own process, which loads the test assembly and runs the code there. So the code can't use
    /// state of the test: pass a <see langword="static"/> lambda, or a static method of the test assembly. The method
    /// that the lambda compiles to identifies the override, so tests with the same overrides share the app instance.
    /// The app applies the overrides in order (see <see cref="ConfigureTestServices(Type, string)"/>).
    /// </para>
    /// <code>
    /// options.ConfigureTestServices(static services => services.AddSingleton&lt;IProductCatalog, TestCatalog&gt;());
    /// options.ConfigureTestServices(TestServices.UseTestCatalog);
    /// </code>
    /// </remarks>
    /// <param name="configureServices">A static lambda, or a static method, that configures the app's services.</param>
    /// <exception cref="ArgumentException">The delegate captures state, or isn't one method.</exception>
    public void ConfigureTestServices(Action<IServiceCollection> configureServices)
    {
        ArgumentNullException.ThrowIfNull(configureServices);

        if (configureServices.GetInvocationList().Length != 1)
        {
            throw new ArgumentException("The service override must be a single lambda or method.", nameof(configureServices));
        }

        var method = configureServices.Method;
        if (configureServices.Target is { } target && GetCapturedState(target.GetType(), method) is { } captured)
        {
            throw new ArgumentException(
                $"The service override captures {captured}, but it runs in the app's process, which can't use the test's " +
                "state. Pass a static lambda (static services => ...) or a static method.",
                nameof(configureServices));
        }

        if (method.DeclaringType is not { } declaringType || method.IsGenericMethod || declaringType.ContainsGenericParameters)
        {
            throw new ArgumentException(
                "The service override must be a lambda or a static method that isn't generic.", nameof(configureServices));
        }

        AddServiceOverride(new(declaringType.AssemblyQualifiedName!, method.Name));
    }

    private void AddServiceOverride(ServiceOverride serviceOverride)
    {
        if (!_serviceOverrides.Contains(serviceOverride))
        {
            _serviceOverrides.Add(serviceOverride);
        }
    }

    // Describes what a delegate's target holds, or returns null for the stateless class that the compiler emits for
    // lambdas that capture nothing.
    private static string? GetCapturedState(Type targetType, MethodInfo method)
    {
        if (!targetType.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
        {
            // A lambda that captures only 'this' compiles to a method of the class, with a name that C# can't declare.
            return method.Name.StartsWith('<') ? "'this'" : $"an instance of {targetType.Name}";
        }

        var fields = targetType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return fields.Length == 0
            ? null
            : string.Join(", ", fields
                .Select(field => field.Name switch
                {
                    var name when name.EndsWith("__this", StringComparison.Ordinal) => "'this'",
                    var name when name.StartsWith("CS$<>", StringComparison.Ordinal) => "variables of an enclosing scope",
                    var name => $"'{name}'",
                })
                .Distinct());
    }

    internal bool IsEmpty
        => EnvironmentVariables.Count == 0 && EnvironmentName is null && Configuration.Count == 0 && AppContextSwitches.Count == 0 &&
            ServerLogLevels.Count == 0 && !Dedicated && _serviceOverrides.Count == 0 &&
            StartupTimeout == s_defaultStartupTimeout;

    // Copies the options that other sets, replacing values with the same key. The service overrides of other come after
    // these ones.
    internal void Override(AppStartOptions other)
    {
        foreach (var (key, value) in other.EnvironmentVariables)
        {
            EnvironmentVariables[key] = value;
        }

        if (other.EnvironmentName is not null)
        {
            EnvironmentName = other.EnvironmentName;
        }

        foreach (var (key, value) in other.Configuration)
        {
            Configuration[key] = value;
        }

        foreach (var (name, isEnabled) in other.AppContextSwitches)
        {
            AppContextSwitches[name] = isEnabled;
        }

        foreach (var (category, level) in other.ServerLogLevels)
        {
            ServerLogLevels[category] = level;
        }

        Dedicated |= other.Dedicated;
        DedicatedTestSession ??= other.DedicatedTestSession;
        foreach (var serviceOverride in other._serviceOverrides)
        {
            AddServiceOverride(serviceOverride);
        }

        if (other.StartupTimeout != s_defaultStartupTimeout)
        {
            StartupTimeout = other.StartupTimeout;
        }
    }

    // Identifies each option that is set, to detect an option that two declarations set. Service overrides add up, so they
    // have no key.
    internal IEnumerable<string> GetKeys()
        => EnvironmentVariables.Keys.Select(name => $"environment variable '{name}'")
            .Concat(EnvironmentName is not null ? ["app environment"] : [])
            .Concat(Configuration.Keys.Select(key => $"app configuration value '{key}'"))
            .Concat(AppContextSwitches.Keys.Select(name => $"AppContext switch '{name}'"))
            .Concat(ServerLogLevels.Keys.Select(category => $"server log level of '{category}'"))
            .Concat(Dedicated ? ["dedicated app"] : [])
            .Concat(StartupTimeout != s_defaultStartupTimeout ? ["startup timeout"] : []);

    /// <inheritdoc/>
    public override string ToString()
        => string.Join(", ", EnvironmentVariables
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => $"environment variable {entry.Key}={entry.Value}")
            .Concat(EnvironmentName is not null ? [$"environment {EnvironmentName}"] : [])
            .Concat(Configuration
                .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => $"{entry.Key}={entry.Value}"))
            .Concat(AppContextSwitches
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => $"AppContext switch {entry.Key}={(entry.Value ? "true" : "false")}"))
            .Concat(ServerLogLevels
                .OrderBy(entry => entry.Key, StringComparer.Ordinal)
                .Select(entry => $"server log level {entry.Key}={entry.Value}"))
            .Concat(Dedicated ? ["dedicated app"] : [])
            .Concat(_serviceOverrides.Select(serviceOverride => $"service override {serviceOverride.MethodName}")));

    // A static method, or the method that a lambda compiles to, which overrides the app's services.
    internal readonly record struct ServiceOverride(string TypeName, string MethodName)
    {
        // The environment variables of the app process that name the type and the method of each service override, by
        // its position in the order that the app applies them.
        internal static string GetTypeVariable(int index) => $"E2E_TEST_SERVICES_{index.ToString(CultureInfo.InvariantCulture)}_TYPE";

        internal static string GetMethodVariable(int index) => $"E2E_TEST_SERVICES_{index.ToString(CultureInfo.InvariantCulture)}_METHOD";
    }
}
