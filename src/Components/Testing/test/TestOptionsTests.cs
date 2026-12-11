// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: AppConfiguration(Microsoft.AspNetCore.Components.Testing.Tests.TestOptionsTests.AssemblyKey, "assembly")]

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestOptionsTests
{
    public const string AssemblyKey = "TestOptionsTests:Assembly";

    [Fact]
    public void Resolve_MethodOptionsOverrideClassOptionsWhichOverrideAssemblyOptions()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.OverridesTheClass));

        Assert.Equal("method", options.App.Configuration[AssemblyKey]);
        Assert.Equal("class", options.App.Configuration["Class"]);
        Assert.True(options.App.AppContextSwitches["Switch"]);
        Assert.Equal(LogLevel.Debug, options.App.ServerLogLevels["Category"]);
        Assert.True(options.App.Dedicated);
    }

    [Fact]
    public void Resolve_WithoutMethodOptions_AppliesTheClassAndAssemblyOptions()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.UsesTheClass));

        Assert.Equal("class", options.App.Configuration[AssemblyKey]);
        Assert.False(options.App.Dedicated);
    }

    [Fact]
    public void Resolve_TakesTheValueOfADataRowFromItsArgument()
    {
        var enabled = Resolve<OptionsTests>(nameof(OptionsTests.DataDriven), true);
        var disabled = Resolve<OptionsTests>(nameof(OptionsTests.DataDriven), false);

        Assert.True(enabled.App.AppContextSwitches["Row"]);
        Assert.False(disabled.App.AppContextSwitches["Row"]);
    }

    [Fact]
    public void Resolve_OptionSetTwiceOnTheSameMember_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<OptionsTests>(nameof(OptionsTests.SetsAnOptionTwice)));

        Assert.Equal("OptionsTests.SetsAnOptionTwice sets the app configuration value 'Twice' more than once.", exception.Message);
    }

    [Fact]
    public void Resolve_ServiceOverridesOfTheClassAndTheMethodAddUp()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.AddsServiceOverrides));

        Assert.Equal(
            ["UseClassServices", "UseSharedServices", "UseMethodServices"],
            options.App.ServiceOverrides.Select(serviceOverride => serviceOverride.MethodName));
    }

    [Fact]
    public void Resolve_BuildsNestedBlazorStartOptions()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.StartsBlazor));

        Assert.Equal("""{"circuit":{"reconnectionOptions":{"maxRetries":3}},"ssr":{"disableDomPreservation":true}}""",
            options.BlazorStart.ToJsonObject().ToJsonString());
    }

    [Fact]
    public void ResolveOptionsWithoutApp_AppOptions_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ContextTest.ResolveOptionsWithoutApp(
            typeof(OptionsTests), new UITestCase(typeof(OptionsTests).GetMethod(nameof(OptionsTests.UsesTheClass))!, [])));

        Assert.StartsWith("OptionsTests declares options for its app (", exception.Message);
        Assert.Contains("Derive from ContextTest<TApp> or PageTest<TApp>", exception.Message);
    }

    [Fact]
    public void ResolveOptionsWithoutApp_LeavesOutTheAppOptionsOfTheAssembly()
    {
        var options = ContextTest.ResolveOptionsWithoutApp(
            typeof(OptionsWithoutAppTests),
            new UITestCase(typeof(OptionsWithoutAppTests).GetMethod(nameof(OptionsWithoutAppTests.StartsBlazor))!, []));

        Assert.True(options.App.IsEmpty);
        Assert.False(options.BlazorStart.IsEmpty);
    }

    private static TestOptions Resolve<TTest>(string methodName, params object[] arguments)
        => TestOptions.Resolve(typeof(TTest), new UITestCase(typeof(TTest).GetMethod(methodName)!, arguments));

    [AppConfiguration(AssemblyKey, "class")]
    [AppConfiguration("Class", "class")]
    [AppContextSwitch("Switch", false)]
    [ServiceOverride(typeof(OptionsTests), nameof(UseClassServices))]
    [ServiceOverride(typeof(OptionsTests), nameof(UseSharedServices))]
    private sealed class OptionsTests
    {
        [ServiceOverride(typeof(OptionsTests), nameof(UseSharedServices))]
        [ServiceOverride(typeof(OptionsTests), nameof(UseMethodServices))]
        public void AddsServiceOverrides()
        {
        }

        public static void UseClassServices(IServiceCollection services)
        {
        }

        public static void UseSharedServices(IServiceCollection services)
        {
        }

        public static void UseMethodServices(IServiceCollection services)
        {
        }

        [AppConfiguration(AssemblyKey, "method")]
        [AppContextSwitch("Switch", true)]
        [ServerLogLevel("Category", LogLevel.Debug)]
        [DedicatedApp]
        public void OverridesTheClass()
        {
        }

        public void UsesTheClass()
        {
        }

        [AppContextSwitch("Row", FromParameter = nameof(isEnabled))]
        public void DataDriven(bool isEnabled)
        {
            _ = isEnabled;
        }

        [AppConfiguration("Twice", "1")]
        [AppConfiguration("Twice", "2")]
        public void SetsAnOptionTwice()
        {
        }

        [BlazorStartOption("ssr.disableDomPreservation", true)]
        [BlazorStartOption("circuit.reconnectionOptions.maxRetries", 3)]
        public void StartsBlazor()
        {
        }
    }

    private sealed class OptionsWithoutAppTests
    {
        [BlazorStartOption("ssr.disableDomPreservation", true)]
        public void StartsBlazor()
        {
        }
    }
}
