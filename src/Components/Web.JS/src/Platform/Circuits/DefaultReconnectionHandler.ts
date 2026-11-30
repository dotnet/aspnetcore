// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { ReconnectionHandler, ReconnectionOptions } from './CircuitStartOptions';
import { ReconnectDisplay, ReconnectDisplayUpdateOptions } from './ReconnectDisplay';
import { DefaultReconnectDisplay } from './DefaultReconnectDisplay';
import { UserSpecifiedDisplay } from './UserSpecifiedDisplay';
import { Logger, LogLevel } from '../Logging/Logger';
import { Blazor } from '../../GlobalExports';

export class DefaultReconnectionHandler implements ReconnectionHandler {
  private readonly _logger: Logger;

  private readonly _reconnectCallback: () => Promise<boolean>;

  private readonly _resumeCallback: () => Promise<boolean>;

  private _currentReconnectionProcess: ReconnectionProcess | null = null;

  private readonly _onCircuitDisposed = () => {
    try {
      this.clearReconnectionProcess();
    } catch (error) {
      this._currentReconnectionProcess = null;
      this._logger.log(LogLevel.Error, `Failed to clean up the paused circuit UI: ${error}`);
    }
  };

  private _reconnectionDisplay?: ReconnectDisplay;

  constructor(logger: Logger, overrideDisplay?: ReconnectDisplay, reconnectCallback?: () => Promise<boolean>, resumeCallback?: () => Promise<boolean>) {
    this._logger = logger;
    this._reconnectionDisplay = overrideDisplay;
    this._reconnectCallback = reconnectCallback || Blazor.reconnect!;
    this._resumeCallback = resumeCallback || Blazor.resumeCircuit!;
  }

  onConnectionDown(options: ReconnectionOptions, _error?: Error, isClientPause?: boolean, remotePause?: boolean): void {
    if (!this._reconnectionDisplay) {
      const modal = document.getElementById(options.dialogId);
      this._reconnectionDisplay = modal
        ? new UserSpecifiedDisplay(modal, document, options.maxRetries)
        : new DefaultReconnectDisplay(options.dialogId, document, this._logger);
    }

    if (!this._currentReconnectionProcess) {
      this._currentReconnectionProcess = new ReconnectionProcess(
        options,
        this._logger,
        this._reconnectCallback,
        this._resumeCallback,
        this._reconnectionDisplay,
        isClientPause,
        remotePause,
      );
    }
    // Retirement must clear the display without reporting a successful reconnection.
    Blazor._internal.circuitEvents?.addEventListener('disposed', this._onCircuitDisposed);
  }

  onConnectionUp(): void {
    this.clearReconnectionProcess();
  }

  private clearReconnectionProcess(): void {
    Blazor._internal.circuitEvents?.removeEventListener('disposed', this._onCircuitDisposed);
    if (this._currentReconnectionProcess) {
      this._currentReconnectionProcess.dispose();
      this._currentReconnectionProcess = null;
    }
  }
}

class ReconnectionProcess {
  static readonly MaximumFirstRetryInterval = 3000;

  readonly reconnectDisplay: ReconnectDisplay;

  isDisposed = false;

  constructor(
    options: ReconnectionOptions,
    private logger: Logger,
    private reconnectCallback: () => Promise<boolean>,
    private resumeCallback: () => Promise<boolean>,
    display: ReconnectDisplay,
    private isGracefulPause?: boolean,
    private isRemote: boolean = false,
  ) {
    this.reconnectDisplay = display;
    const displayOptions: ReconnectDisplayUpdateOptions = {
      type: isGracefulPause ? 'pause' : 'reconnect',
      remote: this.isRemote,
      currentAttempt: 0,
      secondsToNextAttempt: 0,
    };
    this.reconnectDisplay.show(displayOptions);
    if (!this.isGracefulPause) {
      this.attemptPeriodicReconnection(options);
    } else {
      this.reconnectDisplay.update({
        type: 'pause',
        remote: this.isRemote,
      });
    }
  }

