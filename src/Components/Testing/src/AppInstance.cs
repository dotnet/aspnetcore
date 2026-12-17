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
/// A running copy of an app under test: a process that the test infrastructure started from the test assembly's manifest
/// with one set of options, and that browser contexts reach through the test proxy.
/// </summary>
/// <remarks>
/// Tests that start the same app with the same options share an instance, unless the options ask for one that is
/// dedicated to a test (<see cref="AppStartOptions.Dedicated"/>). The test infrastructure stops shared instances when the
/// test process exits, and a dedicated instance when its test ends.
/// </remarks>
public sealed class AppInstance
{
    private Process? _process;
    private readonly string _proxyUrl;
    private readonly Action<string>? _onDisposed;
    private readonly AppOutput _stdout = new();
    private readonly AppOutput _stderr = new();
    private readonly object _wholeOutputLock = new();

    // Identifies the instance to the proxy, which routes the requests of the browser contexts with this value in their
    // e2e-test-backend cookie to it.
    internal string Id { get; } = Guid.NewGuid().ToString("N")[..8];

    /// <summary>
    /// Gets the name of the app, as the test assembly's manifest names it.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// Gets the URL of the app process itself, on a random local port. Requests to it don't go through the test proxy.
    /// </summary>
    /// <remarks>
    /// Use it for clients that call the app directly, such as another app that the test starts and configures with
    /// this URL. Browser contexts use <see cref="Url"/>.
    /// </remarks>
    public string DirectUrl { get; private set; } = "";

    /// <summary>
    /// Gets the public URL that the manifest declares for the app, for example for OAuth redirect URIs.
    /// </summary>
    public string? PublicUrl { get; private set; }

    /// <summary>
    /// Gets the URL that browser contexts use to reach the app, through the test proxy. Browser contexts that the test
    /// infrastructure creates for the app have it as their base URL, so pages can navigate with relative URLs.
    /// </summary>
    public string Url => _proxyUrl;

    internal string Key { get; }

    // Whether the instance belongs to a single test (AppStartOptions.Dedicated), which stops it when it ends.
    internal bool IsDedicated { get; init; }

    /// <summary>
    /// Runs a full garbage collection in the app process and waits until the finalizers of the collected objects have run.
    /// </summary>
    /// <remarks>
    /// Some outcomes only show when the runtime collects the app's objects. For example, when a task faults and nothing
    /// observes its exception, the runtime reports the exception when it finalizes the task, and the server log records it
    /// as an error. The runtime collects garbage whenever it decides to, so call this method to observe such outcomes
    /// deterministically. It collects what is unreachable when the app handles the call, so call it once the operation
    /// under test has finished. The app's background work and other tests leave garbage too, so to own what the
    /// finalizers log, the test needs a dedicated instance (see <see cref="AppStartOptions.Dedicated"/>).
    /// </remarks>
    /// <param name="cancellationToken">Cancels the call.</param>
    public async Task CollectGarbageAsync(CancellationToken cancellationToken = default)
    {
        using var response = await s_testInfrastructureClient
            .PostAsync($"{DirectUrl}{TestInfrastructureStartupFilter.GarbageCollectionPath}", content: null, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode is not HttpStatusCode.NoContent)
        {
            throw new InvalidOperationException(
                $"The app '{Name}' didn't collect garbage ({(int)response.StatusCode}). The test infrastructure does it only in apps " +
                "that it starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }
    }

    private static readonly HttpClient s_testInfrastructureClient = new();

    internal async Task ReleaseLockAsync(string key)
    {
        using var response = await s_testInfrastructureClient
            .PostAsync($"{DirectUrl}{TestInfrastructureStartupFilter.LockReleasePath}?key={Uri.EscapeDataString(key)}", content: null)
            .ConfigureAwait(false);
        EnsureTestInfrastructureResponse(response, "release the lock");
    }

    // Returns false if the app's code didn't reach the lock within the timeout.
    internal async Task<bool> WaitUntilLockReachedAsync(string key, TimeSpan timeout)
    {
        var url = $"{DirectUrl}{TestInfrastructureStartupFilter.LockReachedPath}?key={Uri.EscapeDataString(key)}" +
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
                $"The app '{Name}' didn't {action} ({(int)response.StatusCode}). The test infrastructure provides locks only in apps " +
                "that it starts with its startup hook, not in apps with a compiled (Native AOT) harness.");
        }
    }

