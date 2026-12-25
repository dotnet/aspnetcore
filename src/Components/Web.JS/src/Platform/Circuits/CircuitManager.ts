// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { internalFunctions as navigationManagerFunctions } from '../../Services/NavigationManager';
import { toLogicalRootCommentElement, LogicalElement, toLogicalElement } from '../../Rendering/LogicalElements';
import { ServerComponentDescriptor, descriptorToMarker } from '../../Services/ComponentDescriptorDiscovery';
import { HttpTransportType, HubConnection, HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { getAndRemovePendingRootComponentContainer } from '../../Rendering/JSRootComponents';
import { RootComponentManager } from '../../Services/RootComponentManager';
import { CircuitStartOptions } from './CircuitStartOptions';
import { attachRootComponentToLogicalElement } from '../../Rendering/Renderer';
import { WebRendererId } from '../../Rendering/WebRendererId';
import { JSEventRegistry } from '../../Services/JSEventRegistry';
import * as DotNet from '../../JSInterop/Microsoft.JSInterop';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import { ConsoleLogger } from '../Logging/Loggers';
import { RenderQueue } from './RenderQueue';
import { Blazor } from '../../GlobalExports';
import { showErrorNotification } from '../../BootErrors';
import { attachWebRendererInterop, detachWebRendererInterop, isRendererAttached } from '../../Rendering/WebRendererInteropMethods';
import { sendJSDataStream } from './CircuitStreamingInterop';

// Match SignalR's default server timeout while bounding the lifetime of a retired transport.
const retiredResumeTimeoutMs = 30_000;

export class CircuitManager implements DotNet.DotNetCallDispatcher {

  private readonly _componentManager: RootComponentManager<ServerComponentDescriptor>;

  private _applicationState: string;

  private readonly _options: CircuitStartOptions;

  private readonly _logger: ConsoleLogger;

  private readonly _eventRegistry: JSEventRegistry;

  private _renderQueue: RenderQueue;

  private readonly _dispatcher: DotNet.ICallDispatcher;

  private _connection?: HubConnection;

  private _interopMethodsForReconnection?: DotNet.DotNetObject;

  private _circuitId?: string;

  private _startPromise?: Promise<boolean>;

  private _reconnectPromise?: Promise<boolean>;

  private _renderingFailed = false;

  private _disposePromise?: Promise<void>;

  private _disposed = false;

  private _pausingState = new CircuitState<boolean>('pausing', false, false);

  private _resumingState = new CircuitState<boolean | 'retired'>('resuming', false, false);

  private _disconnectingState = new CircuitState<void>('disconnecting');

  private _persistedCircuitState?: { components: string, applicationState: string };

  private _isFirstRender = true;

  private _activeOperationCount = 0;

  private _connectionUp = false;

  private _activePauseDeferral?: AbortController;

  private _resumeAbortController?: AbortController;

  private _resumeInvocation?: { connection: HubConnection, result: Promise<string> };

  private _connectionGeneration = 0;

  public constructor(
    componentManager: RootComponentManager<ServerComponentDescriptor>,
    appState: string,
    options: CircuitStartOptions,
    logger: ConsoleLogger,
    eventRegistry: JSEventRegistry,
  ) {
    this._circuitId = undefined;
    this._applicationState = appState;
    this._componentManager = componentManager;
    this._options = options;
    this._logger = logger;
    this._eventRegistry = eventRegistry;
    this._renderQueue = new RenderQueue(this._logger);
    this._dispatcher = DotNet.attachDispatcher(this);
  }

  public start(): Promise<boolean> {
    if (this.isDisposedOrDisposing()) {
      throw new Error('Cannot start a disposed circuit.');
    }

    if (!this._startPromise) {
      this._startPromise = this.startCore();
    }

    return this._startPromise;
  }

  public updateRootComponents(operations: string, serverState: string): Promise<void> | undefined {
    if (this._isFirstRender) {
      this._isFirstRender = false;
      return this._connection?.send('UpdateRootComponents', operations, this._applicationState);
    } else {
      return this._connection?.send('UpdateRootComponents', operations, serverState);
    }
  }

  private async startCore(): Promise<boolean> {
    this._connection = await this.startConnection();

    if (this._connection.state !== HubConnectionState.Connected) {
      return false;
    }

    const componentsJson = JSON.stringify(this._componentManager.initialComponents.map(c => descriptorToMarker(c)));
    this._circuitId = await this._connection.invoke<string>(
      'StartCircuit',
      navigationManagerFunctions.getBaseURI(),
      navigationManagerFunctions.getLocationHref(),
      componentsJson,
      this._applicationState || ''
    );

    if (!this._circuitId) {
      return false;
    }

    for (const handler of this._options.circuitHandlers) {
      if (handler.onCircuitOpened) {
        handler.onCircuitOpened();
      }
    }

    return true;
  }

  private async startConnection(signal?: AbortSignal): Promise<HubConnection> {
    const hubProtocol = new MessagePackHubProtocol();
    (hubProtocol as unknown as { name: string }).name = 'blazorpack';

    const connectionBuilder = new HubConnectionBuilder()
      .withUrl('_blazor')
      .withHubProtocol(hubProtocol)
      .withAuthenticationRefresh();

    this._options.configureSignalR(connectionBuilder);

    const connection = connectionBuilder.build();
    const generation = ++this._connectionGeneration;
    const isCurrentConnection = () => generation === this._connectionGeneration && !signal?.aborted;
    const on = (methodName: string, handler: (...args: any[]) => any) => {
      connection.on(methodName, (...args: any[]) => {
        if (isCurrentConnection()) {
          return handler(...args);
        }
      });
    };

    on('JS.AttachComponent', (componentId, selector) => attachRootComponentToLogicalElement(WebRendererId.Server, this.resolveElement(selector), componentId, false));
    on('JS.BeginInvokeJS', (asyncHandle: number, ...rest: unknown[]) => {
      if (asyncHandle !== 0) {
        this.changeActivity(1);
      }
      (this._dispatcher.beginInvokeJSFromDotNet as (...a: unknown[]) => unknown)
        .call(this._dispatcher, asyncHandle, ...rest);
    });
    on('JS.EndInvokeDotNet', (asyncCallId: string, success: boolean, resultJsonOrExceptionMessage: string) => {
      if (asyncCallId) {
        this.changeActivity(-1);
      }
      this._dispatcher.endInvokeDotNetFromJS(asyncCallId, success, resultJsonOrExceptionMessage);
    });
    on('JS.ReceiveByteArray', this._dispatcher.receiveByteArray.bind(this._dispatcher));

    on('JS.SavePersistedState', (circuitId: string, components: string, applicationState: string) => {
      if (!this._circuitId) {
        throw new Error('Circuit host not initialized.');
      }
      if (circuitId !== this._circuitId) {
        throw new Error(`Received persisted state for circuit ID '${circuitId}', but the current circuit ID is '${this._circuitId}'.`);
      }
      this._persistedCircuitState = { components, applicationState };
      return true;
    });

    on('JS.BeginTransmitStream', (streamId: number) => {
      const readableStream = new ReadableStream({
        start: (controller) => {
          this.changeActivity(1);
          connection.stream('SendDotNetStreamToJS', streamId).subscribe({
            next: (chunk: Uint8Array) => controller.enqueue(chunk),
            complete: () => {
              controller.close();
              this.changeActivity(-1);
            },
            error: (err) => {
              controller.error(err);
              this.changeActivity(-1);
            },
          });
        },
      });

      this._dispatcher.supplyDotNetStream(streamId, readableStream);
    });

    on('JS.RenderBatch', async (batchId: number, batchData: Uint8Array) => {
      this._logger.log(LogLevel.Debug, `Received render batch with id ${batchId} and ${batchData.byteLength} bytes.`);
      await this._renderQueue.processBatch(batchId, batchData, connection);
      if (isCurrentConnection()) {
        this._componentManager.onAfterRenderBatch?.(WebRendererId.Server);
      }
    });

    on('JS.EndUpdateRootComponents', (batchId: number) => {
      this._componentManager.onAfterUpdateRootComponents?.(batchId);
    });

    on('JS.RequestPause', async () => {
      try {
        await this.handleServerInitiatedPause();
      } catch (error) {
        this._logger.log(LogLevel.Error, `Failed to handle server-initiated pause: ${error}`);
      }
    });
    on('JS.EndLocationChanging', Blazor._internal.navigationManager.endLocationChanging);
    connection.onclose(error => {
      if (!isCurrentConnection()) {
        return;
      }

      if (isRendererAttached(WebRendererId.Server)) {
        this._interopMethodsForReconnection = detachWebRendererInterop(WebRendererId.Server);
      }

      this.handleConnectionDown();
      this.abortPauseDeferrals('connection closed');

      const pausingWasInProgress = this._pausingState.isInprogress();
      if (!pausingWasInProgress) {
        // Mark the state as 'paused' since the connection got closed without us starting the pause process.
        this._pausingState.transitionTo(true);
      }

      if (!this._disposed && !this.isDisposedOrDisposing() && !this._renderingFailed && !pausingWasInProgress) {
        this._options.reconnectionHandler!.onConnectionDown(this._options.reconnectionOptions, error);
      }
    });
    on('JS.Error', error => {
      this._renderingFailed = true;
      this.unhandledError(error);
      showErrorNotification();
    });

    if (signal?.aborted) {
      return connection;
    }

    let abort: (() => void) | undefined;
    const aborted = signal && new Promise<void>(resolve => {
      abort = () => {
        // SignalR stop can wait for application token acquisition, so retirement must not await it.
        connection.stop().catch(error => this._logger.log(LogLevel.Debug, `Failed to stop the retired resume connection: ${error}`));
        resolve();
      };
      signal.addEventListener('abort', abort, { once: true });
    });

    try {
      const starting = connection.start();
      await (aborted ? Promise.race([starting, aborted]) : starting);
      if (!isCurrentConnection()) {
        return connection;
      }
      this.handleConnectionUp();
    } catch (ex: any) {
      if (!isCurrentConnection()) {
        return connection;
      }
      this.unhandledError(ex as Error);

      if (this._circuitId || ex.errorType === 'FailedToNegotiateWithServerError') {
        // An existing circuit can retry any connection-start failure, including when negotiation is skipped.
        // Throw this exception so it can be handled at the reconnection layer, and don't show the
        // error notification.
        throw ex;
      } else {
        showErrorNotification();
      }

      if (ex.innerErrors) {
        if (ex.innerErrors.some(e => e.errorType === 'UnsupportedTransportError' && e.transport === HttpTransportType.WebSockets)) {
          this._logger.log(LogLevel.Error, 'Unable to connect, please ensure you are using an updated browser that supports WebSockets.');
        } else if (ex.innerErrors.some(e => e.errorType === 'FailedToStartTransportError' && e.transport === HttpTransportType.WebSockets)) {
          this._logger.log(LogLevel.Error, 'Unable to connect, please ensure WebSockets are available. A VPN or proxy may be blocking the connection.');
        } else if (ex.innerErrors.some(e => e.errorType === 'DisabledTransportError' && e.transport === HttpTransportType.LongPolling)) {
          this._logger.log(LogLevel.Error, 'Unable to initiate a SignalR connection to the server. This might be because the server is not configured to support WebSockets. For additional details, visit https://aka.ms/blazor-server-websockets-error.');
        }
      }
    } finally {
      if (abort) {
        signal!.removeEventListener('abort', abort);
      }
    }

    // Check if the connection is established using the long polling transport,
    // using the `features.inherentKeepAlive` property only present with long polling.
    if ((connection as any).connection?.features?.inherentKeepAlive) {
      this._logger.log(LogLevel.Warning, 'Failed to connect via WebSockets, using the Long Polling fallback transport. This may be due to a VPN or proxy blocking the connection. To troubleshoot this, visit https://aka.ms/blazor-server-using-fallback-long-polling.');
    }

    return connection;
  }

  public async disconnect(): Promise<void> {
    if (!this._circuitId) {
      throw new Error('Circuit host not initialized.');
    }

    if (this._disconnectingState.isInprogress()) {
      this._logger.log(LogLevel.Trace, 'Waiting for the circuit to finish disconnecting...');
      return this._disconnectingState.currentProgress();
    }

    try {
      this._disconnectingState.reset();
      const disconnectingPromise = this._disconnectingState.currentProgress();

      this._logger.log(LogLevel.Trace, 'Disconnecting the circuit...');

      await this._connection!.stop();

      this._disconnectingState.complete();
      return disconnectingPromise;
    } catch (error) {
      this._logger.log(LogLevel.Error, `Failed to disconnect the circuit: ${error}`);
      this._disconnectingState.fail(error);
      throw error;
    }
  }

  public async reconnect(): Promise<boolean> {
    if (this.isDisposedOrDisposing()) {
      return false;
    }

    if (!this._circuitId) {
      throw new Error('Circuit host not initialized.');
    }

    if (this._reconnectPromise) {
      return this._reconnectPromise;
    }

    if (this._resumingState.isInprogress()) {
      return (await this._resumingState.currentProgress()) === true;
    }

    if (this._connection!.state === HubConnectionState.Connected) {
      return true;
    }

    this._reconnectPromise = this.reconnectCore();
    try {
      return await this._reconnectPromise;
    } finally {
      this._reconnectPromise = undefined;
    }
  }

  private async reconnectCore(): Promise<boolean> {
    const connection = await this.startConnection();
    if (this.isDisposedOrDisposing()) {
      connection.stop().catch(error => this._logger.log(LogLevel.Debug, `Failed to stop the retired reconnect connection: ${error}`));
      return false;
    }
    this._connection = connection;

    if (this._interopMethodsForReconnection) {
      attachWebRendererInterop(WebRendererId.Server, this._interopMethodsForReconnection);
      this._interopMethodsForReconnection = undefined;
    }

    const connected = await connection.invoke<boolean>('ConnectCircuit', this._circuitId);
    if (this.isDisposedOrDisposing()) {
      return false;
    }
    if (!connected) {
      if (isRendererAttached(WebRendererId.Server)) {
        this._interopMethodsForReconnection = detachWebRendererInterop(WebRendererId.Server);
      }
      return false;
    }

    this._options.reconnectionHandler!.onConnectionUp();

    return true;
  }

  private abortPauseDeferrals(reason?: string): void {
    this._activePauseDeferral?.abort(reason);
    this._activePauseDeferral = undefined;
  }

  // Client-initiated pause: runs the registered pause deferrals, then pauses unless the wait was aborted.
  public async pauseCircuit(externalSignal?: AbortSignal): Promise<boolean> {
    if (this.isDisposedOrDisposing()) {
      return false;
    }

    await this.runPauseDeferrals(externalSignal);
    if (externalSignal?.aborted) {
      return false;
    }
    if (!(await this.pause())) {
      this._logger.log(LogLevel.Information, 'Pause attempt to the circuit was rejected by the server. This may indicate that the associated state is no longer available on the server.');
      return false;
    }
    return true;
  }

  private async runPauseDeferrals(externalSignal?: AbortSignal): Promise<void> {
    const handlers = this._options.circuitHandlers.filter(h => h.onCircuitPausing);
    if (handlers.length === 0) {
      return;
    }
    let signal: AbortSignal;
    if (externalSignal) {
      signal = externalSignal;
    } else {
      this._activePauseDeferral?.abort('superseded by new pause request');
      const controller = new AbortController();
      this._activePauseDeferral = controller;
      signal = controller.signal;
    }
    try {
      await Promise.all(handlers.map(h => h.onCircuitPausing!(signal)));
    } finally {
      if (!externalSignal && this._activePauseDeferral?.signal === signal) {
        this._activePauseDeferral = undefined;
      }
    }
  }

  private async handleServerInitiatedPause(): Promise<void> {
    if (this.isDisposedOrDisposing()) {
      return;
    }

    // Runs the registered pause deferrals, then pauses.
    await this.runPauseDeferrals();
    await this.pause(true);
  }

  public async pause(remote?: boolean): Promise<boolean> {
    if (this.isDisposedOrDisposing()) {
      return false;
    }

    if (!this._circuitId) {
      this._logger.log(LogLevel.Error, 'Circuit host not initialized.');
      return false;
    }

    if (this._connection!.state !== HubConnectionState.Connected) {
      this._logger.log(LogLevel.Trace, 'Pause can only be triggered on connected circuits.');
      return false;
    }

    if (this._resumingState.isInprogress()) {
      this._logger.log(LogLevel.Trace, 'Circuit is currently resuming...');
      return false;
    }

    if (this._pausingState.isInprogress()) {
      this._logger.log(LogLevel.Trace, 'Waiting for the circuit to finish pausing...');
      return this._pausingState.currentProgress();
    }

    if (this._pausingState.lastValue() === true) {
      // If the circuit is already paused, we don't need to do anything.
      this._logger.log(LogLevel.Trace, 'Circuit is already paused.');
      return true;
    }

    this._pausingState.reset();
    const pausingPromise = this._pausingState.currentProgress();

    try {
      this._logger.log(LogLevel.Trace, 'Pausing the circuit...');

      // Notify the reconnection handler that we are pausing the circuit.
      // This is used to trigger the UI display.
      this._options.reconnectionHandler?.onConnectionDown(this._options.reconnectionOptions, undefined, true, remote);

      // Indicate to the server that we want to pause the circuit.
      // The server will initiate the pause on the circuit associated with the current connection.
      const paused = await this._connection!.invoke<boolean>('PauseCircuit')!;
      this._pausingState.complete(paused);
    } catch (error) {
      this._logger.log(LogLevel.Error, `Failed to pause the circuit: ${error}`);
      this._pausingState.fail(error);
    }

    await this.disconnect();

    return pausingPromise;
  }

  public async resume(): Promise<boolean | 'retired'> {
    if (this.isDisposedOrDisposing()) {
      return 'retired';
    }

    if (!this._circuitId) {
      this._logger.log(LogLevel.Error, 'Circuit host not initialized.');
      throw new Error('Circuit host not initialized.');
    }

    if (this._disconnectingState.isInprogress()) {
      // The handler might run before the `onclose` handler gets a chance to run.
      this._logger.log(LogLevel.Trace, 'Circuit is disconnecting, cannot resume.');
      await this._disconnectingState.currentProgress();
      if (this.isDisposedOrDisposing()) {
        return 'retired';
      }
    }

    if (this._reconnectPromise) {
      const reconnected = await this._reconnectPromise;
      if (this.isDisposedOrDisposing()) {
        return 'retired';
      }
      if (reconnected) {
        return true;
      }
    }

    if (this._pausingState.isInprogress()) {
      this._logger.log(LogLevel.Trace, 'Waiting for the circuit to finish pausing...');
      return false;
    }

    if (!this._pausingState.lastValue()) {
      // If the circuit is not paused, we cannot resume it.
      this._logger.log(LogLevel.Trace, 'Circuit is not paused.');
      return false;
    }

    if (this._resumingState.isInprogress()) {
      // If we are already resuming, wait for the current resume operation to complete.
      this._logger.log(LogLevel.Trace, 'Waiting for the circuit to finish resuming...');
      return this._resumingState.currentProgress();
    }

    this._resumingState.reset();
    const resumingPromise = this._resumingState.currentProgress();
    const controller = new AbortController();
    this._resumeAbortController = controller;
    const aborted = new Promise<undefined>(resolve => controller.signal.addEventListener('abort', () => resolve(undefined), { once: true }));

    try {
      if (this._connection!.state !== HubConnectionState.Connected) {
        this._logger.log(LogLevel.Trace, 'Reestablishing SignalR connection...');
        const connection = await this.startConnection(controller.signal);
        if (!controller.signal.aborted) {
          this._connection = connection;
        }
      }

      if (this.isDisposedOrDisposing()) {
        this._resumingState.complete('retired');
        return resumingPromise;
      }

      // When we get here we know the circuit is gone for good.
      // Signal that we are about to start a new circuit so that
      // any existing handlers can perform the necessary cleanup.
      for (const handler of this._options.circuitHandlers) {
        if (handler.onCircuitClosed) {
          handler.onCircuitClosed();
          if (this.isDisposedOrDisposing()) {
            this._resumingState.complete('retired');
            return resumingPromise;
          }
        }
      }

      const persistedCircuitState = this._persistedCircuitState;
      this._persistedCircuitState = undefined;

      const connection = this._connection!;
      const resuming = connection.invoke<string>(
        'ResumeCircuit',
        this._circuitId,
        navigationManagerFunctions.getBaseURI(),
        navigationManagerFunctions.getLocationHref(),
        persistedCircuitState?.components ?? '[]',
        persistedCircuitState?.applicationState ?? '',
      );
      this._resumeInvocation = { connection, result: resuming };
      const newCircuitId = await Promise.race([resuming, aborted]);
      if (controller.signal.aborted) {
        this._resumingState.complete('retired');
        return resumingPromise;
      }
      this._resumeInvocation = undefined;
      if (!newCircuitId) {
        this._resumingState.complete(false);
        return resumingPromise;
      }

      this._circuitId = newCircuitId;
      if (this.isDisposedOrDisposing()) {
        this._resumingState.complete('retired');
        return resumingPromise;
      }

      this._pausingState.transitionTo(false);
      this._renderQueue = new RenderQueue(this._logger);
      for (const handler of this._options.circuitHandlers) {
        if (handler.onCircuitOpened) {
          handler.onCircuitOpened();
          if (this.isDisposedOrDisposing()) {
            this._resumingState.complete('retired');
            return resumingPromise;
          }
        }
      }

      this._options.reconnectionHandler!.onConnectionUp();
      if (this.isDisposedOrDisposing()) {
        this._resumingState.complete('retired');
        return resumingPromise;
      }
      this._componentManager.onComponentReload?.(WebRendererId.Server);
      this._resumingState.complete(this.isDisposedOrDisposing() ? 'retired' : true);
      return resumingPromise;
    } catch (error) {
      if (controller.signal.aborted) {
        this._resumingState.complete('retired');
        return resumingPromise;
      }
      this._logger.log(LogLevel.Error, `Failed to resume the circuit: ${error}`);
      this._resumingState.fail(error);
      return resumingPromise;
    } finally {
      this._resumeInvocation = undefined;
      this._resumeAbortController = undefined;
    }
  }

  // Implements DotNet.DotNetCallDispatcher
  public beginInvokeDotNetFromJS(callId: number, assemblyName: string | null, methodIdentifier: string, dotNetObjectId: number | null, argsJson: string): void {
    this.throwIfDispatchingWhenDisposed();
    if (callId !== 0) {
      this.changeActivity(1);
    }
    this._connection!.send('BeginInvokeDotNetFromJS', callId ? callId.toString() : null, assemblyName, methodIdentifier, dotNetObjectId || 0, argsJson);
  }

  // Implements DotNet.DotNetCallDispatcher
  public endInvokeJSFromDotNet(asyncHandle: number, succeeded: boolean, argsJson: any): void {
    if (this._disposed) {
      return;
    }
    if (asyncHandle !== 0) {
      this.changeActivity(-1);
    }
    this._connection!.send('EndInvokeJSFromDotNet', asyncHandle, succeeded, argsJson);
  }

  // Implements DotNet.DotNetCallDispatcher
  public sendByteArray(id: number, data: Uint8Array): void {
    this.throwIfDispatchingWhenDisposed();
    this._connection!.send('ReceiveByteArray', id, data);
  }

  private throwIfDispatchingWhenDisposed() {
    if (this._disposed) {
      throw new Error('The circuit associated with this dispatcher is no longer available.');
    }
  }

  public sendLocationChanged(uri: string, state: string | undefined, intercepted: boolean): Promise<void> {
    return this._connection!.send('OnLocationChanged', uri, state, intercepted);
  }

  public sendLocationChanging(callId: number, uri: string, state: string | undefined, intercepted: boolean): Promise<void> {
    return this._connection!.send('OnLocationChanging', callId, uri, state, intercepted);
  }

  public sendJsDataStream(data: ArrayBufferView | Blob, streamId: number, chunkSize: number) {
    this.changeActivity(1);
    return sendJSDataStream(this._connection!, data, streamId, chunkSize, () => this.changeActivity(-1));
  }

  public resolveElement(sequenceOrIdentifier: string): LogicalElement {
    // It may be a root component added by JS
    const jsAddedComponentContainer = getAndRemovePendingRootComponentContainer(sequenceOrIdentifier);
    if (jsAddedComponentContainer) {
      return toLogicalElement(jsAddedComponentContainer, true);
    }

    // ... or it may be a root component added by .NET
    const parsedSequence = Number.parseInt(sequenceOrIdentifier);
    if (!Number.isNaN(parsedSequence)) {
      const descriptor = this._componentManager.resolveRootComponent(parsedSequence);
      return toLogicalRootCommentElement(descriptor);
    }

    throw new Error(`Invalid sequence number or identifier '${sequenceOrIdentifier}'.`);
  }

  public getRootComponentManager(): RootComponentManager<ServerComponentDescriptor> {
    return this._componentManager;
  }

  public getEventRegistry(): JSEventRegistry {
    return this._eventRegistry;
  }

  private unhandledError(err: Error): void {
    this._logger.log(LogLevel.Error, err);

    // Disconnect on errors.
    // Trying to call methods on the connection after its been closed will throw.
    this.disconnect();
  }

  private getDisconnectFormData(circuitId = this._circuitId!): FormData {
    const data = new FormData();
    data.append('circuitId', circuitId);
    return data;
  }

  private sendDisconnectRequest(circuitId: string): void {
    const formData = this.getDisconnectFormData(circuitId);
    fetch('_blazor/disconnect', {
      method: 'POST',
      body: formData,
    }).catch(error => this._logger.log(LogLevel.Debug, `Failed to disconnect the retired circuit: ${error}`));
  }

  public didRenderingFail(): boolean {
    return this._renderingFailed;
  }

  private changeActivity(delta: number): void {
    const wasActive = this._activeOperationCount > 0;
    this._activeOperationCount += delta;
    const isActive = this._activeOperationCount > 0;
    if (this._connectionUp && wasActive !== isActive) {
      this.dispatchActivity(isActive);
    }
  }

  private handleConnectionUp(): void {
    this._activeOperationCount = 0;
    this._connectionUp = true;
  }

  private handleConnectionDown(): void {
    const wasBusy = this._connectionUp && this._activeOperationCount > 0;
    this._connectionUp = false;
    if (wasBusy) {
      this.dispatchActivity(false);
    }
  }

  private dispatchActivity(busy: boolean): void {
    this._eventRegistry.dispatchEvent('circuitactivitychanged', { busy });
  }

  public isDisposedOrDisposing(): boolean {
    return this._disposePromise !== undefined;
  }

  public sendDisconnectBeacon() {
    if (this._disposed) {
      return;
    }

    const data = this.getDisconnectFormData();
    this._disposed = navigator.sendBeacon('_blazor/disconnect', data);
  }

  public dispose(): Promise<void> {
    if (!this._disposePromise) {
      const { promise, resolve, reject } = Promise.withResolvers<void>();
      this._disposePromise = promise;
      this.disposeCore().then(resolve, reject);
    }

    return this._disposePromise;
  }

  private async disposeCore(): Promise<void> {
    const resumeInvocation = this._resumeInvocation;
    this._resumeAbortController?.abort();

    // Retire automatic pause before awaiting startup, which can overlap a replacement circuit.
    Blazor._internal.circuitEvents?.dispatchEvent(new Event('disposed'));

    if (!this._startPromise) {
      // The circuit hasn't started, so there isn't anything to dispose.
      this._disposed = true;
      return;
    }

    // The circuit has started. Wait until it's fully initialized before
    // we start stop the connection.
    await this._startPromise;

    // Release renderer ownership before replacement startup, not in the transport's late close callback.
    this._connectionGeneration++;
    if (isRendererAttached(WebRendererId.Server)) {
      detachWebRendererInterop(WebRendererId.Server);
    }
    this._interopMethodsForReconnection = undefined;
    try {
      this.handleConnectionDown();
    } catch (error) {
      this._logger.log(LogLevel.Error, `Failed to notify circuit activity listeners during retirement: ${error}`);
    }
    this.abortPauseDeferrals('circuit disposed');

    this._disposed = true;
    if (resumeInvocation && resumeInvocation.connection === this._connection) {
      // Allow a late resume response to identify the server circuit without blocking replacement startup.
      let stopped = false;
      const stop = () => {
        if (!stopped) {
          stopped = true;
          resumeInvocation.connection.stop().catch(error => this._logger.log(LogLevel.Debug, `Failed to stop the retired circuit connection: ${error}`));
        }
      };
      const timeout = setTimeout(() => {
        this._logger.log(LogLevel.Debug, 'Timed out waiting for the retired resume to complete.');
        stop();
      }, retiredResumeTimeoutMs);
      resumeInvocation.result.then(circuitId => {
        clearTimeout(timeout);
        if (circuitId) {
          this.sendDisconnectRequest(circuitId);
        }
        stop();
      }, error => {
        clearTimeout(timeout);
        this._logger.log(LogLevel.Debug, `Failed to complete the retired resume: ${error}`);
        stop();
      });
    } else {
      this._connection?.stop().catch(error => this._logger.log(LogLevel.Debug, `Failed to stop the retired circuit connection: ${error}`));
    }

    // Dispose the circuit on the server immediately. Closing the SignalR connection alone
    // without sending the disconnect message will result in the circuit being kept
    // alive on the server longer than it needs to be.
    this.sendDisconnectRequest(this._circuitId!);

    for (const handler of this._options.circuitHandlers) {
      if (handler.onCircuitClosed) {
        handler.onCircuitClosed();
      }
    }
  }
}

class CircuitState<T> {

  public constructor(
    private _stateName: string,
    _initialValue?: T,
    private _resetValue?: T
  ) {
    this._lastValue = _initialValue;
  }

  private _promise?: Promise<T>;

  private _resolve?: (value: T | PromiseLike<T>) => void;

  private _reject?: (reason: any) => void;

  private _lastValue?: T;

  public reset(): void {
    if (this._promise) {
      throw new Error(`Circuit state ${this._stateName} is already in progress`);
    }

    const { promise, resolve, reject } = Promise.withResolvers<T>();
    this._promise = promise;
    this._resolve = resolve;
    this._reject = reject;
    this._lastValue = this._resetValue;
  }

  public complete(value: T): void {
    if (!this._resolve) {
      throw new Error(`Circuit state ${this._stateName} not initialized`);
    }

    const resolve = this._resolve;
    this._lastValue = value;

    this._promise = undefined;
    this._resolve = undefined;
    this._reject = undefined;

    resolve(value);
  }

  public fail(reason: any): void {
    if (!this._reject) {
      throw new Error(`Circuit state ${this._stateName} not initialized`);
    }

    const reject = this._reject;

    this._promise = undefined;
    this._resolve = undefined;
    this._reject = undefined;

    reject(reason);
  }

  public isInprogress(): boolean {
    return !!this._promise;
  }

  public currentProgress(): Promise<T> {
    if (!this.isInprogress()) {
      throw new Error(`Circuit state ${this._stateName} is not in progress`);
    }

    return this._promise!;
  }

  public transitionTo(newState: T): void {
    if (this._promise) {
      throw new Error(`Circuit state ${this._stateName} is in progress`);
    }

    this._lastValue = newState;
  }

  public lastValue() {
    return this._lastValue;
  }
}
