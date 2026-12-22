// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// /account é a página mais o componente partilhado com o cofre: os testes de markup leem os dois como um só.
import { readFileSync } from "node:fs";

const panels = readFileSync(new URL("../../src/PocketVault.Web/Components/Account/AccountPanels.razor", import.meta.url), "utf8")
    .replace(/\r\n/g, "\n").replace(/^[\s\S]*?BetaAccessOptions Beta\n\n/, "").trimEnd();

export const expandAccountPanels = markup =>
    markup.replace(/[ \t]*<PocketVault\.Web\.Components\.Account\.AccountPanels \/>/, () => panels);
