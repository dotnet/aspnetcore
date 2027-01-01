// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;

namespace Microsoft.AspNetCore.Components.Testing;

/// <summary>
/// Represents a running app instance started by the E2E test infrastructure.
/// Each instance has a unique <see cref="Id"/> used for YARP proxy routing
/// via the <c>e2e-test-backend</c> cookie.
/// </summary>
/// <remarks>
/// Tests that start the same app with the same options share a server, unless the options ask for one that is dedicated
/// to a test (<see cref="ServerStartOptions.Dedicated"/>). The test infrastructure stops shared servers when the test
/// process exits, and a dedicated server when its test ends. Disposing a <see cref="ServerInstance"/> kills the app
/// process and unregisters it from the proxy.
/// </remarks>
public class ServerInstance : IAsyncDisposable
{
    private Process? _process;
    private int _disposed;
    private readonly string _proxyUrl;
    private readonly Action<string>? _onDisposed;
    private readonly ServerOutput _stdout = new();
    private readonly ServerOutput _stderr = new();
    private readonly object _wholeOutputLock = new();

    /// <summary>
    /// Unique identifier for this server instance (used for the <c>e2e-test-backend</c> cookie).
    /// </summary>
    public string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// The app name (matches the key in the E2E manifest).
    /// </summary>
    public string AppName { get; }

    /// <summary>
    /// Direct URL of the app process (random port, localhost).
    /// </summary>
    public string AppUrl { get; private set; } = "";

    /// <summary>
    /// Public-facing URL from the manifest (for OAuth redirect URIs, etc.).
    /// </summary>
    public string? PublicUrl { get; private set; }

    /// <summary>
    /// URL that tests should navigate to. Always routes through the proxy.
    /// The browser contexts that the test creates for this instance reach it through this URL.
    /// </summary>
    public string TestUrl => _proxyUrl;

    /// <summary>
    /// Gets whether the server belongs to a single test (see <see cref="ServerStartOptions.Dedicated"/>), which stops it
    /// when it ends.
    /// </summary>
    public bool IsDedicated { get; internal init; }

    internal string Key { get; }

    private static readonly HttpClient s_testInfrastructureClient = new();

    internal async Task ReleaseLockAsync(string key)
    {
        using var response = await s_testInfrastructureClient
            .PostAsync($"{AppUrl}{TestInfrastructureStartupFilter.LockReleasePath}?key={Uri.EscapeDataString(key)}", content: null)
            .ConfigureAwait(false);
        EnsureTestInfrastructureResponse(response, "release the lock");
    }

    // Returns false if the app's code didn't reach the lock within the timeout.
    internal async Task<bool> WaitUntilLockReachedAsync(string key, TimeSpan timeout)
    {
        var url = $"{AppUrl}{TestInfrastructureStartupFilter.LockReachedPath}?key={Uri.EscapeDataString(key)}" +
            $"&timeoutMs={(long)timeout.TotalMilliseconds}";
        using var response = await s_testInfrastructureClient.GetAsync(url).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.RequestTimeout)
        {
            return false;
        }

