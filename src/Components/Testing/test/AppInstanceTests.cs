// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class AppInstanceTests
{
    [Fact]
    public void ComputeKey_AppNameOnly_ReturnsAppName()
    {
        // Arrange
        var options = new AppStartOptions();

        // Act
        var key = AppInstance.ComputeKey("MyApp", options);

        // Assert
        Assert.Equal("MyApp", key);
    }

    [Fact]
    public void ComputeKey_WithServiceOverride_IncludesTypeAndMethod()
    {
        // Arrange
        var options = new AppStartOptions();
        options.ConfigureTestServices(typeof(AppInstanceTests), "Configure");

        // Act
        var key = AppInstance.ComputeKey("MyApp", options);

        // Assert
        Assert.StartsWith("MyApp|", key);
        Assert.Contains(typeof(AppInstanceTests).AssemblyQualifiedName!, key);
        Assert.Contains(":Configure", key);
    }

    [Fact]
    public void ComputeKey_WithServiceOverrides_DependsOnTheirOrder()
    {
        var firstThenSecond = new AppStartOptions();
        firstThenSecond.ConfigureTestServices(typeof(AppInstanceTests), "First");
        firstThenSecond.ConfigureTestServices(typeof(AppInstanceTests), "Second");
        var secondThenFirst = new AppStartOptions();
        secondThenFirst.ConfigureTestServices(typeof(AppInstanceTests), "Second");
        secondThenFirst.ConfigureTestServices(typeof(AppInstanceTests), "First");

        Assert.NotEqual(AppInstance.ComputeKey("MyApp", firstThenSecond), AppInstance.ComputeKey("MyApp", secondThenFirst));
    }

    [Fact]
    public void ComputeKey_WithEnvVars_IncludesSortedKeyValues()
    {
        // Arrange
        var options = new AppStartOptions();
        options.EnvironmentVariables["Z_VAR"] = "z";
        options.EnvironmentVariables["A_VAR"] = "a";

        // Act
        var key = AppInstance.ComputeKey("MyApp", options);

        // Assert — env vars sorted by key
        var aIndex = key.IndexOf("A_VAR=a");
        var zIndex = key.IndexOf("Z_VAR=z");
        Assert.True(aIndex < zIndex, "Environment variables should be sorted by key");
    }

    [Fact]
    public void ComputeKey_SameInputs_ProducesSameKey()
    {
        // Arrange
        var options1 = new AppStartOptions();
        options1.ConfigureTestServices(typeof(string), "Method");
        options1.EnvironmentVariables["KEY"] = "val";

        var options2 = new AppStartOptions();
        options2.ConfigureTestServices(typeof(string), "Method");
        options2.EnvironmentVariables["KEY"] = "val";

        // Act
        var key1 = AppInstance.ComputeKey("App", options1);
        var key2 = AppInstance.ComputeKey("App", options2);

        // Assert
        Assert.Equal(key1, key2);
    }

    [Fact]
    public void ComputeKey_DifferentApps_ProducesDifferentKeys()
    {
        // Arrange
        var options = new AppStartOptions();

        // Act
        var key1 = AppInstance.ComputeKey("App1", options);
        var key2 = AppInstance.ComputeKey("App2", options);

        // Assert
        Assert.NotEqual(key1, key2);
    }

    [Fact]
    public void WriteStartupFailureArtifacts_WritesStartupStdoutAndStderrFiles()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            nameof(AppInstanceTests),
            Guid.NewGuid().ToString("N"));
        var instance = new AppInstance("TestApp", "key", "http://localhost", onDisposed: null);

        try
        {
            var paths = instance.WriteStartupFailureArtifacts(
                directory,
                new InvalidOperationException("Intentional startup failure"));

            Assert.Equal(3, paths.Count);
            Assert.Contains(paths, path => path.EndsWith(".startup.log", StringComparison.Ordinal));
            Assert.Contains(paths, path => path.EndsWith(".stdout.log", StringComparison.Ordinal));
            Assert.Contains(paths, path => path.EndsWith(".stderr.log", StringComparison.Ordinal));
            Assert.Contains("Intentional startup failure", File.ReadAllText(paths[0]));
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    [Fact]
    public void BuildProcessEnvironment_StartupHookHarness_SetsManagedInjectionVariables()
    {
        var entry = new E2EAppEntry();

        var environment = AppInstance.BuildProcessEnvironment(
            entry,
            new AppStartOptions(),
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal("http://localhost:5001", environment["ASPNETCORE_URLS"]);
        Assert.Equal("http://localhost:6001/_ready/token", environment["E2E_READY_URL"]);
        Assert.Equal("C:/tests/TestAssembly.dll", environment["DOTNET_STARTUP_HOOKS"]);
        Assert.DoesNotContain("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", environment);
        Assert.Equal(
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            environment["TEST_PARENT_PID"]);
    }

    [Theory]
    [InlineData(null, "Development")]
    [InlineData("Testing", "Testing")]
    public void BuildProcessEnvironment_SetsTheEnvironmentName(string environmentName, string expected)
    {
        var entry = new E2EAppEntry { EnvironmentVariables = { ["ASPNETCORE_ENVIRONMENT"] = "Development" } };

        var environment = AppInstance.BuildProcessEnvironment(
            entry,
            new AppStartOptions { EnvironmentName = environmentName },
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal(expected, environment["ASPNETCORE_ENVIRONMENT"]);
    }

    [Fact]
    public void BuildProcessEnvironment_EnvironmentNameAndVariable_FailsClearly()
    {
        var options = new AppStartOptions { EnvironmentName = "Testing" };
        options.EnvironmentVariables["aspnetcore_environment"] = "Staging";

        var exception = Assert.Throws<InvalidOperationException>(() => AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token"));

        Assert.Contains("both the environment name 'Testing' and the ASPNETCORE_ENVIRONMENT environment variable", exception.Message);
    }

    [Fact]
    public void ComputeKey_DifferentEnvironmentNames_ProduceDifferentKeys()
    {
        Assert.NotEqual(
            AppInstance.ComputeKey("App", new AppStartOptions { EnvironmentName = "Testing" }),
            AppInstance.ComputeKey("App", new AppStartOptions()));
    }
    [Fact]
    public void BuildProcessEnvironment_StartupHookHarness_NamesEachServiceOverrideInOrder()
    {
        var options = new AppStartOptions();
        options.ConfigureTestServices(typeof(AppInstanceTests), "First");
        options.ConfigureTestServices(typeof(string), "Second");

        var environment = AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal(typeof(AppInstanceTests).AssemblyQualifiedName, environment["E2E_TEST_SERVICES_0_TYPE"]);
        Assert.Equal("First", environment["E2E_TEST_SERVICES_0_METHOD"]);
        Assert.Equal(typeof(string).AssemblyQualifiedName, environment["E2E_TEST_SERVICES_1_TYPE"]);
        Assert.Equal("Second", environment["E2E_TEST_SERVICES_1_METHOD"]);
        Assert.DoesNotContain("E2E_TEST_SERVICES_2_TYPE", environment);
    }

    [Fact]
    public void BuildProcessEnvironment_CompiledHarness_SetsLifecycleVariablesAndOmitsManagedInjection()
    {
        var entry = new E2EAppEntry
        {
            HarnessMode = E2EAppEntry.CompiledHarnessMode,
            EnvironmentVariables =
            {
                ["DOTNET_STARTUP_HOOKS"] = "manifest-hook.dll",
                ["ASPNETCORE_HOSTINGSTARTUPASSEMBLIES"] = "Manifest.Assembly",
            },
        };
        var options = new AppStartOptions();
        options.EnvironmentVariables["DOTNET_STARTUP_HOOKS"] = "option-hook.dll";

        var environment = AppInstance.BuildProcessEnvironment(
            entry,
            options,
            "http://localhost:5002",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6002/_ready/token");

        Assert.Equal("http://localhost:5002", environment["ASPNETCORE_URLS"]);
        Assert.Equal("http://localhost:6002/_ready/token", environment["E2E_READY_URL"]);
        Assert.Equal(
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            environment["TEST_PARENT_PID"]);
        Assert.DoesNotContain("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", environment);
        Assert.DoesNotContain("DOTNET_STARTUP_HOOKS", environment);
        Assert.DoesNotContain("E2E_TEST_SERVICES_0_TYPE", environment);
        Assert.DoesNotContain("E2E_TEST_SERVICES_0_METHOD", environment);
    }

    [Fact]
    public void BuildProcessEnvironment_CompiledHarnessWithConfigureTestServices_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = E2EAppEntry.CompiledHarnessMode };
        var options = new AppStartOptions();
        options.ConfigureTestServices(typeof(AppInstanceTests), nameof(Configure));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AppInstance.BuildProcessEnvironment(
                entry,
                options,
                "http://localhost:5003",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6003/_ready/token"));

        Assert.Contains("ConfigureTestServices cannot be used with a compiled E2E harness", exception.Message);
        Assert.Contains("Native AOT app", exception.Message);
    }

    [Fact]
    public void ComputeKey_WithAppContextSwitches_DependsOnValuesButNotOnOrder()
    {
        var enabled = new AppStartOptions();
        enabled.AppContextSwitches["B.Switch"] = true;
        enabled.AppContextSwitches["A.Switch"] = false;

        var sameInOtherOrder = new AppStartOptions();
        sameInOtherOrder.AppContextSwitches["A.Switch"] = false;
        sameInOtherOrder.AppContextSwitches["B.Switch"] = true;

        var disabled = new AppStartOptions();
        disabled.AppContextSwitches["A.Switch"] = false;
        disabled.AppContextSwitches["B.Switch"] = false;

        Assert.Equal(AppInstance.ComputeKey("App", enabled), AppInstance.ComputeKey("App", sameInOtherOrder));
        Assert.NotEqual(AppInstance.ComputeKey("App", enabled), AppInstance.ComputeKey("App", disabled));
        Assert.NotEqual(AppInstance.ComputeKey("App", new AppStartOptions()), AppInstance.ComputeKey("App", disabled));
    }

    [Fact]
    public void BuildProcessEnvironment_WithAppContextSwitches_PassesThemToTheStartupHook()
    {
        var options = new AppStartOptions();
        options.AppContextSwitches["B.Switch"] = false;
        options.AppContextSwitches["A.Switch"] = true;

        var environment = AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5006",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6006/_ready/token");

        Assert.Equal("A.Switch=true;B.Switch=false", environment["E2E_APPCONTEXT_SWITCHES"]);
    }

    [Fact]
    public void Configuration_IsPassedAsEnvironmentVariablesAndIsPartOfTheKey()
    {
        var options = new AppStartOptions();
        options.Configuration["Features:NewCheckout"] = "true";

        var environment = AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5006",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6006/_ready/token");

        Assert.Equal("true", environment["Features__NewCheckout"]);
        Assert.NotEqual(AppInstance.ComputeKey("App", new AppStartOptions()), AppInstance.ComputeKey("App", options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("A;B")]
    [InlineData("A=B")]
    public void BuildProcessEnvironment_InvalidAppContextSwitchName_FailsClearly(string name)
    {
        var options = new AppStartOptions();
        options.AppContextSwitches[name] = true;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AppInstance.BuildProcessEnvironment(
                new E2EAppEntry(),
                options,
                "http://localhost:5007",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6007/_ready/token"));

        Assert.Contains("isn't a valid AppContext switch name", exception.Message);
    }

    [Fact]
    public void BuildProcessEnvironment_CompiledHarnessWithAppContextSwitches_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = E2EAppEntry.CompiledHarnessMode };
        var options = new AppStartOptions();
        options.AppContextSwitches["A.Switch"] = true;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AppInstance.BuildProcessEnvironment(
                entry,
                options,
                "http://localhost:5008",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6008/_ready/token"));

        Assert.Contains("AppContextSwitches cannot be used with a compiled E2E harness", exception.Message);
    }

    [Fact]
    public void BuildProcessEnvironment_WithServerLogLevels_ConfiguresTheServerLogProviderOnly()
    {
        var options = new AppStartOptions();
        options.ServerLogLevels["Microsoft.AspNetCore.Components.Server"] = LogLevel.Debug;
        options.ServerLogLevels["Default"] = LogLevel.Warning;

        var environment = AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5009",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6009/_ready/token");

        Assert.Equal("Debug", environment["Logging__ComponentsTesting__LogLevel__Microsoft.AspNetCore.Components.Server"]);
        Assert.Equal("Warning", environment["Logging__ComponentsTesting__LogLevel__Default"]);
        Assert.NotEqual(AppInstance.ComputeKey("App", new AppStartOptions()), AppInstance.ComputeKey("App", options));
    }

    [Fact]
    public void BuildProcessEnvironment_CompiledHarnessWithServerLogLevels_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = E2EAppEntry.CompiledHarnessMode };
        var options = new AppStartOptions();
        options.ServerLogLevels["Default"] = LogLevel.Debug;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AppInstance.BuildProcessEnvironment(
                entry,
                options,
                "http://localhost:5010",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6010/_ready/token"));

        Assert.Contains("ServerLogLevels cannot be used with a compiled E2E harness", exception.Message);
    }

    [Fact]
    public void DedicatedInstance_BelongsToItsTestsSession()
    {
        static AppStartOptions Dedicated(string session) => new() { Dedicated = true, DedicatedTestSession = session };

        var environment = AppInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            Dedicated("test-a"),
            "http://localhost:5011",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6011/_ready/token");

        Assert.Equal("test-a", environment["E2E_DEDICATED_TEST_SESSION"]);
        Assert.NotEqual(AppInstance.ComputeKey("App", new AppStartOptions()), AppInstance.ComputeKey("App", Dedicated("test-a")));
        Assert.NotEqual(AppInstance.ComputeKey("App", Dedicated("test-a")), AppInstance.ComputeKey("App", Dedicated("test-b")));
    }

    [Fact]
    public void BuildProcessEnvironment_UnknownHarnessMode_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = "unknown" };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            AppInstance.BuildProcessEnvironment(
                entry,
                new AppStartOptions(),
                "http://localhost:5004",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6004/_ready/token"));

        Assert.Contains("Unsupported E2E harness mode 'unknown'", exception.Message);
    }

    [Fact]
    public void ApplyProcessEnvironment_CompiledHarness_RemovesInheritedManagedInjection()
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo();
        startInfo.Environment["DOTNET_STARTUP_HOOKS"] = "inherited-hook.dll";
        startInfo.Environment["ASPNETCORE_HOSTINGSTARTUPASSEMBLIES"] = "Inherited.Assembly";
        var environment = new Dictionary<string, string>
        {
            ["ASPNETCORE_URLS"] = "http://localhost:5005",
            ["E2E_READY_URL"] = "http://localhost:6005/_ready/token",
        };

        AppInstance.ApplyProcessEnvironment(startInfo, environment, isCompiledHarness: true);

        Assert.Equal("http://localhost:5005", startInfo.Environment["ASPNETCORE_URLS"]);
        Assert.Equal("http://localhost:6005/_ready/token", startInfo.Environment["E2E_READY_URL"]);
        Assert.DoesNotContain("DOTNET_STARTUP_HOOKS", startInfo.Environment);
        Assert.DoesNotContain("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", startInfo.Environment);
    }

    [Fact]
    public void ApplyProcessEnvironment_StartupHookHarness_RemovesInheritedHostingStartups()
    {
        var startInfo = new System.Diagnostics.ProcessStartInfo();
        startInfo.Environment["ASPNETCORE_HOSTINGSTARTUPASSEMBLIES"] = "Inherited.Assembly";
        var environment = new Dictionary<string, string>
        {
            ["DOTNET_STARTUP_HOOKS"] = "C:/tests/TestAssembly.dll",
        };

        AppInstance.ApplyProcessEnvironment(startInfo, environment, isCompiledHarness: false);

        Assert.Equal("C:/tests/TestAssembly.dll", startInfo.Environment["DOTNET_STARTUP_HOOKS"]);
        Assert.DoesNotContain("ASPNETCORE_HOSTINGSTARTUPASSEMBLIES", startInfo.Environment);
    }

    [Fact]
    public void EnsureExecutable_AppHostWithoutExecutePermission_MakesItExecutable()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no Unix file modes.");

        var path = Path.GetTempFileName();
        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);

            AppInstance.EnsureExecutable(path);

            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute,
                File.GetUnixFileMode(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void Configure(IServiceCollection services)
    {
    }
}
