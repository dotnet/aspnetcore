const removalBatches = new Set();
let renderBatchGate;
window.elementReferenceDisposalTest = {
  acknowledgedRemovals: 0,
  acknowledgedServerRemovals: 0,
  serverPersistedStateUpdates: 0,
  appliedServerRootRemovals: 0,
  failedDisposalAcknowledgements: 0,
  successfulDisposalAcknowledgements: 0,
  droppedDisposalCompletions: 0,
  droppedDisposalPollResponses: 0,
  failedServerRemovalRequests: 0,
  failedServerAddRequests: 0,
  droppedWebSocketRemovals: 0,
  droppedServerRemovalRetryAcknowledgements: 0,
  acknowledgedServerRemovalRetries: 0,
  serverConnections: 0,
  circuitDisposals: 0,
  captures: new Map(),
  heldRenderBatches: 0,
  completedHeldRenderBatches: 0,
  holdRenderBatches() {
    renderBatchGate = Promise.withResolvers();
  },
  releaseRenderBatches() {
    renderBatchGate?.resolve();
    renderBatchGate = undefined;
  },
  configureSignalR(builder) {
    if (this.useLongPolling || new URLSearchParams(location.search).get('testLongPolling') === 'true') {
      builder.withUrl('_blazor', 4); // HttpTransportType.LongPolling
    }

    const build = builder.build.bind(builder);
    builder.build = () => {
      const connectionNumber = ++this.serverConnections;
      const connection = build();
      const serverRemovalBatches = new Set();
      const serverRootIds = new Set();
      const serverRootRemovalsByRenderBatch = new Map();
      const send = connection.send.bind(connection);
      connection.send = (method, ...args) => {
        if (method === 'UpdateRootComponents') {
          if (args[1]) {
            this.serverPersistedStateUpdates++;
          }
          const batch = JSON.parse(args[0]);
          if (batch.operations.some(operation => operation.type === 'remove')) {
            serverRemovalBatches.add(batch.batchId);
            if (this.failNextServerRemovalRequest) {
              this.failedServerRemovalBatchId = batch.batchId;
            }
          }
        } else if (method === 'OnRenderCompleted' && args[1] === null) {
          for (const id of serverRootRemovalsByRenderBatch.get(args[0]) ?? []) {
            if (serverRootIds.delete(id)) {
              this.appliedServerRootRemovals++;
            }
          }
          serverRootRemovalsByRenderBatch.delete(args[0]);
        }
        return send(method, ...args);
      };
      const on = connection.on.bind(connection);
      on('JS.AttachComponent', componentId => { serverRootIds.add(componentId); });
      on('JS.EndUpdateRootComponents', batchId => {
        if (serverRemovalBatches.delete(batchId)) {
          this.acknowledgedServerRemovals++;
        }
      });
      connection.on = (method, callback) => on(method, method === 'JS.RenderBatch' ? async (batchId, data) => {
        const disposedRoots = getDisposedComponentIds(data).filter(id => serverRootIds.has(id));
        if (disposedRoots.length) {
          serverRootRemovalsByRenderBatch.set(batchId, disposedRoots);
        }

        if (renderBatchGate) {
          this.heldRenderBatches++;
          await renderBatchGate.promise;
          await callback(batchId, data);
          this.completedHeldRenderBatches++;
        } else {
          await callback(batchId, data);
        }
      } : callback);
      const onWithRenderBatchObservation = connection.on;
      connection.on = (method, callback) => {
        if (method === 'JS.BeginInvokeJS') {
          this.beginInvokeServerJS = callback;
        }

        if (method === 'JS.EndUpdateRootComponents') {
          return onWithRenderBatchObservation(method, batchId => {
            if (batchId === this.failedServerRemovalBatchId) {
              if (this.dropNextServerRemovalRetryAcknowledgement) {
                this.dropNextServerRemovalRetryAcknowledgement = false;
                this.droppedServerRemovalRetryAcknowledgements++;
                return;
              }

              this.acknowledgedServerRemovalRetries++;
            }

            callback(batchId);
          });
        }

        return onWithRenderBatchObservation(method, method === 'JS.EndDisposeRootComponent' ? ssrComponentId => {
          if (this.dropDisposalCompletionsOnConnection === connectionNumber) {
            this.droppedDisposalCompletions++;
            return;
          }

          return callback(ssrComponentId);
        } : callback);
      };
      return connection;
    };
  },
  isMissing: element => element === null,
  observeReference(element) {
    this.observedReferenceIsMissing = element === null;
  },
  referenceIsMissing(captureId) {
    const args = JSON.stringify([{ __internalId: captureId }]);
    if (Blazor._internal.invokeJSJson) {
      return JSON.parse(Blazor._internal.invokeJSJson('elementReferenceDisposalTest.isMissing', 0, 0, args, 0, 1));
    }

    // Use the Server dispatcher to resolve the reference when WebAssembly is not running.
    this.observedReferenceIsMissing = undefined;
    this.beginInvokeServerJS(0, 'elementReferenceDisposalTest.observeReference', args, 0, 0, 1);
    if (this.observedReferenceIsMissing === undefined) {
      throw new Error('The Server dispatcher did not resolve the element reference.');
    }

    return this.observedReferenceIsMissing;
  },
  referencesReleased() {
    return [...this.captures.values()].every(id => this.referenceIsMissing(id));
  },
  dropNextWebSocketRemoval() {
    const send = WebSocket.prototype.send;
    const test = this;
    WebSocket.prototype.send = function (data) {
      const message = typeof data === 'string' ? data : new TextDecoder().decode(data);
      if (message.includes('UpdateRootComponents') && message.includes('"type":"remove"')) {
        WebSocket.prototype.send = send;
        test.droppedWebSocketRemovals++;
        return;
      }

      send.call(this, data);
    };
  },
};

