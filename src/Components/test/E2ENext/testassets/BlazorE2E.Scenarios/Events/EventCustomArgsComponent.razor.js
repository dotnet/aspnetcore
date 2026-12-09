// The functions of the Selenium suite's page script, without globals: the component passes its buttons and the .NET
// object that the custom event sends.
export function setUpCustomSerialization(dotNetObject, registerButton, triggerButton) {
  registerButton.addEventListener('click', () => {
    Blazor.registerCustomEventType('sendjsobject', { createEventArgs: event => event.detail });
  });

  triggerButton.addEventListener('click', () => {
    document.getElementById('test-event-target-child').dispatchEvent(new CustomEvent('sendjsobject', {
      bubbles: true,
      detail: {
        jsObject: DotNet.createJSObjectReference({ getMyValue: () => 'Hello!' }),
        dotNetObject,
        byteArray: new Uint8Array([1, 1, 2, 3, 5, 8, 13]),
      },
    }));
  });
}
