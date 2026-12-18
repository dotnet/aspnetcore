// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, describe, expect, jest, test } from '@jest/globals';
import { HubConnection } from '@microsoft/signalr';
import {
  cancelJSDataStreams,
  resumeJSDataStream,
  sendJSDataStream,
} from '../../../src/Platform/Circuits/CircuitStreamingInterop';

describe('CircuitStreamingInterop', () => {
  afterEach(() => {
    cancelJSDataStreams();
    jest.restoreAllMocks();
    jest.useRealTimers();
  });

  test('waits for resume instead of retrying a paused batch on a timer', async () => {
    jest.useFakeTimers();
    const invoke = jest.fn<HubConnection['invoke']>()
      .mockResolvedValueOnce(1)
      .mockResolvedValueOnce(2)
      .mockResolvedValueOnce(1);
    const onComplete = jest.fn();
    const connection = { invoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;

    sendJSDataStream(connection, new Uint8Array([1, 2]), 7, 1, onComplete);
    await jest.advanceTimersByTimeAsync(0);
    expect(invoke).toHaveBeenCalledTimes(2);

    await jest.advanceTimersByTimeAsync(10_000);
    expect(invoke).toHaveBeenCalledTimes(2);
    expect(onComplete).not.toHaveBeenCalled();

    resumeJSDataStream(7);
    await jest.advanceTimersByTimeAsync(0);

    expect(invoke.mock.calls.map(call => call.slice(1, 4))).toEqual([
      [
        7,
        0,
        new Uint8Array([1]),
      ],
      [
        7,
        1,
        new Uint8Array([2]),
      ],
      [
        7,
        1,
        new Uint8Array([2]),
      ],
    ]);
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  test('remembers a resume that arrives before the pause acknowledgement is processed', async () => {
    jest.useFakeTimers();
    let invocationCount = 0;
    const invoke = jest.fn(() => {
      resumeJSDataStream(7);
      return Promise.resolve(invocationCount++ === 0 ? 2 : 1);
    });
    const onComplete = jest.fn();
    const connection = { invoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;

    sendJSDataStream(connection, new Uint8Array([1]), 7, 1, onComplete);
    await jest.advanceTimersByTimeAsync(0);

    expect(invoke).toHaveBeenCalledTimes(2);
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  test('consumes each resume signal for only one pause', async () => {
    jest.useFakeTimers();
    const invoke = jest.fn<HubConnection['invoke']>()
      .mockResolvedValueOnce(2)
      .mockResolvedValueOnce(2)
      .mockResolvedValueOnce(1);
    const onComplete = jest.fn();
    const connection = { invoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;

    sendJSDataStream(connection, new Uint8Array([1]), 7, 1, onComplete);
    await jest.advanceTimersByTimeAsync(0);
    expect(invoke).toHaveBeenCalledTimes(1);

    resumeJSDataStream(7);
    await jest.advanceTimersByTimeAsync(0);
    expect(invoke).toHaveBeenCalledTimes(2);
    expect(onComplete).not.toHaveBeenCalled();

    resumeJSDataStream(7);
    await jest.advanceTimersByTimeAsync(0);
    expect(invoke).toHaveBeenCalledTimes(3);
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  test('stops a paused stream when the circuit is cancelled', async () => {
    jest.useFakeTimers();
    const invoke = jest.fn<HubConnection['invoke']>().mockResolvedValue(2);
    const onComplete = jest.fn();
    const connection = { invoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;

    sendJSDataStream(connection, new Uint8Array([1]), 7, 1, onComplete);
    await jest.advanceTimersByTimeAsync(0);
    expect(invoke).toHaveBeenCalledTimes(1);

    cancelJSDataStreams();
    await jest.advanceTimersByTimeAsync(0);

    expect(invoke).toHaveBeenCalledTimes(1);
    expect(onComplete).toHaveBeenCalledTimes(1);
  });

  test('an old stream completion cannot cancel a reconnected stream with the same id', async () => {
    jest.useFakeTimers();
    const oldInvoke = jest.fn<HubConnection['invoke']>().mockResolvedValue(2);
    const oldConnection = { invoke: oldInvoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;

    sendJSDataStream(oldConnection, new Uint8Array([1]), 7, 1);
    await jest.advanceTimersByTimeAsync(0);
    cancelJSDataStreams();

    const newInvoke = jest.fn<HubConnection['invoke']>()
      .mockResolvedValueOnce(2)
      .mockResolvedValueOnce(1);
    const newConnection = { invoke: newInvoke, send: jest.fn<HubConnection['send']>() } as unknown as HubConnection;
    sendJSDataStream(newConnection, new Uint8Array([1]), 7, 1);
    await jest.advanceTimersByTimeAsync(0);

    resumeJSDataStream(7);
    await jest.advanceTimersByTimeAsync(0);

    expect(newInvoke).toHaveBeenCalledTimes(2);
  });
});
