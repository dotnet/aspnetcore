// The scenario's buttons call these, so that a test can start several steps in one JavaScript turn.
let dotNetObject;

export function initialize(reference) {
  dotNetObject = reference;
  document.getElementById('pause-from-server').dataset.ready = 'true';
}

// On <html>, which Blazor doesn't render: the resumed circuit renders the component again.
function setResult(value) {
  document.documentElement.dataset.serverPauseResult = String(value);
}

window.serverPauseScenario = {
  pauseFromServer() {
    dotNetObject.invokeMethodAsync('TriggerServerPause');
  },
  clickThenPause(clicks) {
    for (let i = 0; i < clicks; i++) {
      document.getElementById('increment-persistent-counter-count').click();
    }
    dotNetObject.invokeMethodAsync('TriggerServerPause');
  },
  pauseTwiceFromServer() {
    dotNetObject.invokeMethodAsync('TriggerServerPause');
    dotNetObject.invokeMethodAsync('TriggerServerPause');
  },
  pauseFromClientAndServer() {
    Blazor.pauseCircuit();
    dotNetObject.invokeMethodAsync('TriggerServerPause');
  },
  async resumeFromJS() {
    setResult(await Blazor.resumeCircuit());
  },
  async pauseDuringResume() {
    const resumePromise = Blazor.resumeCircuit();
    const pauseResult = await Blazor.pauseCircuit();
    await resumePromise;
    setResult(`pause ${pauseResult}`);
  },
};
