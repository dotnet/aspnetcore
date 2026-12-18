let workerExports = {};
let startupError = null;
let loadMainAssemblyExports;

async function initialize(dotnetJsUrl, assemblyName, useMainAssemblyFallback) {
    try {
        const { dotnet } = await import(dotnetJsUrl);
        const { getAssemblyExports, getConfig } = await dotnet.create();
        const mainAssemblyName = useMainAssemblyFallback ? getConfig().mainAssemblyName : null;

        if (mainAssemblyName && mainAssemblyName !== assemblyName) {
            workerExports = { ...await getOptionalAssemblyExports(getAssemblyExports, assemblyName) };

            // Defer app binding so it cannot prevent worker-library calls from succeeding.
            let mainAssemblyExports;
            loadMainAssemblyExports = () => mainAssemblyExports ??= getOptionalAssemblyExports(getAssemblyExports, mainAssemblyName);
        } else {
            workerExports = { ...await getAssemblyExports(assemblyName) };
        }

        self.postMessage({ type: "ready" });
    } catch (err) {
        const errorMessage = err?.message ?? String(err);
        startupError = errorMessage;
        console.error("[Worker] Failed to initialize .NET:", err);
        self.postMessage({ type: "ready", error: errorMessage });
    }
}

self.addEventListener('message', async (e) => {
    if (e.data.type === 'init') {
        await initialize(e.data.dotnetJsUrl, e.data.assemblyName, e.data.useMainAssemblyFallback);
        return;
    }

    const { method, args, requestId } = e.data;

    try {
        if (startupError || (Object.keys(workerExports).length === 0 && !loadMainAssemblyExports)) {
            throw new Error(startupError || "Worker .NET runtime not loaded");
        }

        const path = method.split('.');
        let fn = path.reduce((obj, part) => obj?.[part], workerExports);
        if (typeof fn !== 'function' && loadMainAssemblyExports) {
            fn = path.reduce((obj, part) => obj?.[part], await loadMainAssemblyExports());
        }

        if (typeof fn !== 'function') {
            throw new Error(`Method not found: ${method}`);
        }

        const result = await fn(...args);
        self.postMessage({ type: "result", requestId, result }, collectTransferables(result));
    } catch (err) {
        self.postMessage({ type: "result", requestId, error: err?.message ?? String(err) });
    }
});

async function getOptionalAssemblyExports(getAssemblyExports, assemblyName) {
    try {
        return await getAssemblyExports(assemblyName);
    } catch (err) {
        // CoreCLR can throw when binding an assembly with no generated JS exports.
        if (isMissingGeneratedInitializer(err)) {
            return {};
        }

        throw err;
    }
}

function isMissingGeneratedInitializer(err) {
    const message = err?.message;
    return message?.startsWith("Could not resolve type 'System.Runtime.InteropServices.JavaScript.__GeneratedInitializer' in assembly '") ||
        message?.startsWith("TypeLoad_ResolveTypeFromAssembly, System.Runtime.InteropServices.JavaScript.__GeneratedInitializer,");
}

function collectTransferables(value) {
    if (ArrayBuffer.isView(value)) return [value.buffer];
    if (value instanceof ArrayBuffer) return [value];
    return [];
}
