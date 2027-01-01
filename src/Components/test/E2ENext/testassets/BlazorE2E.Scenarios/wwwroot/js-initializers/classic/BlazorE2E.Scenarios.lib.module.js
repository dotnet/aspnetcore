// One of three JavaScript initializers of the scenarios (classic, classic and modern, modern) that JSInitializers tests
// use to check which callbacks each Blazor script calls. The SDK picks up every BlazorE2E.Scenarios.lib.module.js file.

export function beforeStart(options) {
  appendElement('classic-before-start', 'Classic "beforeStart"');
}

export function afterStarted() {
  appendElement('classic-after-started', 'Classic "afterStarted"');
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