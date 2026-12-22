// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Vista «Gerador» do cofre: as mesmas opções do gerador do Desktop. A password gerada só existe no campo desta vista,
// que é removida ao sair ou ao bloquear; copiar passa pelo caminho único de cópia do cofre.
import { generatePassword } from "@pocketvault/browser-core/password-generator/password-generator";
import { t } from "../i18n/i18n.js";

const SETS = Object.freeze([
    ["uppercase", "Maiúsculas (A a Z)", true],
    ["lowercase", "Minúsculas (a a z)", true],
    ["digits", "Números (0 a 9)", true],
    ["symbols", "Símbolos", true],
    ["excludeAmbiguous", "Sem caracteres parecidos (I, l, 1, O, 0)", true]
]);

export function mountGenerator(host, { copy, generate = generatePassword }) {
    const doc = host.ownerDocument;
    const make = (tag, className, text) => {
        const element = doc.createElement(tag);
        if (className) element.className = className;
        if (text !== undefined) element.textContent = text;
        return element;
    };
    const card = make("div", "pv-generator");

    const output = make("output", "pv-generator__value");
    output.setAttribute("aria-live", "polite");
    output.setAttribute("aria-label", t("Password gerada"));

    const actions = make("div", "pv-generator__actions");
    const again = make("button", "pv-button", t("Gerar outra"));
    again.type = "button";
    const take = make("button", "pv-button pv-button--primary", t("Copiar password"));
    take.type = "button";
    actions.append(again, take);

    const lengthRow = make("label", "pv-generator__length");
    const lengthText = make("span", "", t("Comprimento"));
    const range = make("input");
    range.type = "range";
    range.min = "8";
    range.max = "64";
    range.value = "20";
    const lengthValue = make("strong", "", "20");
    lengthRow.append(lengthText, range, lengthValue);

    const boxes = SETS.map(([name, label, checked]) => {
        const row = make("label", "pv-generator__option");
        const box = make("input");
        box.type = "checkbox";
        box.name = name;
        box.checked = checked;
        row.append(box, make("span", "", t(label)));
        return { name, box, row };
    });

    let value = "";
    const refresh = () => {
        lengthValue.textContent = String(range.value);
        const options = { length: Number(range.value) };
        for (const { name, box } of boxes) options[name] = box.checked;
        // Sem nenhum conjunto de caracteres não há password: o gerador recusa e a vista diz o que falta.
        try { value = generate(options); } catch { value = ""; }
        output.textContent = value || t("Escolhe pelo menos um tipo de caracteres.");
        take.disabled = !value;
    };

    again.addEventListener("click", refresh);
    take.addEventListener("click", () => { if (value) void copy(value, "Password"); });
    range.addEventListener("input", refresh);
    for (const { box } of boxes) box.addEventListener("change", refresh);

    card.append(output, actions, lengthRow, ...boxes.map(item => item.row));
    host.append(card);
    refresh();

    return Object.freeze({ dispose() { value = ""; output.textContent = ""; card.remove(); } });
}
