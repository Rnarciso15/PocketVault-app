// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// The service worker of PocketVault Web, and deliberately almost nothing.
//
// The vault cannot work without the server: what the browser holds is the master password's Argon2id
// key for one session, and the ciphertext comes from the server every time. So there is nothing here to
// make faster or to keep offline, and a persistent cache of anything the server returns would be a copy of
// data the invariants say must not be left behind. The only thing kept is one static page, the same for
// everyone, that says why nothing opens when the server cannot be reached.
//
//   - It caches /offline.html and the three stylesheets that page needs, once, at install.
//   - It answers a *navigation* that fails with that page, and serves those four files, by exact path,
//     from the cache. The stylesheets the site itself links are fingerprinted, so these raw paths
//     are only ever asked for by the offline page.
//   - It touches nothing else: scripts, the API, the replica, images, other origins, and every
//     response that succeeds go through the browser untouched.
//   - It never calls put() or add() after install.
// Mudar o nome da cache força a reinstalação e uma cache nova.
const CACHE = "pocketvault-offline-v3";
const OFFLINE = "/offline.html";
const SHELL = [OFFLINE, "/design-tokens.css", "/tokens.css", "/app.css"];

self.addEventListener("install", event => {
    event.waitUntil(caches.open(CACHE).then(cache => cache.addAll(SHELL)).then(() => self.skipWaiting()));
});

self.addEventListener("activate", event => {
    event.waitUntil(
        caches.keys()
            .then(names => Promise.all(names.filter(name => name !== CACHE).map(name => caches.delete(name))))
            .then(() => self.clients.claim()));
});

self.addEventListener("fetch", event => {
    const request = event.request;
    if (request.method !== "GET") return;

    // Administração mantém a resposta de rede; nunca recebe o shell offline do cofre.
    const url = new URL(request.url);
    if (url.origin === self.location.origin && (url.pathname === "/admin" || url.pathname.startsWith("/admin/")
        || url.pathname === "/api/admin" || url.pathname.startsWith("/api/admin/"))) return;

    if (request.mode === "navigate") {
        event.respondWith(fetch(request).catch(() => caches.match(OFFLINE)));
        return;
    }

    // Without this the offline page would arrive with no stylesheet, because the server is the thing
    // that cannot be reached.
    if (url.origin === self.location.origin && SHELL.includes(url.pathname)) {
        event.respondWith(caches.match(url.pathname).then(hit => hit || fetch(request)));
    }
});
