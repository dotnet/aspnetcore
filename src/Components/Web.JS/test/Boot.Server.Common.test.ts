// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

import { afterEach, expect, jest, test } from '@jest/globals';
import { setCircuitOptions, startServer } from '../src/Boot.Server.Common';
import * as jsInitializers from '../src/JSInitializers/JSInitializers.Server';
import * as componentDescriptorDiscovery from '../src/Services/ComponentDescriptorDiscovery';
import { CircuitManager } from '../src/Platform/Circuits/CircuitManager';
import { Blazor } from '../src/GlobalExports';
import { JSEventRegistry } from '../src/Services/JSEventRegistry';

const initialResumeCircuit = Blazor.resumeCircuit;

afterEach(() => {
  Blazor.resumeCircuit = initialResumeCircuit;
  jest.restoreAllMocks();
});

test('resumeCircuit treats local circuit disposal as handled without masking server rejection', async () => {
  jest.spyOn(jsInitializers, 'fetchAndInvokeInitializers').mockResolvedValue({
    invokeAfterStartedCallbacks: () => {},
  } as never);
  jest.spyOn(componentDescriptorDiscovery, 'discoverServerPersistedState').mockReturnValue(undefined);
  jest.spyOn(CircuitManager.prototype, 'didRenderingFail').mockReturnValue(false);
  jest.spyOn(CircuitManager.prototype, 'start').mockResolvedValue(true);
  const resume = jest.spyOn(CircuitManager.prototype, 'resume')
    .mockResolvedValueOnce('retired')
    .mockResolvedValueOnce(false);
  const isDisposedOrDisposing = jest.spyOn(CircuitManager.prototype, 'isDisposedOrDisposing');
  isDisposedOrDisposing.mockReturnValueOnce(false).mockReturnValueOnce(true);

  setCircuitOptions(Promise.resolve({}));
  await startServer({} as never, new JSEventRegistry());

  expect(await Blazor.resumeCircuit!()).toBe(true);
  expect(await Blazor.resumeCircuit!()).toBe(false);
  expect(resume).toHaveBeenCalledTimes(2);
});
