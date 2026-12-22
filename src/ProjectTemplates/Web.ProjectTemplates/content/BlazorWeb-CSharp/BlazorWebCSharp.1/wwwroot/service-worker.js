// Caution! Be sure you understand the caveats before publishing an application with
// offline support. See https://aka.ms/blazor-offline-considerations

// The server generates the assets manifest from the static assets that it serves. A new deployment changes
// the manifest, which makes the browser install an updated version of this service worker.
self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall(event)));
self.addEventListener('activate', event => event.waitUntil(onActivate(event)));
self.addEventListener('fetch', onFetch);

const manifest = self.assetsManifest;
const offlineAssetsInclude = [ /\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.m?js$/, /\.json$/, /\.css$/, /\.woff2?$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.svg$/, /\.blat$/, /\.dat$/, /\.webmanifest$/ ];
const offlineAssetsExclude = [ /^service-worker(\.[a-z0-9]+)?\.js$/ ];

// The application's base URL is the location of this script.
const baseUrl = new URL('./', self.location).href;
// Cache names include the base URL, so apps with different base paths on the same origin keep their own caches.
const cacheNamePrefix = `offline-cache ${baseUrl} `;
const cacheName = `${cacheNamePrefix}${manifest.version}`;
// The app shell is the app's page without prerendered content. When the server can't be reached,
// it's served for every page, and the app renders the requested page in the browser.
const appShellUrl = new URL(manifest.appShell, baseUrl).href;
// Pages that are rendered on the server even though the rest of the app runs in the browser, such as
// the account pages. They're always loaded from the network.
const serverRoutes = manifest.serverRoutes.map(pattern => new RegExp(pattern, 'i'));

// Fingerprinted URLs are cached on install and never change. Their unfingerprinted labels are
// served from the network when possible, and from the cache when offline.
const offlineAssets = new Map();
const labelUrls = new Map();
for (const asset of manifest.assets) {
    const name = asset.label ?? asset.url;
    if (offlineAssetsInclude.some(pattern => pattern.test(name)) && !offlineAssetsExclude.some(pattern => pattern.test(name))) {
        const url = new URL(asset.url, baseUrl).href;
        offlineAssets.set(url, asset);
        if (asset.label) {
            labelUrls.set(new URL(asset.label, baseUrl).href, url);
        }
    }
}

async function onInstall(event) {
    if (!manifest.offlineSupport) {
        return;
    }

    console.info('Service worker: Install');
    const cache = await caches.open(cacheName);
    await Promise.all([...offlineAssets].map(([url, asset]) => cacheAsset(cache, url, asset)));

    // If the app shell isn't available yet, for example because it requires a signed-in user,
    // it's cached after a later visit.
    await cacheAppShell(cache);
}

async function cacheAsset(cache, url, asset) {
    if (asset.label) {
        // A fingerprinted URL always has the same content, so reuse a copy cached by a previous version.
        const previous = await caches.match(url);
        if (previous) {
            return cache.put(url, previous);
        }
    }

    const response = await fetch(new Request(url, { integrity: asset.hash, cache: 'no-cache' }));
    if (!response.ok) {
        throw new Error(`Failed to cache '${url}': ${response.status}`);
    }

    return cache.put(url, response);
}

// The app shell references the assets of the version that the server runs. Only cache it when that's
// the version this service worker cached, because the server can be updated at any time.
async function cacheAppShell(cache) {
    const response = await fetch(new Request(appShellUrl, { cache: 'no-cache' }));
    if (response.ok && !response.redirected && response.headers.get('blazor-service-worker-version') === manifest.version) {
        await cache.put(appShellUrl, response);
    }
}

async function onActivate(event) {
    console.info('Service worker: Activate');

    // Delete unused caches
    const cacheKeys = await caches.keys();
    await Promise.all(cacheKeys
        .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
        .map(key => caches.delete(key)));

    await self.clients.claim();
}

function onFetch(event) {
    const request = event.request;
    if (!manifest.offlineSupport || request.method !== 'GET' || !request.url.startsWith(baseUrl)) {
        return;
    }

    if (request.mode === 'navigate') {
        event.respondWith(onNavigate(event));
    } else if (offlineAssets.has(request.url)) {
        event.respondWith(cacheFirst(request));
    } else if (labelUrls.has(request.url)) {
        event.respondWith(networkFirst(request, labelUrls.get(request.url)));
    }
}

function isServerRoute(url) {
    const path = new URL(url).pathname.substring(new URL(baseUrl).pathname.length - 1);
    return serverRoutes.some(route => route.test(path));
}

// Pages are always loaded from the server when it's reachable, so they show current data
// and the current user. The app shell is only used when the server can't be reached.
async function onNavigate(event) {
    try {
        const response = await fetch(event.request);

        // Any request that reached the server, including a redirect such as the one after signing out,
        // can change the current user, so keep the app shell up to date.
        event.waitUntil(caches.open(cacheName).then(cacheAppShell));

        return response;
    } catch {
        if (isServerRoute(event.request.url)) {
            return Response.error();
        }

        const cache = await caches.open(cacheName);
        return await cache.match(appShellUrl) ?? Response.error();
    }
}

async function cacheFirst(request) {
    const cache = await caches.open(cacheName);
    return await cache.match(request.url) ?? fetch(request);
}

async function networkFirst(request, cachedUrl) {
    try {
        return await fetch(request);
    } catch {
        const cache = await caches.open(cacheName);
        return await cache.match(cachedUrl) ?? Response.error();
    }
}
