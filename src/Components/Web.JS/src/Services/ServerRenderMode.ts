// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { disposeCircuit, hasStartedServer, isCircuitAvailable, startCircuit, startServer, updateServerRootComponents } from '../Boot.Server.Common';
import { ServerComponentDescriptor } from './ComponentDescriptorDiscovery';
import { JSEventRegistry } from './JSEventRegistry';
import { RootComponentManager } from './RootComponentManager';

export { setCircuitOptions } from '../Boot.Server.Common';

export class ServerRenderMode {
  private _circuitInactivityTimeoutId: any;

  public constructor(
    private readonly _components: RootComponentManager<ServerComponentDescriptor>,
    private readonly _jsEventRegistry: JSEventRegistry,
    private readonly _circuitInactivityTimeoutMs: number,
    private readonly _isCircuitInUse: () => boolean,
  ) {
  }

  public startIfNeeded() {
    if (!hasStartedServer()) {
      return startServer(this._components, this._jsEventRegistry);
    }

    if (!isCircuitAvailable()) {
      return startCircuit();
    }
  }

  public updateRootComponents(operations: string, serverState: string) {
    return updateServerRootComponents(operations, serverState);
  }

  public checkForInactivity() {
    if (this._isCircuitInUse()) {
      // Clear the timeout because we know the circuit is in use.
      clearTimeout(this._circuitInactivityTimeoutId);
      this._circuitInactivityTimeoutId = undefined;
      return;
    }

    if (this._circuitInactivityTimeoutId !== undefined) {
      // A timeout is already present, so we shouldn't reset it.
      return;
    }

    // Start a new timeout to dispose the circuit unless it starts getting used.
    this._circuitInactivityTimeoutId = setTimeout(() => {
      if (!this._isCircuitInUse()) {
        disposeCircuit();
        this._circuitInactivityTimeoutId = undefined;
      }
    }, this._circuitInactivityTimeoutMs) as unknown as number;
  }
}
