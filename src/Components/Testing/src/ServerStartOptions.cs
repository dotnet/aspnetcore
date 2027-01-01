// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Globalization;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Options for starting an app through the E2E test infrastructure.
/// These options form part of the deduplication key: starting an app
/// twice with the same app name and same options returns the same instance.
/// </summary>
public class ServerStartOptions
{
    private const int DefaultReadinessTimeoutMs = 60_000;

    /// <summary>
    /// Additional environment variables to pass to the app process.
    /// Applied on top of manifest-defined variables (overrides them).
    /// </summary>
    public Dictionary<string, string> EnvironmentVariables { get; } = new();

    /// <summary>
    /// Configuration values for the app, by configuration key (for example <c>Section:Key</c>).
    /// </summary>
    /// <remarks>
    /// The app reads them through its environment variables configuration source, so they override the values in the
    /// app's <c>appsettings.json</c> files.
    /// </remarks>
    public Dictionary<string, string> Configuration { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets whether the test gets a server that no other test uses. The server starts for the test and stops
    /// when the test ends.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Use a dedicated server for a test that observes the app process as a whole, such as what the app does outside
    /// of the test's requests. Everything that the server does is for the test.
    /// </para>
    /// <para>
    /// Each dedicated server costs an app start, so shared servers are the default.
    /// </para>
    /// </remarks>
    public bool Dedicated { get; set; }

    // Identifies the test that a dedicated server belongs to. Part of the deduplication key, so that each test gets its own
    // server.
    internal string? DedicatedTestSession { get; set; }

    /// <summary>
    /// Readiness timeout in milliseconds. Default 60s covers WASM apps
    /// that need to download the .NET runtime on first load.
    /// </summary>
    public int ReadinessTimeoutMs { get; set; } = DefaultReadinessTimeoutMs;

    private readonly List<ServiceOverride> _serviceOverrides = [];

    // The service overrides, in the order that the app applies them.
    internal IReadOnlyList<ServiceOverride> ServiceOverrides => _serviceOverrides;

    /// <summary>
    /// Adds a static method that overrides DI services in the app process.
    /// The method must have signature: <c>static void MethodName(IServiceCollection services)</c>.
    /// This is the cross-process equivalent of WAF's <c>ConfigureTestServices</c>.
    /// </summary>
    /// <remarks>
    /// The app applies the overrides after it has registered its own services, in the order that they're added. If two
    /// overrides register the same service, the later one wins. Adding an override again has no effect.
    /// </remarks>
    /// <param name="type">The type containing the static override method.</param>
    /// <param name="methodName">The name of the static method.</param>
    public void ConfigureServices(Type type, string methodName)
    {
        var serviceOverride = new ServiceOverride(type.AssemblyQualifiedName!, methodName);
        if (!_serviceOverrides.Contains(serviceOverride))
        {
            _serviceOverrides.Add(serviceOverride);
        }
    }

    /// <summary>
    /// Adds a static method that overrides DI services in the app process.
    /// The method must have signature: <c>static void MethodName(IServiceCollection services)</c>.
    /// </summary>
    /// <remarks>
    /// The app applies the overrides in order (see <see cref="ConfigureServices(Type, string)"/>).
    /// </remarks>
    /// <typeparam name="T">The type containing the static override method.</typeparam>
    /// <param name="methodName">The name of the static method.</param>
    public void ConfigureServices<T>(string methodName) => ConfigureServices(typeof(T), methodName);

    // Copies the options that other sets, replacing values with the same key. The service overrides of other come after
    // these ones.
    internal void Override(ServerStartOptions other)
    {
        foreach (var (key, value) in other.EnvironmentVariables)
        {
            EnvironmentVariables[key] = value;
        }

        foreach (var (key, value) in other.Configuration)
        {
            Configuration[key] = value;
        }

        Dedicated |= other.Dedicated;
        DedicatedTestSession ??= other.DedicatedTestSession;
        foreach (var serviceOverride in other._serviceOverrides)
        {
            if (!_serviceOverrides.Contains(serviceOverride))
            {
                _serviceOverrides.Add(serviceOverride);
            }
        }

        if (other.ReadinessTimeoutMs != DefaultReadinessTimeoutMs)
        {
            ReadinessTimeoutMs = other.ReadinessTimeoutMs;
        }
    }

    // A static method that overrides the app's services.
    internal readonly record struct ServiceOverride(string TypeName, string MethodName)
    {
        // The environment variables of the app process that name the type and the method of each service override, by
        // its position in the order that the app applies them.
        internal static string GetTypeVariable(int index) => $"E2E_TEST_SERVICES_{index.ToString(CultureInfo.InvariantCulture)}_TYPE";

        internal static string GetMethodVariable(int index) => $"E2E_TEST_SERVICES_{index.ToString(CultureInfo.InvariantCulture)}_METHOD";
    }
}
