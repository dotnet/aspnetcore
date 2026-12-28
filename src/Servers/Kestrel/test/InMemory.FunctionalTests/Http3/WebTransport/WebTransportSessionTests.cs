// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Http;
using System.Text;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.InternalTesting;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.Http3;
using Microsoft.AspNetCore.Server.Kestrel.Core.Internal.WebTransport;
using Microsoft.AspNetCore.Server.Kestrel.Core.WebTransport;

namespace Microsoft.AspNetCore.Server.Kestrel.Core.Tests;

public class WebTransportSessionTests : Http3TestBase
{
    [Fact]
    public async Task WebTransportSession_CanOpenNewStream()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var session = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs);

        var stream = await session.OpenUnidirectionalStreamAsync(CancellationToken.None);

        //verify that we opened an output stream
        Assert.NotNull(stream);
        var streamDirectionFeature = stream.Features.GetRequiredFeature<IStreamDirectionFeature>();
        Assert.True(streamDirectionFeature.CanWrite);
        Assert.False(streamDirectionFeature.CanRead);

        // end the application
        exitTcs.SetResult();
    }

    [Fact]
    public async Task WebTransportSession_AcceptNewStreamsInOrderOfArrival()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true; // TODO add more sync code as now it is flaky

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs);

        // pretend that we received 2 new stream requests from a client
        session.AddStream(WebTransportTestUtilities.CreateStream(WebTransportStreamType.Bidirectional));
        session.AddStream(WebTransportTestUtilities.CreateStream(WebTransportStreamType.Input));

        var stream = await session.AcceptStreamAsync(CancellationToken.None);

        // verify that we accepted a bidirectional stream
        Assert.NotNull(stream);
        var streamDirectionFeature = stream.Features.GetRequiredFeature<IStreamDirectionFeature>();
        Assert.True(streamDirectionFeature.CanWrite);
        Assert.True(streamDirectionFeature.CanRead);

        var stream2 = await session.AcceptStreamAsync(CancellationToken.None);

        // verify that we accepted a unidirectional stream
        Assert.NotNull(stream2);
        var streamDirectionFeature2 = stream2.Features.GetRequiredFeature<IStreamDirectionFeature>();
        Assert.False(streamDirectionFeature2.CanWrite);
        Assert.True(streamDirectionFeature2.CanRead);

        exitTcs.SetResult();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WebTransportSession_Closed_RemovedFromConnection(bool abortSession)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs);

        Assert.Equal(1, Http3Api.Connection.WebTransportSessionCount);

        if (abortSession)
        {
            session.Abort(new(), System.Net.Http.Http3ErrorCode.InternalError);
        }
        else
        {
            session.OnClientConnectionClosed();
        }

        Assert.Equal(0, Http3Api.Connection.WebTransportSessionCount);

        exitTcs.SetResult();
    }

    [Fact]
    public async Task WebTransportSession_ConcurrentAbortAndConnectionClosed_DoesNotThrow()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var acceptedSession = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs);
        var connectStream = (Http3Stream)Http3Api.Connection._streams[acceptedSession.SessionId];

        try
        {
            // The two methods overlap only sometimes, so race them on many sessions.
            const int sessionCount = 20_000;
            var sessions = new WebTransportSession[sessionCount];
            for (var i = 0; i < sessionCount; i++)
            {
                sessions[i] = new WebTransportSession(Http3Api.Connection, connectStream);
            }

            using var barrier = new Barrier(participantCount: 2);
            var abortTask = Task.Factory.StartNew(
                () => CloseAll(session => session.Abort(new(), System.Net.Http.Http3ErrorCode.InternalError)),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            var connectionClosedTask = Task.Factory.StartNew(
                () => CloseAll(session => session.OnClientConnectionClosed()),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

            var exceptions = await Task.WhenAll(abortTask, connectionClosedTask).DefaultTimeout();

            Assert.Empty(exceptions.SelectMany(e => e));

            List<Exception> CloseAll(Action<WebTransportSession> close)
            {
                var exceptions = new List<Exception>();
                foreach (var session in sessions)
                {
                    barrier.SignalAndWait();
                    try
                    {
                        close(session);
                    }
                    catch (Exception ex)
                    {
                        exceptions.Add(ex);
                    }
                }
                return exceptions;
            }
        }
        finally
        {
            exitTcs.SetResult();
        }
    }

    [Fact]
    public async Task WebTransportSession_LateAssociatedStreamDoesNotAbortConnection()
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs, _echoApplication);
        var request = await Http3Api.CreateRequestStream(new[]
        {
            new KeyValuePair<string, string>(InternalHeaderNames.Method, "POST"),
            new KeyValuePair<string, string>(InternalHeaderNames.Path, "/"),
            new KeyValuePair<string, string>(InternalHeaderNames.Scheme, "http"),
            new KeyValuePair<string, string>(InternalHeaderNames.Authority, "localhost:80"),
        });

        await request.OnStreamCreatedTask.DefaultTimeout();

        session.OnClientConnectionClosed();

        var lateStream = await WebTransportTestUtilities.CreateUnidirectionalStream(
            Http3Api,
            (long)Http3StreamType.WebTransportUnidirectional,
            session.SessionId);

        await Assert.ThrowsAsync<ConnectionAbortedException>(async () => await lateStream.ReceiveEndAsync());

        await request.SendDataAsync("Hello world"u8.ToArray(), endStream: true);
        await request.ExpectHeadersAsync();
        var responseData = await request.ExpectDataAsync();
        Assert.Equal("Hello world", Encoding.ASCII.GetString(responseData.Span));

        exitTcs.SetResult();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task WebTransportSession_ClosesProperly(int method)
    {
        Http3Api._serviceContext.ServerOptions.EnableWebTransportAndH3Datagrams = true;

        var exitTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var session = await WebTransportTestUtilities.GenerateSession(Http3Api, exitTcs);

        switch (method)
        {
            case 0: // manual abort
                session.Abort(new(), System.Net.Http.Http3ErrorCode.InternalError);
                break;
            case 1: // manual graceful close
                session.OnClientConnectionClosed();
                break;
            case 2: // automatic graceful close due to application and connection ending
                exitTcs.SetResult();
                break;
            case 3: // automatic abort due to host stream aborting
                Http3Api.Connection._streams[session.SessionId].Abort(new(), System.Net.Http.Http3ErrorCode.InternalError);
                break;
        }

        // check that all future method calls which are not related to closing throw
        Assert.Null(await session.AcceptStreamAsync(CancellationToken.None));
        Assert.Null(await session.OpenUnidirectionalStreamAsync(CancellationToken.None));

        // doublec check that no exceptions are thrown
        var _ = WebTransportTestUtilities.CreateStream(WebTransportStreamType.Bidirectional);

        exitTcs.TrySetResult();
    }
}
