function withTimeout(promise, timeoutMs, timeoutMessage) {
    const timeout = new Promise((_, reject) =>
        setTimeout(() => reject(new Error(timeoutMessage)), timeoutMs));
    return Promise.race([promise, timeout]);
}

class DotnetWebWorkerClient {
    #worker;
    #ready;
    #pendingRequests = {};
    #requestId = 0;

    constructor(worker, ready) {
        this.#worker = worker;
        this.#ready = ready;
    }

    // Starts the worker and returns the client right away, so the caller can terminate it
    // if it stops waiting for initialization (for example, when creation is cancelled).
    static create(options = {}) {
        const worker = new Worker('_content/Company.WebWorker1/dotnet-web-worker.js', { type: "module" });

        const initWorker = new Promise((resolve, reject) => {
            worker.addEventListener('error', (e) =>
                reject(new Error(e.message || 'Worker encountered an error')));
            worker.addEventListener('message', function onMessage(e) {
                if (e.data.type === "ready") {
                    worker.removeEventListener('message', onMessage);
                    e.data.error ? reject(new Error(e.data.error)) : resolve();
                }
            });
        });

        const dotnetJsUrl = DotnetWebWorkerClient.#resolveDotnetJsUrl();
        const assemblyName = options?.assemblyName ?? null;
        worker.postMessage({ type: 'init', dotnetJsUrl, assemblyName });

        const client = new DotnetWebWorkerClient(worker, initWorker);
        client.#setupMessageHandler();
        return client;
    }

    waitForReady(timeoutMs) {
        return withTimeout(this.#ready, timeoutMs, 'Worker initialization timed out');
    }

    static #resolveDotnetJsUrl() {
        // Resolve using the browser's import map (handles fingerprinted URLs in published apps).
        // Workers don't inherit the page's import map, so we resolve on the main thread and pass the URL.
        const dotnetJsUrl = new URL('_framework/dotnet.js', document.baseURI).href;
        return import.meta.resolve?.(dotnetJsUrl) ?? dotnetJsUrl;
    }

    invoke(method, args, timeoutMs) {
        const id = ++this.#requestId;
        const invoke = new Promise((resolve, reject) => {
            this.#pendingRequests[id] = { resolve, reject };
            this.#worker.postMessage({ method, args, requestId: id });
        });

        return withTimeout(invoke, timeoutMs, `Worker method '${method}' timed out`).catch(err => {
            if (this.#pendingRequests[id]) {
                delete this.#pendingRequests[id];
            }
            throw err;
        });
    }

    terminate() {
        this.#rejectAllPending("Worker terminated");
        this.#worker?.terminate();
        this.#worker = null;
    }

    #setupMessageHandler() {
        this.#worker.addEventListener('message', (e) => {
            if (e.data.type === "result") {
                const request = this.#pendingRequests[e.data.requestId];
                if (request) {
                    delete this.#pendingRequests[e.data.requestId];
                    if (e.data.error) {
                        request.reject(new Error(e.data.error));
                    } else {
                        request.resolve(e.data.result);
                    }
                }
            }
        });

        this.#worker.addEventListener('error', (e) => {
            this.#rejectAllPending(e.message || 'Worker error');
        });
    }

    #rejectAllPending(errorMessage) {
        for (const id in this.#pendingRequests) {
            this.#pendingRequests[id].reject(new Error(errorMessage));
            delete this.#pendingRequests[id];
        }
    }
}

export function create(options) {
    return DotnetWebWorkerClient.create(options);
}