        EnsureTestInfrastructureResponse(response, "report the lock");
        return true;
    }

    private void EnsureTestInfrastructureResponse(HttpResponseMessage response, string action)
    {
        if (response.StatusCode is not HttpStatusCode.OK)
        {
            throw new InvalidOperationException(
                $"The app '{AppName}' didn't {action} ({(int)response.StatusCode}). The test infrastructure provides locks only in apps " +
                "that it starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }
    }

    internal ServerInstance(string appName, string key, string proxyUrl, Action<string>? onDisposed)
    {
        AppName = appName;
        Key = key;
        _proxyUrl = proxyUrl;
        _onDisposed = onDisposed;
    }

    internal async Task LaunchAsync(
        E2EAppEntry appEntry,
        ServerStartOptions options,
        string testAssemblyLocation,
        string readyUrl,
        Task readySignal)
    {
        var port = GetAvailablePort();
        AppUrl = $"http://localhost:{port}";
        PublicUrl = appEntry.PublicUrl;

        var startInfo = BuildProcessStartInfo(appEntry);
        EnsureExecutable(startInfo.FileName);

        var environment = BuildProcessEnvironment(
            appEntry,
            options,
            AppUrl,
            testAssemblyLocation,
            readyUrl);

        ApplyProcessEnvironment(
            startInfo,
            environment,
            appEntry.HarnessMode == E2EAppEntry.CompiledHarnessMode);

        _process = Process.Start(startInfo)!;

        _ = DrainStreamAsync(_process.StandardOutput, $"[{AppName}:{Id}] ", _stdout);
        _ = DrainStreamAsync(_process.StandardError, $"[{AppName}:{Id} ERR] ", _stderr);

        // Wait for the app to signal readiness via the callback, with timeout as fallback.
        // Also monitor for early process exit to fail fast with diagnostics.
        var timeoutTask = Task.Delay(options.ReadinessTimeoutMs);
        var processExitTask = _process.WaitForExitStatusAsync();
        var completed = await Task.WhenAny(readySignal, timeoutTask, processExitTask).ConfigureAwait(false);

        if (completed == processExitTask)
        {
            // Give drain tasks a moment to capture remaining output
            await Task.Delay(100).ConfigureAwait(false);
            var output = GetCapturedOutput();
            throw new InvalidOperationException(
                $"App '{AppName}' process exited with code {_process.ExitCode} before signaling readiness. " +
                $"Command: {appEntry.Executable} {appEntry.Arguments}.\n" +
                $"--- Captured output ---\n{output}");
        }

        if (completed == timeoutTask)
        {
            var output = GetCapturedOutput();
            throw new TimeoutException(
                $"App '{AppName}' did not signal readiness within {options.ReadinessTimeoutMs}ms. " +
                $"Process still running: {!_process.HasExited}. " +
                $"Command: {appEntry.Executable} {appEntry.Arguments}.\n" +
                $"--- Captured output ---\n{output}");
        }
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        // A test can stop its dedicated server before the test infrastructure stops it when the test ends.
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _onDisposed?.Invoke(Key);

        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitStatusAsync().ConfigureAwait(false);
        }

        _process?.Dispose();
    }

    /// <summary>
    /// Writes the captured stdout and stderr to two files (<c>{AppName}-{Id}.stdout.log</c>,
    /// <c>{AppName}-{Id}.stderr.log</c>) under <paramref name="directory"/>, with the time of each line. The directory is
    /// created if it does not exist.
    /// </summary>
    /// <remarks>
    /// With <paramref name="since"/>, the files have the output from then on, such as from the start of a test that
    /// shares the server. The <c>apps</c> directory of the artifact root then has the server's whole output, which the
    /// files point to.
    /// </remarks>
    /// <param name="directory">Destination directory.</param>
    /// <param name="since">The time of the first output to write, or <see langword="null"/> for all of it.</param>
    /// <returns>The absolute paths of the stdout and stderr log files that were written to <paramref name="directory"/>.</returns>
    internal IReadOnlyList<string> WriteCapturedOutputTo(string directory, DateTimeOffset? since = null)
    {
        Directory.CreateDirectory(directory);
        return
        [
            WriteOutput(directory, $"{AppName}-{Id}.stdout.log", _stdout, since),
            WriteOutput(directory, $"{AppName}-{Id}.stderr.log", _stderr, since),
        ];
    }

    private string WriteOutput(string directory, string fileName, ServerOutput output, DateTimeOffset? since)
    {
        var path = Path.Combine(directory, fileName);
        var text = output.Format(since, out var earlierLines);
        if (earlierLines > 0)
        {
            var appsDirectory = TestArtifactDirectory.GetPath("apps");
            Directory.CreateDirectory(appsDirectory);
            var wholePath = Path.Combine(appsDirectory, fileName);

            // Tests that share the server and fail at the same time write the same file.
            lock (_wholeOutputLock)
            {
                File.WriteAllText(wholePath, output.Format(since: null, out _));
            }

            text = ServerOutput.FormatEarlierLines(earlierLines, Path.GetRelativePath(directory, wholePath)) + text;
        }

        File.WriteAllText(path, text);
        return path;
    }

    internal IReadOnlyList<string> WriteStartupFailureArtifacts(string directory, Exception exception)
    {
        var paths = new List<string>(WriteCapturedOutputTo(directory));
        var startupPath = Path.Combine(directory, $"{AppName}-{Id}.startup.log");
        File.WriteAllText(startupPath, exception.ToString());
        paths.Insert(0, startupPath);
        return paths;
    }

    internal static string ComputeKey(string appName, ServerStartOptions options)
    {
        var sb = new StringBuilder(appName);

        foreach (var serviceOverride in options.ServiceOverrides)
        {
            sb.Append('|').Append(serviceOverride.TypeName);
            sb.Append(':').Append(serviceOverride.MethodName);
        }

        foreach (var kvp in options.EnvironmentVariables.OrderBy(x => x.Key))
        {
            sb.Append('|').Append(kvp.Key).Append('=').Append(kvp.Value);
        }

        if (options.EnvironmentName is { } environmentName)
        {
            sb.Append('|').Append(EnvironmentNameVariable).Append('=').Append(environmentName);
        }

        foreach (var (key, value) in GetConfigurationVariables(options).OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append('|').Append(key).Append('=').Append(value);
        }

        if (options.AppContextSwitches.Count > 0)
        {
            sb.Append('|').Append(AppContextSwitchesVariable).Append('=').Append(FormatAppContextSwitches(options.AppContextSwitches));
        }

        if (options.Dedicated)
        {
            sb.Append("|dedicated=").Append(options.DedicatedTestSession);
        }

        return sb.ToString();
    }

    // ServerStartOptions.Configuration as environment variables, which the app's default configuration reads.
    internal static IEnumerable<KeyValuePair<string, string>> GetConfigurationVariables(ServerStartOptions options)
        => options.Configuration.Select(entry => new KeyValuePair<string, string>(entry.Key.Replace(":", "__"), entry.Value));

    // The startup hook that StartupHookGenerator emits reads this variable, so the format is shared with it:
    // 'name=true;name=false', sorted by name.
    internal const string AppContextSwitchesVariable = "E2E_APPCONTEXT_SWITCHES";

    private const string EnvironmentNameVariable = "ASPNETCORE_ENVIRONMENT";

    internal static string FormatAppContextSwitches(IDictionary<string, bool> switches)
    {
        foreach (var name in switches.Keys)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Contains(';') || name.Contains('='))
            {
                throw new InvalidOperationException(
                    $"'{name}' isn't a valid AppContext switch name for an E2E app. Names can't be empty or contain ';' or '='.");
            }
        }

        return string.Join(';', switches
            .OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => $"{entry.Key}={(entry.Value ? "true" : "false")}"));
    }

    internal static IReadOnlyDictionary<string, string> BuildProcessEnvironment(
        E2EAppEntry appEntry,
        ServerStartOptions options,
        string appUrl,
        string testAssemblyLocation,
        string readyUrl)
    {
        var isCompiledHarness = appEntry.HarnessMode == E2EAppEntry.CompiledHarnessMode;
        if (!isCompiledHarness && appEntry.HarnessMode != E2EAppEntry.StartupHookHarnessMode)
        {
            throw new InvalidOperationException(
                $"Unsupported E2E harness mode '{appEntry.HarnessMode}'.");
        }

        if (isCompiledHarness && options.ServiceOverrides.Count > 0)
        {
            throw new InvalidOperationException(
                "ServerStartOptions.ConfigureServices cannot be used with a compiled E2E harness. " +
                "The override method lives in the managed test assembly and cannot be loaded by a Native AOT app.");
        }

        if (isCompiledHarness && options.AppContextSwitches.Count > 0)
        {
            throw new InvalidOperationException(
                "ServerStartOptions.AppContextSwitches cannot be used with a compiled E2E harness. " +
                "The switches are set by the startup hook in the managed test assembly, which a Native AOT app doesn't load.");
        }

        // Build unified environment: infrastructure, then manifest, then options.
        // Each layer can override the previous one.
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ASPNETCORE_URLS"] = appUrl,
            ["TEST_PARENT_PID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            ["ASPNETCORE_ENVIRONMENT"] = "Development",
            ["E2E_READY_URL"] = readyUrl,
        };

        if (!isCompiledHarness)
        {
            environment["DOTNET_STARTUP_HOOKS"] = testAssemblyLocation;
        }

        // Propagate DOTNET_ROOT so published app hosts can find the correct runtime
        // (e.g. when building against a preview SDK that isn't globally installed).
        var dotnetRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(dotnetRoot))
        {
            environment["DOTNET_ROOT"] = dotnetRoot;
        }

        // Service overrides: static methods (WAF-like), in the order that the app applies them.
        for (var i = 0; i < options.ServiceOverrides.Count; i++)
        {
            environment[ServerStartOptions.ServiceOverride.GetTypeVariable(i)] = options.ServiceOverrides[i].TypeName;
            environment[ServerStartOptions.ServiceOverride.GetMethodVariable(i)] = options.ServiceOverrides[i].MethodName;
        }

        foreach (var (key, value) in appEntry.EnvironmentVariables)
        {
            environment[key] = value;
        }

        foreach (var (key, value) in options.EnvironmentVariables)
        {
            environment[key] = value;
        }

        if (options.EnvironmentName is { } environmentName)
        {
            if (options.EnvironmentVariables.Keys.Any(key => string.Equals(key, EnvironmentNameVariable, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException(
                    $"The server options set both the environment name '{environmentName}' and the {EnvironmentNameVariable} " +
                    "environment variable. Set only the environment name.");
            }

            environment[EnvironmentNameVariable] = environmentName;
        }

        foreach (var (key, value) in GetConfigurationVariables(options))
        {
            environment[key] = value;
        }

        if (options.AppContextSwitches.Count > 0)
        {
            environment[AppContextSwitchesVariable] = FormatAppContextSwitches(options.AppContextSwitches);
        }

        if (isCompiledHarness)
        {
            // A compiled harness is already in the app. Never try to load the managed test assembly.
            environment.Remove("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES");
            environment.Remove("DOTNET_STARTUP_HOOKS");
        }

        return environment;
    }

    internal static ProcessStartInfo BuildProcessStartInfo(E2EAppEntry appEntry)
    {
        var executable = appEntry.Executable;
        var args = appEntry.Arguments;
        string? workingDir = null;

        if (appEntry.WorkingDirectory is not null)
        {
            workingDir = Path.Combine(AppContext.BaseDirectory, appEntry.WorkingDirectory);

            // Resolve relative executable path within the working directory
            if (executable != "dotnet")
            {
                executable = Path.Combine(workingDir, executable);
            }
        }

        var startInfo = new ProcessStartInfo(executable, args)
        {
            InheritedHandles = [],
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };

        if (workingDir is not null)
        {
            startInfo.WorkingDirectory = workingDir;
        }

        return startInfo;
    }

    // Copies that don't keep Unix file modes, such as Helix payloads, leave a published app host without its execute
    // permission.
    internal static void EnsureExecutable(string path)
    {
        if (OperatingSystem.IsWindows() || !Path.IsPathRooted(path) || !File.Exists(path))
        {
            return;
        }

        var mode = File.GetUnixFileMode(path);
        if ((mode & UnixFileMode.UserExecute) == 0)
        {
            File.SetUnixFileMode(path, mode | UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute);
        }
    }

    internal static void ApplyProcessEnvironment(
        ProcessStartInfo startInfo,
        IReadOnlyDictionary<string, string> environment,
        bool isCompiledHarness)
    {
        // ProcessStartInfo starts with a copy of the parent environment. The hosting startups of the test process aren't the
        // app's; the app gets the ones that its manifest entry or the test's options set.
        startInfo.Environment.Remove("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES");

        foreach (var (key, value) in environment)
        {
            startInfo.Environment[key] = value;
        }

        if (isCompiledHarness)
        {
            // ProcessStartInfo starts with a copy of the parent environment. Remove managed
            // injection variables even when they were inherited rather than supplied by options.
            startInfo.Environment.Remove("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES");
            startInfo.Environment.Remove("DOTNET_STARTUP_HOOKS");
        }
    }

    static int GetAvailablePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    static async Task DrainStreamAsync(StreamReader reader, string prefix, ServerOutput output)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                output.Add(DateTimeOffset.UtcNow, line);
                if (ServerOutput.Show)
                {
                    Console.WriteLine($"{prefix}{line}");
                }
            }
        }
        catch
        {
            // Process exited
        }
    }

    string GetCapturedOutput()
    {
        var sb = new StringBuilder();
        var stdout = _stdout.GetText();
        if (stdout.Length > 0)
        {
            sb.AppendLine("[STDOUT]");
            sb.Append(stdout);
        }

        var stderr = _stderr.GetText();
        if (stderr.Length > 0)
        {
            sb.AppendLine("[STDERR]");
            sb.Append(stderr);
        }

        return sb.Length > 0 ? sb.ToString() : "(no output captured)";
    }
}
