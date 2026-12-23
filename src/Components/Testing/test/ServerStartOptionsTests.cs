// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class ServerStartOptionsTests
{
    [Fact]
    public void DefaultTimeout_Is60Seconds()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Equal(60_000, options.ReadinessTimeoutMs);
    }

    [Fact]
    public void ConfigureServices_Generic_CapturesTypeAndMethod()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.ConfigureServices<ServerStartOptionsTests>("MyMethod");

        // Assert
        Assert.Equal(new(typeof(ServerStartOptionsTests).AssemblyQualifiedName!, "MyMethod"), Assert.Single(options.ServiceOverrides));
    }

    [Fact]
    public void ConfigureServices_NonGeneric_CapturesTypeAndMethod()
    {
        // Arrange
        var options = new ServerStartOptions();
        var type = typeof(string);

        // Act
        options.ConfigureServices(type, "Configure");

        // Assert
        Assert.Equal(new(type.AssemblyQualifiedName!, "Configure"), Assert.Single(options.ServiceOverrides));
    }

    [Fact]
    public void ConfigureServices_CalledTwice_AddsBothInOrder()
    {
        var options = new ServerStartOptions();

        options.ConfigureServices<string>("First");
        options.ConfigureServices<int>("Second");
        options.ConfigureServices<string>("First");

        Assert.Equal(
            [new(typeof(string).AssemblyQualifiedName!, "First"), new(typeof(int).AssemblyQualifiedName!, "Second")],
            options.ServiceOverrides);
    }

    [Fact]
    public void ConfigureServices_StatelessDelegate_RecordsTheMethodThatTheAppCalls()
    {
        var options = new ServerStartOptions();
        Action<IServiceCollection> lambda = static services => services.AddSingleton("lambda");

        options.ConfigureServices(lambda);
        options.ConfigureServices(UseFakes);

        Assert.Equal(
            [new(lambda.Method.DeclaringType!.AssemblyQualifiedName!, lambda.Method.Name), new(typeof(ServerStartOptionsTests).AssemblyQualifiedName!, nameof(UseFakes))],
            options.ServiceOverrides);
    }

    [Fact]
    public void ConfigureServices_DelegateThatCapturesState_FailsClearly()
    {
        var options = new ServerStartOptions();
        var name = "local";

        var capturesLocal = Assert.Throws<ArgumentException>(() => options.ConfigureServices(services => services.AddSingleton(name)));
        var capturesThis = Assert.Throws<ArgumentException>(() => options.ConfigureServices(services => services.AddSingleton(_name)));
        var instanceMethod = Assert.Throws<ArgumentException>(() => options.ConfigureServices(Configure));

        Assert.StartsWith("The service override captures ", capturesLocal.Message);
        Assert.Contains("'name'", capturesLocal.Message);
        Assert.Contains("but it runs in the app's process", capturesLocal.Message);
        Assert.Contains("'this'", capturesThis.Message);
        Assert.StartsWith($"The service override captures an instance of {nameof(ServerStartOptionsTests)}, but", instanceMethod.Message);
        Assert.Empty(options.ServiceOverrides);
    }

    [Fact]
    public void EnvironmentVariables_IsEmptyByDefault()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Empty(options.EnvironmentVariables);
    }

    [Fact]
    public void EnvironmentVariables_CanAddMultiple()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.EnvironmentVariables["KEY1"] = "value1";
        options.EnvironmentVariables["KEY2"] = "value2";

        // Assert
        Assert.Equal(2, options.EnvironmentVariables.Count);
        Assert.Equal("value1", options.EnvironmentVariables["KEY1"]);
        Assert.Equal("value2", options.EnvironmentVariables["KEY2"]);
    }

    [Fact]
    public void ServiceOverrides_AreEmptyByDefault()
    {
        // Arrange & Act
        var options = new ServerStartOptions();

        // Assert
        Assert.Empty(options.ServiceOverrides);
    }

    [Fact]
    public void ReadinessTimeoutMs_CanBeCustomized()
    {
        // Arrange
        var options = new ServerStartOptions();

        // Act
        options.ReadinessTimeoutMs = 120_000;

        // Assert
        Assert.Equal(120_000, options.ReadinessTimeoutMs);
    }

    [Fact]
    public void Override_ReplacesValuesWithTheSameKeyAndAddsTheServiceOverridesAfterTheTargets()
    {
        var source = new ServerStartOptions { Dedicated = true, ReadinessTimeoutMs = 120_000, EnvironmentName = "Testing" };
        source.EnvironmentVariables["KEY"] = "source";
        source.Configuration["Section:Key"] = "source";
        source.AppContextSwitches["Switch"] = true;
        source.ConfigureServices<string>("Second");
        var target = new ServerStartOptions();
        target.EnvironmentVariables["KEY"] = "target";
        target.EnvironmentVariables["OTHER"] = "target";
        target.AppContextSwitches["Switch"] = false;
        target.AppContextSwitches["Other"] = false;
        target.ConfigureServices<int>("First");

        target.Override(source);

        Assert.Equal(new Dictionary<string, string> { ["KEY"] = "source", ["OTHER"] = "target" }, target.EnvironmentVariables);
        Assert.Equal("source", target.Configuration["section:key"]);
        Assert.Equal("Testing", target.EnvironmentName);
        Assert.Equal(new Dictionary<string, bool> { ["Switch"] = true, ["Other"] = false }, target.AppContextSwitches);
        Assert.True(target.Dedicated);
        Assert.Equal(120_000, target.ReadinessTimeoutMs);
        Assert.Equal(
            [new(typeof(int).AssemblyQualifiedName!, "First"), new(typeof(string).AssemblyQualifiedName!, "Second")],
            target.ServiceOverrides);
        Assert.Single(source.ServiceOverrides);
    }

    [Fact]
    public void Override_WithoutAnEnvironmentName_KeepsTheTargets()
    {
        var target = new ServerStartOptions { EnvironmentName = "Testing" };

        target.Override(new ServerStartOptions());

        Assert.Equal("Testing", target.EnvironmentName);
    }

    private readonly string _name = "field";

    private void Configure(IServiceCollection services) => services.AddSingleton(_name);

    private static void UseFakes(IServiceCollection services) => services.AddSingleton("fake");
}
