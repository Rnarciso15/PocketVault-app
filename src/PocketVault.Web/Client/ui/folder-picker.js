// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
export function createFolderPicker(select, input, custom, onChange) {
    let choices = new Map();
    const doc = select.ownerDocument;
    const option = (value, text) => {
        const node = doc.createElement("option");
        node.value = value;
        node.textContent = text;
        return node;
    };
    select.addEventListener("change", () => {
        custom.hidden = select.value !== "new";
        input.value = choices.get(select.value) ?? "";
        onChange();
        if (!custom.hidden) input.focus();
    });
    return {
        refresh(names) {
            const found = new Map();
            for (const name of [...names, input.value]) {
                if (typeof name === "string" && name.trim() && !found.has(name.toLocaleLowerCase()))
                    found.set(name.toLocaleLowerCase(), name);
            }
            choices = new Map([...found.values()].sort((a, b) => a.localeCompare(b))
                .map((name, index) => [`folder-${index}`, name]));
            select.replaceChildren(option("", "Sem pasta"),
                ...[...choices].map(([value, name]) => option(value, name)), option("new", "Nova pasta…"));
            select.value = [...choices].find(([, name]) => name.toLocaleLowerCase() === input.value.toLocaleLowerCase())?.[0] ?? "";
            custom.hidden = true;
        },
        clear() {
            choices.clear();
            select.replaceChildren();
            input.value = "";
            custom.hidden = true;
        }
    };
}
