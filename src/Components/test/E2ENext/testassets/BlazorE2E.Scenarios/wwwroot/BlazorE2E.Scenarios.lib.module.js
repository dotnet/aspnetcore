// The JavaScript initializer of the scenarios. blazor.web.js, blazor.webassembly.js, and blazor.webview.js import the
// initializers of the app's libraries and call them before Blazor starts, so what it defines exists before Blazor
// renders anything, in every host. blazor.web.js calls beforeWebStart, the others call beforeStart.

export function beforeWebStart() {
  defineCustomElements();
}

export function beforeStart() {
  defineCustomElements();
}

// Custom elements that scenarios render. They must exist before Blazor creates their elements, like the global scripts
// that define them in the Selenium suite's BasicTestApp.
function defineCustomElements() {
  // Used by Events/RenderAttributesBeforeConnectedCallback: it shows whether Blazor set the element's attributes before
  // it added the element to the document.
  defineCustomElement('custom-web-component-data-from-attribute', class extends HTMLElement {
    connectedCallback() {
      const myattribute = this.getAttribute('myattribute') || 'failed';
      this.innerHTML = myattribute;
    }
  });

  // Used by Events/EventDuringBatchRendering: it calls .NET while Blazor adds it to the document.
  defineCustomElement('custom-web-component-performing-js-interop', class extends HTMLElement {
    connectedCallback() {
      this.attachShadow({ mode: 'open' });
      this.shadowRoot.innerHTML = `
        <div style='border: 2px dashed red; margin: 10px 0; padding: 5px; background: #dddddd;'>
          <slot></slot>
        </div>
      `;

      // Since this happens during batch rendering, it will be blocked.
      // In the future we could allow async calls, but this is enough of an edge case
      // that it doesn't need to be implemented currently. Developers who need to do this
      // can wrap their interop call in requestAnimationFrame or setTimeout(..., 0).
      (async function () {
        try {
          await DotNet.invokeMethodAsync('SomeAssembly', 'SomeMethodThatDoesntNeedToExistForThisTest');
        } catch (ex) {
          document.getElementById('web-component-error-log').innerText += ex.toString() + '\n';
        }
      })();
    }
  });
}

function defineCustomElement(name, constructor) {
  if (!customElements.get(name)) {
    customElements.define(name, constructor);
  }
}
