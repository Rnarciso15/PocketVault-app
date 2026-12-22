// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createMotion } from "../../src/PocketVault.Web/Client/ui/motion.js";

// Decisões de movimento de 2026-12-19 no cofre Web: fade da pesquisa (100 ms), salto da estrela, fade cruzado do avatar,
// gaveta em folha no ecrã estreito, «Anular» (5 s), progresso real do envio e «Copiado». Tudo a 0 ms com movimento reduzido.
const web = new URL("../../src/PocketVault.Web/", import.meta.url);
const read = path => readFileSync(new URL(path, web), "utf8").replace(/\r\n/g, "\n");
const page = read("Client/security/vault-page.js");
const razor = read("Components/Pages/Vault.razor");
const pack = read("wwwroot/css/motion-pack.css");
const tokens = read("wwwroot/tokens.css");

function fakeElement() {
    const element = { calls: [], removed: false, animate(keyframes, timing) { const animation = { keyframes, timing, cancel() {} }; element.calls.push(animation); return animation; }, remove() { element.removed = true; } };
    return element;
}
const durations = { "--motion-search-fade": 0.1, "--motion-crossfade": 0.12, "--motion-pop": 0.2, "--motion-layer-in": 0.18, "--motion-layer-out": 0.12, "--motion-sheet-out": 0.16 };
const motionWith = (overrides = {}, narrow = false) => createMotion({ readDuration: name => overrides[name] ?? durations[name] ?? 0, readToken: () => "linear", isNarrow: () => narrow });

test("pesquisa: só os itens que entram fazem fade de 100 ms, sem atraso (nunca cascata por tecla) e sem tocar nos que saem", () => {
    const motion = motionWith();
    const items = [fakeElement(), fakeElement(), fakeElement()];
    assert.equal(motion.fadeIn(items), 3);
    for (const item of items) {
        assert.equal(item.calls.length, 1);
        assert.equal(item.calls[0].timing.duration, 100);
        assert.equal(item.calls[0].timing.delay, undefined, "sem atraso entre itens");
        assert.deepEqual(item.calls[0].keyframes, [{ opacity: 0 }, { opacity: 1 }], "só opacidade: nada desliza nem encolhe");
    }
    assert.equal(motionWith({ "--motion-search-fade": 0 }).fadeIn(items), 0, "com movimento reduzido nada se anima");
    assert.equal(items[0].calls.length, 1);
});

test("a lista só anima os que ficam novos: guarda as chaves anteriores por vista e sessão", () => {
    assert.match(page, /motion\.fadeIn\?\.\(options\.filter\(tile => !renderedList\.keys\.has\(tile\.getAttribute\("data-key"\)\)\)\)/);
    assert.match(page, /!cascaded && renderedList\.view === viewKey && renderedList\.generation === generation/, "não se junta à cascata do desbloqueio");
});

