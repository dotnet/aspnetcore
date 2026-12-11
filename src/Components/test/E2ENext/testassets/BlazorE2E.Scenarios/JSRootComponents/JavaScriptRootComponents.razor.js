// The script of JavaScriptRootComponents, which was an inline script with global functions in the Selenium suite's
// BasicTestApp. It adds, updates, and removes root components with the public Blazor.rootComponents API.
let dotNetObjectReferenceForJSComponents;
let numAddedComponents = 0;
let nextCallbackParameterId = 0;
const addedComponents = [];
const jsObject = DotNet.createJSObjectReference({
  getValue() {
    return `You've added ${numAddedComponents} components.`;
  },

  willDispose() {
    setMessage('Received call to willDispose');
  }
});

export function initialize(dotNetObjectReference) {
  dotNetObjectReferenceForJSComponents = dotNetObjectReference;
  onClick('add-root-component', () => addRootComponent(false));
  onClick('add-root-component-inside-blazor', () => addRootComponent(true));
  onClick('remove-root-component', removeRootComponent);
  onClick('add-persistent-state-root-component', addPersistentStateRootComponent);
  onClick('show-initializer-call-log', showInitializerCallLog);
  onClick('set-non-js-root-parameters', setNonJSRootParameters);
  onClick('set-increment-amount', setIncrementAmount);
  onClick('set-complex-params', setComplexParameters);
  onClick('set-invalid-params', setInvalidParameters);
  onClick('set-catchall-params', setCatchAllParameters);
  onClick('set-callback-params', setCallbackParameters);
  onClick('remove-callback-params', removeCallbackParameters);
}

function onClick(id, handler) {
  document.getElementById(id).addEventListener('click', handler);
}

async function addRootComponent(intoBlazorUi) {
  let containerElement;
  if (intoBlazorUi) {
    // We want to test putting it *directly* into a Blazor-rendered element, not some child of it
    containerElement = document.getElementById('container-rendered-by-blazor');
  } else {
    containerElement = document.createElement('div');
    containerElement.id = `root-container-${++numAddedComponents}`;
    document.body.appendChild(containerElement);
  }

  if (document.getElementById('add-shadow-root').checked) {
    containerElement = containerElement.attachShadow({ mode: 'open' });
    containerElement.id = 'ShadowDOM';
  }

  const component = await Blazor.rootComponents.add(containerElement, 'my-dynamic-root-component', { incrementAmount: 1 });
  addedComponents.push({ component, containerElement });
  setMessage(`Added component in ${containerElement.id}`);
}

async function addPersistentStateRootComponent() {
  const containerElement = document.createElement('div');
  containerElement.id = 'persistent-state-root-container';
  document.body.appendChild(containerElement);

  await Blazor.rootComponents.add(containerElement, 'persistent-state-counter', {});
  setMessage(`Added component in ${containerElement.id}`);
}

async function setIncrementAmount() {
  const { component, containerElement } = addedComponents[addedComponents.length - 1];
  const value = parseInt(document.getElementById('increment-amount').value);

  setMessage(`Calling setParameters on component in ${containerElement.id}...`);

  try {
    await component.setParameters({ incrementAmount: value });
    setMessage(`Updated parameters on component in ${containerElement.id}`);
  } catch (ex) {
    setMessage(`Error setting parameters: ${ex}`);
  }
}

function setComplexParameters() {
  const { component } = addedComponents[addedComponents.length - 1];
  component.setParameters({
    incrementAmount: 123,
    showComplexParameters: true,
    somePerson: { name: 'Bert', age: 123.456 },
    someJSObject: jsObject,
    someDotNetObject: dotNetObjectReferenceForJSComponents,
    byteArray: new Uint8Array([2, 3, 5, 7, 11, 13, 17]),
    someUndefinedValue: undefined, // Undefined isn't serialized into the JSON. Adding this to show parameter counting still works.
  });
}

async function setInvalidParameters() {
  const { component } = addedComponents[addedComponents.length - 1];
  try {
    await component.setParameters({ incrementAmount: 'not-a-number' });
  } catch (ex) {
    setMessage(`Error setting parameters: ${ex}`);
  }
}

async function setCatchAllParameters() {
  const { component, containerElement } = addedComponents[addedComponents.length - 1];
  await component.setParameters({
    stringVal: 'Hello',
    wholeNumberVal: 1,
    fractionalNumberVal: -123.456,
    trueVal: true,
    falseVal: false,
    nullVal: null
  });
  setMessage(`Finished setting catchall parameters on component in ${containerElement.id}`);
}

async function setCallbackParameters() {
  const { component, containerElement } = addedComponents[addedComponents.length - 1];
  const id = nextCallbackParameterId++;
  await component.setParameters({
    onJSCallbackButtonClick: () => onJSCallbackButtonClick(id),
    onJSCallbackWithParamsButtonClick: (eventArgs) => onJSCallbackWithParamsButtonClick(id, eventArgs),
  });
  setMessage(`Finished setting callback parameters on component in ${containerElement.id}`);
}

async function removeCallbackParameters() {
  const { component, containerElement } = addedComponents[addedComponents.length - 1];
  await component.setParameters({
    onJSCallbackButtonClick: null,
    onJSCallbackWithParamsButtonClick: null,
  });
  setMessage(`Finished removing callback parameters on component in ${containerElement.id}`);
}

function removeRootComponent() {
  // Treat it like a FIFO queue
  const { component, containerElement } = addedComponents.shift();
  setMessage(`Disposed component in ${containerElement.id}`);
  component.dispose();
}

function onJSCallbackButtonClick(id) {
  setMessage(`JavaScript button callback invoked (id=${id})`);
}

function onJSCallbackWithParamsButtonClick(id, mouseEventArgs) {
  setMessage(`JavaScript button callback received mouse event args (id=${id}, buttons=${mouseEventArgs.buttons})`);
}

// The scenarios' JavaScript initializer defines myJsRootComponentInitializers (BlazorE2E.Scenarios.lib.module.js).
function showInitializerCallLog() {
  const callLog = myJsRootComponentInitializers.getCallLog();
  setMessage(JSON.stringify(callLog));
}

async function setNonJSRootParameters() {
  const error = await myJsRootComponentInitializers.setRootComponentParameters(
    0,
    { nonJSRootParameter: 'Updated non-JS root value' });
  setMessage(error
    ? `Error setting parameters on non-JS root: ${error}`
    : 'Unexpectedly updated parameters on non-JS root');
}

function setMessage(message) {
  document.getElementById('message').textContent = message;
}
