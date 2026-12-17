// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Registers the service worker that only serves the "no connection" page (wwwroot/sw.js). It needs a
// secure context, so over plain HTTP or where there is no service worker it does nothing.
export function registerOfflinePage(environment = globalThis) {
    const worker = environment.navigator?.serviceWorker;
    if (!worker || environment.isSecureContext !== true) return Promise.resolve(false);
    return worker.register("/sw.js", { scope: "/" }).then(() => true, () => false);
}
