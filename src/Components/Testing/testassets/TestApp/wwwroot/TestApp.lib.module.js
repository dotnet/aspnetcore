// The app's JavaScript initializer. On pages whose URL has the "hold-pause" query parameter, a circuit handler defers
// each pause of the circuit until the page calls window.releasePause().
export function beforeWebStart(options) {
  if (!new URLSearchParams(location.search).has('hold-pause')) {
    return;
  }

  options.circuit ??= {};
  options.circuit.circuitHandlers = [
    ...(options.circuit.circuitHandlers ?? []),
    { onCircuitPausing: () => new Promise(resolve => { window.releasePause = resolve; }) },
  ];
}