// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Net.Http;
using System.Reflection;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.AspNetCore.Components.Testing.Infrastructure;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TestApp.Components;

namespace TestApp.E2E.Tests.Tests;

// Tests of the servers that a test asks to have for itself (ServerStartOptions.Dedicated).
[UITest]
public partial class DedicatedServerTests : BrowserTest
{
    [TestMethod]
    public async Task DedicatedServer_IsNotSharedWithOtherTests()
    {
        var otherTest = new OtherTest();
        try
        {
            var shared = await StartServerAsync<App>();
            var dedicated = await StartServerAsync<App>(options => options.Dedicated = true);
            var otherTestsDedicated = await otherTest.StartDedicatedServerAsync();

            Assert.IsFalse(shared.IsDedicated);
            Assert.IsTrue(dedicated.IsDedicated);
            Assert.AreNotSame(shared, dedicated);
            Assert.AreNotSame(dedicated, otherTestsDedicated);
            Assert.AreSame(dedicated, await StartServerAsync<App>(options => options.Dedicated = true));
        }
        finally
        {
            await ((IAsyncDisposable)otherTest).DisposeAsync();
        }
    }

    [TestMethod]
    public async Task DedicatedServer_StopsWhenItsTestEnds()
    {
        var otherTest = new OtherTest();
        var server = await otherTest.StartDedicatedServerAsync();
        using var client = new HttpClient();
        Assert.IsTrue(await RespondsAsync(client, server.AppUrl));

        await ((IAsyncDisposable)otherTest).DisposeAsync();

        // The test kills the server's process tree, whose app process can exit a moment after the process that launched it.
        var stopping = Stopwatch.StartNew();
        while (await RespondsAsync(client, server.AppUrl))
        {
            Assert.IsTrue(stopping.Elapsed < TimeSpan.FromSeconds(10), "The dedicated server still responds after its test ended.");
            await Task.Delay(100);
        }
    }

    [TestMethod]
    public async Task DedicatedServer_CanBeStoppedBeforeItsTestEnds()
    {
        var otherTest = new OtherTest();
        var server = await otherTest.StartDedicatedServerAsync();

        await server.DisposeAsync();

        await ((IAsyncDisposable)otherTest).DisposeAsync();
    }

    [TestMethod]
    public async Task DedicatedServer_StopsWaitingWhenTheTestIsCanceled()
    {
        var otherTest = new OtherTest();
        try
        {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            otherTest.Cancellation = cancellation.Token;

            await Assert.ThrowsAsync<OperationCanceledException>(() => otherTest.StartDedicatedServerAsync());

            // The server still starts, and the test gets it when it waits again.
            otherTest.Cancellation = CancellationToken.None;
            var server = await otherTest.StartDedicatedServerAsync();
            Assert.IsTrue(server.IsDedicated);
        }
        finally
        {
            await ((IAsyncDisposable)otherTest).DisposeAsync();
        }
    }

    private static async Task<bool> RespondsAsync(HttpClient client, string url)
    {
        try
        {
            using var response = await client.GetAsync(url);
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    // Another test, which starts a dedicated server and stops it when it's disposed, as a test does when it ends.
    private sealed class OtherTest : UITest, ITestFrameworkBinding
    {
        // The cancellation that the test framework gives the test.
        public CancellationToken Cancellation { get; set; }

        public Task<ServerInstance> StartDedicatedServerAsync() => StartServerAsync<App>(options => options.Dedicated = true);

        MethodInfo ITestFrameworkBinding.TestMethod => typeof(OtherTest).GetMethod(nameof(StartDedicatedServerAsync))!;

        IReadOnlyList<object> ITestFrameworkBinding.TestArguments => [];

        string ITestFrameworkBinding.TestDisplayName => nameof(StartDedicatedServerAsync);

        int ITestFrameworkBinding.TestAttempt => 1;

        TestOutcome ITestFrameworkBinding.Outcome => TestOutcome.Passed;

        Exception ITestFrameworkBinding.TestException => null;

        CancellationToken ITestFrameworkBinding.TestCancellation => Cancellation;

        TextWriter ITestFrameworkBinding.Output => TextWriter.Null;

        void ITestFrameworkBinding.AddResultFile(string path)
        {
        }
    }
}
