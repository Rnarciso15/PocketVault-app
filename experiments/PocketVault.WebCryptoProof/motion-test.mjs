// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createMotion } from "../../src/PocketVault.Web/Client/ui/motion.js";

function element() {
    return {
        calls: [],
        animate(keyframes, options) {
            const animation = { canceled: false, cancel() { this.canceled = true; this.oncancel?.(); } };
            this.calls.push({ keyframes, options, animation });
            return animation;
        }
    };
}
// Os valores vêm dos tokens --motion-*; o teste fixa os números do contrato (160/180 a entrar, 120 a sair).
const durations = { "--motion-enter": .16, "--motion-layer-in": .18, "--motion-layer-out": .12 };
const tokens = { "--motion-ease-enter": "cubic-bezier(0.22, 1, 0.36, 1)", "--motion-ease-exit": "cubic-bezier(0.4, 0, 1, 1)", "--motion-scale-dialog": "0.98" };
const make = (overrides = {}) => createMotion({ readDuration: name => durations[name], readToken: name => tokens[name], ...overrides });
{
    const target = element();
    const motion = make();
    motion.enter(target);
    assert.equal(target.calls.length, 1);
    assert.deepEqual(target.calls[0].keyframes, [{ opacity: 0, translate: "0 4px" }, { opacity: 1, translate: "0 0" }]);
    assert.equal(target.calls[0].options.duration, 160);
    assert.equal(target.calls[0].options.easing, tokens["--motion-ease-enter"], "a curva de entrada vem do token, não de ease-out");
    assert.equal(target.calls[0].options.fill, "none", "a animação não deixa estilos persistentes");
    motion.layer(target);
    assert.equal(target.calls[0].animation.canceled, true, "uma transição nova cancela apenas a anterior deste módulo");
    assert.equal(target.calls[1].options.duration, 180);
    assert.equal(target.calls[1].options.easing, tokens["--motion-ease-enter"]);
    target.calls[0].animation.onfinish();
    motion.enter(target);
    assert.equal(target.calls[1].animation.canceled, true, "um evento tardio não remove a transição nova");
}
{
    // Saída de 120 ms, curva de saída do token, e o chamador só continua quando termina.
    const target = element();
    let done = 0;
    make().leave(target, () => { done += 1; });
    assert.equal(target.calls.length, 1);
    assert.deepEqual(target.calls[0].keyframes, [{ opacity: 1, translate: "0 0" }, { opacity: 0, translate: "0 4px" }]);
    assert.equal(target.calls[0].options.duration, 120);
    assert.equal(target.calls[0].options.easing, tokens["--motion-ease-exit"]);
    assert.equal(done, 0, "o fim só chega quando a animação acaba");
    target.calls[0].animation.onfinish();
    assert.equal(done, 1);
    assert.equal(target.calls[0].animation.canceled, true, "depois do fim o estado final já está no DOM e a animação sai");
    assert.equal(done, 1, "cancelar a seguir ao fim não repete o fim");
}
{
    // Sem `finish` (separador sem desenho) a saída conclui por um temporizador; nunca duas vezes e nunca depois de cancelada.
    const timers = [];
    const motion = make({ setTimeout: (callback, milliseconds) => (timers.push({ callback, milliseconds, cleared: false }), timers.length - 1), clearTimeout: handle => { timers[handle].cleared = true; } });
    const target = element();
    let done = 0;
    motion.leave(target, () => { done += 1; });
    assert.equal(timers.length, 1);
    assert.ok(timers[0].milliseconds > 120 && timers[0].milliseconds <= 250, "o temporizador cobre os 120 ms com uma folga curta");
    timers[0].callback();
    assert.equal(done, 1);
    target.calls[0].animation.onfinish?.();
    assert.equal(done, 1, "o `finish` tardio não repete o fim");
    const second = element();
    motion.leave(second, () => { done += 1; });
    motion.layer(second);
    assert.equal(timers[1].cleared, true, "uma saída cancelada limpa o temporizador");
    timers[1].callback();
    assert.equal(done, 1, "e o temporizador já não a conclui");
    const third = element();
    motion.layer(third);
    assert.equal(timers.length, 2, "só as saídas têm temporizador");
}
{
    // Uma entrada nova interrompe a saída sem a concluir: a gaveta não se esvazia por baixo do utilizador.
    const target = element();
    let done = 0;
    const motion = make();
    motion.leave(target, () => { done += 1; });
    motion.layer(target);
    assert.equal(target.calls[0].animation.canceled, true);
    assert.equal(done, 0, "uma saída cancelada não chama o fim");
}
{
    // O diálogo entra com a escala do token e sai como as restantes camadas.
    const target = element();
    make().dialog(target);
    assert.deepEqual(target.calls[0].keyframes, [{ opacity: 0, scale: 0.98 }, { opacity: 1, scale: 1 }]);
    assert.equal(target.calls[0].options.duration, 180);
    assert.equal(target.calls[0].options.easing, tokens["--motion-ease-enter"]);
    assert.equal(target.calls[0].options.fill, "none");
    assert.equal(target.calls.length, 1, "sem showModal não há escurecimento para animar");
}
{
    // Num <dialog> modal o escurecimento por trás acompanha a entrada e a saída, com o mesmo tempo e a mesma curva.
    const target = Object.assign(element(), { showModal() {} });
    const motion = make();
    motion.dialog(target);
    assert.equal(target.calls.length, 2);
    assert.deepEqual(target.calls[1].keyframes, [{ opacity: 0 }, { opacity: 1 }]);
    assert.equal(target.calls[1].options.pseudoElement, "::backdrop");
    assert.equal(target.calls[1].options.duration, 180);
    let done = 0;
    motion.leave(target, () => { done += 1; });
    assert.equal(target.calls[0].animation.canceled && target.calls[1].animation.canceled, true, "a saída substitui a entrada e o seu escurecimento");
    assert.deepEqual(target.calls[3].keyframes, [{ opacity: 1 }, { opacity: 0 }]);
    assert.equal(target.calls[3].options.duration, 120);
    assert.equal(target.calls[3].options.easing, tokens["--motion-ease-exit"]);
    target.calls[2].animation.onfinish();
    assert.equal(done, 1);
    assert.equal(target.calls[3].animation.canceled, true, "o escurecimento sai com o diálogo");
}
{
    // Movimento reduzido (0 ms) ou nada que animar: sem animações, e o fim é imediato e síncrono.
    const target = element();
    const motion = make({ readDuration: () => 0 });
    let done = 0;
    motion.enter(target);
    motion.layer(target);
    motion.dialog(target);
    motion.leave(target, () => { done += 1; });
    motion.enter(null);
    motion.layer({});
    let doneWithoutAnimate = 0;
    motion.leave({}, () => { doneWithoutAnimate += 1; });
    motion.leave(null, () => { doneWithoutAnimate += 1; });
    assert.equal(target.calls.length, 0, "com movimento reduzido não há animações");
    assert.equal(done, 1, "sem animação o fim é chamado de imediato");
    assert.equal(doneWithoutAnimate, 2, "sem API de animação o fim também é imediato");
    motion.leave(target);
}
{
    // Leitura real: tudo vem de getComputedStyle sobre o elemento raiz, uma única fonte para durações e curvas.
    const previousDocument = globalThis.document, previousStyle = globalThis.getComputedStyle;
    const root = {}, target = element(), read = [];
    globalThis.document = { documentElement: root, querySelector: () => { throw new Error("já não há segundo âmbito"); } };
    globalThis.getComputedStyle = scope => ({ getPropertyValue: name => { read.push([scope === root, name]); return name === "--motion-layer-in" ? " 180ms " : name === "--motion-ease-enter" ? " cubic-bezier(0.22, 1, 0.36, 1) " : ""; } });
    try {
        createMotion().layer(target);
        assert.equal(target.calls[0].options.duration, 180);
        assert.equal(target.calls[0].options.easing, "cubic-bezier(0.22, 1, 0.36, 1)", "a curva é lida do token por getPropertyValue");
        assert.ok(read.every(([isRoot]) => isRoot), "todas as leituras são feitas no elemento raiz");
    } finally { globalThis.document = previousDocument; globalThis.getComputedStyle = previousStyle; }
}
console.log("Native motion tests passed.");
