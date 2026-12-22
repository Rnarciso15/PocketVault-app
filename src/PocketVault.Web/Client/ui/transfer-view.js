// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Vista «Importar e exportar» do cofre. O CSV é lido neste browser; o que se lê dele só existe em memória enquanto a
// vista está aberta. Quem cifra e grava é a página do cofre.
import { MAX_IMPORT_BYTES } from "../security/vault-csv-import.js";
import { t, tf } from "../i18n/i18n.js";

export function mountTransfer(host, { plan, run, exportAll }) {
    const doc = host.ownerDocument;
    const make = (tag, className, text) => {
        const element = doc.createElement(tag);
        if (className) element.className = className;
        if (text !== undefined) element.textContent = text;
        return element;
    };
    const card = heading => {
        const section = make("section", "pv-transfer__card");
        section.append(make("h2", "", t(heading)));
        return section;
    };
    const wrap = make("div", "pv-transfer");

    const importCard = card("Importar passwords");
    importCard.append(make("p", "", t("Escolhe um ficheiro CSV exportado do Google, das Passwords da Apple, do Bitwarden ou do KeePassXC. É lido neste browser e não é enviado.")));
    const input = make("input");
    input.type = "file";
    input.accept = ".csv,text/csv";
    input.setAttribute("aria-label", t("Ficheiro CSV a importar"));
    const status = make("p", "pv-transfer__status");
    status.setAttribute("role", "status");
    const go = make("button", "pv-button pv-button--primary", t("Importar"));
    go.type = "button";
    go.hidden = true;
    importCard.append(input, status, go);

    const exportCard = card("Exportar passwords");
    exportCard.append(make("p", "", t("Cria um ficheiro CSV sem cifra. Pede a password principal.")));
    const out = make("button", "pv-button", t("Exportar"));
    out.type = "button";
    out.addEventListener("click", () => void exportAll());
    exportCard.append(out);

    let pending = [];
    let alive = true;
    let reading = 0;
    const clear = () => { pending = []; go.hidden = true; };

    input.addEventListener("change", async () => {
        clear();
        status.textContent = "";
        const file = input.files?.[0];
        if (!file) return;
        const turn = ++reading;
        let result = null;
        let reason = null;
        if (file.size > MAX_IMPORT_BYTES) reason = "too-big";
        else {
            try { result = plan(await file.text()); }
            catch (error) { reason = error?.reason ?? "format"; }
        }
        if (!alive || turn !== reading) return;
        if (result === null) {
            status.textContent = t(reason === "too-big" || reason === "too-many"
                ? "O ficheiro é grande demais: no máximo 5 MB e 5000 linhas."
                : "Não reconheço o formato deste ficheiro.");
            return;
        }
        pending = result.rows.filter(row => row.status === "new").map(row => row.entry);
        status.textContent = tf("Novas: {n}. Repetidas: {d}. Sem nome ou sem password: {i}.", { n: result.counts.new, d: result.counts.duplicate, i: result.counts.invalid });
        go.hidden = pending.length === 0;
    });

    go.addEventListener("click", async () => {
        const rows = pending;
        clear();
        input.disabled = true;
        const result = await run(rows, done => {
            if (alive) status.textContent = tf("A importar {n} de {total}", { n: done, total: rows.length });
            return alive;
        });
        if (!alive) return;
        input.disabled = false;
        input.value = "";
        status.textContent = result.failed
            ? tf("A importação parou. Ficaram guardadas {n} passwords.", { n: result.done })
            : tf("Importadas: {n}. Apaga o ficheiro CSV: não está cifrado.", { n: result.done });
    });

    wrap.append(importCard, exportCard);
    host.append(wrap);

    return Object.freeze({ dispose() { alive = false; clear(); input.value = ""; status.textContent = ""; wrap.remove(); } });
}
