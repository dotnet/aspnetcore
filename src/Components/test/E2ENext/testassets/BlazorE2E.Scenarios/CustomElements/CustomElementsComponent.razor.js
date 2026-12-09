// Sets the parameters of a custom element that only properties can set: an object and a callback.
export function updateComplexProperties(element, count) {
  element.complexTypeParam = {
    property: `Clicked ${count} times`,
  };
  element.callbackParam = () => {
    document.getElementById('message').innerText = `Callback with count = ${count}`;
  };
}
