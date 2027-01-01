// Lets tests call interactive counters from JavaScript with window.incrementCounter(index), where index is the order in
// which the counters registered. A counter registers after its first interactive render, so a test waits until
// window.registeredCounterCount() includes it.
const counters = [];

window.incrementCounter = index => counters[index].invokeMethodAsync('IncrementCount');
window.registeredCounterCount = () => counters.length;

export function registerCounter(dotNetObject) {
  counters.push(dotNetObject);
}