  public dispose() {
    this.isDisposed = true;
    this.reconnectDisplay.hide();
  }

  async attemptPeriodicReconnection(options: ReconnectionOptions) {
    for (let i = 0; options.maxRetries === undefined || i < options.maxRetries; i++) {
      let retryInterval: number;
      if (typeof (options.retryIntervalMilliseconds) === 'function') {
        const computedRetryInterval = options.retryIntervalMilliseconds(i);
        if (computedRetryInterval === null || computedRetryInterval === undefined) {
          break;
        }
        retryInterval = computedRetryInterval;
      } else {
        retryInterval = i === 0 && options.retryIntervalMilliseconds > ReconnectionProcess.MaximumFirstRetryInterval
          ? ReconnectionProcess.MaximumFirstRetryInterval
          : options.retryIntervalMilliseconds;
      }

      await this.runTimer(retryInterval, /* intervalMs */ 1000, remainingMs => {
        this.reconnectDisplay.update({ type: 'reconnect', currentAttempt: i + 1, secondsToNextAttempt: Math.round(remainingMs / 1000) });
      });

      if (this.isDisposed) {
        return;
      }

      try {
        // reconnectCallback will asynchronously return:
        // - true to mean success
        // - false to mean we reached the server, but it rejected the connection (e.g., unknown circuit ID)
        // - exception to mean we didn't reach the server (this can be sync or async)
        const result = await this.reconnectCallback();
        if (this.isDisposed) {
          return;
        }
        if (!result) {
          // Try to resume the circuit if the reconnect failed
          // If the server responded and refused to reconnect, stop auto-retrying.
          const resumeResult = await this.resumeCallback();
          if (this.isDisposed || resumeResult) {
            return;
          }

          this.reconnectDisplay.rejected();
          return;
        }
        return;
      } catch (err: unknown) {
        if (this.isDisposed) {
          return;
        }
        // We got an exception so will try again momentarily
        this.logger.log(LogLevel.Error, err as Error);
      }
    }

    if (!this.isDisposed) {
      this.reconnectDisplay.failed();
    }
  }

  private async runTimer(totalTimeMs: number, intervalMs: number, callback: (remainingMs: number) => void): Promise<void> {
    if (totalTimeMs <= 0) {
      callback(0);
      return;
    }

    let lastTime = Date.now();
    let timeoutId: unknown;
    let resolveTimerPromise: () => void;

    callback(totalTimeMs);

    const step = () => {
      if (this.isDisposed) {
        // Stop invoking the callback after disposal.
        resolveTimerPromise();
        return;
      }

      const currentTime = Date.now();
      const deltaTime = currentTime - lastTime;
      lastTime = currentTime;

      // Get the number of steps that should have passed have since the last
      // call to "step". We expect this to be 1 in most cases, but it may
      // be higher if something causes the timeout to get significantly
      // delayed (e.g., the browser sleeps the tab).
      const simulatedSteps = Math.max(1, Math.floor(deltaTime / intervalMs));
      const simulatedTime = intervalMs * simulatedSteps;

      totalTimeMs -= simulatedTime;
      if (totalTimeMs < Number.EPSILON) {
        callback(0);
        resolveTimerPromise();
        return;
      }

      const nextTimeout = Math.min(totalTimeMs, intervalMs - (deltaTime - simulatedTime));
      callback(totalTimeMs);
      timeoutId = setTimeout(step, nextTimeout);
    };

    const stepIfDocumentIsVisible = () => {
      // If the document becomes visible while the timeout is running, immediately
      // invoke the callback.
      if (!this.isDisposed && document.visibilityState === 'visible') {
        clearTimeout(timeoutId as number);
        callback(0);
        resolveTimerPromise();
      }
    };

    timeoutId = setTimeout(step, Math.min(totalTimeMs, intervalMs));

    document.addEventListener('visibilitychange', stepIfDocumentIsVisible);
    await new Promise<void>(resolve => resolveTimerPromise = resolve);
    document.removeEventListener('visibilitychange', stepIfDocumentIsVisible);
  }
}
