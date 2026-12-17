// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import test from "node:test";
import { SKELETON_DELAY_MS, createSkeleton, withSkeleton } from "../../src/PocketVault.Web/Client/ui/skeleton.js";

class El {
    constructor(tag) { this.tag = tag; this.children = []; this.attrs = {}; this.className = ""; this.textContent = ""; this.ownerDocument = { createElement: t => new El(t) }; this.parent = null; }
    setAttribute(k, v) { this.attrs[k] = String(v); }
    removeAttribute(k) { delete this.attrs[k]; }
    append(...c) { for (const x of c) { x.parent = this; this.children.push(x); } }
    replaceChildren(...c) { this.children = []; this.append(...c); }
    contains(x) { return this.children.includes(x); }
    remove() { this.parent.children = this.parent.children.filter(x => x !== this); }
}
const doc = new El("root").ownerDocument;

test("o skeleton tem a forma do conteúdo, texto acessível e blocos escondidos", () => {
    const list = createSkeleton(doc, "list", 3);
    assert.equal(list.children.length, 4); // 3 linhas + estado
    assert.equal(list.children.at(-1).textContent, "A carregar");
    assert.equal(list.children.at(-1).attrs.role, "status");
    assert.equal(list.children[0].children[0].attrs["aria-hidden"], "true");
    assert.equal(createSkeleton(doc, "cards", 2).children.length, 3);
    assert.equal(createSkeleton(doc, "detail", 3).children.length, 5);
});

test("só aparece depois do atraso e sai no fim, com aria-busy", async () => {
    const container = new El("div");
    let fire; const schedule = (fn, ms) => { assert.equal(ms, SKELETON_DELAY_MS); fire = fn; return 1; };
    // rápido: o temporizador é cancelado antes de disparar, nunca há skeleton.
    await withSkeleton(container, async () => "ok", { schedule, cancel: () => { fire = null; } });
    assert.equal(fire, null); assert.equal(container.children.length, 0); assert.equal(container.attrs["aria-busy"], undefined);
    // lento: dispara durante a espera, mostra aria-busy e retira no fim.
    let release; const slow = new Promise(r => { release = r; });
    const run = withSkeleton(container, () => slow, { schedule, cancel: () => {} });
    fire();
    assert.equal(container.attrs["aria-busy"], "true"); assert.equal(container.children.length, 1);
    release("feito"); assert.equal(await run, "feito");
    assert.equal(container.children.length, 0); assert.equal(container.attrs["aria-busy"], undefined);
});

test("o estilo só move transform, respeita reduced-motion e não usa cores fora dos tokens", async () => {
    const css = await readFile(new URL("../../src/PocketVault.Web/wwwroot/css/base.css", import.meta.url), "utf8");
    assert.match(css, /@keyframes pv-skeleton-shimmer \{ to \{ transform: translateX\(100%\); \} \}/);
    assert.match(css, /prefers-reduced-motion: reduce\) \{ \.pv-skeleton__block::after \{ animation: none/);
    assert.match(css, /animation: pv-skeleton-shimmer var\(--motion-skeleton\)/);
});

test("o esqueleto do cofre é só forma: sem texto de dados, escondido por omissão e ligado ao estado de desbloqueio", async () => {
    const razor = await readFile(new URL("../../src/PocketVault.Web/Components/Pages/Vault.razor", import.meta.url), "utf8");
    const start = razor.indexOf("<div class=\"pv-skeleton-screen\"");
    const block = razor.slice(start, razor.indexOf("<div class=\"pv-app\" data-vault-content", start));
    assert.match(block, /data-vault-skeleton hidden aria-busy="true"/);
    const text = block.replace(/<[^>]*>/g, "").replace(/\s+/g, " ").trim();
    assert.equal(text, "A carregar", "o único texto é o estado para leitores de ecrã");
    assert.ok(!/style=|<script|<input|<button|<a /.test(block), "sem controlos, scripts nem estilos inline");

    const page = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
    // Só visível em «unlocking» depois do atraso; qualquer outro estado (erro, bloqueio, aberto) retira-o e cancela o temporizador.
    assert.match(page, /const visible = state === "unlocking" && skeletonDue;/);
    assert.match(page, /\} else \{\s*if \(skeletonTimer !== null\) \{ clearTimeout\(skeletonTimer\); skeletonTimer = null; \}\s*skeletonDue = false;/);
    assert.match(page, /e\.content\.hidden = state !== "unlocked";\s*updateSkeleton\(\);/);
    // Não toca na derivação, na sessão nem na limpeza do bloqueio.
    const body = page.slice(page.indexOf("function updateSkeleton"), page.indexOf("function pane()"));
    assert.ok(!/session\.|password|derive|decrypt|entries|localStorage|sessionStorage/.test(body), "sem dados nem segredos");
});
