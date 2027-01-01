// This web component is used from the EventDuringBatchRendering test case

window.setWebComponentInteropReference = reference => {
    window.webComponentInteropReference = reference;
};

window.customElements.define('custom-web-component-performing-js-interop', class extends HTMLElement {
    connectedCallback() {
        this.attachShadow({ mode: 'open' });
        this.shadowRoot.innerHTML = `
            <div style='border: 2px dashed red; margin: 10px 0; padding: 5px; background: #dddddd;'>
                <slot></slot>
            </div>
        `;

        if (Blazor.platform) {
            try {
                DotNet.invokeMethod('BasicTestApp', 'SomeMethodThatDoesntNeedToExistForThisTest');
            } catch (ex) {
                document.getElementById('web-component-sync-interop-error').innerText = ex.toString();
            }
        }

        (async function () {
            const result = document.getElementById('web-component-interop-result');
            try {
                const results = await Promise.all([
                    new Uint8Array([1, 5, 255]),
                    new Uint8Array([2, 6, 254]),
                ].map(bytes => window.webComponentInteropReference.invokeMethodAsync('RoundTripByteArrayAndRecordInvocation', bytes)));
                result.innerText += results.map(bytes => bytes.join(',')).join('\n') + '\n';
            } catch (ex) {
                result.innerText += ex.toString() + '\n';
            }
        })();
    }
});
