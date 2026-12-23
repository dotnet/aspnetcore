// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.AspNetCore.Components.Testing.Tests;

public class TestOptionsTests
{
    [Fact]
    public async Task ContextTest_StartsItsServerWithTheOptionsThatConfigureServerAsyncSets()
    {
        var test = new OptionsTest();

        await Assert.ThrowsAsync<ServerStartedException>(test.CreateContextForTestAsync);

        Assert.Same(test.Options.Server, test.StartedWith);
        Assert.Equal("configured", test.StartedWith.Configuration["Section:Key"]);
    }

    private sealed class OptionsTest : ContextTest<OptionsTest>
    {
        public ServerStartOptions StartedWith { get; private set; }

        public Task CreateContextForTestAsync() => CreateContextAsync();

        protected override Task ConfigureServerAsync(TestOptions options)
        {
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
