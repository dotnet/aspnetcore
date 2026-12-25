// The JavaScript initializer of the Blazor Web App's own project. JSInitializers tests check that blazor.web.js also calls
// the WebAssembly callbacks of the server project's initializer. Like the scenarios' initializers, it only records the
// callbacks on the pages that ask for it.

export function beforeWebAssemblyStart() {
  appendElement('server--classic-and-modern-before-web-assembly-start', 'Server project Classic and modern "beforeWebAssemblyStart"');
}

export function afterWebAssemblyStarted() {
  appendElement('server--classic-and-modern-after-web-assembly-started', 'Server project Classic and modern "afterWebAssemblyStarted"');
}

// The same as in the scenarios' initializers (BlazorE2E.Scenarios/wwwroot/js-initializers).
function appendElement(id, text) {
  let content = document.getElementById('initializers-content');
  if (!content) {
    if (!new URLSearchParams(location.search).has('initializers')) {
      return;
    }

    content = document.createElement('div');
    content.id = 'initializers-content';
    document.body.appendChild(content);
  }

  const element = document.createElement('p');
  element.id = id;
  element.innerText = text;
  content.appendChild(element);
}
