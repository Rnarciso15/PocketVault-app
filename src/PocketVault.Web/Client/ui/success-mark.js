// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Visto de sucesso: um <svg> decorativo (aria-hidden) cujo traço é desenhado em CSS (stroke-dashoffset). O texto de estado
// ao lado, com o seu role/aria-live, continua a ser o que os leitores de ecrã anunciam; o visto nunca tem texto.
import { createIcon } from "./icons.js";

export function createSuccessMark(doc) {
    if (typeof doc?.createElementNS !== "function") return null;
    const mark = createIcon(doc, "check");
    if (!mark) return null;
    mark.setAttribute("class", "pv-icon pv-check");
    // pathLength=1 permite que o CSS desenhe o traço com dasharray/dashoffset 1 → 0, sem medir nada em JavaScript.
    for (const path of mark.querySelectorAll("path")) path.setAttribute("pathLength", "1");
    return mark;
}
