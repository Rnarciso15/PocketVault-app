// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Passo «Email» do assistente de criar conta: verifica de tempos a tempos se o endereço já foi confirmado (a ligação do
// email abre-se noutro separador). Só lê o estado em GET /api/account/onboarding; nunca guarda nem regista valores.

/** O endereço fica confirmado quando o estado o diz, ou quando a conta já está ativa. */
export function isEmailConfirmed(state) {
    return state?.emailConfirmed === true || state?.active === true;
}

/**
 * Verifica a confirmação do email. `start()` agenda uma verificação a cada `intervalMs` enquanto o passo está à vista;
 * com a página escondida salta o pedido e volta a tentar no ciclo seguinte. `checkNow()` verifica já (botão «Já confirmei»).
 * Para sozinho ao confirmar, em 401 (sessão perdida) ou em `stop()`.
 */
export function createEmailConfirmationWatcher({ readState, onConfirmed, onError = () => {}, schedule = setTimeout, clearSchedule = clearTimeout,
    isHidden = () => false, intervalMs = 4000 }) {
    let running = false;
    let timer = null;
    let inFlight = false;

    function clearTimer() {
        if (timer !== null) { clearSchedule(timer); timer = null; }
    }

    function queue() {
        clearTimer();
        if (!running) return;
        timer = schedule(() => { timer = null; void tick(); }, intervalMs);
    }

    // Devolve verdadeiro quando confirmou. Um pedido de cada vez: o botão e o ciclo automático não se sobrepõem.
    async function check() {
        if (inFlight || !running) return false;
        inFlight = true;
        let confirmed = false;
        try {
            const state = await readState();
            if (!running) return false;
            confirmed = isEmailConfirmed(state);
            if (confirmed) { stop(); onConfirmed(); }
        } catch (error) {
            if (!running) return false;
            if (error?.status === 401) stop();
            onError(error);
        } finally { inFlight = false; }
        return confirmed;
    }

    async function tick() {
        if (!running) return;
        if (!isHidden()) await check();
        queue();
    }

    function start() {
        if (running) return;
        running = true;
        queue();
    }

    function stop() {
        running = false;
        clearTimer();
    }

    return { start, stop, checkNow: check, get running() { return running; } };
}
