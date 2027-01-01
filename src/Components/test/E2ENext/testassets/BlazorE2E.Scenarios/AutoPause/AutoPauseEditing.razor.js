// The editing page's JavaScript: an editable element in a shadow root, and the name of the chosen file.
export function initialize() {
  if (!customElements.get('shadow-editor')) {
    customElements.define('shadow-editor', class extends HTMLElement {
      constructor() {
        super();
        const input = document.createElement('input');
        input.type = 'text';
        input.id = 'shadow-input';
        this.attachShadow({ mode: 'open' }).appendChild(input);
      }
    });
  }

  document.getElementById('native-input').dataset.ready = 'true';
}

export function getFileName(id) {
  return document.getElementById(id).files[0]?.name ?? '';
}
