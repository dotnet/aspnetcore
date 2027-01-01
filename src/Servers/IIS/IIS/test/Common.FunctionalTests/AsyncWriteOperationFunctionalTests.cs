// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Server.IntegrationTesting;
using Xunit;

#if !IIS_FUNCTIONALS
using Microsoft.AspNetCore.Server.IIS.FunctionalTests;

#if IISEXPRESS_FUNCTIONALS
namespace Microsoft.AspNetCore.Server.IIS.IISExpress.FunctionalTests;
#elif NEWHANDLER_FUNCTIONALS
namespace Microsoft.AspNetCore.Server.IIS.NewHandler.FunctionalTests;
#elif NEWSHIM_FUNCTIONALS
namespace Microsoft.AspNetCore.Server.IIS.NewShim.FunctionalTests;
#endif

#else
namespace Microsoft.AspNetCore.Server.IIS.FunctionalTests;
#endif

[Collection(IISTestSiteCollectionInProc.Name)]
public class AsyncWriteOperationFunctionalTests
{
    private readonly IISTestSiteFixture _fixture;

    public AsyncWriteOperationFunctionalTests(IISTestSiteFixture fixture)
    {
        _fixture = fixture;
    }

    [ConditionalTheory]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(129)]
    public async Task FragmentedResponseBody_RemainsIntactAcrossCompactingGc(int chunks)
    {
        // Use DeploymentResult's base client so the IIS-specific LoggingHandler does not
        // buffer the response body before this test can apply backpressure.
        using var client = _fixture.DeploymentResult.CreateHttpClient(new HttpClientHandler());
        using var response = await client.GetAsync(
            $"/FragmentedResponseBody?chunks={chunks}",
            HttpCompletionOption.ResponseHeadersRead);

        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync();
        // HttpClient.Timeout no longer applies after ResponseHeadersRead returns.
        // Bound the body read explicitly so a stalled native write cannot hang the test job.
        using var readTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        // Give the server time to fill the unbuffered response path before consuming it.
        await Task.Delay(250, readTimeout.Token);

        var totalChunks = chunks + 4; // The server writes 1, then chunks, then 3 to exercise operation reuse.
        var actual = new byte[totalChunks * 65536];
        var offset = 0;

        while (offset < actual.Length)
        {
            var read = await stream.ReadAsync(
                actual.AsMemory(offset, Math.Min(16384, actual.Length - offset)),
                readTimeout.Token);
            Assert.True(read > 0);
            offset += read;
            await Task.Delay(1, readTimeout.Token);
        }

        var extraByte = new byte[1];
        Assert.Equal(0, await stream.ReadAsync(extraByte.AsMemory(), readTimeout.Token));

        var expected = new byte[actual.Length];
        for (var chunk = 0; chunk < totalChunks; chunk++)
        {
            expected.AsSpan(chunk * 65536, 65536).Fill((byte)(chunk % 251));
        }

        Assert.Equal(expected, actual);
    }
}
