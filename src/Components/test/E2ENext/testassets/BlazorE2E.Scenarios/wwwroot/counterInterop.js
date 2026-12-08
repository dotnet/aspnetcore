// Lets tests call interactive counters from JavaScript with window.incrementCounter(index), where index is the order in
// which the counters became interactive on the page.
const counters = [];

window.incrementCounter = index => counters[index].invokeMethodAsync('IncrementCount');

export function registerCounter(dotNetObject) {
  counters.push(dotNetObject);
}
