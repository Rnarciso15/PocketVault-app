// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Servidor estático local mínimo (127.0.0.1, só leitura, sem dependências) reutilizado pelos scripts de validação visual.
import { createServer } from "node:http";
import { readFile, stat } from "node:fs/promises";
import { extname, join, normalize, resolve } from "node:path";

const types = { ".html": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8", ".js": "text/javascript; charset=utf-8", ".json": "application/json", ".svg": "image/svg+xml", ".webp": "image/webp", ".png": "image/png", ".jpg": "image/jpeg", ".txt": "text/plain; charset=utf-8", ".xml": "application/xml", ".md": "text/markdown; charset=utf-8", ".woff2": "font/woff2" };

/** @param {string} folder @param {number} port 0 = porta livre  @param {{prefix:string, root:string}} [mount] outra pasta sob um prefixo */
export function startStaticServer(folder, port = 0, mount = null) {
    const root = resolve(folder);
    const mountRoot = mount ? resolve(mount.root) : null;
    const prefix = mount ? "/" + mount.prefix.replace(/^\/+/, "") : null;
    const server = createServer(async (request, response) => {
        try {
            const decoded = decodeURIComponent(new URL(request.url ?? "/", "http://localhost").pathname);
            const mounted = prefix && (decoded === prefix || decoded.startsWith(prefix + "/"));
            const base = mounted ? mountRoot : root;
            const path = normalize(mounted ? decoded.slice(prefix.length) : decoded).replace(/^([/\\])+/, "");
            let file = join(base, path);
            if (!file.startsWith(base)) { response.writeHead(403).end(); return; }
            const info = await stat(file).catch(() => null);
            if (info?.isDirectory()) file = join(file, "index.html");
            const body = await readFile(file);
            response.writeHead(200, { "Content-Type": types[extname(file)] ?? "application/octet-stream", "Cache-Control": "no-store" }).end(body);
        } catch {
            response.writeHead(404, { "Content-Type": "text/plain" }).end("404");
        }
    });
    return new Promise(resolvePromise => server.listen(port, "127.0.0.1", () =>
        resolvePromise({ server, port: server.address().port, close: () => new Promise(r => server.close(r)) })));
}
