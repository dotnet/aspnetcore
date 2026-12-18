// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Text.Json;
using AGUI.Abstractions;
using Microsoft.AspNetCore.Components.Testing;
using Microsoft.Extensions.AI;

namespace DojoClient.E2E.Tests.ServiceOverrides;

// Replaces the model client inside AGUIDojoApi. The rest of the stack — the AG-UI request
// serialization, the SSE response, AGUIChatClient in DojoClient, and Components.AI — is the
// real one, which is what these tests exist to cover.
//
// Between checkpoints the client waits for the test to release a server lock, so a test can
// assert the partially streamed UI before letting the response finish. DojoClient's calls carry
// the test, so the lock belongs to the test that typed the message.
internal sealed class RecordedChatClient : IChatClient
{
    private const string PredictiveStateMediaType =
        "application/vnd.aspnetcore.ai.predictive-state+json";
    private readonly RecordedScript _script;
    private readonly TestSessionContext _test;

    public RecordedChatClient(RecordedScript script, TestSessionContext test)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(test);
        _script = script;
        _test = test;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        var messageList = messages.ToList();
        var lastUserMessage =
            messageList.LastOrDefault(message => message.Role == ChatRole.User)?.Text ?? "";
        var call = _script.GetCall(lastUserMessage, messageList.Count);
        AssertRequest(call, messageList, options);
        var messageId = Guid.NewGuid().ToString("N");

        for (var frameIndex = 0; frameIndex < call.Frames.Count; frameIndex++)
        {
            var frame = call.Frames[frameIndex];
            if (frame.State is { } state)
            {
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    MessageId = messageId,
                    Contents =
                    [
                        new DataContent(
                            JsonSerializer.SerializeToUtf8Bytes(state),
                            PredictiveStateMediaType),
                    ],
                };
            }

            if (frame.FunctionCall is not null)
            {
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    MessageId = messageId,
                    Contents =
                    [
                        new FunctionCallContent(
                            frame.FunctionCall.CallId,
                            frame.FunctionCall.Name,
                            frame.FunctionCall.Arguments)
                    ],
                    FinishReason = ChatFinishReason.ToolCalls,
                };
            }

            foreach (var chunk in frame.Chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    MessageId = messageId,
                    Contents = [new TextContent(chunk)],
                };
            }

            if (frameIndex < call.Frames.Count - 1)
            {
                await _test.WaitForLockAsync(GetLockName(lastUserMessage, frame.Name), cancellationToken);
            }
        }
    }

    // The name of the lock that holds the response to a message at a checkpoint. A released lock stays released for the
    // rest of the test, so each message and checkpoint has its own.
    internal static string GetLockName(string lastUserMessage, string frameName)
        => $"{lastUserMessage}:{frameName}";

    private void AssertRequest(
        RecordedCall call,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions? options)
    {
        if (call.ToolNames is not null)
        {
            var actualToolNames = options?.Tools?
                .OfType<AIFunctionDeclaration>()
                .Select(tool => tool.Name)
                .ToList() ?? [];
            if (!actualToolNames.SequenceEqual(call.ToolNames))
            {
                throw new InvalidOperationException(
                    $"Expected tools [{string.Join(", ", call.ToolNames)}], " +
                    $"received [{string.Join(", ", actualToolNames)}].");
            }
        }

        if (call.ToolResultCallIds is not null)
        {
            var actualCallIds = messages
                .Where(message => message.Role == ChatRole.Tool)
                .SelectMany(message => message.Contents)
                .OfType<FunctionResultContent>()
                .Select(result => result.CallId)
                .ToList();
            if (!actualCallIds.SequenceEqual(call.ToolResultCallIds))
            {
                throw new InvalidOperationException(
                    $"Expected tool results [{string.Join(", ", call.ToolResultCallIds)}], " +
                    $"received [{string.Join(", ", actualCallIds)}].");
            }

            if (call.ToolResults is not null)
            {
                var actualResults = messages
                    .Where(message => message.Role == ChatRole.Tool)
                    .SelectMany(message => message.Contents)
                    .OfType<FunctionResultContent>()
                    .Select(result => new RecordedToolResult
                    {
                        CallId = result.CallId,
                        Result = result.Result?.ToString() ?? "",
                    })
                    .ToList();
                if (!actualResults.Select(result => (result.CallId, result.Result))
                    .SequenceEqual(call.ToolResults.Select(result => (result.CallId, result.Result))))
                {
                    throw new InvalidOperationException(
                        $"Expected tool results " +
                        $"[{string.Join(", ", call.ToolResults.Select(result => $"{result.CallId}: {result.Result}"))}], " +
                        $"received [{string.Join(", ", actualResults.Select(result => $"{result.CallId}: {result.Result}"))}].");
                }
            }
        }

        if (call.State is { } || call.RequireStableThread)
        {
            var input = options?.AdditionalProperties?.Values
                .OfType<RunAgentInput>()
                .SingleOrDefault()
                ?? throw new InvalidOperationException("Expected an AG-UI RunAgentInput.");

            if (call.State is { } expectedState &&
                (input.State is not { } actualState ||
                    !JsonElement.DeepEquals(expectedState, actualState)))
            {
                throw new InvalidOperationException(
                    $"Expected state {expectedState.GetRawText()}, received " +
                    $"{input.State?.GetRawText() ?? "<null>"}.");
            }

            if (call.RequireStableThread)
            {
                _script.AssertStableThread(input.ThreadId);
            }
        }
    }

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
        => GetStreamingResponseAsync(messages, options, cancellationToken)
            .ToChatResponseAsync(cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceType == typeof(IChatClient) ? this : null;

    public void Dispose()
    {
    }
}