    internal AppInstance(string appName, string key, string proxyUrl, Action<string>? onDisposed)
    {
        Name = appName;
        Key = key;
        _proxyUrl = proxyUrl;
        _onDisposed = onDisposed;
    }

    internal async Task LaunchAsync(
        E2EAppEntry appEntry,
        AppStartOptions options,
        string testAssemblyLocation,
        string readyUrl,
        Task readySignal)
    {
        var port = GetAvailablePort();
        DirectUrl = $"http://localhost:{port}";
        PublicUrl = appEntry.PublicUrl;

        var startInfo = BuildProcessStartInfo(appEntry);
        EnsureExecutable(startInfo.FileName);

        var environment = BuildProcessEnvironment(
            appEntry,
            options,
            DirectUrl,
            testAssemblyLocation,
            readyUrl);

        ApplyProcessEnvironment(
            startInfo,
            environment,
            appEntry.HarnessMode == E2EAppEntry.CompiledHarnessMode);

        _process = Process.Start(startInfo)!;

        _ = DrainStreamAsync(_process.StandardOutput, $"[{Name}:{Id}] ", _stdout);
        _ = DrainStreamAsync(_process.StandardError, $"[{Name}:{Id} ERR] ", _stderr);

        // Wait for the app to signal readiness via the callback, with timeout as fallback.
        // Also monitor for early process exit to fail fast with diagnostics.
        var timeoutTask = Task.Delay(options.StartupTimeout);
        var processExitTask = _process.WaitForExitStatusAsync();
        var completed = await Task.WhenAny(readySignal, timeoutTask, processExitTask).ConfigureAwait(false);

        if (completed == processExitTask)
        {
            // Give drain tasks a moment to capture remaining output
            await Task.Delay(100).ConfigureAwait(false);
            var output = GetCapturedOutput();
            throw new InvalidOperationException(
                $"App '{Name}' process exited with code {_process.ExitCode} before signaling readiness. " +
                $"Command: {appEntry.Executable} {appEntry.Arguments}.\n" +
                $"--- Captured output ---\n{output}");
        }

        if (completed == timeoutTask)
        {
            var output = GetCapturedOutput();
            throw new TimeoutException(
                $"App '{Name}' did not signal readiness within {options.StartupTimeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds. " +
                $"Process still running: {!_process.HasExited}. " +
                $"Command: {appEntry.Executable} {appEntry.Arguments}.\n" +
                $"--- Captured output ---\n{output}");
        }
    }

    // Stops the app process and unregisters it from the proxy. The factory stops shared instances; a test stops its
    // dedicated instance when it ends.
    internal async ValueTask DisposeAsync()
    {
        _onDisposed?.Invoke(Key);

        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitStatusAsync().ConfigureAwait(false);
        }

