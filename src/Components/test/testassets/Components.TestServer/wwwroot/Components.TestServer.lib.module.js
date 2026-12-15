export function beforeWebStart(options) {
    options.webAssembly.loadBootResource ??= (type, name) => `WasmMinimal/_framework/${name}`;
    if (new URLSearchParams(location.search).has('initializer-circuit-log-trace')) {
        options.circuit.logLevel = 0;
        window.circuitLogInitializerRan = true;
    }
    if (new URLSearchParams(location.search).has('initializer-preserve-dom')) {
        options.ssr.disableDomPreservation = false;
        window.preserveDomInitializerRan = true;
    }
    if (new URLSearchParams(location.search).has('initializer-inactivity-timeout')) {
        options.ssr.circuitInactivityTimeoutMs = 500;
        window.inactivityTimeoutInitializerRan = true;
    }
    if (new URLSearchParams(location.search).has('initializer-replace-ssr')) {
        options.ssr = { ...options.ssr, disableDomPreservation: false, circuitInactivityTimeoutMs: 500 };
        window.preserveDomInitializerRan = true;
        window.inactivityTimeoutInitializerRan = true;
    }
    if (new URLSearchParams(location.search).has('initializer-replace-and-update-ssr')) {
        options.ssr = { ...options.ssr, disableDomPreservation: true, circuitInactivityTimeoutMs: 5000 };
        options.ssr.disableDomPreservation = false;
        options.ssr.circuitInactivityTimeoutMs = 500;
        window.preserveDomInitializerRan = true;
        window.inactivityTimeoutInitializerRan = true;
    }
    if (new URLSearchParams(location.search).has('initializer-retry-interval')) {
        options.circuit.reconnectionOptions.retryIntervalMilliseconds = () => {
            window.retryIntervalInitializerRan = true;
            return 200;
        };
    }
}

export function beforeWebAssemblyStart() {
    if (location.pathname.endsWith('/persistent-state/wasm-startup') &&
        new URLSearchParams(location.search).get('observeBatches') === 'true') {
        // Install the observer before WebAssembly binds the acknowledgement import.
        observeWebAssemblyStartupBatches();
    }
    appendElement('server--classic-and-modern-before-web-assembly-start', 'Server project Classic and modern "beforeWebAssemblyStart"');
}

function observeWebAssemblyStartupBatches() {
    const internal = Blazor._internal;
    const update = internal.updateRootComponents;
    const end = internal.endUpdateRootComponents;
    const pending = new Map();
    const acknowledged = window.wasmStartupDestinationBatches = [];
    const removalOnly = new Set();

    internal.updateRootComponents = (operations, state) => {
        const batch = JSON.parse(operations);
        if (!state && batch.operations.length > 0 && batch.operations.every(operation => operation.type === 'remove')) {
            removalOnly.add(batch.batchId);
        }
        if (batch.operations.some(operation => operation.type === 'add' &&
            (operation.marker.typeName.endsWith('.WebAssemblyStartupStateCounter') ||
             operation.marker.typeName.endsWith('.WebAssemblyStartupStateGate')))) {
            pending.set(batch.batchId, state.length > 0);
        }
        update(operations, state);
    };
    internal.endUpdateRootComponents = batchId => {
        end(batchId);
        if (removalOnly.delete(batchId)) {
            window.wasmStartupRemovalOnlyBatchAcknowledged = true;
        }
        if (pending.has(batchId)) {
            acknowledged.push(pending.get(batchId));
            pending.delete(batchId);
        }
    };
}

export function afterWebAssemblyStarted() {
    appendElement('server--classic-and-modern-after-web-assembly-started', 'Server project Classic and modern "afterWebAssemblyStarted"');
}

// Duplicated in BasicTestApp\wwwroot\JSInitializers\ClassicAndModern\BasicTestApp.lib.module.js
function appendElement(id, text) {
    var content = document.getElementById('initializers-content');
    if (!content) {
        return;
    }
    var element = document.createElement('p');
    element.id = id;
    element.innerText = text;
    content.appendChild(element);
}