function getDisposedComponentIds(data) {
  // Match OutOfProcessRenderBatch: the third-to-last int32 points to the count and disposed IDs.
  const view = new DataView(data.buffer, data.byteOffset, data.byteLength);
  const offset = view.getInt32(view.byteLength - 12, true);
  const count = view.getInt32(offset, true);
  return Array.from({ length: count }, (_, index) => view.getInt32(offset + 4 * (index + 1), true));
}

const originalFetch = window.fetch;
window.fetch = async (...args) => {
  const test = window.elementReferenceDisposalTest;
  const options = args[1];
  const message = options?.method === 'POST' && options.body instanceof ArrayBuffer
    ? new TextDecoder().decode(options.body) : '';
  if (test.failNextServerAddRequest && message.includes('UpdateRootComponents') && message.includes('"type":"add"')) {
    test.failNextServerAddRequest = false;
    test.failedServerAddRequests++;
    return new Response(null, { status: 503 });
  }

  if (test.failNextServerRemovalRequest && message.includes('UpdateRootComponents') && message.includes('"type":"remove"')) {
    test.failNextServerRemovalRequest = false;
    test.failedServerRemovalRequests++;
    return new Response(null, { status: 503 });
  }

  const isDisposalAcknowledgement = message.includes('OnRootComponentDisposalCompleted');
  if (isDisposalAcknowledgement && test.failNextDisposalAcknowledgement) {
    test.failNextDisposalAcknowledgement = false;
    test.failedDisposalAcknowledgements++;
    return new Response(null, { status: 503 });
  }

  const response = await originalFetch(...args);
  if (test.disposalPollResponsesToDrop > 0 && options?.method === 'GET' &&
      response.status === 200 && new URL(args[0], location.href).pathname.endsWith('/_blazor')) {
    const body = await response.clone().arrayBuffer();
    if (new TextDecoder().decode(body).includes('JS.EndDisposeRootComponent')) {
      test.disposalPollResponsesToDrop--;
      test.droppedDisposalPollResponses++;
      // An empty successful poll is handled as a timeout without closing the connection.
      return new Response(null);
    }
  }
  if (isDisposalAcknowledgement && response.ok) {
    test.successfulDisposalAcknowledgements++;
  }
  if (args[0] === '_blazor/disconnect' && args[1]?.method === 'POST' && response.ok) {
    window.elementReferenceDisposalTest.circuitDisposals++;
  }
  return response;
};

// Observe the real removal acknowledgement before releasing any disposal gate.
Object.defineProperty(window, 'Blazor', {
  configurable: true,
  set(blazor) {
    Object.defineProperty(window, 'Blazor', { value: blazor, configurable: true, writable: true, enumerable: true });
    observeAssignment(blazor._internal, 'updateRootComponents', original => (operations, state) => {
      const batch = JSON.parse(operations);
      if (batch.operations.some(operation => operation.type === 'remove')) {
        removalBatches.add(batch.batchId);
      }
      return original(operations, state);
    });
    observeAssignment(blazor._internal, 'endUpdateRootComponents', original => batchId => {
      original(batchId);
      if (removalBatches.delete(batchId)) {
        window.elementReferenceDisposalTest.acknowledgedRemovals++;
      }
    });
  },
});

function observeAssignment(target, name, wrap) {
  Object.defineProperty(target, name, {
    configurable: true,
    set(value) {
      Object.defineProperty(target, name, { value: wrap(value), configurable: true, writable: true, enumerable: true });
    },
  });
}
