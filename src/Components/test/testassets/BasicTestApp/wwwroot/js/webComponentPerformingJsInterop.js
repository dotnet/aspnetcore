// This web component is used from the EventDuringBatchRendering test case

let renderBatchInteropTarget;
window.setRenderBatchInteropTarget = target => renderBatchInteropTarget = target;

window.customElements.define('custom-web-component-performing-js-interop', class extends HTMLElement {
    connectedCallback() {
        this.attachShadow({ mode: 'open' });
        this.shadowRoot.innerHTML = `
            <div style='border: 2px dashed red; margin: 10px 0; padding: 5px; background: #dddddd;'>
                <slot></slot>
            </div>
        `;

        (async function () {
            const result = document.getElementById('web-component-interop-result');
            try {
                const results = await Promise.all([
                    renderBatchInteropTarget.invokeMethodAsync('RoundTripByteArrayAsync', new Uint8Array([1, 5, 255])),
                    renderBatchInteropTarget.invokeMethodAsync('RoundTripByteArrayAsync', new Uint8Array([2, 6, 254]))
                ]);
                result.innerText += results.map(bytes => bytes.join(',')).join('\n') + '\n';
            } catch (ex) {
                result.innerText += ex.toString() + '\n';
            }
        })();
    }
});
