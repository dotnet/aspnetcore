// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using Microsoft.AspNetCore.Components.E2E.Next.Tests.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.AspNetCore.Components.Testing.Playwright;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Microsoft.AspNetCore.Components.E2E.Next.Tests;

// Verifies that the app options that tests declare reach the app process, and that tests with different options use
// different apps, so options can't leak between tests.
[UITest]
[AppConfiguration(ClassValueKey, "from class")]
public partial class AppOptionsTest : ScenarioTest
{
    private const string ClassValueKey = "AppOptionsTest:ClassValue";
    private const string ComputedValueKey = "AppOptionsTest:ComputedValue";
    private const string TestSwitch = "BlazorE2E.AppOptionsTest.Switch";

    protected override Task ConfigureAppAsync(AppOptions options)
    {
        options.Configuration[ComputedValueKey] = "computed";
        return Task.CompletedTask;
    }

    [TestMethod]
    public async Task ClassAndComputedOptionsApplyToEveryTest()
    {
        Assert.AreEqual("from class", await GetConfigurationAsync(Server, ClassValueKey));
        Assert.AreEqual("computed", await GetConfigurationAsync(Server, ComputedValueKey));
        Assert.AreEqual("unset", await GetAppContextSwitchAsync(Server, TestSwitch));
    }

    [TestMethod]
    [AppConfiguration(ClassValueKey, "from method")]
    public async Task MethodOptionsOverrideClassOptions()
    {
        Assert.AreEqual("from method", await GetConfigurationAsync(Server, ClassValueKey));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    [AppContextSwitch(TestSwitch, FromParameter = nameof(isEnabled))]
    public async Task OptionsCanComeFromTestArguments(bool isEnabled)
    {
        Assert.AreEqual(isEnabled ? "true" : "false", await GetAppContextSwitchAsync(Server, TestSwitch));
    }

    [TestMethod]
    [AppContextSwitch(TestSwitch, true)]
    public async Task TestsWithDifferentOptionsUseDifferentApps()
    {
        var appWithoutOptions = await StartAppAsync(new AppOptions());

        Assert.AreNotEqual(appWithoutOptions.Id, Server.Id);
        Assert.AreEqual("true", await GetAppContextSwitchAsync(Server, TestSwitch));
        Assert.AreEqual("unset", await GetAppContextSwitchAsync(appWithoutOptions, TestSwitch));
    }

    private static Task<string> GetConfigurationAsync(ServerInstance server, string key)
        => GetAsync(server, $"_e2e/app-options/configuration/{key}");

    private static Task<string> GetAppContextSwitchAsync(ServerInstance server, string name)
        => GetAsync(server, $"_e2e/app-options/appcontext-switch/{name}");

    private static async Task<string> GetAsync(ServerInstance server, string relativeUrl)
    {
        using var client = new HttpClient();
        return await client.GetStringAsync($"{server.AppUrl}/{relativeUrl}");
    }
}
