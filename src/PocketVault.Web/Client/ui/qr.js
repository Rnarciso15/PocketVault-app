// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Draws a QR code from the rows of modules the server produced ('1' dark, '0' light).
//
// It is built with DOM calls and SVG attributes only, no inline style and no data: image, so the
// Content-Security-Policy (style-src 'self', img-src 'self') is untouched. Colours come from classes in
// app.css, which take them from the design tokens. The dark modules are one path, one run per row.
const SVG = "http://www.w3.org/2000/svg";
const MAXIMUM_SIZE = 200;

/// The rows as a validated square, or null. The server is trusted for what it is, but this is drawn from
/// a network response, and a malformed one must draw nothing rather than something odd.
export function readModules(rows) {
    if (!Array.isArray(rows) || rows.length === 0 || rows.length > MAXIMUM_SIZE) return null;
    const size = rows.length;
    for (const row of rows) if (typeof row !== "string" || row.length !== size || !/^[01]+$/.test(row)) return null;
    return rows;
}

export function pathOf(rows) {
    const parts = [];
    rows.forEach((row, y) => {
        for (let x = 0; x < row.length;) {
            if (row[x] !== "1") { x += 1; continue; }
            let end = x;
            while (end < row.length && row[end] === "1") end += 1;
            parts.push(`M${x} ${y}h${end - x}v1h-${end - x}z`);
            x = end;
        }
    });
    return parts.join("");
}

export function drawQr(container, rows, doc = container.ownerDocument) {
    container.replaceChildren();
    const modules = readModules(rows);
    if (modules === null) return false;

    const size = modules.length;
    const svg = doc.createElementNS(SVG, "svg");
    svg.setAttribute("viewBox", `0 0 ${size} ${size}`);
    svg.setAttribute("role", "img");
    svg.setAttribute("aria-label", "Código QR para o Authenticator");
    svg.setAttribute("shape-rendering", "crispEdges");

    const light = doc.createElementNS(SVG, "rect");
    light.setAttribute("width", String(size));
    light.setAttribute("height", String(size));
    light.setAttribute("class", "qr-light");

    const dark = doc.createElementNS(SVG, "path");
    dark.setAttribute("d", pathOf(modules));
    dark.setAttribute("class", "qr-dark");

    svg.append(light, dark);
    container.append(svg);
    return true;
}
