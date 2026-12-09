// One of three JavaScript initializers of the scenarios (classic, classic and modern, modern) that JSInitializers tests
// use to check which callbacks each Blazor script calls. The SDK picks up every BlazorE2E.Scenarios.lib.module.js file.

export function beforeWebStart() {
  // Ensure that initializers can be async by "yielding" execution
  return new Promise(resolve => {
    setTimeout(() => {
      appendElement('modern-before-web-start', 'Modern "beforeWebStart"');
      resolve();
    }, 0);
  });
}

export function afterWebStarted() {
  appendElement('modern-after-web-started', 'Modern "afterWebStarted"');
}

export function beforeWebAssemblyStart() {
  return new Promise(resolve => {
    setTimeout(() => {
      appendElement('modern-before-web-assembly-start', 'Modern "beforeWebAssemblyStart"');
      resolve();
    }, 0);
  });
}

export function afterWebAssemblyStarted() {
  appendElement('modern-after-web-assembly-started', 'Modern "afterWebAssemblyStarted"');
}

export function beforeServerStart(options) {
  // Ensure that initializers can be async by "yielding" execution
  return new Promise(resolve => {
    options.circuitHandlers.push({
      onCircuitOpened: () => {
        appendElement('modern-circuit-opened', 'Modern "circuitOpened"');
      },
      onCircuitClosed: () => appendElement('modern-circuit-closed', 'Modern "circuitClosed"')
    });
    appendElement('modern-before-server-start', 'Modern "beforeServerStart"');
    resolve();
  });
}

export function afterServerStarted() {
  appendElement('modern-after-server-started', 'Modern "afterServerStarted"');
}

// Records a callback in #initializers-content, which a page renders or which the initializers create when the page's URL
// has the "initializers" query parameter. Other pages aren't affected.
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