// The work page's JavaScript. The calls into .NET start in plain DOM handlers, and the calls from .NET wait for the
// release of the work through the app's endpoint (auto-pause/work/{work}), outside the circuit.
let dotNetObject;

export function initialize(reference) {
  dotNetObject = reference;
  document.getElementById('js-to-dotnet').dataset.ready = 'true';
}

window.autoPauseWork = {
  async readStream(streamReference) {
    await streamReference.arrayBuffer();
  },
  createBlob(size) {
    return new Blob([new Uint8Array(size)]);
  },
  async waitForRelease(work) {
    await fetch(`auto-pause/work/${work}`);
  },
  async waitForReleaseWithArgument(work, argument) {
    await fetch(`auto-pause/work/${work}`);
    return argument.length;
  },
  callDotNet() {
    dotNetObject.invokeMethodAsync('CallDotNet');
  },
  callDotNetWithLargeArgument() {
    dotNetObject.invokeMethodAsync('CallDotNetWithLargeArgument', new Uint8Array(1024 * 1024));
  },
  uploadWithFetch() {
    fetch('auto-pause/upload/fetch-upload', { method: 'POST', body: new Uint8Array(256 * 1024) });
  },
};
