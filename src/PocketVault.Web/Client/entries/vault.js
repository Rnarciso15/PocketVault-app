// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Entry point for /vault. The page module stays free of side effects so the Node test suite can
// import it; everything that touches the live document is wired here instead — including motion,
// the only way GSAP reaches the page.
import { createVaultPageCoordinator } from "../security/vault-page.js";
import { createPreferences, createClipboardCleaner } from "../ui/preferences.js";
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

import { detectLanguage, setLanguage, storedLanguage, t, translateStatic } from "../i18n/i18n.js";
import { bindLanguageButtons } from "../i18n/boot.js";
import { createAccountPageCoordinator } from "../security/account-page.js";
import { createProfileNameApi, mountProfileName } from "../account/profile-name.js";
import { createVaultViews } from "../ui/vault-views.js";

let vaultSession = null;
const root = document.querySelector("[data-pocketvault-vault-page]");
if (root) {
    // Idioma: é o primeiro passo de «Criar conta» (cartões com bandeira dentro do cartão do registo). Depois só se muda
    // na página da conta. Quem entra numa conta que já existe não é interrogado: segue o browser.
    setLanguage(detectLanguage(), { persist: false });
    translateStatic(document.body);
    for (const card of root.querySelectorAll("[data-vault-lang]"))
        card.addEventListener("click", () => {
            // Guarda a escolha e recarrega no passo seguinte: os textos do cofre nascem já no idioma certo.
            setLanguage(card.dataset.vaultLang, { persist: true });
            location.assign("/criar-conta");
        }, { once: true });
    bindPasswordVisibility(root);
    hydrateIcons(root);
    const demo = root.dataset.vaultDemo === "True" || root.dataset.vaultDemo === "true";
    const local = root.dataset.vaultLocal === "True" || root.dataset.vaultLocal === "true";
    const storage = local ? createLocalVaultPersistence() : demo ? createVolatileDemo() : {};
    // Partilha entre contas (ADR-0100): só quando o servidor a liga. A sessão do cofre é capturada para proteger as chaves privadas.
    const sharingOn = root.dataset.vaultSharing === "true";
    // Perfil e Definições dentro do cofre (só com conta: o cofre local e a demonstração não os têm no markup).
    const motion = createMotion();
    const preferences = createPreferences({
        storage: (() => { try { return demo ? null : localStorage; } catch { return null; } })(),
        doc: document,
        media: window.matchMedia?.("(prefers-color-scheme: light)") ?? null
    });
    preferences.apply();
    const clipboardCleaner = createClipboardCleaner({ clipboard: navigator.clipboard, delayMs: preferences.clipboardMs });
    const views = createVaultViews(root, {
        mountPreferences: host => preferences.mount(host),
        prepare: page => { translateStatic(page); hydrateIcons(page); bindLanguageButtons(page, "data-account-lang"); },
        mountName: host => mountProfileName(host),
        readName: () => createProfileNameApi().read(),
        mountAccount: (page, options) => createAccountPageCoordinator(page, { ...options, motion, onDeleted: () => location.replace("/entrar") })
    });
    createVaultPageCoordinator(root, {
        ...storage,
        views,
        preferences,
        clipboardCleaner,
        languageChosen: () => Boolean(storedLanguage()),
        ...(sharingOn ? { createSession: options => (vaultSession = createBrowserVaultSession(options)) } : {}),
        motion,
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

// Menu lateral recolhido ou largo: preferência deste browser, não dados do cofre.
const RAIL_KEY = "pocketvault.rail";
const railToggle = root?.querySelector("[data-vault-rail-toggle]");
if (railToggle) {
    const apply = collapsed => {
        root.dataset.vaultRail = collapsed ? "collapsed" : "open";
        const label = t(collapsed ? "Alargar o menu" : "Recolher o menu");
        railToggle.setAttribute("aria-expanded", String(!collapsed));
        railToggle.setAttribute("aria-label", label);
        railToggle.title = label;
    };
    let collapsed = false;
    try { collapsed = localStorage.getItem(RAIL_KEY) === "collapsed"; } catch { /* sem armazenamento: menu largo */ }
    apply(collapsed);
    railToggle.addEventListener("click", () => {
        collapsed = !collapsed;
        apply(collapsed);
        try { localStorage.setItem(RAIL_KEY, collapsed ? "collapsed" : "open"); } catch { /* dura até recarregar */ }
    });
}

// Janela estreita: o menu lateral abre por cima, atrás do ☰, e fecha ao escolher, com Esc ou ao clicar fora.
const menuToggle = root?.querySelector("[data-vault-menu-toggle]");
if (menuToggle) {
    const rail = root.querySelector(".pv-rail");
    const setMenu = open => {
        root.dataset.vaultMenu = open ? "open" : "closed";
        menuToggle.setAttribute("aria-expanded", String(open));
    };
    menuToggle.addEventListener("click", () => {
        const open = root.dataset.vaultMenu !== "open";
        setMenu(open);
        if (open) rail?.querySelector("button")?.focus();
    });
    root.addEventListener("click", event => {
        if (root.dataset.vaultMenu !== "open" || menuToggle.contains(event.target)) return;
        if (!rail?.contains(event.target) || event.target.closest("button, a")) setMenu(false);
    });
    root.addEventListener("keydown", event => {
        if (event.key === "Escape" && root.dataset.vaultMenu === "open") { setMenu(false); menuToggle.focus(); }
    });
}

startConsent();
startLegalDialog();
if (root?.dataset.vaultSharing === "true") {
    const sharing = createSharingUi({ doc: document, root, client: createSharingClient({ session: { protectSharingIdentity: identity => vaultSession.protectSharingIdentity(identity), recoverSharingIdentity: (blob, pub) => vaultSession.recoverSharingIdentity(blob, pub) } }) });
    root.addEventListener("pocketvault:share-entry", event => sharing.shareEntry(event.detail.entry));
    root.querySelector("[data-vault-shares-open]")?.addEventListener("click", () => sharing.overview());
}
