// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { createHash } from "node:crypto";
import { resolveServiceIcon, renderServiceIcon } from "../../branding/services/service-icon.js";

test("a marca depende do domínio normalizado, sem reconhecer nomes ou substrings", () => {
    for (const url of ["codeberg.org", "https://www.codeberg.org/in/example", "https://CODEBERG.ORG.:443/", "https://codeberg.org/"]) {
        assert.equal(resolveServiceIcon("Nome livre", url).image, "codeberg.org.png");
    }
    for (const url of ["https://codeberg.org.example.test", "https://notcodeberg.org", "https://codeberg.org@evil.test", "https://evil.test@codeberg.org", "javascript://codeberg.org", "https://codeberg.org:invalid", "https://cоdeberg.org", "", null]) {
        assert.equal(resolveServiceIcon("Codeberg", url).image, null);
    }
});

test("entradas hostis ou malformadas nunca produzem uma marca nem lançam exceções", () => {
    const hostile = [
        "https://xn--cdeberg-5ve.org", "https://code%2eberg.org.evil.test", "https://codeberg.org%2eevil.test",
        "https://www.www.codeberg.org", "https://evil.codeberg.org", "ftp://codeberg.org", "file:///codeberg.org",
        "https://[::1]/codeberg.org", "https://127.0.0.1/codeberg.org",
        "https://codeberg.org\u0000.evil.test", "https://codeberg .org", `https://${"a".repeat(10_000)}.codeberg.org.evil.test`,
        "https://localhost", "   ", "https://.", undefined, 42, {}, []
    ];
    for (const url of hostile) assert.equal(resolveServiceIcon("Codeberg", url).image, null, String(url).slice(0, 60));
    // O que o browser também trataria como o mesmo anfitrião continua a ser reconhecido (parser WHATWG), nunca por substring.
    for (const url of ["HTTPS://CODEBERG.ORG/", "https://code%62erg.org", "  https://codeberg.org/path?q=https://evil.test  ", "https://codeberg.org:8443/x#frag", "//codeberg.org", "https:///codeberg.org"])
        assert.equal(resolveServiceIcon("x", url).image, "codeberg.org.png", url);
});

test("o ícone só usa o recurso local e volta ao monograma se o ficheiro faltar", () => {
    const element = { children: [], setAttribute() {}, replaceChildren() { for (const child of this.children) child.parentNode = null; this.children = []; }, append(child) { child.parentNode = this; this.children.push(child); } };
    let onError;
    const document = { createElement: () => ({ addEventListener: (_, callback) => { onError = callback; } }) };
    renderServiceIcon(element, document, "Conta", "https://codeberg.org/in/synthetic");
    assert.equal(element.children[0].src, "/images/services/icons.svg#codeberg.org");
    onError();
    assert.deepEqual(element.children, []);
    assert.equal(element.textContent, "C");
    renderServiceIcon(element, document, "Outra", "https://codeberg.org");
    const staleError = onError;
    element.replaceChildren();
    element.textContent = "";
    staleError();
    assert.equal(element.textContent, "", "uma resposta tardia não repõe texto depois da limpeza");
    renderServiceIcon(element, document, "Outra", "https://unknown.example.test/private");
    assert.deepEqual(element.children, []);
});

test("o mesmo domínio mantém o monograma e a cor nas plataformas, sem depender do nome", () => {
    assert.equal(resolveServiceIcon("A", "https://unknown.example.test/x").className,
        resolveServiceIcon("B", "unknown.example.test").className);
    assert.notEqual(resolveServiceIcon("SNS", "sns.gov.pt").className,
        resolveServiceIcon("Outro", "outro.gov.pt").className);
    assert.equal(resolveServiceIcon("Conta", null).initial, "C");
});

test("só os subdomínios aprovados recebem o recurso; marcas sem uso confirmado ficam em monograma", () => {
    assert.equal(resolveServiceIcon("Godot", "https://forum.godotengine.org").image, "godotengine.org.png");
    assert.equal(resolveServiceIcon("Godot", "https://other.godotengine.org").image, null);
    assert.equal(resolveServiceIcon("SourceHut", "https://git.sr.ht").image, "sr.ht.png");
    assert.equal(resolveServiceIcon("SourceHut", "https://other.sr.ht").image, null);
    for (const domain of ["linkedin.com", "microsoft.com", "x.com"]) assert.equal(resolveServiceIcon("Conta", domain).image, null);
});

test("os seis recursos aprovados mantêm a proveniência e os hashes, sem imagens extra", () => {
    const root = new URL("../../branding/services/", import.meta.url);
    const data = JSON.parse(readFileSync(new URL("catalog.json", root), "utf8"));
    const images = [...new Set(data.brands.map(b => b.image).filter(Boolean))].sort();
    assert.equal(images.length, 6);
    assert.deepEqual(readdirSync(root).filter(n => n.endsWith(".png")).sort(), images);
    for (const file of images) {
        const provenance = data.provenance[file];
        assert.ok(provenance.licence && provenance.upstreamEvidence && provenance.terms);
        assert.equal(createHash("sha256").update(readFileSync(new URL(file, root))).digest("hex"), provenance.sha256);
    }
});
