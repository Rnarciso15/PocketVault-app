// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// The vault's icons, drawn here and nowhere else: stroke paths on a 24 x 24 grid, coloured by the text colour of
// whatever holds them. Nothing is fetched, so there is no icon font and no image to allow in the CSP.
const SVG = "http://www.w3.org/2000/svg";

const PATHS = Object.freeze({
    lock: ["M7 10V7a5 5 0 0 1 10 0v3", "M5 10h14v11H5z", "M12 14v3"],
    help: ["M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20Z", "M9.5 9a2.5 2.5 0 1 1 4 2c-1 .7-1.5 1.2-1.5 2.5", "M12 17h.01"],
    grid: ["M4 4h6v6H4z", "M14 4h6v6h-6z", "M4 14h6v6H4z", "M14 14h6v6h-6z"],
    list: ["M8 6h12", "M8 12h12", "M8 18h12", "M4 6h.01", "M4 12h.01", "M4 18h.01"],
    star: ["m12 3 2.8 5.7 6.2.9-4.5 4.4 1.1 6.2-5.6-2.9-5.6 2.9 1.1-6.2L3 9.6l6.2-.9L12 3Z"],
    folder: ["M3 6a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"],
    note: ["M6 3h9l4 4v14H6z", "M14 3v5h5", "M9 13h7", "M9 17h7"],
    document: ["M6 3h9l4 4v14H6z", "M14 3v5h5", "M9 13l3 3 3-3", "M12 10v6"],
    user: ["M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8z", "M4 21a8 8 0 0 1 16 0"],
    copy: ["M9 9h11v11H9z", "M5 15V4h11"],
    eye: ["M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7-10-7-10-7Z", "M12 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6z"],
    "eye-off": ["M3 3l18 18", "M10.6 6.1A9.6 9.6 0 0 1 12 6c6.4 0 10 6 10 6a17 17 0 0 1-3.2 3.9", "M6.2 7.6C3.6 9.4 2 12 2 12s3.6 7 10 7a9.7 9.7 0 0 0 4.2-.9"],
    external: ["M14 4h6v6", "M20 4l-9 9", "M18 14v5H5V6h5"],
    search: ["M11 17a6 6 0 1 0 0-12 6 6 0 0 0 0 12z", "m16 16 4 4"],
    close: ["M6 6l12 12", "M18 6 6 18"],
    back: ["m15 18-6-6 6-6"],
    account: ["M12 12a4 4 0 1 0 0-8 4 4 0 0 0 0 8z", "M4 21a8 8 0 0 1 16 0"],
    settings: ["M12 8a4 4 0 1 0 0 8 4 4 0 0 0 0-8z", "M19.4 15a1.7 1.7 0 0 0 .34 1.88l.06.06-1.7 2.94-.08-.03a1.7 1.7 0 0 0-1.83.38l-.06.06h-3.4l-.02-.08a1.7 1.7 0 0 0-1.24-1.34l-.09-.02-1.7-2.94.06-.06A1.7 1.7 0 0 0 10 14l-.04-.08v-3.4L10 10.5a1.7 1.7 0 0 0 1.35-1.24l.02-.09h3.4l.06.06a1.7 1.7 0 0 0 1.88.34l.06-.03 2.94 1.7-.03.08A1.7 1.7 0 0 0 20 13.15l.06.06v3.4z"],
    plus: ["M12 5v14", "M5 12h14"],
    trash: ["M4 7h16", "M9 7V4h6v3", "M6 7l1 13h10l1-13"],
    pencil: ["M4 20l1-4L16 5l3 3L8 19l-4 1z", "M14 6l3 3"],
    // Mesmo desenho e significado dos ícones do Desktop (Themes/Components.xaml, `PvIcon.*`); ver design-system/guidelines/pt-PT/iconografia.md.
    key: ["M4 15a4 4 0 1 0 8 0 4 4 0 1 0-8 0Z", "M11 12l8.5-8.5", "M16.5 6.5l2.5 2.5"],
    sparkle: ["M11 4l1.7 4.8 4.8 1.7-4.8 1.7L11 17l-1.7-4.8-4.8-1.7 4.8-1.7z", "M18 15l.6 1.4 1.4.6-1.4.6-.6 1.4-.6-1.4-1.4-.6 1.4-.6z"],
    shield: ["M12 3.5l7 2.6v5.4c0 4.3-2.9 7.6-7 9-4.1-1.4-7-4.7-7-9V6.1z"],
    sliders: ["M4 7h9", "M17 7h3", "M13 7a2 2 0 1 1 4 0 2 2 0 1 1-4 0Z", "M4 17h3", "M11 17h9", "M7 17a2 2 0 1 1 4 0 2 2 0 1 1-4 0Z"],
    refresh: ["M19.5 12a7.5 7.5 0 1 1-2.4-5.5", "M19.8 3.4V7h-3.6"],
    share: ["M18 8a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z", "M6 15a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z", "M18 22a3 3 0 1 0 0-6 3 3 0 0 0 0 6Z", "M8.6 13.5l6.8 4", "M15.4 6.5l-6.8 4"],
    chat: ["M5 5h14a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2h-7l-4 3.5V17H5a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2z"],
    // Ícones de edição (notas e documentos).
    save: ["M5 3h11l3 3v15H5z", "M8 3v5h7V3", "M8 21v-7h8v7"],
    undo: ["M9 14 4 9l5-5", "M4 9h10a6 6 0 0 1 0 12h-3"],
    download: ["M12 4v11", "M7 11l5 5 5-5", "M5 20h14"],
    upload: ["M12 16V5", "M7 9l5-5 5 5", "M5 20h14"],
    replace: ["M4 8h13", "M14 4l4 4-4 4", "M20 16H7", "M10 12l-4 4 4 4"],
    bold: ["M7 4h6a4 4 0 0 1 0 8H7z", "M7 12h7a4 4 0 0 1 0 8H7z"],
    italic: ["M14 4h-4", "M14 20h-4", "M15 4l-6 16"],
    heading: ["M6 4v16", "M18 4v16", "M6 12h12"],
    checklist: ["M4 6l1.5 1.5L8 5", "M4 12l1.5 1.5L8 11", "M4 18l1.5 1.5L8 17", "M12 6h8", "M12 12h8", "M12 18h8"],
    quote: ["M5 8h5v5a4 4 0 0 1-4 4", "M14 8h5v5a4 4 0 0 1-4 4"],
    code: ["m8 7-5 5 5 5", "m16 7 5 5-5 5", "m14 4-4 16"],
    strikethrough: ["M4 12h16", "M16.5 7.5C16 6 14.4 5 12.2 5 9.7 5 8 6.2 8 8c0 1.1.6 2 2 2.6", "M8 16.5C8.6 18 10.2 19 12.4 19c2.5 0 4.1-1.2 4.1-3 0-.5-.1-.9-.4-1.3"],
    link: ["M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1 1", "M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1-1"],
    "list-ordered": ["M11 6h9", "M11 12h9", "M11 18h9", "M4 4.5 5.5 4v5", "M4 13.5c0-1.3 3-1.3 3 0 0 1.4-3 1.8-3 3h3", "M4 19h3l-1.5 1.5c1 0 1.5.6 1.5 1.3 0 1-1 1.4-3 1"],
    rule: ["M4 12h16", "M7 6h.01", "M12 6h.01", "M17 6h.01", "M7 18h.01", "M12 18h.01", "M17 18h.01"],
    redo: ["m15 14 5-5-5-5", "M20 9H10a6 6 0 0 0 0 12h3"],
    more: ["M5 12h.01", "M12 12h.01", "M19 12h.01"],
    check: ["m5 12 5 5 9-10"]
});

export const ICON_NAMES = Object.freeze(Object.keys(PATHS));

/// An <svg> for the named icon, or null for a name that is not one of ours. Hidden from assistive technology:
/// the button or label around it carries the name.
export function createIcon(doc, name) {
    const paths = PATHS[name];
    if (!paths) return null;
    const svg = doc.createElementNS(SVG, "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("class", "pv-icon");
    for (const d of paths) {
        const path = doc.createElementNS(SVG, "path");
        path.setAttribute("d", d);
        svg.append(path);
    }
    return svg;
}

/// Fills every [data-pv-icon] placeholder under the root with its icon.
export function hydrateIcons(root, doc = root.ownerDocument) {
    for (const holder of root.querySelectorAll("[data-pv-icon]")) {
        const icon = createIcon(doc, holder.getAttribute("data-pv-icon"));
        if (icon) holder.replaceChildren(icon);
    }
}
