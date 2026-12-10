// LongRunningInterop calls this function by its global name, so importing the module defines it on window. It returns a
// promise that only completes when the page clicks #complete-js-call, instead of after a delay, so the test decides
// when the late completion reaches .NET: after .NET canceled the call.
const pendingCalls = [];

function asyncFunctionTakesLongerThanDefaultTimeoutToResolve() {
  return new Promise(resolve => {
    pendingCalls.push(resolve);
    document.getElementById('complete-js-call').disabled = false;
  });
}

function completePendingCalls() {
  document.getElementById('complete-js-call').disabled = true;
  for (const resolve of pendingCalls.splice(0)) {
    resolve(undefined);
  }
}

window.asyncFunctionTakesLongerThanDefaultTimeoutToResolve = asyncFunctionTakesLongerThanDefaultTimeoutToResolve;
document.getElementById('complete-js-call').addEventListener('click', completePendingCalls);
