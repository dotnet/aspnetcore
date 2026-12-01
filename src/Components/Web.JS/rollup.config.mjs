import path from 'path';
import { fileURLToPath } from 'url';
import createBaseConfig from '../Shared.JS/rollup.config.mjs';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);

export default createBaseConfig({
  inputOutputMap: {
    '_framework/blazor.server': './src/Boot.Server.ts',
    '_framework/blazor.web': './src/Boot.Web.ts',
    '_framework/blazor.web.esm': './src/Boot.Web.Esm.ts',
    '_framework/blazor.webassembly': './src/Boot.WebAssembly.ts',
    'blazor.webview': './src/Boot.WebView.ts',
  },
  dir: __dirname,
  updateConfig: (config, environment, output, input) => {
    config.plugins.push({
      name: 'Resolve dotnet.js dynamic import',
      resolveDynamicImport(source, importer) {
        if (source === './dotnet.js') {
          return { id: './dotnet.js', moduleSideEffects: false, external: 'relative' };
        }
        return null;
      }
    });

    if (output === '_framework/blazor.web.esm') {
      config.preserveEntrySignatures = 'strict';
      config.output.format = 'es';
      config.output.sourcemap = environment === 'production' ? 'hidden' : true;
      config.output.chunkFileNames = ({ name }) => {
        const mode = name === 'ServerRenderMode' ? 'server' : name === 'Boot.WebAssembly.Common' ? 'webassembly' : name;
        return `_framework/blazor.web.esm.${mode}.js`;
      };
      // No chunk should import the entry by its unfingerprinted name when the app
      // originally loaded it through a fingerprinted static asset endpoint.
      config.output.manualChunks = {
        shared: [
          './src/Boot.Web.Common.ts',
          './src/BootErrors.ts',
          './src/Rendering/RenderBatch/OutOfProcessRenderBatch.ts',
          './src/Services/HostStartupValues.ts',
        ],
      };
    } else if (input.includes("WebView")) {
      config.output.sourcemap = 'inline';
    } else if (environment === 'production' && (output === 'blazor.web' || output === 'blazor.webassembly')) {
      // Generate sourcemaps but don't emit sourcemap link comments for production bundles
      config.output.sourcemap = 'hidden';
    } else {
      config.output.sourcemap = true;
    }
  }
});