test("estrela: salto com mola só ao ficar favorita, e 0 ms com movimento reduzido", () => {
    const motion = motionWith();
    const star = fakeElement();
    motion.pop(star);
    assert.equal(star.calls.length, 1);
    assert.equal(star.calls[0].timing.duration, 200);
    assert.ok(star.calls[0].keyframes.some(frame => frame.scale > 1), "sobe acima de 1 e volta");
    assert.equal(star.calls[0].keyframes.at(-1).scale, 1);
    const still = fakeElement();
    assert.equal(motionWith({ "--motion-pop": 0 }).pop(still), null);
    assert.equal(still.calls.length, 0);
    assert.match(page, /if \(on\) motion\.pop\?\.\(/, "só ao ligar");
});

test("avatar: fade cruzado de 120 ms; o fantasma da imagem antiga é sempre removido, também sem movimento", () => {
    const motion = motionWith();
    const next = fakeElement(), previous = fakeElement();
    assert.equal(motion.crossfade(next, previous), true);
    assert.equal(next.calls[0].timing.duration, 120);
    assert.equal(previous.calls[0].timing.duration, 120);
    assert.deepEqual(previous.calls[0].keyframes, [{ opacity: 1 }, { opacity: 0 }]);
    previous.calls[0].onfinish();
    assert.equal(previous.removed, true);
    const ghost = fakeElement();
    assert.equal(motionWith({ "--motion-crossfade": 0 }).crossfade(fakeElement(), ghost), false);
    assert.equal(ghost.removed, true, "movimento reduzido: troca direta, sem fantasma");
    assert.match(read("Client/security/account-page.js"), /motion\.crossfade\(elements\.photo, ghost\)/);
    assert.match(read("Client/security/account-page.js"), /ghost\.setAttribute\("aria-hidden", "true"\)/);
    assert.match(read("Client/entries/account.js"), /createAccountPageCoordinator\(root, \{ motion: createMotion\(\), onEmailConfirmed/);
});

test("ecrã estreito: a gaveta de entrada sobe de baixo como uma folha; em ecrã largo continua a entrar pela direita", () => {
    const wide = fakeElement(), narrow = fakeElement();
    motionWith({}, false).drawer(wide);
    motionWith({}, true).drawer(narrow);
    assert.equal(wide.calls[0].keyframes[0].translate, "24px 0");
    assert.equal(narrow.calls[0].keyframes[0].translate, "0 24px");
    let left = 0;
    motionWith({}, true).leave(narrow, () => { left++; }, "end");
    assert.equal(narrow.calls.at(-1).keyframes[1].translate, "0 24px", "sai para baixo no ecrã estreito");
    assert.equal(narrow.calls.at(-1).timing.duration, 160);
});

test("«Anular»: o apagamento no servidor só é pedido passados 5 s e «Anular» cancela o temporizador", () => {
    assert.match(page, /const UNDO_MS = 5000;/);
    const deleteEntry = /function deleteEntry\(target\) \{([\s\S]*?)\n    \}\n/.exec(page)?.[1] ?? "";
    assert.ok(deleteEntry.length > 0);
    assert.doesNotMatch(deleteEntry, /\.remove\(/, "apagar nunca chama o servidor de imediato");
    assert.match(deleteEntry, /pending\.timer = schedule\(\(\) => \{ void commitPendingDelete\(pending\); \}, UNDO_MS\)/);
    assert.match(deleteEntry, /shrinkTile\(target\.id\)/, "o item encolhe e sai");
    const undo = /function undoPendingDelete\(\) \{([\s\S]*?)\n    \}\n/.exec(page)?.[1] ?? "";
    assert.match(undo, /clearTimer\(pending\.timer\)/);
    assert.doesNotMatch(undo, /entriesClient/, "anular não toca no servidor: os dados nunca foram apagados");
    assert.match(undo, /byName\(\[\.\.\.entries\.filter\(item => item\.id !== pending\.id\), pending\.target\]\)/);
});

test("«Anular»: bloquear, sair ou fechar a página conclui o pedido já e solta o conteúdo; falhas devolvem o registo à lista", () => {
    assert.match(page, /function locked\(message = "", revoke = true\) \{\n        flushPendingDelete\(\);/);
    assert.match(page, /addEventListener\?\.\("pagehide", flushPendingDelete\)/);
    assert.match(page, /const target = releaseTarget \? null : pending\.target;\n        pending\.target = null;/);
    assert.match(page, /if \(pendingDelete !== pending\) return;/, "um pedido só se conclui uma vez");
    assert.match(page, /flushPendingDelete\(\);\n        entries = entries\.filter/, "um segundo apagamento conclui o primeiro");
    const commit = /async function commitPendingDelete[\s\S]*?\n    \}\n/.exec(page)?.[0] ?? "";
    assert.match(commit, /restore\(/, "se o servidor falhar o registo volta à lista (nada se perde)");
    assert.match(commit, /entriesClient\.remove\(pending\.vaultId, current\.recordId, current\.revision\)/);
});

test("o aviso «Anular» é anunciado (role=status), tem botão de 44 px e não usa estilos em linha", () => {
    const markup = /<div class="pv-undo"[\s\S]*?<\/div>/.exec(razor)?.[0] ?? "";
    assert.match(markup, /data-vault-undo-text role="status" aria-live="polite"/);
    assert.match(markup, /<button type="button" class="pv-undo__action" data-vault-undo-action>Anular<\/button>/);
    assert.doesNotMatch(markup, /\sstyle=/);
    assert.match(read("wwwroot/css/workspace.css"), /\.pv-undo__action \{ min-height: 44px; min-width: 44px;/);
    assert.match(read("Client/i18n/en-messages.js"), /"Anular": "Undo"/);
});

test("envio de documentos: a barra usa o progresso real dos blocos e conclui com o visto e texto de estado", () => {
    assert.match(page, /onProgress: \(\{ uploadedBytes, totalBytes \}\) =>/);
    assert.match(page, /e\.uploadBar\.value = percent;/);
    assert.match(page, /finishUploadProgress\(true\)/);
    assert.match(page, /e\.uploadText\.prepend\(mark\)/, "o visto é o mesmo SVG decorativo");
    const markup = /<div class="pv-upload"[\s\S]*?<\/div>/.exec(razor)?.[0] ?? "";
    assert.match(markup, /<progress class="pv-upload__bar"[^>]*max="100" value="0" aria-label="Progresso do envio do documento"/);
    assert.match(markup, /role="status" aria-live="polite"/);
    assert.doesNotMatch(markup, /\sstyle=/);
    assert.doesNotMatch(page, /uploadBar\.style|\.style\.(width|setProperty)/, "a CSP proíbe estilos em linha: só o atributo value");
});

test("copiar: texto «Copiado», visto e pulso verde, 2,5 s; sem movimento só muda a cor/estado", () => {
    assert.match(page, /const COPY_NOTICE_MS = 2500;/);
    assert.match(page, /t\("Copiado\."\), true\)/);
    assert.match(read("Client/i18n/en-messages.js"), /"Copiado\.": "Copied\."/);
    assert.match(pack, /@keyframes pv-feedback-glow \{\s*from \{ background-color: color-mix\(in srgb, var\(--success\) 30%, transparent\); \}/);
    assert.match(pack, /\.pv-feedback\.is-positive \{\s*animation: pv-feedback-pulse [^,]+, pv-feedback-glow/);
});

test("movimento reduzido: os tokens novos valem 0 ms e o aviso e a barra ficam estáticos", () => {
    const reduce = tokens.slice(tokens.indexOf("@media (prefers-reduced-motion: reduce)"));
    for (const name of ["search-fade", "crossfade", "pop", "progress"]) assert.match(reduce, new RegExp(`--motion-${name}:\\s*0ms`));
    assert.match(tokens, /--motion-search-fade:\s*100ms/);
    assert.match(tokens, /--motion-crossfade:\s*var\(--pv-motion-duration-exit\)/, "120 ms");
    const reducePack = pack.slice(pack.lastIndexOf("@media (prefers-reduced-motion: reduce)"));
    assert.match(reducePack, /\.pv-undo,\s*\.pv-upload,/);
    assert.match(reducePack, /animation:\s*none/);
    const noPreference = pack.slice(0, pack.lastIndexOf("@media (prefers-reduced-motion: reduce)"));
    assert.match(noPreference, /\.pv-undo:not\(\[hidden\]\) \{\s*animation: pv-undo-in/);
});

test("bloqueio e desbloqueio: o painel faz fade curto e a lista entra em cascata uma só vez por vista", () => {
    assert.match(page, /motion\.enter\(localMode \? e\.localChecking/);
    assert.match(page, /!cascadedViews\.has\(viewKey\)/);
    assert.match(page, /motion\.cascade\(options\)/);
});
