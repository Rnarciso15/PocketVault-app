// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Entry point for /vault. The page module stays free of side effects so the Node test suite can
// import it; everything that touches the live document is wired here instead — including motion,
// the only way GSAP reaches the page.
import { createVaultPageCoordinator } from "../security/vault-page.js";
import { createMotion } from "../ui/motion.js";
import { registerOfflinePage } from "../ui/pwa.js";
import { setupInstall } from "../ui/pwa-install.js";
import { hydrateIcons } from "../ui/icons.js";
import { bindPasswordVisibility } from "../ui/password-visibility.js";
import { createVolatileDemo } from "../security/vault-demo-memory.js";
import { VaultSnapshotMissingError } from "../security/vault-snapshot-errors.js";
import { createLocalVaultPersistence } from "../security/vault-local-indexeddb.js";
import { startConsent, startLegalDialog } from "../ui/consent.js";
import { createSharingUi } from "../ui/sharing-ui.js";
import { createSharingClient } from "../security/sharing-client.js";
import { createBrowserVaultSession } from "@pocketvault/browser-core/sessions/browser-vault-session";

let vaultSession = null;
const root = document.querySelector("[data-pocketvault-vault-page]");
if (root) {
    bindPasswordVisibility(root);
    hydrateIcons(root);
    const demo = root.dataset.vaultDemo === "True" || root.dataset.vaultDemo === "true";
    const local = root.dataset.vaultLocal === "True" || root.dataset.vaultLocal === "true";
    const storage = local ? createLocalVaultPersistence() : demo ? createVolatileDemo() : {};
    // Partilha entre contas (ADR-0100): só quando o servidor a liga. A sessão do cofre é capturada para proteger as chaves privadas.
    const sharingOn = root.dataset.vaultSharing === "true";
    createVaultPageCoordinator(root, {
        ...storage,
        ...(sharingOn ? { createSession: options => (vaultSession = createBrowserVaultSession(options)) } : {}),
        motion: createMotion(),
        ...(demo ? { initializeNewVault: true, isSnapshotMissing: error => error instanceof VaultSnapshotMissingError } : {}),
        ...(local ? { isSnapshotMissing: error => error instanceof VaultSnapshotMissingError } : {}),
        ...(local ? { localMode: true } : {}),
        // Zoom do texto e aspas tipográficas do editor de notas: preferências deste browser, não dados do cofre (como a
        // vista em mosaicos/lista abaixo). Na demonstração não se guarda nada.
        // Estado do assistente de primeiros passos: o armazenamento vem daqui porque o módulo da página nunca lhe toca.
        onboardingStorage: demo ? null : (() => { try { return localStorage; } catch { return null; } })(),
        editorPreferences: demo ? null : {
            get: key => { try { return localStorage.getItem(key); } catch { return null; } },
            set: (key, value) => { try { localStorage.setItem(key, value); } catch { /* a escolha dura até recarregar */ } }
        }
    });
}
if (root?.dataset.vaultDemo !== "True" && root?.dataset.vaultDemo !== "true" && root?.dataset.vaultLocal !== "True" && root?.dataset.vaultLocal !== "true") void registerOfflinePage();
setupInstall();

// Mosaics or a list is a preference of this browser, not vault data, so it lives here and not in the page module
// (which never touches storage). If storage is blocked the list stays.
const VIEW_KEY = "pocketvault.view";
const toggle = document.querySelector("[data-vault-view-toggle]");
if (root && toggle) {
    // Na demonstração o botão também funciona, mas sem tocar no armazenamento (a escolha dura até recarregar).
    const persist = root.dataset.vaultDemo !== "True" && root.dataset.vaultDemo !== "true";
    const read = () => { if (!persist) return true; try { return localStorage.getItem(VIEW_KEY) !== "tiles"; } catch { return true; } };
    // Nome constante («Vista em lista») e estado em aria-pressed (premido = lista): o nome não muda com o estado.
    const apply = list => {
        root.dataset.vaultView = list ? "list" : "tiles";
        toggle.setAttribute("aria-pressed", String(list));
        toggle.setAttribute("aria-label", "Vista em lista");
        toggle.title = "Vista em lista";
    };
    apply(read());
    toggle.addEventListener("click", () => {
        const list = root.dataset.vaultView !== "list";
        apply(list);
        if (persist) try { localStorage.setItem(VIEW_KEY, list ? "list" : "tiles"); } catch { /* the choice just lasts until reload */ }
    });
}

startConsent();
startLegalDialog();
if (root?.dataset.vaultSharing === "true") {
    const sharing = createSharingUi({ doc: document, root, client: createSharingClient({ session: { protectSharingIdentity: identity => vaultSession.protectSharingIdentity(identity), recoverSharingIdentity: (blob, pub) => vaultSession.recoverSharingIdentity(blob, pub) } }) });
    root.addEventListener("pocketvault:share-entry", event => sharing.shareEntry(event.detail.entry));
    root.querySelector("[data-vault-shares-open]")?.addEventListener("click", () => sharing.overview());
}
