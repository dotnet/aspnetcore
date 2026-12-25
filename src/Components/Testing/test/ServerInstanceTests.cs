// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerInstanceTests
{
    [Fact]
    public void ComputeKey_AppNameOnly_ReturnsAppName()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        var key = ServerInstance.ComputeKey("MyApp", options);

        // Assert
        Assert.Equal("MyApp", key);
    }

    [Fact]
    public void ComputeKey_WithServiceOverride_IncludesTypeAndMethod()
    {
        // Arrange
        var options = new ServerStartOptions();
        options.ConfigureServices<ServerInstanceTests>("Configure");

        // Act
        var key = ServerInstance.ComputeKey("MyApp", options);

        // Assert
        Assert.StartsWith("MyApp|", key);
        Assert.Contains(typeof(ServerInstanceTests).AssemblyQualifiedName!, key);
        Assert.Contains(":Configure", key);
    }

    [Fact]
    public void ComputeKey_WithServiceOverrides_DependsOnTheirOrder()
    {
        var firstThenSecond = new ServerStartOptions();
        firstThenSecond.ConfigureServices<ServerInstanceTests>("First");
        firstThenSecond.ConfigureServices<ServerInstanceTests>("Second");
        var secondThenFirst = new ServerStartOptions();
        secondThenFirst.ConfigureServices<ServerInstanceTests>("Second");
        secondThenFirst.ConfigureServices<ServerInstanceTests>("First");

        Assert.NotEqual(ServerInstance.ComputeKey("MyApp", firstThenSecond), ServerInstance.ComputeKey("MyApp", secondThenFirst));
    }

    [Fact]
    public void ComputeKey_WithEnvVars_IncludesSortedKeyValues()
    {
        // Arrange
        var options = new ServerStartOptions();
        options.EnvironmentVariables["Z_VAR"] = "z";
        options.EnvironmentVariables["A_VAR"] = "a";

        // Act
        var key = ServerInstance.ComputeKey("MyApp", options);

        // Assert — env vars sorted by key
        var aIndex = key.IndexOf("A_VAR=a");
        var zIndex = key.IndexOf("Z_VAR=z");
        Assert.True(aIndex < zIndex, "Environment variables should be sorted by key");
    }

    [Fact]
    public void ComputeKey_SameInputs_ProducesSameKey()
    {
        // Arrange
        var options1 = new ServerStartOptions();
        options1.ConfigureServices<string>("Method");
        options1.EnvironmentVariables["KEY"] = "val";

        var options2 = new ServerStartOptions();
        options2.ConfigureServices<string>("Method");
        options2.EnvironmentVariables["KEY"] = "val";

        // Act
        var key1 = ServerInstance.ComputeKey("App", options1);
        var key2 = ServerInstance.ComputeKey("App", options2);

        // Assert
        Assert.Equal(key1, key2);
    }

    [Fact]
    public void ComputeKey_DifferentApps_ProducesDifferentKeys()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        var key1 = ServerInstance.ComputeKey("App1", options);
        var key2 = ServerInstance.ComputeKey("App2", options);

        // Assert
        Assert.NotEqual(key1, key2);
    }

    [Fact]
    public void ComputeKey_DedicatedServers_DependOnTheirTest()
    {
        var firstTest = new ServerStartOptions { Dedicated = true, DedicatedTestSession = "first" };
        var secondTest = new ServerStartOptions { Dedicated = true, DedicatedTestSession = "second" };
        var sameTestAgain = new ServerStartOptions { Dedicated = true, DedicatedTestSession = "first" };

        Assert.NotEqual(ServerInstance.ComputeKey("App", new ServerStartOptions()), ServerInstance.ComputeKey("App", firstTest));
        Assert.NotEqual(ServerInstance.ComputeKey("App", firstTest), ServerInstance.ComputeKey("App", secondTest));
        Assert.Equal(ServerInstance.ComputeKey("App", firstTest), ServerInstance.ComputeKey("App", sameTestAgain));
    }

    [Fact]
    public void Configuration_IsPassedAsEnvironmentVariablesAndIsPartOfTheKey()
    {
        var options = new ServerStartOptions();
        options.Configuration["Features:NewCheckout"] = "true";

        var environment = ServerInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal("true", environment["Features__NewCheckout"]);
        Assert.NotEqual(ServerInstance.ComputeKey("App", new ServerStartOptions()), ServerInstance.ComputeKey("App", options));
    }

    [Theory]
    [InlineData(null, "Development")]
    [InlineData("Testing", "Testing")]
    public void BuildProcessEnvironment_SetsTheEnvironmentName(string environmentName, string expected)
    {
        var entry = new E2EAppEntry { EnvironmentVariables = { ["ASPNETCORE_ENVIRONMENT"] = "Development" } };

        var environment = ServerInstance.BuildProcessEnvironment(
            entry,
            new ServerStartOptions { EnvironmentName = environmentName },
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal(expected, environment["ASPNETCORE_ENVIRONMENT"]);
    }

    [Fact]
    public void BuildProcessEnvironment_EnvironmentNameAndVariable_FailsClearly()
    {
        var options = new ServerStartOptions { EnvironmentName = "Testing" };
        options.EnvironmentVariables["aspnetcore_environment"] = "Staging";

        var exception = Assert.Throws<InvalidOperationException>(() => ServerInstance.BuildProcessEnvironment(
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
            ServerInstance.ComputeKey("App", new ServerStartOptions { EnvironmentName = "Testing" }),
            ServerInstance.ComputeKey("App", new ServerStartOptions()));
    }

    [Fact]
    public void ComputeKey_WithAppContextSwitches_DependsOnValuesButNotOnOrder()
    {
        var enabled = new ServerStartOptions();
        enabled.AppContextSwitches["B.Switch"] = true;
        enabled.AppContextSwitches["A.Switch"] = false;

        var sameInOtherOrder = new ServerStartOptions();
        sameInOtherOrder.AppContextSwitches["A.Switch"] = false;
        sameInOtherOrder.AppContextSwitches["B.Switch"] = true;

        var disabled = new ServerStartOptions();
        disabled.AppContextSwitches["A.Switch"] = false;
        disabled.AppContextSwitches["B.Switch"] = false;

        Assert.Equal(ServerInstance.ComputeKey("App", enabled), ServerInstance.ComputeKey("App", sameInOtherOrder));
        Assert.NotEqual(ServerInstance.ComputeKey("App", enabled), ServerInstance.ComputeKey("App", disabled));
        Assert.NotEqual(ServerInstance.ComputeKey("App", new ServerStartOptions()), ServerInstance.ComputeKey("App", disabled));
    }

    [Fact]
    public void BuildProcessEnvironment_WithAppContextSwitches_PassesThemToTheStartupHook()
    {
        var options = new ServerStartOptions();
        options.AppContextSwitches["B.Switch"] = false;
        options.AppContextSwitches["A.Switch"] = true;

        var environment = ServerInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5006",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6006/_ready/token");

        Assert.Equal("A.Switch=true;B.Switch=false", environment["E2E_APPCONTEXT_SWITCHES"]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("A;B")]
    [InlineData("A=B")]
    public void BuildProcessEnvironment_InvalidAppContextSwitchName_FailsClearly(string name)
    {
        var options = new ServerStartOptions();
        options.AppContextSwitches[name] = true;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ServerInstance.BuildProcessEnvironment(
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
        var options = new ServerStartOptions();
        options.AppContextSwitches["A.Switch"] = true;

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ServerInstance.BuildProcessEnvironment(
                entry,
                options,
                "http://localhost:5008",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6008/_ready/token"));

        Assert.Contains("AppContextSwitches cannot be used with a compiled E2E harness", exception.Message);
    }

    [Fact]
    public void WriteStartupFailureArtifacts_WritesStartupStdoutAndStderrFiles()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            nameof(ServerInstanceTests),
            Guid.NewGuid().ToString("N"));
        var instance = new ServerInstance("TestApp", "key", "http://localhost", onDisposed: null);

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

        var environment = ServerInstance.BuildProcessEnvironment(
            entry,
            new ServerStartOptions(),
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

    [Fact]
    public void BuildProcessEnvironment_StartupHookHarness_NamesEachServiceOverrideInOrder()
    {
        var options = new ServerStartOptions();
        options.ConfigureServices<ServerInstanceTests>("First");
        options.ConfigureServices<string>("Second");

        var environment = ServerInstance.BuildProcessEnvironment(
            new E2EAppEntry(),
            options,
            "http://localhost:5001",
            "C:/tests/TestAssembly.dll",
            "http://localhost:6001/_ready/token");

        Assert.Equal(typeof(ServerInstanceTests).AssemblyQualifiedName, environment["E2E_TEST_SERVICES_0_TYPE"]);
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
        var options = new ServerStartOptions();
        options.EnvironmentVariables["DOTNET_STARTUP_HOOKS"] = "option-hook.dll";

        var environment = ServerInstance.BuildProcessEnvironment(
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
    public void BuildProcessEnvironment_CompiledHarnessWithConfigureServices_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = E2EAppEntry.CompiledHarnessMode };
        var options = new ServerStartOptions();
        options.ConfigureServices<ServerInstanceTests>(nameof(Configure));

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ServerInstance.BuildProcessEnvironment(
                entry,
                options,
                "http://localhost:5003",
                "C:/tests/TestAssembly.dll",
                "http://localhost:6003/_ready/token"));

        Assert.Contains("ConfigureServices cannot be used with a compiled E2E harness", exception.Message);
        Assert.Contains("Native AOT app", exception.Message);
    }

    [Fact]
    public void BuildProcessEnvironment_UnknownHarnessMode_FailsClearly()
    {
        var entry = new E2EAppEntry { HarnessMode = "unknown" };

        var exception = Assert.Throws<InvalidOperationException>(() =>
            ServerInstance.BuildProcessEnvironment(
                entry,
                new ServerStartOptions(),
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

        ServerInstance.ApplyProcessEnvironment(startInfo, environment, isCompiledHarness: true);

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

        ServerInstance.ApplyProcessEnvironment(startInfo, environment, isCompiledHarness: false);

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

            ServerInstance.EnsureExecutable(path);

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
