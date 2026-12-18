// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.DependencyInjection;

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
    public void Resolve_MethodPropertiesOverrideClassPropertiesWithTheSameKey()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.SetsProperties));

        Assert.Equal("method", options.Properties["Shared"]);
        Assert.Equal("class", options.Properties["Class"]);
        Assert.Contains("Shared=method", options.ToString());
    }

    [Fact]
    public void Resolve_PropertySetTwiceOnTheSameMember_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<OptionsTests>(nameof(OptionsTests.SetsAPropertyTwice)));

        Assert.Equal("OptionsTests.SetsAPropertyTwice sets the option 'Twice' more than once.", exception.Message);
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
        Assert.Equal("value", options.Properties["Browser"]);
    }

    private static TestOptions Resolve<TTest>(string methodName, params object[] arguments)
        => TestOptions.Resolve(typeof(TTest), new UITestCase(typeof(TTest).GetMethod(methodName)!, arguments));

    [AppConfiguration(AssemblyKey, "class")]
    [AppConfiguration("Class", "class")]
    [AppContextSwitch("Switch", false)]
    [TestProperty("Shared", "class")]
    [TestProperty("Class", "class")]
    [TestServices(nameof(UseClassServices))]
    [TestServices(nameof(UseSharedServices))]
    private sealed class OptionsTests
    {
        [TestServices(nameof(UseSharedServices))]
        [TestServices(nameof(UseMethodServices))]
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

        [TestProperty("Shared", "method")]
        public void SetsProperties()
        {
        }

        [TestProperty("Twice", "1")]
        [TestProperty("Twice", "2")]
        public void SetsAPropertyTwice()
        {
        }
    }

    [Fact]
    public void Resolve_MethodEnvironmentOverridesTheClasses()
    {
        Assert.Equal("Testing", Resolve<EnvironmentTests>(nameof(EnvironmentTests.UsesTheClass)).App.EnvironmentName);
        Assert.Equal("Staging", Resolve<EnvironmentTests>(nameof(EnvironmentTests.OverridesTheClass)).App.EnvironmentName);
    }

    [Fact]
    public void Resolve_EnvironmentSetTwiceOnTheSameMember_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<EnvironmentTests>(nameof(EnvironmentTests.SetsTheEnvironmentTwice)));

        Assert.Equal("EnvironmentTests.SetsTheEnvironmentTwice sets the app environment more than once.", exception.Message);
    }

    // The recipe for options that are code: a custom attribute, here one that adds a static method of OptionsTests as
    // test services.
    private sealed class TestServicesAttribute(string methodName) : TestOptionAttribute
    {
        public override void Apply(TestOptions options, UITestCase testCase)
            => options.App.ConfigureTestServices(typeof(OptionsTests), methodName);
    }

    // An option for the test's own infrastructure, such as its base classes.
    private sealed class TestPropertyAttribute(string key, string value) : TestOptionAttribute
    {
        public override void Apply(TestOptions options, UITestCase testCase)
            => options.Properties[key] = value;
    }

    [AppEnvironment("Testing")]
    private sealed class EnvironmentTests
    {
        public void UsesTheClass()
        {
        }

        [AppEnvironment("Staging")]
        public void OverridesTheClass()
        {
        }

        [AppEnvironment("Staging")]
        [AppEnvironment("Production")]
        public void SetsTheEnvironmentTwice()
        {
        }
    }

    private sealed class OptionsWithoutAppTests
    {
        [TestProperty("Browser", "value")]
        public void StartsBlazor()
        {
        }
    }
}