        _process?.Dispose();
    }

    /// <summary>
    /// Writes the captured stdout and stderr to two files (<c>{Name}-{Id}.stdout.log</c>, <c>{Name}-{Id}.stderr.log</c>)
    /// under <paramref name="directory"/>, with the time of each line. The directory is created if it does not exist.
    /// </summary>
    /// <remarks>
    /// With <paramref name="since"/>, the files have the output from then on, such as from the start of a test that
    /// shares the instance. The <c>apps</c> directory of the artifact root then has the instance's whole output, which
    /// the files point to.
    /// </remarks>
    /// <param name="directory">Destination directory.</param>
    /// <param name="since">The time of the first output to write, or <see langword="null"/> for all of it.</param>
    /// <returns>The absolute paths of the stdout and stderr log files that were written to <paramref name="directory"/>.</returns>
    internal IReadOnlyList<string> WriteCapturedOutputTo(string directory, DateTimeOffset? since = null)
    {
        Directory.CreateDirectory(directory);
        return
        [
            WriteOutput(directory, $"{Name}-{Id}.stdout.log", _stdout, since),
            WriteOutput(directory, $"{Name}-{Id}.stderr.log", _stderr, since),
        ];
    }

    private string WriteOutput(string directory, string fileName, AppOutput output, DateTimeOffset? since)
    {
        var path = Path.Combine(directory, fileName);
        var text = output.Format(since, out var earlierLines);
        if (earlierLines > 0)
        {
            var appsDirectory = TestArtifactDirectory.GetPath("apps");
            Directory.CreateDirectory(appsDirectory);
            var wholePath = Path.Combine(appsDirectory, fileName);

            // Tests that share the instance and fail at the same time write the same file.
            lock (_wholeOutputLock)
            {
                File.WriteAllText(wholePath, output.Format(since: null, out _));
            }

            text = AppOutput.FormatEarlierLines(earlierLines, Path.GetRelativePath(directory, wholePath)) + text;
        }

        File.WriteAllText(path, text);
        return path;
    }

    internal IReadOnlyList<string> WriteStartupFailureArtifacts(string directory, Exception exception)
    {
        var paths = new List<string>(WriteCapturedOutputTo(directory));
        var startupPath = Path.Combine(directory, $"{Name}-{Id}.startup.log");
        File.WriteAllText(startupPath, exception.ToString());
        paths.Insert(0, startupPath);
        return paths;
    }

    internal static string ComputeKey(string appName, AppStartOptions options)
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

        foreach (var (key, value) in GetServerLogLevelVariables(options).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            sb.Append('|').Append(key).Append('=').Append(value);
        }

        if (options.Dedicated)
        {
            sb.Append('|').Append(ServerLogRecorder.DedicatedTestSessionVariable).Append('=').Append(options.DedicatedTestSession);
        }

        return sb.ToString();
    }

    // AppStartOptions.ServerLogLevels as the configuration of the server log's logger provider, which the standard
    // logging configuration applies to that provider only.
    internal static IEnumerable<KeyValuePair<string, string>> GetServerLogLevelVariables(AppStartOptions options)
        => options.ServerLogLevels.Select(entry => new KeyValuePair<string, string>(
            $"Logging__{ServerLogProvider.Alias}__LogLevel__{entry.Key}",
            entry.Value.ToString()));

    // AppStartOptions.Configuration as environment variables, which the app's default configuration reads.
    internal static IEnumerable<KeyValuePair<string, string>> GetConfigurationVariables(AppStartOptions options)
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
        AppStartOptions options,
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
                "AppStartOptions.ConfigureTestServices cannot be used with a compiled E2E harness. " +
                "The override method lives in the managed test assembly and cannot be loaded by a Native AOT app.");
        }

        if (isCompiledHarness && options.AppContextSwitches.Count > 0)
        {
            throw new InvalidOperationException(
                "AppStartOptions.AppContextSwitches cannot be used with a compiled E2E harness. " +
                "The switches are set by the startup hook in the managed test assembly, which a Native AOT app doesn't load.");
        }

        if (isCompiledHarness && options.ServerLogLevels.Count > 0)
        {
            throw new InvalidOperationException(
                "AppStartOptions.ServerLogLevels cannot be used with a compiled E2E harness, which doesn't record the server log.");
        }

        // Build unified environment: infrastructure, then manifest, then options.
        // Each layer can override the previous one.
        var environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ASPNETCORE_URLS"] = appUrl,
            ["TEST_PARENT_PID"] = Environment.ProcessId.ToString(CultureInfo.InvariantCulture),
            [EnvironmentNameVariable] = "Development",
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
            environment[AppStartOptions.ServiceOverride.GetTypeVariable(i)] = options.ServiceOverrides[i].TypeName;
            environment[AppStartOptions.ServiceOverride.GetMethodVariable(i)] = options.ServiceOverrides[i].MethodName;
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
                    $"The app options set both the environment name '{environmentName}' and the {EnvironmentNameVariable} " +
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

        foreach (var (key, value) in GetServerLogLevelVariables(options))
        {
            environment[key] = value;
        }

        if (options.Dedicated)
        {
            environment[ServerLogRecorder.DedicatedTestSessionVariable] = options.DedicatedTestSession
                ?? throw new InvalidOperationException("A dedicated app instance needs the session of its test.");
        }

        if (isCompiledHarness)
        {
            // A compiled harness is already in the app. Never try to load the managed test assembly.
            environment.Remove("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES");
            environment.Remove("DOTNET_STARTUP_HOOKS");
            environment.Remove("E2E_TEST_SERVICES_TYPE");
            environment.Remove("E2E_TEST_SERVICES_METHOD");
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
            startInfo.Environment.Remove("E2E_TEST_SERVICES_TYPE");
            startInfo.Environment.Remove("E2E_TEST_SERVICES_METHOD");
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

    static async Task DrainStreamAsync(StreamReader reader, string prefix, AppOutput output)
    {
        try
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                output.Add(DateTimeOffset.UtcNow, line);
                if (AppOutput.Show)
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
