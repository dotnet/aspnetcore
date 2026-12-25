// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

[assembly: ServerConfiguration(Microsoft.AspNetCore.Components.Testing.Tests.TestOptionsTests.AssemblyKey, "assembly")]

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestOptionsTests
{
    public const string AssemblyKey = "TestOptionsTests:Assembly";

    [Fact]
    public async Task ContextTest_StartsItsServerWithTheDeclaredOptionsAndThoseThatConfigureServerAsyncSets()
    {
        var test = new OptionsTest();

        await Assert.ThrowsAsync<ServerStartedException>(test.CreateContextForTestAsync);

        Assert.Same(test.Options.Server, test.StartedWith);
        Assert.Equal("assembly", test.StartedWith.Configuration[AssemblyKey]);
        Assert.Equal("configured", test.StartedWith.Configuration["Section:Key"]);
        Assert.Equal("Testing", test.StartedWith.EnvironmentName);
        Assert.Equal("attribute", test.ConfiguredAfter);
    }

    [Fact]
    public void Resolve_MethodOptionsOverrideClassOptionsWhichOverrideAssemblyOptions()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.OverridesTheClass));

        Assert.Equal("method", options.Server.Configuration[AssemblyKey]);
        Assert.Equal("class", options.Server.Configuration["Class"]);
        Assert.True(options.Server.AppContextSwitches["Switch"]);
        Assert.True(options.Server.Dedicated);
    }

    [Fact]
    public void Resolve_WithoutMethodOptions_AppliesTheClassAndAssemblyOptions()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.UsesTheClass));

        Assert.Equal("class", options.Server.Configuration[AssemblyKey]);
        Assert.False(options.Server.AppContextSwitches["Switch"]);
        Assert.False(options.Server.Dedicated);
    }

    [Fact]
    public void Resolve_TakesTheValueOfADataRowFromItsArgument()
    {
        var enabled = Resolve<OptionsTests>(nameof(OptionsTests.DataDriven), true, "first");
        var disabled = Resolve<OptionsTests>(nameof(OptionsTests.DataDriven), false, "second");

        Assert.True(enabled.Server.AppContextSwitches["Row"]);
        Assert.Equal("first", enabled.Server.Configuration["Row"]);
        Assert.False(disabled.Server.AppContextSwitches["Row"]);
        Assert.Equal("second", disabled.Server.Configuration["Row"]);
    }

    [Fact]
    public void Resolve_OptionWithAValueAndFromParameter_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<OptionsTests>(nameof(OptionsTests.HasAValueAndFromParameter), "row"));

        Assert.Equal("[ServerConfiguration(\"Both\")] needs either a value or FromParameter, but not both.", exception.Message);
    }

    [Fact]
    public void Resolve_OptionSetTwiceOnTheSameMember_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<OptionsTests>(nameof(OptionsTests.SetsAnOptionTwice)));

        Assert.Equal("OptionsTests.SetsAnOptionTwice sets the server configuration value 'Twice' more than once.", exception.Message);
    }

    [Fact]
    public void Resolve_ServiceOverridesOfTheClassAndTheMethodAddUp()
    {
        var options = Resolve<OptionsTests>(nameof(OptionsTests.AddsServiceOverrides));

        Assert.Equal(
            ["UseClassServices", "UseSharedServices", "UseMethodServices"],
            options.Server.ServiceOverrides.Select(serviceOverride => serviceOverride.MethodName));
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
    public void Resolve_MethodEnvironmentOverridesTheClasses()
    {
        Assert.Equal("Testing", Resolve<EnvironmentTests>(nameof(EnvironmentTests.UsesTheClass)).Server.EnvironmentName);
        Assert.Equal("Staging", Resolve<EnvironmentTests>(nameof(EnvironmentTests.OverridesTheClass)).Server.EnvironmentName);
    }

    [Fact]
    public void Resolve_EnvironmentSetTwiceOnTheSameMember_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Resolve<EnvironmentTests>(nameof(EnvironmentTests.SetsTheEnvironmentTwice)));

        Assert.Equal("EnvironmentTests.SetsTheEnvironmentTwice sets the server environment more than once.", exception.Message);
    }

    [Fact]
    public void ResolveOptionsWithoutApp_ServerOptions_FailsClearly()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => ContextTest.ResolveOptionsWithoutApp(
            typeof(OptionsTests), new UITestCase(typeof(OptionsTests).GetMethod(nameof(OptionsTests.UsesTheClass))!, [])));

        Assert.StartsWith("OptionsTests declares options for its server (", exception.Message);
        Assert.Contains("Derive from ContextTest<TApp> or PageTest<TApp>", exception.Message);
    }

    [Fact]
    public void ResolveOptionsWithoutApp_LeavesOutTheServerOptionsOfTheAssembly()
    {
        var options = ContextTest.ResolveOptionsWithoutApp(
            typeof(OptionsWithoutAppTests),
            new UITestCase(typeof(OptionsWithoutAppTests).GetMethod(nameof(OptionsWithoutAppTests.UsesABrowserOption))!, []));

        Assert.True(options.Server.IsEmpty);
        Assert.Equal("value", options.Properties["Browser"]);
    }

    private static TestOptions Resolve<TTest>(string methodName, params object[] arguments)
        => TestOptions.Resolve(typeof(TTest), new UITestCase(typeof(TTest).GetMethod(methodName)!, arguments));

    [ServerConfiguration(AssemblyKey, "class")]
    [ServerConfiguration("Class", "class")]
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

        [ServerConfiguration(AssemblyKey, "method")]
        [AppContextSwitch("Switch", true)]
        [DedicatedServer]
        public void OverridesTheClass()
        {
        }

        public void UsesTheClass()
        {
        }

        [AppContextSwitch("Row", FromParameter = nameof(isEnabled))]
        [ServerConfiguration("Row", FromParameter = nameof(name))]
        public void DataDriven(bool isEnabled, string name)
        {
            _ = isEnabled;
            _ = name;
        }

        [ServerConfiguration("Both", "value", FromParameter = nameof(value))]
        public void HasAValueAndFromParameter(string value)
        {
            _ = value;
        }

        [ServerConfiguration("Twice", "1")]
        [ServerConfiguration("Twice", "2")]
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

    // The recipe for options that are code: a custom attribute, here one that adds a static method of OptionsTests as
    // test services.
    private sealed class TestServicesAttribute(string methodName) : TestOptionAttribute
    {
        public override void Apply(TestOptions options, UITestCase testCase)
            => options.Server.ConfigureServices(typeof(OptionsTests), methodName);
    }

    // An option for the test's own infrastructure, such as its base classes.
    private sealed class TestPropertyAttribute(string key, string value) : TestOptionAttribute
    {
        public override void Apply(TestOptions options, UITestCase testCase)
            => options.Properties[key] = value;
    }

    [ServerEnvironment("Testing")]
    private sealed class EnvironmentTests
    {
        public void UsesTheClass()
        {
        }

        [ServerEnvironment("Staging")]
        public void OverridesTheClass()
        {
        }

        [ServerEnvironment("Staging")]
        [ServerEnvironment("Production")]
        public void SetsTheEnvironmentTwice()
        {
        }
    }

    private sealed class OptionsWithoutAppTests
    {
        [TestProperty("Browser", "value")]
        public void UsesABrowserOption()
        {
        }
    }

    [ServerEnvironment("Testing")]
    private sealed class OptionsTest : ContextTest<OptionsTest>, ITestFrameworkBinding
    {
        public ServerStartOptions StartedWith { get; private set; }

        // The environment that the attribute set when ConfigureServerAsync ran.
        public string ConfiguredAfter { get; private set; }

        public Task CreateContextForTestAsync() => CreateContextAsync();

        MethodInfo ITestFrameworkBinding.TestMethod => typeof(OptionsTest).GetMethod(nameof(CreateContextForTestAsync))!;

        IReadOnlyList<object> ITestFrameworkBinding.TestArguments => [];

        string ITestFrameworkBinding.TestDisplayName => nameof(CreateContextForTestAsync);

        int ITestFrameworkBinding.TestAttempt => 1;

        TestOutcome ITestFrameworkBinding.Outcome => TestOutcome.NotCompleted;

        Exception ITestFrameworkBinding.TestException => null;

        CancellationToken ITestFrameworkBinding.TestCancellation => CancellationToken.None;

        TextWriter ITestFrameworkBinding.Output { get; } = new StringWriter();

        void ITestFrameworkBinding.AddResultFile(string path)
        {
        }

        protected override Task ConfigureServerAsync(TestOptions options)
        {
            ConfiguredAfter = options.Server.EnvironmentName is "Testing" ? "attribute" : "nothing";
            options.Server.Configuration["Section:Key"] = "configured";
            return Task.CompletedTask;
        }

        // Stops the test before it starts a server and opens a browser context.
        protected override Task<ServerInstance> StartServerAsync(ServerStartOptions options, CancellationToken cancellationToken = default)
        {
            StartedWith = options;
            throw new ServerStartedException();
        }
    }

    private sealed class ServerStartedException : Exception;
}
