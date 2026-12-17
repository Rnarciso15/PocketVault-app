// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Ao voltar do segundo plano (visibilitychange para «visible», ou pageshow ao restaurar da cache de páginas, o que
// acontece nas apps instaladas em iOS e Android), reavalia o estado antes de o utilizador tocar em nada:
//   1. o bloqueio automático é julgado contra o relógio (os temporizadores de uma página suspensa não são de confiança);
//   2. a sessão da conta é confirmada no servidor; se terminou (logout noutro dispositivo, expiração), o cofre é bloqueado
//      e o estado em memória é limpo pelo caminho normal de bloqueio da página.
// Uma falha de rede não bloqueia nem desbloqueia: o estado fica como estava (o servidor é quem manda quando voltar).
export function createResumeGuard({ doc, win = doc?.defaultView, isUnlocked, checkAutoLock, readSession, onSessionLost }) {
    let running = false;
    let disposed = false;

    async function resume() {
        if (disposed || running || !isUnlocked()) return;
        running = true;
        try {
            checkAutoLock();
            if (!isUnlocked()) return;
            let session;
            try { session = await readSession(); } catch { return; }
            if (!disposed && isUnlocked() && session?.authenticated !== true) onSessionLost();
        } finally {
            running = false;
        }
    }

    const onVisibility = () => { if (doc.visibilityState === "visible") void resume(); };
    const onPageShow = event => { if (event?.persisted === true || doc.visibilityState === "visible") void resume(); };
    doc?.addEventListener?.("visibilitychange", onVisibility);
    win?.addEventListener?.("pageshow", onPageShow);

    return Object.freeze({
        resume,
        dispose() {
            disposed = true;
            doc?.removeEventListener?.("visibilitychange", onVisibility);
            win?.removeEventListener?.("pageshow", onPageShow);
        }
    });
}
