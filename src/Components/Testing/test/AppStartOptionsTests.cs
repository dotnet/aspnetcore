// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class AppStartOptionsTests
{
    [Fact]
    public void DefaultStartupTimeout_Is60Seconds()
    {
        // Arrange & Act
        var options = new AppStartOptions();

        // Assert
        Assert.Equal(TimeSpan.FromSeconds(60), options.StartupTimeout);
    }

    [Fact]
    public void ConfigureTestServices_CapturesTypeAndMethod()
    {
        // Arrange
        var options = new AppStartOptions();
        var type = typeof(string);

        // Act
        options.ConfigureTestServices(type, "Configure");

        // Assert
        Assert.Equal(new(type.AssemblyQualifiedName!, "Configure"), Assert.Single(options.ServiceOverrides));
    }

    [Fact]
    public void ConfigureTestServices_CalledTwice_AddsBothInOrder()
    {
        var options = new AppStartOptions();

        options.ConfigureTestServices(typeof(string), "First");
        options.ConfigureTestServices(typeof(int), "Second");
        options.ConfigureTestServices(typeof(string), "First");

        Assert.Equal(
            [new(typeof(string).AssemblyQualifiedName!, "First"), new(typeof(int).AssemblyQualifiedName!, "Second")],
            options.ServiceOverrides);
    }

    [Fact]
    public void Override_AddsTheServiceOverridesOfTheLaterOptions()
    {
        var earlier = new AppStartOptions();
        earlier.ConfigureTestServices(typeof(string), "First");
        earlier.ConfigureTestServices(typeof(string), "Shared");
        var later = new AppStartOptions();
        later.ConfigureTestServices(typeof(string), "Shared");
        later.ConfigureTestServices(typeof(string), "Last");

        earlier.Override(later);

        Assert.Equal(["First", "Shared", "Last"], earlier.ServiceOverrides.Select(serviceOverride => serviceOverride.MethodName));
    }

    [Fact]
    public void ConfigureTestServices_StatelessDelegate_RecordsTheMethodThatTheAppCalls()
    {
        var options = new AppStartOptions();
        Action<IServiceCollection> lambda = static services => services.AddSingleton("lambda");

        options.ConfigureTestServices(lambda);
        options.ConfigureTestServices(UseFakes);

        Assert.Equal(
            [
                new(lambda.Method.DeclaringType.AssemblyQualifiedName!, lambda.Method.Name),
                new(typeof(AppStartOptionsTests).AssemblyQualifiedName!, nameof(UseFakes)),
            ],
            options.ServiceOverrides);
    }

    [Fact]
    public void ConfigureTestServices_DelegateThatCapturesState_FailsClearly()
    {
        var options = new AppStartOptions();
        var name = "local";

        var capturesLocal = Assert.Throws<ArgumentException>(() => options.ConfigureTestServices(services => services.AddSingleton(name)));
        var capturesThis = Assert.Throws<ArgumentException>(() => options.ConfigureTestServices(services => services.AddSingleton(_name)));
        var instanceMethod = Assert.Throws<ArgumentException>(() => options.ConfigureTestServices(Configure));

        Assert.StartsWith("The service override captures ", capturesLocal.Message);
        Assert.Contains("'name'", capturesLocal.Message);
        Assert.Contains("but it runs in the app's process", capturesLocal.Message);
        Assert.Contains("'this'", capturesThis.Message);
        Assert.StartsWith($"The service override captures an instance of {nameof(AppStartOptionsTests)}, but", instanceMethod.Message);
        Assert.Empty(options.ServiceOverrides);
    }

    [Fact]
    public void EnvironmentVariables_IsEmptyByDefault()
    {
        // Arrange & Act
        var options = new AppStartOptions();

        // Assert
        Assert.Empty(options.EnvironmentVariables);
    }

    [Fact]
    public void EnvironmentVariables_CanAddMultiple()
    {
        // Arrange
        var options = new AppStartOptions();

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
        var options = new AppStartOptions();

        // Assert
        Assert.Empty(options.ServiceOverrides);
    }

    [Fact]
    public void StartupTimeout_CanBeCustomized()
    {
        // Arrange
        var options = new AppStartOptions();

        // Act
        options.StartupTimeout = TimeSpan.FromMinutes(2);

        // Assert
        Assert.Equal(TimeSpan.FromMinutes(2), options.StartupTimeout);
    }

    private readonly string _name = "field";

    private void Configure(IServiceCollection services) => services.AddSingleton(_name);

    private static void UseFakes(IServiceCollection services) => services.AddSingleton("fake");
}
