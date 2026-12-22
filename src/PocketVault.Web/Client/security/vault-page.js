// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Página do cofre: entrada, desbloqueio, listagem do snapshot e criação, edição e remoção de entradas, notas e documentos.
//
// Único módulo que põe texto decifrado no documento, logo o único que o retira. Três regras, todas testadas:
//   1. locked() limpa tudo o que é decifrado: tiles, drawer, password revelada, avisos e formulários abertos.
//   2. Cada await após decifrar ou gravar verifica o contador de geração que locked() avança, para um resultado
//      lento nunca aterrar num cofre fechado.
//   3. Uma escrita só sai daqui como texto cifrado (session.encryptEntry/encryptNote); nenhum campo em claro
//      chega ao transporte. Renomear ou apagar uma pasta reescreve a categoria de cada item, um a um, lido de novo
//      imediatamente antes da sua escrita, nunca em lote nem em transação, porque o servidor não conhece pastas
//      (um teste lê este ficheiro à procura dos verbos e rotas que nomeia diretamente).
//
// O movimento é uma dependência injetada (o módulo nunca carrega GSAP); sem ela nada se move, como em testes e
// com movimento reduzido.
import { otpauthHref } from "./otpauth-href.js";
import { createResumeGuard } from "./resume-guard.js";
import { createBrowserVaultSession } from "./browser-vault-session.js";
import { fetchEncryptedVaultSnapshot, isReplicaSnapshotMissing } from "./encrypted-vault-replica-transport.js";
import { createVaultRecordsClient, identifierToGuid, guidToIdentifier, VaultRecordConflictError } from "./vault-records-transport.js";
import { createDocumentContentClient } from "./document-content-transport.js";
import { uploadDocument } from "./document-upload.js";
import { downloadDocument } from "./document-download.js";
import { MAX_DOCUMENT_FILE_NAME, createRevisionStore, mayApplyEdit, mayApplyReplacement, withEditedMetadata, withReplacedContent } from "./document-metadata.js";
import { generatePassword } from "@pocketvault/browser-core/password-generator/password-generator";
import { createAccountSession, PasskeyUnavailableError } from "./account-session.js";
import { createInitialVaultHeader } from "./browser-unlock.js";
import { createAutoLock } from "./auto-lock.js";
import { planImport } from "./vault-csv-import.js";
import { formatRoute, parseRoute } from "../ui/vault-routes.js";
import { createMarkdownNoteEditor, renderMarkdownPreview } from "./markdown-note-editor.js";
import { createAutosaver, createNoteSheet } from "../ui/note-sheet.js";
import { mountImageDropZone } from "../ui/image-drop-zone.js";
import { localVaultErrorMessage } from "./vault-local-persistence-errors.js";
import { kdfAssetErrorMessage } from "./kdf-asset-error.js";
import { inspectLocalVaultSnapshot } from "./vault-local-startup.js";
import { LOCK_EVENT } from "../ui/password-visibility.js";
import { bindOtpCodeField, renderOtpCode, setOtpInvalid } from "./otp-code-field.js";
import { createFolderPicker } from "../ui/folder-picker.js";
import { createVaultDialogs } from "../ui/vault-dialogs.js";
import { createExportDialog } from "../ui/export-dialog.js";
import { createPwnedChecker } from "./pwned-check.js";
import { buildVaultCsv, exportCsvFileName } from "./vault-csv-export.js";
import { unlockVaultInBrowser } from "./browser-unlock.js";
import { createOnboardingTour } from "../ui/onboarding-tour.js";
import { drawQr } from "../ui/qr.js";
import { normalizeTerm, rank } from "../ui/search.js";
import { createEmptyState, createTile } from "../ui/tiles.js";
import { SKELETON_DELAY_MS } from "../ui/skeleton.js";
import { renderServiceIcon } from "../../../../branding/services/service-icon.js";
import { currentLanguage, t, tf } from "../i18n/i18n.js";
import { setButtonBusy } from "../ui/busy-button.js";
import { createSuccessMark } from "../ui/success-mark.js";
import { passwordStrength } from "./password-strength.js";
import { createEmailConfirmationWatcher } from "./email-confirmation-watcher.js";
import { createAcademicOnboardingApi } from "../account/academic-onboarding.js";
import { focusFirstDrawerControl, registerDrawerResizeListener, restoreDrawerFocus, setDrawerModalState, trapDrawerTab } from "../ui/drawer-accessibility.js";

const ENTRIES = "entries", FAVORITES = "favorites", FOLDERS = "folders", NOTES = "notes", DOCUMENTS = "documents";
const IDENTIFIER_SIZE = 16;
const MASK = "•".repeat(12);
const COPY_NOTICE_MS = 2500;
const UNDO_MS = 5000; // prazo de «Anular» depois de apagar uma password
/// How long a revealed password stays on screen, and the number the page counts down from.
export const REVEAL_SECONDS = 15;
// Teclas de caractere único (WCAG 2.1.4): só valem com o foco na lista ou no detalhe, nunca num campo de texto.
const SHORTCUTS = new Map([["c", "copy-password"], ["u", "copy-username"], ["n", "new-entry"]]);

/// A ação de uma tecla de atalho, ou null. Sem Ctrl, Alt, Meta (nem o AltGr, que chega como Ctrl+Alt) nem Shift,
/// sem composição de texto (IME) nem repetição de tecla premida.
export function shortcutFor(event) {
    if (!event || typeof event.key !== "string") return null;
    if (event.ctrlKey || event.altKey || event.metaKey || event.shiftKey) return null;
    if (event.isComposing || event.keyCode === 229 || event.repeat || event.defaultPrevented) return null;
    return SHORTCUTS.get(event.key.toLowerCase()) ?? null;
}

// Atalhos de área de trabalho: Alt+Shift+letra. Escolha deliberada (ver docs/atalhos-2026-12-05.md):
//  - Ctrl+N/T/W/Shift+N/Ctrl+L/Ctrl+S/Ctrl+G/Ctrl+Shift+A... são do browser ou do sistema e nem sempre se conseguem intercetar;
//  - Alt+Shift+letra não é AltGr (AltGr = Ctrl+Alt no teclado PT), não escreve carateres e só colide com alguns atalhos do Chrome/Edge
//    de barras (T, B, A, I), do Firefox (Alt+Shift+… só em menus) e do editor de notas (Alt+Shift+M/↑/↓), que ficam de fora.
// A letra vem de event.code: vale em qualquer disposição de teclado.
const WORKSPACE_SHORTCUTS = new Map([["KeyP", "new-entry"], ["KeyN", "new-note"], ["KeyD", "new-document"], ["KeyG", "generate"], ["KeyL", "lock"]]);
export const WORKSPACE_SHORTCUT_LABELS = Object.freeze({
    "new-entry": "Alt + Shift + P", "new-note": "Alt + Shift + N", "new-document": "Alt + Shift + D", generate: "Alt + Shift + G", lock: "Alt + Shift + L"
});

/// A ação de um atalho de área de trabalho (Alt+Shift+letra), ou null. Exige exatamente Alt+Shift (sem Ctrl/Meta: AltGr chega como Ctrl+Alt).
export function workspaceShortcutFor(event) {
    if (!event || typeof event.code !== "string") return null;
    if (!event.altKey || !event.shiftKey || event.ctrlKey || event.metaKey) return null;
    if (event.isComposing || event.keyCode === 229 || event.repeat || event.defaultPrevented) return null;
    return WORKSPACE_SHORTCUTS.get(event.code) ?? null;
}

/// Um elemento onde a tecla é texto: campos, editáveis e papéis de caixa de texto.
export function isTextEntry(element) {
    if (!element) return false;
    if (element.tagName === "INPUT" || element.tagName === "TEXTAREA" || element.tagName === "SELECT") return true;
    if (element.isContentEditable === true) return true;
    const role = element.getAttribute?.("role");
    return role === "textbox" || role === "searchbox" || role === "combobox";
}
const STILL = Object.freeze({ enter() {}, layer() {}, drawer() {}, slide() {}, cascade() { return 0; }, shrink() {}, settle() { return 0; }, dialog() {}, leave(_element, done) { done?.(); } });
// Ordem das vistas do cofre: dá a direção do deslize lateral ao mudar de vista (para a frente = para a direita).
const NAV_ORDER = Object.freeze([ENTRIES, FAVORITES, FOLDERS, NOTES, DOCUMENTS]);
// Ordem dos passos do registo (a passkey opcional fica entre a password principal e a fotografia): dá a direção do deslize.
const REGISTER_FLOW = Object.freeze(["register-language", "register-credentials", "register-totp", "register-email", "register-master", "register-passkey", "register-photo"]);
const SESSION_ENDED = "A sessão da conta terminou. Entra outra vez com o código do Authenticator.";
const LOCKED_OUT = "Conta bloqueada por uns minutos (códigos errados). Tenta mais tarde.";

const TITLES = Object.freeze({ [ENTRIES]: "Passwords", [FAVORITES]: "Favoritos", [FOLDERS]: "Pastas", [NOTES]: "Notas", [DOCUMENTS]: "Documentos" });
const PLURALS = Object.freeze({ [ENTRIES]: ["password", "passwords"], [FAVORITES]: ["favorito", "favoritos"], [FOLDERS]: ["pasta", "pastas"], [NOTES]: ["nota", "notas"], [DOCUMENTS]: ["documento", "documentos"] });

export class BrowserVaultPageError extends Error {
    constructor() { super("Vault is unavailable."); this.name = "BrowserVaultPageError"; }
}
const fail = () => { throw new BrowserVaultPageError(); };

// Rotas que mostram a entrada, no mesmo documento que /vault: a password principal do registo só
// existe em memória e é consumida sem recarregar. /login é o nome antigo e já não é escrito por esta página.
const SIGN_IN_ROUTES = new Set(["/entrar", "/criar-conta", "/login"]);

// Um assunto por ecrã: cada passo da entrada e do registo tem o seu título e a sua frase, e o foco vai para o título
// quando o passo muda. Os passos «login-*» entram; os «register-*» criam a conta.
const SIGN_IN_STEPS = Object.freeze({
    "login": ["Entrar no PocketVault", "A password da conta e o Authenticator validam o acesso. A password principal abre o cofre."],
    "login-password": ["Password da conta", "Escreve a password da conta para continuar."],
    "login-totp": ["Confirma com o Authenticator", "Escreve o código de 6 dígitos da aplicação."],
    "register-language": ["Cria a tua conta", "Escolhe o idioma da interface. Podes mudá-lo mais tarde na tua conta."],
    "register-credentials": ["Cria a tua conta", "Define o email e a password da conta."],
    "register-totp": ["Liga o Authenticator", "Lê o QR e escreve o código da aplicação."],
    "register-email": ["Confirma o email", "Abre a ligação que te enviámos. Esta página avança sozinha."],
    "register-master": ["Define a password principal", "Cifra o teu cofre e fica só neste browser. Tem de ser diferente da password da conta."],
    "register-passkey": ["Entrar mais depressa", "Entra neste dispositivo sem escrever a password."],
    "register-photo": ["Fotografia (opcional)", "Escolhe uma fotografia para a tua conta, ou salta este passo e adiciona-a mais tarde."]
});
// Registo aberto (ADR-0092, adenda de 2026-11-17): cada pessoa cria a sua conta, sem código de proprietário nem convite.
const OPEN_REGISTRATION_CREDENTIALS = Object.freeze(["Cria a tua conta", "Define o email e a password da conta."]);
const REGISTER_STEPS = Object.freeze(["register-language", "register-credentials", "register-totp", "register-email", "register-master", "register-photo"]);
const RECOVERY_SIGN_IN = Object.freeze(["Usa um código de recuperação", "Escreve um código de recuperação. Cada um só funciona uma vez."]);

// O mesmo ecrã cria o cofre local (Desktop) e retoma um registo Web interrompido; só o texto muda.
const LOCAL_CREATE_COPY = Object.freeze({
    title: "Criar cofre local",
    lead: "Define e confirma uma password principal para criar o cofre.",
    button: "Criar cofre local"
});
const SETUP_COPY = Object.freeze({
    title: "Cria a password principal do cofre",
    lead: "Último passo: a conta está pronta, falta o cofre. Define uma password principal, diferente da da conta, e confirma-a. Não há recuperação: sem ela, ninguém consegue abrir o cofre.",
    button: "Criar cofre"
});
const LOCAL_IMAGES_UNAVAILABLE = "As imagens nas notas precisam do cofre Web com conta.";
const SETUP_EXISTS = "O cofre já existe. Escreve a password principal para o abrir.";
// O cofre é grande de mais para abrir de uma só vez e a leitura por partes também falhou (I3). O cofre existe e não foi alterado.
const LARGE_VAULT_READ_FAILED = "Não foi possível ler o cofre agora. Os dados estão intactos. Tenta daqui a pouco.";
// Falha ao guardar uma nota: diz a causa e o passo seguinte, junto à barra do editor. O texto escrito nunca se perde.
function noteSaveFailureMessage(error, editing, sealed = true) {
    const what = editing ? "as alterações" : "a nota";
    const kept = t("O texto continua aqui");
    if (error?.name === "VaultRecordTransportError") {
        if (error.network) return `${tf("Não foi possível guardar {what}: sem ligação.", { what: t(what) })} ${kept}.`;
        if (error.status === 413) return `${t("A nota é grande de mais para guardar.")} ${kept}.`;
        if (error.status === 429) return `${tf("Não foi possível guardar {what}: pedidos a mais. Espera um minuto.", { what: t(what) })} ${kept}.`;
        if (error.status === 403) return `${t("Esta conta não pode guardar agora.")} ${kept}: copia o texto.`;
        if (error.status >= 500) return `${tf("Não foi possível guardar {what}: o servidor falhou. Tenta daqui a pouco.", { what: t(what) })} ${kept}.`;
        return `${tf("Não foi possível guardar {what}: o servidor recusou.", { what: t(what) })} ${kept}.`;
    }
    if (!sealed) return `${tf("Não foi possível cifrar {what} neste browser.", { what: t(what) })} ${kept}.`;
    return `${tf("Não foi possível guardar {what}: o pedido falhou.", { what: t(what) })} ${kept}.`;
}
const SETUP_FAILED = "Não foi possível criar o cofre. Tenta outra vez.";
const REGISTER_STEP_NAMES = Object.freeze(["Idioma", "Conta", "Authenticator", "Email", "Password principal", "Fotografia"]);
// O erro tem a sua região (role="alert") e liga-se ao campo com aria-describedby; este é o id dessa região em Vault.razor.
const SIGNIN_ERROR_ID = "vault-signin-error";

const safe = value => (typeof value === "string" ? value : "");

// A VaultId is only usable when it is the canonical 16-byte identity the authenticated VaultHeader carries.
// The browser never invents or accepts another one.
const identity = value => (value instanceof Uint8Array && value.length === IDENTIFIER_SIZE && !value.every(byte => byte === 0) ? value : null);

// Only an absolute http(s) URL becomes an openable target; anything else stays inert text.
function openable(value) {
    if (typeof value !== "string" || value.length === 0) return null;
    let parsed;
    try { parsed = new URL(value); } catch { return null; }
    return parsed.protocol === "http:" || parsed.protocol === "https:" ? parsed.href : null;
}

function copyNoticeText(updatedUtc) {
    if (!Number.isFinite(updatedUtc)) return "";
    const date = new Date(updatedUtc);
    const two = value => String(value).padStart(2, "0");
    return `${t("Última atualização")}: ${two(date.getDate())}/${two(date.getMonth() + 1)}/${date.getFullYear()}.`;
}

const byName = items => [...items].sort((a, b) => a.name.localeCompare(b.name));
const byRecent = items => [...items].sort((a, b) => b.updatedUtc - a.updatedUtc || a.title.localeCompare(b.title));
const byFileName = items => [...items].sort((a, b) => a.fileName.localeCompare(b.fileName));
const countOf = (nav, count) => `${count} ${t(PLURALS[nav][count === 1 ? 0 : 1])}`;

// A document's size, the one unavoidable plaintext leak of an encrypted attachment: MB/KB to one
// decimal place, never more precise than that.
function formatBytes(bytes) {
    if (!Number.isFinite(bytes) || bytes < 0) return "";
    if (bytes < 1024) return `${bytes} B`;
    const units = ["KB", "MB", "GB"];
    let value = bytes / 1024;
    let unit = 0;
    while (value >= 1024 && unit < units.length - 1) { value /= 1024; unit += 1; }
    return `${value.toFixed(1).replace(".", ",")} ${units[unit]}`;
}

// A file's own name, kept within the Desktop's own limit and never carrying a path: the browser
// never hands one over (File.name is always a bare name), but a future drag-and-drop source might.
function fileNameFor(file) {
    const raw = typeof file.name === "string" ? file.name.replaceAll(/[/\\:]/g, "_").trim() : "";
    const name = raw.length > 0 ? raw : "Documento";
    return name.length > MAX_DOCUMENT_FILE_NAME ? name.slice(0, MAX_DOCUMENT_FILE_NAME) : name;
}

const mediaTypeFor = file => (typeof file.type === "string" && file.type.length > 0 ? file.type : "application/octet-stream");

// A folder is a category that entries and notes share; there is no separate record for it. `count` counts entries
// and `noteCount` notes, so a folder that exists only through a note is still listed. Categories that differ only
// in case are the same folder; the name shown is the most frequent spelling among its entries and notes, ties
// going to the first in code-unit order — never whichever item happened to be read first.
function foldersOf(entries, notes = []) {
    const found = new Map();
    const add = (item, field) => {
        if (typeof item.category !== "string" || !item.category.trim()) return;
        const key = item.category.toLocaleLowerCase();
        const known = found.get(key) ?? { key, count: 0, noteCount: 0, spellings: new Map() };
        known[field] += 1;
        known.spellings.set(item.category, (known.spellings.get(item.category) ?? 0) + 1);
        found.set(key, known);
    };
    for (const entry of entries) add(entry, "count");
    for (const note of notes) add(note, "noteCount");
    const nameOf = spellings => [...spellings].reduce((best, candidate) =>
        candidate[1] > best[1] || (candidate[1] === best[1] && candidate[0] < best[0]) ? candidate : best)[0];
    return [...found.values()]
        .map(({ key, count, noteCount, spellings }) => ({ key, name: nameOf(spellings), count, noteCount }))
        .sort((a, b) => a.name.localeCompare(b.name));
}

const summarize = (id, note) => Object.freeze({ id, title: note.title, category: note.category, updatedUtc: note.updatedUtc });

function base64UrlToBytes(value, win) {
    if (typeof value !== "string" || !/^[A-Za-z0-9_-]*$/.test(value)) throw new Error("Invalid WebAuthn options.");
    const padded = value.replaceAll("-", "+").replaceAll("_", "/") + "=".repeat((4 - value.length % 4) % 4);
    const binary = win.atob(padded);
    return Uint8Array.from(binary, character => character.charCodeAt(0));
}

function bytesToBase64Url(value, win) {
    const bytes = new Uint8Array(value);
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return win.btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/g, "");
}

function publicKeyOptionsFromJson(options, win, ceremony) {
    const publicKey = win.PublicKeyCredential;
    if (ceremony === "create" && typeof publicKey?.parseCreationOptionsFromJSON === "function")
        return publicKey.parseCreationOptionsFromJSON(options);
    if (ceremony === "get" && typeof publicKey?.parseRequestOptionsFromJSON === "function")
        return publicKey.parseRequestOptionsFromJSON(options);
    const parsed = { ...options, challenge: base64UrlToBytes(options.challenge, win) };
    if (options.user) parsed.user = { ...options.user, id: base64UrlToBytes(options.user.id, win) };
    for (const property of ["allowCredentials", "excludeCredentials"])
        if (Array.isArray(options[property])) parsed[property] = options[property].map(credential => ({ ...credential, id: base64UrlToBytes(credential.id, win) }));
    return parsed;
}

function credentialToJson(credential, win) {
    // Serializar os bytes explicitamente: implementações de PublicKeyCredential.toJSON()
    // de browsers/password managers podem devolver formatos que o handler ASP.NET Core não aceita.
    const response = credential.response;
    const serializedResponse = response.attestationObject
        ? { attestationObject: bytesToBase64Url(response.attestationObject, win), clientDataJSON: bytesToBase64Url(response.clientDataJSON, win), transports: response.getTransports?.() ?? [] }
        : { authenticatorData: bytesToBase64Url(response.authenticatorData, win), clientDataJSON: bytesToBase64Url(response.clientDataJSON, win), signature: bytesToBase64Url(response.signature, win), userHandle: response.userHandle ? bytesToBase64Url(response.userHandle, win) : null };
    return JSON.stringify({ id: credential.id, rawId: bytesToBase64Url(credential.rawId, win), type: credential.type,
        authenticatorAttachment: credential.authenticatorAttachment ?? null, clientExtensionResults: credential.getClientExtensionResults?.() ?? {}, response: serializedResponse });
}

// Every element the page drives, found once. A page that lacks one refuses to start rather than half-working.
function elementsFor(root) {
    const required = selector => {
        const found = root.querySelector(selector);
        if (!found) fail();
        return found;
    };
    const nav = Object.fromEntries([ENTRIES, FAVORITES, FOLDERS, NOTES, DOCUMENTS].map(key => [key, required(`[data-vault-nav=${key}]`)]));
    return {
        // The screens before the vault opens
        signin: required("[data-vault-signin]"),
        signinStatus: required("[data-vault-signin-status]"),
        signinError: required("[data-vault-signin-error]"),
        signinTitle: required("[data-vault-signin-title]"),
        signinLead: required("[data-vault-signin-lead]"),
        loginMethod: required("[data-vault-login-method]"),
        loginPasskey: required("[data-vault-login-passkey]"),
        loginExternal: required("[data-vault-login-external]"),
        emailContinue: required("[data-vault-email-continue]"),
        loginEmailForm: required("[data-vault-login-email]"),
        registerStepText: required("[data-vault-register-step-text]"),
        registerLanguage: required("[data-vault-register-language]"),
        accountEmailEcho: required("[data-vault-account-email-echo]"),
        usernameHint: required("[data-vault-account-username-hint]"),
        loginChangeEmail: required("[data-vault-login-change-email]"),
        registerMasterForm: required("[data-vault-register-master]"),
        // O passo «Email» do registo público: opcional no markup (sem ele o registo segue como antes).
        registerVerify: root.querySelector("[data-vault-register-verify]"),
        verifyText: root.querySelector("[data-vault-verify-text]"),
        verifyResend: root.querySelector("[data-vault-verify-resend]"),
        verifyCheck: root.querySelector("[data-vault-verify-check]"),
        verifyStatus: root.querySelector("[data-vault-verify-status]"),
        loginPasswordForm: required("[data-vault-login-password]"),
        accountEmail: required("[data-vault-account-email]"),
        accountPassword: required("[data-vault-account-password]"),
        passwordSubmit: required("[data-vault-password-submit]"),
        passkeySignIn: required("[data-vault-passkey-signin]"),
        loginTotpForm: required("[data-vault-login-totp]"),
        loginBack: required("[data-vault-login-back]"),
        showRegister: required("[data-vault-show-register]"),
        showLogin: required("[data-vault-show-login]"),
        upgradeBlocked: required("[data-vault-upgrade-blocked]"),
        upgradeSignout: required("[data-vault-upgrade-signout]"),
        register: required("[data-vault-register]"),
        registerCredentials: required("[data-vault-register-credentials]"),
        registerEmail: required("[data-vault-register-email]"),
        registerFirstName: required("[data-vault-register-first-name]"),
        registerLastName: required("[data-vault-register-last-name]"),
        registerPassword: required("[data-vault-register-password]"),
        registerMasterPassword: required("[data-vault-register-master-password]"),
        registerMasterPasswordConfirm: required("[data-vault-register-master-password-confirm]"),
        registerTotp: required("[data-vault-register-totp]"),
        registerPasskey: required("[data-vault-register-passkey]"),
        // O passo da fotografia é opcional: sem o markup (ou sem canvas) o registo segue direto para o cofre.
        registerPhoto: root.querySelector("[data-vault-register-photo]"),
        registerPhotoZone: root.querySelector("[data-vault-register-photo-zone]"),
        photoCanvas: root.querySelector("[data-vault-photo-canvas]"),
        photoPlaceholder: root.querySelector("[data-vault-photo-placeholder]"),
        photoNote: root.querySelector("[data-vault-photo-note]"),
        photoSkip: root.querySelector("[data-vault-photo-skip]"),
        passkeyAdd: required("[data-vault-passkey-add]"),
        passkeySkip: required("[data-vault-passkey-skip]"),
        code: required("[data-vault-code]"),
        recoveryCode: required("[data-vault-recovery-code]"),
        totpField: required("[data-vault-totp-field]"),
        totpLabel: required("[data-vault-totp-label]"),
        recoveryField: required("[data-vault-recovery-field]"),
        recoveryToggle: required("[data-vault-recovery-toggle]"),
        codeSubmit: required("[data-vault-code-submit]"),
        codeLabel: required("[data-vault-code-label]"),
        qr: required("[data-vault-qr]"),
        totpSecret: required("[data-vault-totp-secret]"),
        totpLink: required("[data-vault-totp-link]"),
        enrollCode: required("[data-vault-enroll-code]"),
        enrollConfirm: required("[data-vault-enroll-confirm]"),
        locked: required("[data-vault-locked]"),
        localChecking: required("[data-vault-local-checking]"),
        localCreate: required("[data-vault-local-create]"),
        localCreateForm: required("[data-vault-local-create-form]"),
        localCreatePassword: required("[data-vault-local-create-password]"),
        localCreateConfirm: required("[data-vault-local-create-confirm]"),
        localCreateButton: required("[data-vault-local-create-button]"),
        localCreateStatus: required("[data-vault-local-create-status]"),
        localCreateStrength: root.querySelector("[data-vault-local-create-strength]"),
        localCreateLabel: root.querySelector("[data-vault-local-create-label]"),
        localCreateTitle: required("[data-vault-local-create-title]"),
        localCreateLead: required("[data-vault-local-create-lead]"),
        setupSignOut: required("[data-vault-setup-signout]"),
        localError: required("[data-vault-local-error]"),
        localErrorMessage: required("[data-vault-local-error-message]"),
        localRetry: required("[data-vault-local-retry]"),
        lockedSignOut: required("[data-vault-locked-signout]"),
        password: required("[data-vault-password]"),
        unlock: required("[data-vault-unlock]"),
        unlockLabel: required("[data-vault-unlock-label]"),
        unlockReveal: required("[data-vault-password-reveal]"),
        status: required("[data-vault-status]"),
        // The open vault
        content: required("[data-vault-content]"),
        skeleton: root.querySelector?.("[data-vault-skeleton]") ?? null,
        navLandmark: required(".pv-rail"),
        mainLandmark: required(".pv-main"),
        nav,
        lock: required("[data-vault-lock]"),
        title: required("[data-vault-title]"),
        count: required("[data-vault-count]"),
        folderBack: required("[data-vault-folder-back]"),
        folderRename: required("[data-vault-folder-rename]"),
        folderDelete: required("[data-vault-folder-delete]"),
        folderNotice: required("[data-vault-folder-notice]"),
        documentNotice: required("[data-vault-document-notice]"),
        upload: required("[data-vault-upload]"),
        uploadBar: required("[data-vault-upload-bar]"),
        uploadText: required("[data-vault-upload-text]"),
        undo: required("[data-vault-undo]"),
        undoText: required("[data-vault-undo-text]"),
        undoAction: required("[data-vault-undo-action]"),
        search: required("[data-vault-search]"),
        notice: required("[data-vault-copy-notice]"),
        list: required("[data-vault-list]"),
        newButton: required("[data-vault-new]"),
        newButtonLabel: root.querySelector("[data-vault-new-label]"),
        documentUploadInput: required("[data-vault-document-upload-input]"),
        // The drawer
        drawer: required("[data-vault-drawer]"),
        drawerClose: required("[data-vault-drawer-close]"),
        noteClose: required("[data-vault-drawer-close-note]"),
        entryPane: required("[data-vault-entry]"),
        notePane: required("[data-vault-note]"),
        avatar: required("[data-vault-avatar]"),
        name: required("[data-vault-name]"),
        category: required("[data-vault-category]"),
        rows: {
            username: required("[data-vault-row=username]"),
            password: required("[data-vault-row=password]"),
            url: required("[data-vault-row=url]"),
            notes: required("[data-vault-row=notes]"),
            tags: required("[data-vault-row=tags]")
        },
        username: required("[data-vault-username]"),
        passwordDisplay: required("[data-vault-password-display]"),
        revealTimer: required("[data-vault-reveal-timer]"),
        reveal: required("[data-vault-reveal]"),
        revealShow: required("[data-vault-reveal-show]"),
        revealHide: required("[data-vault-reveal-hide]"),
        copyUser: required("[data-vault-copy-username]"),
        copyPassword: required("[data-vault-copy-password]"),
        url: required("[data-vault-url]"),
        openUrl: required("[data-vault-open-url]"),
        notes: required("[data-vault-notes]"),
        tags: required("[data-vault-tags]"),
        feedback: required("[data-vault-feedback]"),
        entryEdit: required("[data-vault-entry-edit]"),
        entryDelete: required("[data-vault-entry-delete]"),
        noteTitle: required("[data-vault-note-title]"),
        noteCategory: required("[data-vault-note-category]"),
        noteUpdated: required("[data-vault-note-updated]"),
        noteContent: required("[data-vault-note-content]"),
        noteFeedback: required("[data-vault-note-feedback]"),
        noteEdit: required("[data-vault-note-edit]"),
        noteDelete: required("[data-vault-note-delete]"),
        // Create and edit entry
        entryFormPane: required("[data-vault-entry-form]"),
        entryForm: required("[data-vault-entry-form-submit]"),
        entryFormHeading: required("[data-vault-entry-form-heading]"),
        entryFormCancel: required("[data-vault-entry-form-cancel]"),
        entryFormName: required("[data-vault-entry-form-name]"),
        entryFormUsername: required("[data-vault-entry-form-username]"),
        entryFormPassword: required("[data-vault-entry-form-password]"),
        entryFormPasswordReveal: required("[data-vault-entry-form-password-reveal]"),
        entryFormPasswordRevealShow: required("[data-vault-entry-form-password-reveal-show]"),
        entryFormPasswordRevealHide: required("[data-vault-entry-form-password-reveal-hide]"),
        entryFormGenerate: required("[data-vault-entry-form-generate]"),
        entryFormUrl: required("[data-vault-entry-form-url]"),
        entryFormCategory: required("[data-vault-entry-form-category]"),
        entryFolderSelect: required("[data-vault-entry-folder-select]"),
        entryFolderCustom: required("[data-vault-entry-folder-custom]"),
        entryFormNotes: required("[data-vault-entry-form-notes]"),
        entryFormFavorite: required("[data-vault-entry-form-favorite]"),
        entryFormSave: required("[data-vault-entry-form-save]"),
        entryFormSaveLabel: required("[data-vault-entry-form-save-label]"),
        entryFormError: required("[data-vault-entry-form-error]"),
        entryFormConflict: required("[data-vault-entry-form-conflict]"),
        entryFormConflictMine: required("[data-vault-entry-form-conflict-mine]"),
        entryFormConflictTheirs: required("[data-vault-entry-form-conflict-theirs]"),
        // Create and edit note
        noteFormPane: required("[data-vault-note-form]"),
        noteForm: required("[data-vault-note-form-submit]"),
        noteFormHeading: required("[data-vault-note-form-heading]"),
        noteFormCancel: required("[data-vault-note-form-cancel]"),
        noteEditorLock: required("[data-vault-note-editor-lock]"),
        noteFormTitle: required("[data-vault-note-form-title]"),
        noteFormCategory: required("[data-vault-note-form-category]"),
        noteFolderSelect: required("[data-vault-note-folder-select]"),
        noteFolderCustom: required("[data-vault-note-folder-custom]"),
        noteFormContent: required("[data-vault-note-form-content]"),
        noteEditorToolbar: required("[data-vault-note-editor-toolbar]"),
        noteEditorToolbarOverflow: required("[data-vault-note-toolbar-overflow]"),
        noteEditorLive: required("[data-vault-note-live]"),
        noteEditorStats: required("[data-vault-note-stats]"),
        noteEditorAnnounce: required("[data-vault-note-announce]"),
        noteEditorLanguage: required("[data-vault-note-language]"),
        noteEditorHeading: required("[data-vault-note-heading]"),
        noteEditorTable: required("[data-vault-table-menu]"),
        noteFind: required("[data-vault-note-find]"),
        noteFindInput: required("[data-vault-note-find-input]"),
        noteFindCount: required("[data-vault-note-find-count]"),
        noteFindPrevious: required("[data-vault-note-find-previous]"),
        noteFindNext: required("[data-vault-note-find-next]"),
        noteFindCase: required("[data-vault-note-find-case]"),
        noteFindWord: required("[data-vault-note-find-word]"),
        noteFindClose: required("[data-vault-note-find-close]"),
        noteReplaceRow: required("[data-vault-note-find-replace-row]"),
        noteReplaceInput: required("[data-vault-note-replace-input]"),
        noteReplaceOne: required("[data-vault-note-replace-one]"),
        noteReplaceAll: required("[data-vault-note-replace-all]"),
        noteEditorStatus: required("[data-vault-note-editor-status]"),
        noteFormSave: required("[data-vault-note-form-save]"),
        noteFormSaveLabel: required("[data-vault-note-form-save-label]"),
        noteFormError: required("[data-vault-note-form-error]"),
        noteFormConflict: required("[data-vault-note-form-conflict]"),
        noteFormConflictMine: required("[data-vault-note-form-conflict-mine]"),
        noteFormConflictTheirs: required("[data-vault-note-form-conflict-theirs]"),
        // The document's own detail pane: metadata only, never content.
        documentPane: required("[data-vault-document]"),
        documentClose: required("[data-vault-drawer-close-document]"),
        documentName: required("[data-vault-document-name]"),
        documentMeta: required("[data-vault-document-meta]"),
        documentDescriptionRow: required("[data-vault-document-description-row]"),
        documentDescription: required("[data-vault-document-description]"),
        documentDownload: required("[data-vault-document-download]"),
        documentDelete: required("[data-vault-document-delete]"),
        documentEdit: required("[data-vault-document-edit]"),
        documentReplace: required("[data-vault-document-replace]"),
        documentReplaceInput: required("[data-vault-document-replace-input]"),
        documentEditForm: required("[data-vault-document-edit-form]"),
        documentNameInput: required("[data-vault-document-name-input]"),
        documentDescriptionInput: required("[data-vault-document-description-input]"),
        documentEditError: required("[data-vault-document-edit-error]"),
        documentEditSave: required("[data-vault-document-edit-save]"),
        documentEditCancel: required("[data-vault-document-edit-cancel]"),
        documentEditConflict: required("[data-vault-document-edit-conflict]"),
        documentEditConflictMine: required("[data-vault-document-edit-conflict-mine]"),
        documentEditConflictTheirs: required("[data-vault-document-edit-conflict-theirs]"),
        documentFeedback: required("[data-vault-document-feedback]")
    };
}

export function createVaultPageCoordinator(root, deps = {}) {
    const e = elementsFor(root);
    const otpInputs = [e.code, e.enrollCode];
    const clearOtpCode = input => { input.value = ""; renderOtpCode(input); };
    for (const input of otpInputs) bindOtpCodeField(input);
    const doc = root.ownerDocument;
    const session = (deps.createSession ?? createBrowserVaultSession)({
        onLock: () => { if (state !== "locked") locked(); }
    });
    const fetchSnapshot = deps.fetchSnapshot ?? fetchEncryptedVaultSnapshot;
    const buildInitialVaultHeader = deps.createInitialVaultHeader ?? createInitialVaultHeader;
    const isSnapshotMissing = deps.isSnapshotMissing ?? isReplicaSnapshotMissing;
    const clock = deps.now ?? Date.now;
    const clipboard = deps.clipboard ?? (typeof navigator === "undefined" ? null : navigator.clipboard);
    // A Web não fala com o ClipboardGuard local: a CSP (connect-src 'self') bloqueia http://localhost:51823 e abri-la seria
    // enfraquecer a política. O passo de limpar o histórico do Windows só existe se quem compõe a página o injetar.
    const clipboardGuard = deps.clipboardGuard ?? { clearRecentClipboardHistory: async () => false };
    const openWindow = deps.openWindow ?? ((...args) => { if (typeof window !== "undefined") window.open(...args); });
    const schedule = deps.setTimeout ?? setTimeout;
    const clearSchedule = deps.clearTimeout ?? clearTimeout;
    const keyboardTarget = deps.keyboardTarget ?? doc;
    const account = deps.account ?? createAccountSession();
    const motion = deps.motion ?? STILL;
    const entriesClient = deps.entriesClient ?? createVaultRecordsClient("entries");
    const notesClient = deps.notesClient ?? createVaultRecordsClient("notes");
    const documentsClient = deps.documentsClient ?? createVaultRecordsClient("documents");
    const documentContentClient = deps.documentContentClient ?? createDocumentContentClient();
    const uploadDocumentImpl = deps.uploadDocument ?? uploadDocument;
    const downloadDocumentImpl = deps.downloadDocument ?? downloadDocument;
    const generatePasswordImpl = deps.generatePassword ?? generatePassword;
    const entryFolderPicker = createFolderPicker(e.entryFolderSelect, e.entryFormCategory, e.entryFolderCustom, () => { dirty = true; });
    const noteFolderPicker = createFolderPicker(e.noteFolderSelect, e.noteFormCategory, e.noteFolderCustom, refreshNoteDirty);
    const folderNames = () => foldersOf([...entries, ...noteSummaries]).map(item => item.name);
    const dialogs = createVaultDialogs(doc, motion);
    const exportDialog = createExportDialog(doc);
    // Assistente inicial: uma vez por browser após o primeiro desbloqueio; reabrível pelo botão «Primeiros passos».
    // Os passos dependem do modo: cofre local (sem conta), demonstração, ou o plano conhecido da conta (lido uma vez
    // após o desbloqueio; se falhar, o texto genérico de conta). Não afirma ativação online nem sincronização.
    const demoMode = root.dataset.vaultDemo === "True" || root.dataset.vaultDemo === "true";
    const localMode = deps.localMode === true && (root.dataset.vaultLocal === "True" || root.dataset.vaultLocal === "true");
    const onboardingMode = () => localMode ? "local" : demoMode ? "demo" : "account";
    const onboardingTriggers = [...(root.querySelectorAll?.("[data-vault-onboarding-open]") ?? [])];
    // Ao fechar o tutorial (Esc incluído) o foco volta a quem o abriu; se esse já não o aceita (abriu sozinho depois do
    // desbloqueio), vai para o primeiro botão «Primeiros passos» que o aceitar, nunca para o corpo da página.
    const onboardingFocusFallback = () => onboardingTriggers;
    const onboarding = deps.onboarding ?? createOnboardingTour(doc, { mode: onboardingMode, storage: deps.onboardingStorage ?? null, fallbackFocus: onboardingFocusFallback });
    for (const trigger of onboardingTriggers) trigger.addEventListener("click", () => { if (state === "unlocked") onboarding.open(); });

    // Exportar para CSV (sem cifra): repete a password principal (derivação e desembrulho sem alterar a sessão), gera o
    // ficheiro no browser e descarrega-o. A password nunca é guardada nem registada.
    const verifyMasterPassword = deps.verifyMasterPassword ?? (async typed => {
        const snapshot = await fetchSnapshot();
        const key = await unlockVaultInBrowser(typed, snapshot.header);
        try { return true; } finally { key?.fill?.(0); }
    });
    // Verificar se a password do formulário foi exposta (ADR-0113): só por clique, com consentimento na primeira vez por
    // sessão do cofre; só o prefixo de 5 caracteres do SHA-1 sai do browser; falha fechada.
    const pwnedButton = root.querySelector?.("[data-vault-entry-form-pwned]");
    const pwnedStatus = root.querySelector?.("[data-vault-entry-form-pwned-status]");
    if (pwnedButton && pwnedStatus) {
        const checker = createPwnedChecker({ fetchRange: prefix => account.pwnedRange(prefix) });
        let consented = false;
        const say = text => { pwnedStatus.textContent = text; pwnedStatus.hidden = false; };
        pwnedButton.addEventListener("click", async () => {
            if (state !== "unlocked") return;
            const password = e.entryFormPassword.value;
            if (!password) { say(t("Escreve ou gera primeiro uma password para verificar.")); return; }
            if (!consented) {
                if (!await dialogs.confirm(t("Vamos perguntar ao Have I Been Pwned se esta password apareceu em fugas de dados. Só sai do browser uma pequena parte de uma impressão digital, nunca a password."), t("Verificar se está exposta?"), "Verificar")) return;
                consented = true;
            }
            const g = generation;
            say(t("A verificar…"));
            try {
                const count = await checker.check(password);
                if (g !== generation || state !== "unlocked") return;
                say(count > 0 ? tf("Esta password apareceu {n} vezes em fugas de dados. Cria outra.", { n: count.toLocaleString(currentLanguage()) })
                    : t("Não foi encontrada em fugas de dados conhecidas. Isto não garante que seja forte."));
            } catch {
                if (g === generation) say("Não foi possível verificar agora. Não ficou provado que seja segura.");
            }
        });
    }
    async function exportEntries() {
        if (state !== "unlocked") return;
        const g = generation;
        const choice = await exportDialog.ask(verifyMasterPassword);
        if (!choice || g !== generation || state !== "unlocked") return;
        const text = buildVaultCsv(entries, choice.format);
        const url = URL.createObjectURL(new Blob([text], { type: "text/csv;charset=utf-8" }));
        try {
            const link = doc.createElement("a");
            link.href = url;
            link.download = exportCsvFileName(choice.format);
            link.click();
        } finally { schedule(() => URL.revokeObjectURL(url), 0); }
        const done = tf("Passwords exportadas: {n}. O ficheiro não está cifrado: apaga-o depois de importar.", { n: entries.length });
        e.status.textContent = done;
        notice(done, true);
    }
    root.querySelector?.("[data-vault-export-open]")?.addEventListener("click", () => void exportEntries());

    // Importar: cada password é cifrada e criada como no formulário. Bloquear ou sair da vista interrompe.
    async function importEntries(rows, onProgress) {
        const g = generation;
        let done = 0;
        const current = () => g === generation && state === "unlocked";
        try {
            for (const row of rows) {
                if (!current()) break;
                const entryId = randomIdentifier();
                const plain = Object.freeze({ id: identifierToGuid(entryId), ...row, tags: [] });
                const envelope = await session.encryptEntry(entryId, plain);
                if (!current()) break;
                await entriesClient.create(vaultIdentifier, entryId, envelope);
                if (!current()) break;
                entries = byName([...entries, plain]);
                done += 1;
                if (onProgress(done) === false) break;
            }
        } catch (error) {
            if (current() && sessionLost(error)) signedOut(t(SESSION_ENDED));
            return { done, failed: true };
        }
        if (current()) renderList();
        return { done, failed: done < rows.length };
    }
    const importer = Object.freeze({ plan: text => planImport(text, entries), run: importEntries, exportAll: exportEntries });
    const confirmAction = deps.confirmDiscard ?? dialogs.confirm;
    const confirmDiscard = deps.confirmDiscard ??
        (message => dialogs.confirm(message, t("Alterações por guardar"), "Continuar"));
    const promptText = deps.promptText ?? dialogs.prompt;

    // The vault's own state. "locked" until an unlock has succeeded; "unlocking" while Argon2id runs.
    let state = "locked";
    let generation = 0;
    let request = 0;
    let leaveRequest = 0;
    let entries = [];
    let noteSummaries = [];
    let noteRecords = [];
    let documents = [];
    // Revisão conhecida de cada documento (ver createRevisionStore): condiciona o update de editar/substituir.
    const documentRevisions = createRevisionStore();
    let nav = ENTRIES;
    // Perfil ou Definições por cima da lista (null = a lista). As vistas vêm da entrada da página (ui/vault-views.js).
    const views = deps.views ?? null;
    let panel = null;
    let panelTab = "security";
    let folder = null;
    let term = "";
    let selectedEntry = null;
    let selectedNote = null;
    let selectedDocument = null;
    let uploadingDocument = false;
    let uploadController = null;
    let replacingDocument = false;
    let replaceController = null;
    // True when the documents record type could not be listed at unlock — a production copy with
    // Vault:WritesEnabled still off has no such route at all (Program.cs only maps it once that flag
    // is on), and that is never a reason to fail opening entries and notes, which never depended on it.
    let documentsUnavailable = false;
    let vaultIdentifier = null;
    // "view" | "new-entry" | "edit-entry" | "new-note" | "edit-note".
    let mode = "view";
    let dirty = false;
    let savingEntry = false;
    let savingNote = false;
    // Only meaningful while mode is "edit-entry" or "edit-note": the identifier and revision the update or
    // delete is conditioned on, and (for a note) the creation instant, which an edit must never change.
    let editingRecordId = null;
    let editingRevision = null;
    let editingNoteCreatedUtc = null;
    let noteBaseline = null;
    // Edição do nome e descrição do documento aberto: o que estava no formulário ao abrir (para o «dirty»)
    // e, depois de um 409, o registo já cifrado à espera da escolha do utilizador.
    let documentBaseline = null;
    let documentConflict = null;
    // Gravações de metadados em curso, por documento (um 409 ou um sucesso tardio nunca fala pelo editor atual),
    // e a identidade da edição aberta: sobe sempre que uma edição abre ou termina.
    const documentSavesInFlight = new Set();
    let documentEditOperation = 0;
    // Set only while the conflict banner of the entry/note form is showing: what a refused edit was trying to
    // save (the plaintext and its already-sealed envelope), so "keep mine" can retry without re-encrypting and
    // "use the server's" knows what it is replacing. Cleared by clearDrawer() like everything else the drawer holds.
    let entryConflict = null;
    let noteConflict = null;
    const noteEditor = createMarkdownNoteEditor({
        textarea: e.noteFormContent,
        live: e.noteEditorLive,
        toolbar: e.noteEditorToolbar,
        announceElement: e.noteEditorAnnounce,
        statsElement: e.noteEditorStats,
        overflowStatus: e.noteEditorToolbarOverflow,
        languageSelect: e.noteEditorLanguage,
        headingSelect: e.noteEditorHeading,
        tableSelect: e.noteEditorTable,
        find: {
            panel: e.noteFind, searchInput: e.noteFindInput, countElement: e.noteFindCount, previousButton: e.noteFindPrevious, nextButton: e.noteFindNext,
            caseBox: e.noteFindCase, wordBox: e.noteFindWord, closeButton: e.noteFindClose, replaceRow: e.noteReplaceRow, replaceInput: e.noteReplaceInput,
            replaceButton: e.noteReplaceOne, replaceAllButton: e.noteReplaceAll
        },
        // Zoom e aspas tipográficas são preferências do browser (não dados do cofre); o armazenamento vem do
        // ponto de entrada (entries/vault.js), porque este módulo nunca toca em armazenamento.
        dialogContainer: doc.body,
        focusRoot: e.noteFormPane,
        getTitle: () => e.noteFormTitle.value,
        // Imagens das notas: guardadas como documentos cifrados (mesmo caminho e formato de uploadDocumentFlow).
        // Sem conta (cofre local) não há documentos cifrados no servidor: o botão fica desativado e explica porquê.
        imageStore: localMode ? null : { save: (blob, name) => storeNoteImage(blob, name), read: id => readNoteImage(id) },
        imagesUnavailableReason: localMode ? LOCAL_IMAGES_UNAVAILABLE : null,
        preferences: deps.editorPreferences ?? null,
        onChange: refreshNoteDirty,
        // Só a mudança entre o editor ao vivo e o Markdown cru anima (opacidade + 4 px); o outro desaparece de imediato.
        onModeChange: raw => motion.enter(raw ? e.noteFormContent : e.noteEditorLive)
    });
    // A folha da nota (ui/note-sheet.js): estado de guardar, barra acessível, abertura e gravação automática 1,5 s depois
    // de parar de escrever. A gravação automática usa o mesmo caminho cifrado do botão Guardar e mantém o editor aberto.
    const noteSheet = createNoteSheet({
        doc, screen: e.noteFormPane, toolbar: e.noteEditorToolbar, statusElement: e.noteEditorStatus, editor: noteEditor,
        onSavedExpired: () => { if (!savingNote) setNoteDirty(dirty); },
        setTimer: (...args) => schedule(...args), clearTimer: handle => clearSchedule(handle)
    });
    let autoSavingNote = false;
    // Uma nota nova passa a «edit-note» na primeira gravação automática; quem já esperava para sair não é cancelado por isso.
    let promotedNewNote = false;
    const noteAutosaveEligible = () => state === "unlocked" && dirty && !noteConflict
        && (mode === "edit-note" || mode === "new-note") && Boolean(e.noteFormTitle.value.trim());
    const noteAutosaver = createAutosaver({
        save: () => (noteAutosaveEligible() ? submitNote({ auto: true }) : Promise.resolve(!dirty)),
        setTimer: (...args) => schedule(...args), clearTimer: handle => clearSchedule(handle)
    });
    // Ao esconder o separador (fechar, mudar de aplicação) grava já o que falta.
    doc.addEventListener?.("visibilitychange", () => {
        if (doc.visibilityState === "hidden" && noteAutosaveEligible()) void noteAutosaver.flush();
    });
    if (localMode) {
        // O botão «Inserir imagem» fica desativado (pelo editor); aqui só se lhe junta a explicação (dica e descrição).
        const imageButton = root.querySelector('[data-markdown-command="image"]');
        const imageHelp = root.querySelector("[data-vault-note-image-unavailable]");
        if (imageHelp) imageHelp.textContent = LOCAL_IMAGES_UNAVAILABLE;
        if (imageButton) {
            imageButton.setAttribute("title", LOCAL_IMAGES_UNAVAILABLE);
            if (imageHelp?.id) imageButton.setAttribute("aria-describedby", imageHelp.id);
        }
    }
    let accountState = "checking";
    let accountCheck = Promise.resolve();
    let signingIn = false;
    let pendingEnrollment = null;
    let pendingRegistration = null;
    let pendingLoginChallenge = null;
    let pendingRegistrationMasterPassword = null;
    // A password da conta fica em memória só entre o início do registo e a escolha da password principal, para as
    // comparar; nunca vai para storage, URL ou DOM, e é esquecida em erro, abandono, bloqueio e logo após a comparação.
    let pendingRegistrationAccountPassword = null;
    // O email do registo só serve para o dizer no passo «Email»; não é segredo, mas também não fica depois do assistente.
    let pendingRegistrationEmail = null;
    let pendingLoginEmail = null;
    // Email confirmado e visto a desenhar: o avanço espera pelo fim do visto (0 ms sem movimento); só avança uma vez.
    let emailConfirmedPending = false;
    // Passo «Email» do registo público: a ligação do email abre-se noutro separador e este ciclo deteta a confirmação.
    const onboardingApi = deps.onboardingApi ?? createAcademicOnboardingApi();
    const emailWatcher = createEmailConfirmationWatcher({
        readState: () => onboardingApi.read(),
        onConfirmed: () => {
            if (signinStep !== "register-email" || accountState !== "passkey-setup" || emailConfirmedPending) return;
            if (e.verifyStatus) e.verifyStatus.textContent = "";
            const advance = () => { if (signinStep === "register-email") setSigninStep("register-master", { focusTitle: false }); };
            const wait = motion.settle?.() ?? 0;
            if (!(wait > 0)) { advance(); return; }
            emailConfirmedPending = true;
            e.registerVerify?.setAttribute?.("data-confirmed", "");
            schedule(advance, wait);
        },
        onError: error => {
            if (e.verifyStatus) e.verifyStatus.textContent = error?.status === 401 ? t("Entra para concluir a conta.") : t("Não foi possível verificar agora. Tenta outra vez.");
        },
        schedule: (...args) => schedule(...args),
        clearSchedule: (...args) => clearSchedule(...args),
        isHidden: () => doc.hidden === true
    });
    // O cofre pode ter sido criado noutro separador (a ligação do email abre um): ao voltar ao passo da password
    // principal, segue-se para o cofre em vez de pedir uma password que já não serve.
    async function leaveIfVaultExists() {
        if (signinStep !== "register-master" || accountState !== "passkey-setup" || signingIn || doc.hidden === true) return;
        if (await readVaultStatus() !== "exists" || signinStep !== "register-master") return;
        pendingRegistrationAccountPassword = null;
        pendingRegistrationEmail = null;
        e.registerMasterPassword.value = "";
        e.registerMasterPasswordConfirm.value = "";
        navigateTo("/vault");
    }
    doc.addEventListener?.("visibilitychange", () => void leaveIfVaultExists());
    doc.defaultView?.addEventListener?.("focus", () => void leaveIfVaultExists());
    let signinErrorField = null;
    let initializeNewVault = !localMode && deps.initializeNewVault === true;
    // Registo interrompido: a conta e a sessão existem mas o cabeçalho do cofre não foi criado (o utilizador saiu entre o
    // Authenticator e a password principal). Só o servidor o pode afirmar (GET /api/vault/initialize); nunca se deduz de
    // um erro de rede. Enquanto for verdade, em vez de «Desbloquear» (que não pode funcionar) oferece-se criar o cofre.
    let vaultSetupRequired = false;
    let localSnapshotState = localMode ? "checking" : "existing";
    let localSnapshotError = "";
    let localCreating = false;
    let localInspecting = false;
    let loginRecoveryMode = false;
    let signinStep = "login";
    // A revealed password and a "copied" notice are transient plaintext surfaces of their own.
    let revealed = false;
    let revealLeft = 0;
    let revealTimer = null;
    let feedbackTimer = null;
    let drawerOrigin = null;
    let drawerModal = false;
    let disposed = false;

    function updateDrawerAccessibility(open) {
        drawerModal = open && (root.dataset.vaultNoteEditor === "open" || doc.defaultView?.matchMedia?.("(max-width: 1100px)")?.matches === true);
        const heading = open ? e.drawer.querySelector("article:not([hidden]) :is(h1, h2)[id]") : null;
        setDrawerModalState(e.drawer, [e.navLandmark, e.mainLandmark, ...root.querySelectorAll(".pv-mobile-nav")], drawerModal, heading?.id ?? null);
    }

    function drawerViewportChanged() {
        const more = root.querySelector(".pv-mobile-more");
        if (more?.open && doc.defaultView?.matchMedia?.("(min-width: 721px)")?.matches) more.open = false;
        if (root.dataset.vaultDetail !== "open") return;
        const wasModal = drawerModal;
        updateDrawerAccessibility(true);
        if (!wasModal && drawerModal) focusFirstDrawerControl(e.drawer);
    }

    const removeDrawerResizeListener = registerDrawerResizeListener(doc.defaultView, drawerViewportChanged);

    function lockWarning(seconds) {
        const box = root.querySelector("[data-vault-lock-warning]");
        if (!box) return;
        box.hidden = seconds === null;
        const count = box.querySelector("[data-vault-lock-count]");
        if (count) count.textContent = seconds === null ? "" : `${seconds} s`;
    }
    const autoLock = createAutoLock({
        warn: lockWarning,
        ...(deps.preferences ? { idleMs: () => deps.preferences.idleMs() } : {}),
        doc,
        lock: () => locked(t("O cofre foi bloqueado por inatividade.")),
        isUnlocked: () => state === "unlocked",
        now: clock,
        schedule,
        clearSchedule
    });

    const clearTimer = handle => { if (handle !== null) clearSchedule(handle); return null; };

    // --- What the drawer holds, and taking it out again ------------------------------------------------------

    function setReveal(on) {
        e.revealShow.hidden = on;
        e.revealHide.hidden = !on;
        // Nome constante («Mostrar a password») e estado só em aria-pressed: mudar os dois fazia o leitor de ecrã dizer
        // «Esconder a password, premido» (duas respostas contraditórias).
        e.reveal.setAttribute("aria-pressed", on ? "true" : "false");
    }

    // A máscara «••••••••••••» seria lida como doze «pontos»; com role="img" o leitor de ecrã diz «Password oculta» e
    // nada do valor. Revelada, volta a ser texto simples (a leitura é então uma ação deliberada do utilizador).
    function markMaskedSecret(masked) {
        if (masked) {
            e.passwordDisplay.setAttribute("role", "img");
            e.passwordDisplay.setAttribute("aria-label", "Password oculta");
        } else {
            e.passwordDisplay.removeAttribute("role");
            e.passwordDisplay.removeAttribute("aria-label");
        }
    }

    /// The password goes back to a mask, and nothing of it is left counting down.
    function hideSecret() {
        revealTimer = clearTimer(revealTimer);
        revealed = false;
        revealLeft = 0;
        e.passwordDisplay.textContent = MASK;
        e.passwordDisplay.className = "pv-secret";
        markMaskedSecret(true);
        e.revealTimer.textContent = "";
        e.revealTimer.hidden = true;
        setReveal(false);
    }

    function clearFeedback() {
        feedbackTimer = clearTimer(feedbackTimer);
        for (const target of [e.feedback, e.noteFeedback, e.documentFeedback]) { target.textContent = ""; target.className = "pv-feedback"; }
    }

    /// Everything decrypted that the drawer can hold, removed from the document.
    function clearDrawer({ preserveOrigin = false } = {}) {
        resetEntryForm();
        noteAutosaver.cancel();
        noteSheet.clearState();
        promotedNewNote = false;
        noteEditor.reset();
        e.noteFormTitle.value = "";
        noteFolderPicker.clear();
        noteBaseline = null;
        setNoteDirty(false);
        hideSecret();
        clearFeedback();
        for (const target of [e.avatar, e.name, e.category, e.username, e.url, e.notes, e.noteTitle, e.noteCategory, e.noteUpdated, e.noteContent, e.documentName, e.documentMeta, e.documentDescription]) target.textContent = "";
        e.avatar.className = "pv-avatar pv-avatar--lg";
        e.documentName.title = "";
        e.tags.replaceChildren();
        e.entryPane.hidden = true;
        e.notePane.hidden = true;
        e.documentPane.hidden = true;
        endDocumentEdit();
        e.entryFormPane.hidden = true;
        e.noteFormPane.hidden = true;
        e.entryFormConflict.hidden = true;
        e.noteFormConflict.hidden = true;
        mode = "view";
        dirty = false;
        editingRecordId = null;
        editingRevision = null;
        editingNoteCreatedUtc = null;
        entryConflict = null;
        noteConflict = null;
        root.dataset.vaultDetail = "closed";
        delete root.dataset.vaultNoteEditor;
        updateDrawerAccessibility(false);
        if (!preserveOrigin) drawerOrigin = null;
        selectedEntry = null;
        selectedNote = null;
        selectedDocument = null;
        request += 1;
    }

    function showFeedback(target, message, positive) {
        feedbackTimer = clearTimer(feedbackTimer);
        target.textContent = message;
        target.className = positive ? "pv-feedback is-positive" : "pv-feedback";
        if (!positive) return;
        // O visto (decorativo) é desenhado junto ao texto; o pulso vem do estado visual «is-positive».
        const mark = typeof target.prepend === "function" ? createSuccessMark(doc) : null;
        if (mark) target.prepend(mark);
        const g = generation;
        feedbackTimer = schedule(() => {
            feedbackTimer = null;
            if (g === generation && state === "unlocked") clearFeedback();
        }, COPY_NOTICE_MS);
    }

    // Com o detalhe fechado (copiar na própria linha) o aviso aparece no canto, onde se vê.
    let toastTimer = null;
    function notice(message, positive) {
        showFeedback(e.feedback, message, positive);
        const toast = root.querySelector("[data-vault-toast]");
        if (!toast || root.dataset.vaultDetail === "open") return;
        toast.textContent = message;
        toast.hidden = false;
        toast.setAttribute("data-tone", positive ? "ok" : "error");
        toastTimer = clearTimer(toastTimer);
        toastTimer = schedule(() => { toast.hidden = true; toast.textContent = ""; }, 4000);
    }
    function noticeNote(message, positive) { showFeedback(e.noteFeedback, message, positive); }
    function noticeDocument(message, positive) { showFeedback(e.documentFeedback, message, positive); }

    function showEntry(entry) {
        const previous = e.entryPane.hidden ? null : e.name.textContent;
        if (previous !== entry.name) { hideSecret(); clearFeedback(); }
        renderServiceIcon(e.avatar, doc, entry.name, entry.url, { large: true });
        e.name.textContent = entry.name;
        const category = safe(entry.category);
        e.category.textContent = category;
        e.category.hidden = !category;
        e.username.textContent = safe(entry.username);
        e.rows.username.hidden = !safe(entry.username);
        e.copyUser.disabled = !safe(entry.username);
        e.rows.password.hidden = !safe(entry.password);
        e.copyPassword.disabled = !safe(entry.password);
        e.reveal.disabled = !safe(entry.password);
        e.passwordDisplay.textContent = revealed ? safe(entry.password) : MASK;
        e.passwordDisplay.className = revealed ? "pv-secret is-revealed" : "pv-secret";
        markMaskedSecret(!revealed);
        e.url.textContent = safe(entry.url);
        e.rows.url.hidden = !safe(entry.url);
        e.openUrl.disabled = openable(entry.url) === null;
        e.notes.textContent = safe(entry.notes);
        e.rows.notes.hidden = !safe(entry.notes);
        const tags = Array.isArray(entry.tags) ? entry.tags.filter(tag => typeof tag === "string" && tag.length > 0) : [];
        e.tags.replaceChildren(...tags.map(tag => {
            const chip = doc.createElement("span");
            chip.className = "pv-chip";
            chip.textContent = tag;
            return chip;
        }));
        e.rows.tags.hidden = tags.length === 0;
        e.entryPane.hidden = false;
        e.notePane.hidden = true;
        e.documentPane.hidden = true;
    }

    function showNote(note, full) {
        e.noteTitle.textContent = note.title;
        const category = safe(note.category);
        e.noteCategory.textContent = category;
        e.noteCategory.hidden = !category;
        e.noteUpdated.textContent = new Date(note.updatedUtc).toLocaleDateString("pt-PT");
        renderMarkdownPreview(e.noteContent, full.content);
        e.notePane.hidden = false;
        e.entryPane.hidden = true;
        e.documentPane.hidden = true;
    }

    /// A document's own detail: name, media type, size and (if there is one) a description. Never the
    /// content — that only ever exists as a downloaded Blob, outside this pane entirely.
    function showDocument(document) {
        e.documentName.textContent = document.fileName;
        e.documentName.title = document.fileName;
        e.documentMeta.textContent = `${document.mediaType} · ${formatBytes(document.sizeBytes)}`;
        const description = safe(document.description);
        e.documentDescription.textContent = description;
        e.documentDescriptionRow.hidden = !description;
        endDocumentEdit();
        e.documentPane.hidden = false;
        e.entryPane.hidden = true;
        e.notePane.hidden = true;
    }

    function openDrawer(origin = doc.activeElement, { animate = true } = {}) {
        const wasClosed = root.dataset.vaultDetail !== "open";
        if (wasClosed && drawerOrigin === null) drawerOrigin = origin;
        root.dataset.vaultDetail = "open";
        updateDrawerAccessibility(true);
        if (wasClosed && drawerModal) focusFirstDrawerControl(e.drawer);
        if (animate) motion.drawer(e.drawer);
    }

    /// Whether a form with unsaved input may be abandoned: always when there is none, otherwise only with the
    /// user's confirmation. A forced lock (locked()) never goes through this — it always discards, unconditionally.
    function confirmLeaveDrawer() {
        if (savingEntry) return false;
        // Uma gravação automática em curso não bloqueia a saída: espera-se por ela e decide-se a seguir.
        if (savingNote) return autoSavingNote ? noteAutosaver.settled().then(() => confirmLeaveDrawer()) : false;
        if (selectedDocument && documentSavesInFlight.has(selectedDocument.documentId))
            return confirmDiscard(t("A gravação continua depois de saíres. Continuar?"));
        // Numa nota com título, sair grava primeiro; só se a gravação falhar se pergunta se o texto é para perder.
        if (noteAutosaveEligible())
            return noteAutosaver.flush().then(saved => (saved && !dirty) || confirmDiscard("Perdes o que escreveste. Continuar?"));
        return mode === "view" || !dirty || confirmDiscard("Perdes o que escreveste. Continuar?");
    }

    // Mantém as ações sem rascunho síncronas; uma confirmação pendente só vale para esta seleção/sessão.
    function afterLeaveDecision(decision, action) {
        const ticket = ++leaveRequest;
        const g = generation;
        const previousMode = mode;
        const previousEntry = selectedEntry;
        const previousNote = selectedNote;
        const previousDocument = selectedDocument;
        const previousNav = nav;
        const previousFolder = folder;
        const apply = allowed => {
            if (!allowed || state !== "unlocked" || g !== generation || ticket !== leaveRequest ||
                (mode !== previousMode && !(previousMode === "new-note" && mode === "edit-note" && promotedNewNote)) || selectedEntry !== previousEntry || selectedNote !== previousNote ||
                selectedDocument !== previousDocument || nav !== previousNav || folder !== previousFolder) return false;
            return action();
        };
        return typeof decision === "boolean" ? apply(decision) : decision.then(apply);
    }

    function afterDrawerLeave(action) {
        return afterLeaveDecision(confirmLeaveDrawer(), action);
    }

    function closeDrawer() {
        return afterDrawerLeave(() => {
            const origin = drawerOrigin;
            const originKey = origin?.getAttribute?.("data-key") ?? null;
            const g = generation;
            // A gaveta sai em 120 ms e só depois se limpa; um bloqueio ou outra abertura interrompe e vence.
            motion.leave(e.drawer, () => {
                if (g !== generation || state !== "unlocked") return;
                clearDrawer();
                renderList();
                const replacement = originKey === null
                    ? null
                    : [...e.list.children].find(tile => tile.getAttribute?.("data-key") === originKey) ?? null;
                restoreDrawerFocus(origin, e.search, replacement);
            }, "end");
        });
    }

    // --- Creating, editing and deleting an entry or note -----------------------------------------

    function setEntryFormPasswordReveal(on) {
        e.entryFormPasswordRevealShow.hidden = on;
        e.entryFormPasswordRevealHide.hidden = !on;
        e.entryFormPasswordReveal.setAttribute("aria-pressed", on ? "true" : "false");
    }

    function refreshEntryFormIcon() {
        const icon = root.querySelector("[data-vault-entry-form-icon]");
        if (icon) renderServiceIcon(icon, doc, e.entryFormName.value, e.entryFormUrl.value);
    }

    function resetEntryForm() {
        const pwnedNote = root.querySelector("[data-vault-entry-form-pwned-status]");
        if (pwnedNote) { pwnedNote.textContent = ""; pwnedNote.hidden = true; }
        e.entryFormName.value = "";
        e.entryFormUsername.value = "";
        e.entryFormPassword.value = "";
        e.entryFormPassword.type = "password";
        setEntryFormPasswordReveal(false);
        e.entryFormUrl.value = "";
        entryFolderPicker.clear();
        e.entryFormNotes.value = "";
        setFormFavorite(false);
        refreshEntryFormIcon();
        clearRequiredFieldError(e.entryFormName, e.entryFormError);
    }

    function fillEntryForm(entry) {
        e.entryFormName.value = entry.name;
        e.entryFormUsername.value = entry.username;
        e.entryFormPassword.value = entry.password;
        e.entryFormPassword.type = "password";
        setEntryFormPasswordReveal(false);
        e.entryFormUrl.value = entry.url;
        e.entryFormCategory.value = safe(entry.category);
        entryFolderPicker.refresh(folderNames());
        e.entryFormNotes.value = entry.notes;
        setFormFavorite(entry.isFavorite === true);
        refreshEntryFormIcon();
        clearRequiredFieldError(e.entryFormName, e.entryFormError);
    }

    function resetNoteForm() {
        e.noteFormTitle.value = "";
        noteFolderPicker.clear();
        noteEditor.reset();
        noteBaseline = { title: "", category: "", content: "" };
        setNoteDirty(false);
        updateNoteSaveState();
        clearRequiredFieldError(e.noteFormTitle, e.noteFormError);
    }

    function fillNoteForm(full) {
        e.noteFormTitle.value = full.title;
        e.noteFormCategory.value = safe(full.category);
        noteFolderPicker.refresh(folderNames());
        noteEditor.reset(full.content);
        noteBaseline = { title: e.noteFormTitle.value, category: e.noteFormCategory.value, content: full.content };
        setNoteDirty(false);
        updateNoteSaveState();
        clearRequiredFieldError(e.noteFormTitle, e.noteFormError);
    }

    function clearRequiredFieldError(field, error) {
        field.removeAttribute("aria-invalid");
        field.removeAttribute("aria-describedby");
        error.textContent = "";
    }

    /// O único sítio que escreve o estado «por guardar» da nota: texto e atributo (ponto) juntos.
    function setNoteDirty(value) {
        e.noteEditorStatus.textContent = value ? "Por guardar" : t("Sem alterações por guardar");
        e.noteEditorStatus.dataset.dirty = String(value);
    }

    function refreshNoteDirty() {
        dirty = noteBaseline !== null && (
            e.noteFormTitle.value !== noteBaseline.title
            || e.noteFormCategory.value !== noteBaseline.category
            || noteEditor.getValue() !== noteBaseline.content
        );
        setNoteDirty(dirty);
        updateNoteSaveState();
        if (noteAutosaveEligible()) noteAutosaver.schedule(); else noteAutosaver.cancel();
    }

    function updateNoteSaveState() {
        e.noteFormSave.disabled = savingNote || !dirty;
        e.noteFormSave.setAttribute("aria-busy", String(savingNote));
    }

    function openNewEntry({ animate = true } = {}) {
        if (state !== "unlocked") return;
        return afterDrawerLeave(() => {
            clearDrawer({ preserveOrigin: true });
            resetEntryForm();
            e.entryFormCategory.value = folder?.name ?? "";
            entryFolderPicker.refresh(folderNames());
            mode = "new-entry";
            e.entryFormHeading.textContent = "Nova password";
            e.entryFormPane.hidden = false;
            openDrawer(undefined, { animate });
            e.entryFormName.focus?.();
        });
    }

    function openNewNote() {
        if (state !== "unlocked") return;
        return afterDrawerLeave(() => {
            clearDrawer({ preserveOrigin: true });
            resetNoteForm();
            noteFolderPicker.refresh(folderNames());
            mode = "new-note";
            e.noteFormHeading.textContent = t("Nova nota");
            e.noteFormPane.hidden = false;
            root.dataset.vaultNoteEditor = "open";
            openDrawer();
            noteSheet.opened();
            e.noteFormTitle.focus?.();
        });
    }

    /// The revision a write must be conditioned on lives only in the write-side store, never in the read-only
    /// snapshot this page loads from: editing or deleting a record always looks it up there first.
    /// null means the record is not there yet — not imported, or a network/session failure looking it up.
    async function findCurrentRecord(client, id) {
        const rows = await client.list(vaultIdentifier);
        return rows.find(row => row.id === id) ?? null;
    }

    async function openEditEntry(target) {
        if (state !== "unlocked") return;
        return afterDrawerLeave(async () => {
            const g = generation;
            let current;
            let latest;
            try {
                current = await findCurrentRecord(entriesClient, target.id);
                if (current) latest = await session.decryptEntry(current.recordId, current.envelope);
            } catch (error) {
                if (g !== generation || state !== "unlocked") return;
                if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
                const localMessage = localMode ? localVaultErrorMessage(error) : null;
                notice(localMessage ?? t("Não foi possível preparar a edição."), false);
                return;
            }
            if (g !== generation || state !== "unlocked" || selectedEntry !== target) return;
            if (!current) { notice(t("Esta password ainda não pode ser editada."), false); return; }
            if (!latest || latest.id !== target.id) { notice("Não foi possível preparar a edição.", false); return; }
            entries = byName(entries.map(item => item.id === latest.id ? latest : item));
            clearDrawer({ preserveOrigin: true });
            resetEntryForm();
            fillEntryForm(latest);
            mode = "edit-entry";
            editingRecordId = current.recordId;
            editingRevision = current.revision;
            e.entryFormHeading.textContent = "Editar password";
            e.entryFormPane.hidden = false;
            openDrawer();
            e.entryFormName.focus?.();
        });
    }

    async function openEditNote(target) {
        if (state !== "unlocked" || !inNotesScope() || !noteSummaries.includes(target)) return;
        return afterDrawerLeave(async () => {
            const g = generation;
            let current;
            let full;
            try {
                current = await findCurrentRecord(notesClient, target.id);
                if (current) full = await session.decryptNote(current.recordId, current.envelope);
            } catch (error) {
                if (g !== generation || state !== "unlocked") return;
                if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
                noticeNote(t("Não foi possível preparar a edição."), false);
                return;
            }
            if (g !== generation || state !== "unlocked" || selectedNote !== target) return;
            if (!current) { noticeNote(t("Esta nota ainda não pode ser editada."), false); return; }
            noteRecords = noteRecords.map(record => record.id === target.id
                ? { id: current.id, recordId: current.recordId, envelope: current.envelope } : record);
            noteSummaries = byRecent(noteSummaries.map(note => note.id === target.id ? summarize(target.id, full) : note));
            clearDrawer({ preserveOrigin: true });
            resetNoteForm();
            fillNoteForm(full);
            mode = "edit-note";
            editingRecordId = current.recordId;
            editingRevision = current.revision;
            editingNoteCreatedUtc = full.createdUtc;
            e.noteFormHeading.textContent = t("Editar nota");
            e.noteFormPane.hidden = false;
            root.dataset.vaultNoteEditor = "open";
            openDrawer();
            noteSheet.opened();
            e.noteFormTitle.focus?.();
        });
    }

    function busyEntrySave(on) {
        savingEntry = on;
        for (const field of [e.entryFormName, e.entryFormUsername, e.entryFormPassword, e.entryFormUrl,
            e.entryFormCategory, e.entryFolderSelect, e.entryFormNotes, e.entryFormFavorite, e.entryFormPasswordReveal, e.entryFormGenerate]) field.disabled = on;
        e.entryFormSave.disabled = on;
        if (on) e.entryFormSave.dataset.busy = ""; else delete e.entryFormSave.dataset.busy;
        e.entryFormSaveLabel.textContent = on ? "A guardar…" : "Guardar";
        if (on) {
            e.entryFormError.textContent = t("A guardar…");
            e.entryFormError.focus?.();
        } else if (e.entryFormError.textContent === "A guardar…") {
            e.entryFormError.textContent = "";
        } else if (e.entryFormError.textContent && state === "unlocked") {
            e.entryFormError.focus?.();
        }
    }

    function busyNoteSave(on) {
        savingNote = on;
        autoSavingNote = false;
        e.noteFormTitle.disabled = on;
        e.noteFormCategory.disabled = on;
        e.noteFolderSelect.disabled = on;
        noteEditor.setDisabled(on);
        updateNoteSaveState();
        if (on) e.noteFormSave.dataset.busy = ""; else delete e.noteFormSave.dataset.busy;
        e.noteFormSaveLabel.textContent = on ? "A guardar…" : "Guardar";
        if (on) e.noteEditorStatus.textContent = t("A guardar…");
        else if (noteBaseline !== null) {
            setNoteDirty(dirty);
        }
    }

    function randomIdentifier() {
        const bytes = new Uint8Array(IDENTIFIER_SIZE);
        crypto.getRandomValues(bytes);
        return bytes;
    }

    const CONFLICT_MESSAGE = t("Isto mudou noutro sítio. Fecha e abre de novo.");

    async function submitEntry() {
        const editing = mode === "edit-entry";
        if (state !== "unlocked" || savingEntry || (!editing && mode !== "new-entry")) return;
        const name = e.entryFormName.value.trim();
        if (!name) {
            e.entryFormError.textContent = t("O nome é obrigatório.");
            e.entryFormName.setAttribute("aria-invalid", "true");
            e.entryFormName.setAttribute("aria-describedby", e.entryFormError.id);
            e.entryFormName.focus();
            return;
        }
        clearRequiredFieldError(e.entryFormName, e.entryFormError);
        busyEntrySave(true);
        const g = generation;
        const entryId = editing ? editingRecordId : randomIdentifier();
        const existing = editing ? entries.find(item => item.id === identifierToGuid(entryId)) : null;
        const category = e.entryFormCategory.value.trim();
        const plain = Object.freeze({
            id: identifierToGuid(entryId),
            name,
            username: e.entryFormUsername.value,
            password: e.entryFormPassword.value,
            url: e.entryFormUrl.value,
            notes: e.entryFormNotes.value,
            category: category ? category : null,
            tags: Array.isArray(existing?.tags) ? [...existing.tags] : [],
            isFavorite: e.entryFormFavorite.getAttribute("aria-pressed") === "true"
        });
        let envelope;
        try {
            envelope = await session.encryptEntry(entryId, plain);
            if (g !== generation || state !== "unlocked") return;
            if (editing) await entriesClient.update(vaultIdentifier, entryId, editingRevision, envelope);
            else await entriesClient.create(vaultIdentifier, entryId, envelope);
            if (g !== generation || state !== "unlocked") return;
            entries = byName([...entries.filter(item => item.id !== plain.id), plain]);
            dirty = false;
            busyEntrySave(false);
            clearDrawer({ preserveOrigin: true });
            selectEntry(plain);
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            const localMessage = localMode ? localVaultErrorMessage(error) : null;
            // A conflict while editing offers a choice, because the plaintext to keep and the sealed envelope
            // to retry with are both already in hand; a conflict on create (a fresh random id colliding) is
            // astronomically unlikely and gets the plain message instead of a UI built for a case that never
            // happens in practice.
            if (editing && error instanceof VaultRecordConflictError && envelope) {
                entryConflict = { entryId, plain, envelope };
                e.entryFormConflict.hidden = false;
                return;
            }
            e.entryFormError.textContent = localMessage ?? (error instanceof VaultRecordConflictError
                ? CONFLICT_MESSAGE
                : (editing ? "Não foi possível guardar as alterações." : t("Não foi possível guardar a password.")));
        } finally {
            if (g === generation) busyEntrySave(false);
        }
    }

    /// Grava a nota. Manual: fecha o editor e mostra a nota. Automática (`auto`): o editor fica aberto e utilizável, sem
    /// mexer no foco. Devolve true se ficou gravada.
    async function submitNote({ auto = false } = {}) {
        const editing = mode === "edit-note";
        if (state !== "unlocked" || savingNote || !dirty || (!editing && mode !== "new-note")) return false;
        const title = e.noteFormTitle.value.trim();
        if (!title) {
            if (auto) return false;
            e.noteFormError.textContent = t("O título é obrigatório.");
            e.noteFormTitle.setAttribute("aria-invalid", "true");
            e.noteFormTitle.setAttribute("aria-describedby", e.noteFormError.id);
            e.noteFormTitle.focus();
            return false;
        }
        clearRequiredFieldError(e.noteFormTitle, e.noteFormError);
        if (auto) {
            // Sem busyNoteSave: os campos continuam ativos para se poder escrever durante a gravação.
            savingNote = true;
            autoSavingNote = true;
            updateNoteSaveState();
            noteSheet.showSaving();
        } else {
            noteAutosaver.cancel();
            busyNoteSave(true);
        }
        // O que fica gravado é este instantâneo; o que se escrever entretanto continua por guardar.
        const written = { title: e.noteFormTitle.value, category: e.noteFormCategory.value, content: noteEditor.getValue() };
        const g = generation;
        const noteId = editing ? editingRecordId : randomIdentifier();
        const category = e.noteFormCategory.value.trim();
        const now = clock();
        const plain = Object.freeze({
            id: identifierToGuid(noteId),
            title,
            content: written.content,
            category: category ? category : null,
            createdUtc: editing ? editingNoteCreatedUtc : now,
            updatedUtc: now
        });
        let envelope;
        let failed = false;
        try {
            envelope = await session.encryptNote(noteId, plain);
            if (g !== generation || state !== "unlocked") return false;
            const result = editing
                ? await notesClient.update(vaultIdentifier, noteId, editingRevision, envelope)
                : await notesClient.create(vaultIdentifier, noteId, envelope);
            if (g !== generation || state !== "unlocked") return false;
            const summary = summarize(plain.id, plain);
            noteSummaries = byRecent([...noteSummaries.filter(item => item.id !== plain.id), summary]);
            noteRecords = [...noteRecords.filter(item => item.id !== plain.id), { id: plain.id, recordId: noteId, envelope }];
            if (auto) {
                // A gravação seguinte tem de partir da revisão nova.
                const revision = result?.revision ?? (await findCurrentRecord(notesClient, plain.id))?.revision;
                if (g !== generation || state !== "unlocked") return false;
                if (!editing) {
                    mode = "edit-note";
                    promotedNewNote = true;
                    editingRecordId = noteId;
                    editingNoteCreatedUtc = now;
                    e.noteFormHeading.textContent = t("Editar nota");
                }
                editingRevision = revision;
                noteBaseline = written;
                savingNote = false;
                autoSavingNote = false;
                e.noteFormError.textContent = "";
                refreshNoteDirty();
                if (!dirty) noteSheet.showSaved();
                return true;
            }
            dirty = false;
            clearDrawer({ preserveOrigin: true });
            selectedNote = summary;
            selectedEntry = null;
            showNote(summary, plain);
            openDrawer();
            renderList({ keepFocus: false });
            // O formulário já fechou: a confirmação vai para a região viva do painel de leitura, onde o utilizador está.
            noticeNote(t("Nota guardada."), true);
            // O editor fechou: o foco segue para o título da nota guardada, não para o corpo da página.
            if (!e.drawer.contains?.(doc.activeElement)) e.noteTitle.focus?.();
            return true;
        } catch (error) {
            if (g !== generation || state !== "unlocked") return false;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return false; }
            const localMessage = localMode ? localVaultErrorMessage(error) : null;
            if (editing && error instanceof VaultRecordConflictError && envelope) {
                noteConflict = { noteId, plain, envelope };
                e.noteFormConflict.hidden = false;
                failed = auto;
                return false;
            }
            e.noteFormError.textContent = localMessage ?? (error instanceof VaultRecordConflictError
                ? CONFLICT_MESSAGE
                : noteSaveFailureMessage(error, editing, envelope !== undefined));
            failed = true;
            return false;
        } finally {
            if (g === generation && auto) {
                // Falha da gravação automática: o texto fica no editor e volta-se a tentar na próxima alteração.
                if (autoSavingNote) {
                    savingNote = false;
                    autoSavingNote = false;
                    updateNoteSaveState();
                    setNoteDirty(dirty);
                    if (failed) noteSheet.showError();
                }
            } else if (g === generation) {
                busyNoteSave(false);
                // Os campos desativam-se enquanto guarda e o foco cai no corpo da página: volta ao editor para continuar.
                if (failed && state === "unlocked" && !e.noteFormPane.hidden) noteEditor.focus();
            }
        }
    }

    // --- Resolving a 409 conflict on an edit -----------------------------------------------------
    // "Keep mine" retries the exact write already sealed, against a freshly looked-up revision. "Use the
    // server's" throws the local edit away and shows what is there now. Either way, the choice is the owner's:
    // nothing here ever picks one side on its own.

    async function resolveEntryConflict(keepMine) {
        if (!entryConflict || mode !== "edit-entry") return;
        const { entryId, plain, envelope } = entryConflict;
        const g = generation;
        busyEntrySave(true);
        try {
            const current = await findCurrentRecord(entriesClient, plain.id);
            if (g !== generation || state !== "unlocked") return;
            if (!current) { e.entryFormError.textContent = t("Esta password já não existe."); entryConflict = null; e.entryFormConflict.hidden = true; return; }
            if (keepMine) {
                await entriesClient.update(vaultIdentifier, entryId, current.revision, envelope);
                if (g !== generation || state !== "unlocked") return;
                entries = byName([...entries.filter(item => item.id !== plain.id), plain]);
                dirty = false;
                busyEntrySave(false);
                clearDrawer({ preserveOrigin: true });
                selectEntry(plain);
            } else {
                const server = await session.decryptEntry(current.recordId, current.envelope);
                if (g !== generation || state !== "unlocked") return;
                entries = byName([...entries.filter(item => item.id !== plain.id), server]);
                dirty = false;
                busyEntrySave(false);
                clearDrawer({ preserveOrigin: true });
                selectEntry(server);
            }
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            const localMessage = localMode ? localVaultErrorMessage(error) : null;
            // Still conflicting (someone keeps editing it) or some other failure: the banner stays, so the
            // owner can try again rather than lose the choice they were in the middle of making.
            e.entryFormError.textContent = localMessage ?? (error instanceof VaultRecordConflictError
                ? t("Continua a mudar noutro sítio; tenta outra vez.")
                : t("Não foi possível resolver o conflito."));
        } finally {
            if (g === generation) busyEntrySave(false);
        }
    }

    async function resolveNoteConflict(keepMine) {
        if (!noteConflict || mode !== "edit-note") return;
        const { noteId, plain, envelope } = noteConflict;
        const g = generation;
        busyNoteSave(true);
        try {
            const current = await findCurrentRecord(notesClient, plain.id);
            if (g !== generation || state !== "unlocked") return;
            if (!current) { e.noteFormError.textContent = t("Esta nota já não existe."); noteConflict = null; e.noteFormConflict.hidden = true; return; }
            if (keepMine) {
                await notesClient.update(vaultIdentifier, noteId, current.revision, envelope);
                if (g !== generation || state !== "unlocked") return;
                const summary = summarize(plain.id, plain);
                noteSummaries = byRecent([...noteSummaries.filter(item => item.id !== plain.id), summary]);
                noteRecords = [...noteRecords.filter(item => item.id !== plain.id), { id: plain.id, recordId: noteId, envelope }];
                dirty = false;
                clearDrawer({ preserveOrigin: true });
                selectedNote = summary;
                selectedEntry = null;
                showNote(summary, plain);
                openDrawer();
                renderList({ keepFocus: false });
            } else {
                const server = await session.decryptNote(current.recordId, current.envelope);
                if (g !== generation || state !== "unlocked") return;
                const summary = summarize(plain.id, server);
                noteSummaries = byRecent([...noteSummaries.filter(item => item.id !== plain.id), summary]);
                noteRecords = [...noteRecords.filter(item => item.id !== plain.id), { id: plain.id, recordId: current.recordId, envelope: current.envelope }];
                dirty = false;
                clearDrawer({ preserveOrigin: true });
                selectedNote = summary;
                selectedEntry = null;
                showNote(summary, server);
                openDrawer();
                renderList({ keepFocus: false });
            }
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            const localMessage = localMode ? localVaultErrorMessage(error) : null;
            e.noteFormError.textContent = localMessage ?? (error instanceof VaultRecordConflictError
                ? t("Continua a mudar noutro sítio; tenta outra vez.")
                : t("Não foi possível resolver o conflito."));
        } finally {
            if (g === generation) busyNoteSave(false);
        }
    }

    // Apagar uma password: o item encolhe e sai da lista de imediato, mas o apagamento no servidor só é pedido passados
    // UNDO_MS (5 s). Dentro desse prazo «Anular» devolve o item à lista sem ter tocado nos dados. Se o cofre for bloqueado
    // ou a sessão terminar antes, o pedido de apagamento é enviado já (sem o conteúdo em memória); se falhar, o registo
    // fica onde estava e nada se perde. Só há um apagamento pendente de cada vez: um segundo conclui o primeiro.
    let pendingDelete = null, undoNoticeTimer = null;

    function showUndoNotice(message, withAction) {
        undoNoticeTimer = clearTimer(undoNoticeTimer);
        e.undoText.textContent = message;
        e.undoAction.hidden = !withAction;
        e.undo.hidden = false;
        if (!withAction) undoNoticeTimer = schedule(() => { undoNoticeTimer = null; if (!pendingDelete) hideUndoNotice(); }, UNDO_MS);
    }

    function hideUndoNotice() {
        undoNoticeTimer = clearTimer(undoNoticeTimer);
        e.undo.hidden = true;
        e.undoText.textContent = "";
    }

    function deleteEntry(target) {
        if (state !== "unlocked" || selectedEntry !== target) return;
        flushPendingDelete();
        entries = entries.filter(item => item.id !== target.id);
        shrinkTile(target.id);
        closeDrawer();
        const pending = { target, id: target.id, generation, vaultId: vaultIdentifier, timer: null };
        pendingDelete = pending;
        pending.timer = schedule(() => { void commitPendingDelete(pending); }, UNDO_MS);
        showUndoNotice(t("Password apagada."), true);
    }

    function undoPendingDelete() {
        const pending = pendingDelete;
        if (!pending) return;
        pendingDelete = null;
        pending.timer = clearTimer(pending.timer);
        hideUndoNotice();
        if (pending.generation !== generation || state !== "unlocked") return;
        entries = byName([...entries.filter(item => item.id !== pending.id), pending.target]);
        renderList({ keepFocus: false });
    }

    // Conclui já o apagamento pendente (outro apagamento, bloqueio, fecho da página); não espera pelo fim do prazo.
    function flushPendingDelete() {
        const pending = pendingDelete;
        if (pending) void commitPendingDelete(pending, { releaseTarget: true });
    }

    async function commitPendingDelete(pending, { releaseTarget = false } = {}) {
        if (pendingDelete !== pending) return;
        pendingDelete = null;
        pending.timer = clearTimer(pending.timer);
        hideUndoNotice();
        // Ao bloquear, o conteúdo descifrado não fica retido à espera da resposta do servidor.
        const target = releaseTarget ? null : pending.target;
        pending.target = null;
        const stillHere = () => pending.generation === generation && state === "unlocked";
        const restore = message => {
            if (!stillHere() || !target) return;
            entries = byName([...entries.filter(item => item.id !== pending.id), target]);
            renderList({ keepFocus: false });
            showUndoNotice(message, false);
        };
        let current;
        try {
            const rows = await entriesClient.list(pending.vaultId);
            current = rows.find(row => row.id === pending.id) ?? null;
            if (current) await entriesClient.remove(pending.vaultId, current.recordId, current.revision);
        } catch (error) {
            if (!stillHere()) return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            restore(localMode ? localVaultErrorMessage(error) ?? (error instanceof VaultRecordConflictError ? CONFLICT_MESSAGE : t("Não foi possível apagar a password."))
                : error instanceof VaultRecordConflictError ? CONFLICT_MESSAGE : t("Não foi possível apagar a password."));
        }
    }

    async function deleteNote(target) {
        if (state !== "unlocked" || !inNotesScope()) return;
        const g = generation;
        if (!await confirmAction(t("Apagar esta nota? Não se pode desfazer."))) return;
        if (g !== generation || state !== "unlocked") return;
        setButtonBusy(e.noteDelete, true, t("A apagar…"));
        try { await deleteNoteConfirmed(target, g); } finally { setButtonBusy(e.noteDelete, false); }
    }

    async function deleteNoteConfirmed(target, g) {
        let current;
        try {
            current = await findCurrentRecord(notesClient, target.id);
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            noticeNote((localMode ? localVaultErrorMessage(error) : null) ?? t("Não foi possível apagar a nota."), false);
            return;
        }
        if (g !== generation || state !== "unlocked" || selectedNote !== target) return;
        if (!current) { noticeNote(t("Esta nota já não existe."), false); return; }
        try {
            await notesClient.remove(vaultIdentifier, current.recordId, current.revision);
            if (g !== generation || state !== "unlocked") return;
            noteSummaries = noteSummaries.filter(item => item.id !== target.id);
            noteRecords = noteRecords.filter(item => item.id !== target.id);
            shrinkTile(target.id);
            closeDrawer();
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            noticeNote(localMode ? localVaultErrorMessage(error) ?? (error instanceof VaultRecordConflictError ? CONFLICT_MESSAGE : t("Não foi possível apagar a nota."))
                : error instanceof VaultRecordConflictError ? CONFLICT_MESSAGE : t("Não foi possível apagar a nota."), false);
        }
    }

    // --- Documents: uploading, downloading and deleting ------------------------------------------
    // Só os metadados vivem no mesmo store que entradas e notas; os bytes do conteúdo são outra troca
    // (document-upload.js/document-download.js), alcançada pelo contentId do registo. Renomear ou descrever um
    // documento reescreve só o registo de metadados; o conteúdo nunca é reenviado.

    // Barra de progresso do envio: o valor é o dos blocos já enviados (0 a 100); ao concluir mostra o visto e «Documento
    // enviado» durante COPY_NOTICE_MS. Só atributos e texto (a CSP proíbe estilos em linha); o texto é o que se anuncia.
    let uploadProgressTimer = null;
    function showUploadProgress(fraction, file) {
        uploadProgressTimer = clearTimer(uploadProgressTimer);
        const percent = Math.max(0, Math.min(100, Math.round(fraction * 100)));
        e.upload.hidden = false;
        e.upload.removeAttribute("data-done");
        e.uploadBar.hidden = false;
        e.uploadBar.value = percent;
        e.uploadText.textContent = `${tf("A enviar «{name}»…", { name: fileNameFor(file) })} ${percent}%`;
    }
    function finishUploadProgress(succeeded) {
        uploadProgressTimer = clearTimer(uploadProgressTimer);
        if (!succeeded) { e.upload.hidden = true; e.uploadText.textContent = ""; return; }
        e.uploadBar.value = 100;
        e.upload.setAttribute("data-done", "");
        e.uploadText.textContent = t("Documento enviado.");
        const mark = typeof e.uploadText.prepend === "function" ? createSuccessMark(doc) : null;
        if (mark) e.uploadText.prepend(mark);
        const g = generation;
        uploadProgressTimer = schedule(() => {
            uploadProgressTimer = null;
            if (g === generation) { e.upload.hidden = true; e.uploadText.textContent = ""; e.upload.removeAttribute("data-done"); }
        }, COPY_NOTICE_MS);
    }

    async function uploadDocumentFlow(file) {
        if (state !== "unlocked" || uploadingDocument || replacingDocument || nav !== DOCUMENTS) return;
        uploadingDocument = true;
        e.documentReplace.disabled = true;
        documentNoticeShow("");
        const g = generation;
        e.newButton.disabled = true;
        e.newButton.setAttribute("aria-label", t("A enviar…"));
        e.newButton.setAttribute("title", t("A enviar…"));
        if (e.newButtonLabel) e.newButtonLabel.textContent = t("A enviar…");
        const documentId = randomIdentifier();
        const controller = typeof AbortController === "function" ? new AbortController() : null;
        uploadController = controller;
        try {
            showUploadProgress(0, file);
            const uploaded = await uploadDocumentImpl({
                vaultId: vaultIdentifier, documentId, file, session,
                transport: documentContentClient, signal: controller?.signal,
                // Progresso real: o envio é feito por blocos e cada bloco enviado avança a barra.
                onProgress: ({ uploadedBytes, totalBytes }) => { if (g === generation) showUploadProgress(totalBytes > 0 ? uploadedBytes / totalBytes : 1, file); }
            });
            if (g !== generation || state !== "unlocked") return;
            const now = clock();
            const plain = Object.freeze({
                documentId: identifierToGuid(documentId),
                contentId: identifierToGuid(uploaded.contentId),
                fileName: fileNameFor(file),
                description: null,
                mediaType: mediaTypeFor(file),
                sizeBytes: uploaded.totalContentBytes,
                contentSha256: uploaded.plaintextSha256,
                totalChunks: uploaded.totalChunks,
                createdUtc: now,
                updatedUtc: now,
                linkedEntryIds: [],
                ciphertextBytes: 0
            });
            const envelope = await session.encryptDocumentMetadata(documentId, plain);
            if (g !== generation || state !== "unlocked") return;
            const created = await documentsClient.create(vaultIdentifier, documentId, envelope, uploaded.contentId);
            if (g !== generation || state !== "unlocked") return;
            rememberDocumentRevision(plain.documentId, documentId, created);
            documents = byFileName([...documents, plain]);
            renderList();
            finishUploadProgress(true);
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            finishUploadProgress(false);
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            documentNoticeShow(t("Não foi possível enviar o documento."));
        } finally {
            if (uploadController === controller) uploadController = null;
            if (g === generation) {
                uploadingDocument = false;
                e.newButton.disabled = false;
                e.documentReplace.disabled = false;
                renderList();
            }
        }
    }

    // --- Imagens das notas ----------------------------------------------------------------------------
    // Uma imagem de nota é um documento como outro qualquer (uploadDocument + encryptDocumentMetadata); a nota
    // guarda só `pv-doc:<id em hexadecimal>`. Nenhum formato novo; os backups completos já incluem documentos.
    async function storeNoteImage(blob, name) {
        if (state !== "unlocked") throw new Error("O cofre está bloqueado.");
        const g = generation;
        const documentId = randomIdentifier();
        const file = new File([blob], name, { type: blob.type });
        const uploaded = await uploadDocumentImpl({ vaultId: vaultIdentifier, documentId, file, session, transport: documentContentClient });
        if (g !== generation || state !== "unlocked") throw new Error("O cofre foi bloqueado.");
        const now = clock();
        const plain = Object.freeze({
            documentId: identifierToGuid(documentId),
            contentId: identifierToGuid(uploaded.contentId),
            fileName: fileNameFor(file),
            description: t("Imagem de nota"),
            mediaType: mediaTypeFor(file),
            sizeBytes: uploaded.totalContentBytes,
            contentSha256: uploaded.plaintextSha256,
            totalChunks: uploaded.totalChunks,
            createdUtc: now,
            updatedUtc: now,
            linkedEntryIds: [],
            ciphertextBytes: 0
        });
        const envelope = await session.encryptDocumentMetadata(documentId, plain);
        if (g !== generation || state !== "unlocked") throw new Error("O cofre foi bloqueado.");
        const created = await documentsClient.create(vaultIdentifier, documentId, envelope, uploaded.contentId);
        if (g !== generation || state !== "unlocked") throw new Error("O cofre foi bloqueado.");
        rememberDocumentRevision(plain.documentId, documentId, created);
        documents = byFileName([...documents, plain]);
        return plain.documentId.replaceAll("-", "");
    }

    async function readNoteImage(id) {
        if (state !== "unlocked" || !/^[0-9a-f]{32}$/.test(id)) throw new Error("Imagem indisponível.");
        const guid = `${id.slice(0, 8)}-${id.slice(8, 12)}-${id.slice(12, 16)}-${id.slice(16, 20)}-${id.slice(20)}`;
        const target = documents.find(item => item.documentId === guid);
        if (!target || !/^image\/(png|jpeg|webp|gif)$/.test(target.mediaType)) throw new Error(t("Imagem indisponível."));
        return downloadDocumentImpl({
            vaultId: vaultIdentifier, documentId: guidToIdentifier(target.documentId), contentId: guidToIdentifier(target.contentId),
            session, transport: documentContentClient, mimeType: target.mediaType
        });
    }

    async function downloadSelectedDocument(target) {
        if (state !== "unlocked" || selectedDocument !== target) return;
        const g = generation;
        setButtonBusy(e.documentDownload, true, t("A descarregar…"));
        try {
            const blob = await downloadDocumentImpl({
                vaultId: vaultIdentifier,
                documentId: guidToIdentifier(target.documentId),
                contentId: guidToIdentifier(target.contentId),
                session,
                transport: documentContentClient,
                mimeType: target.mediaType
            });
            if (g !== generation || state !== "unlocked" || selectedDocument !== target) return;
            const url = URL.createObjectURL(blob);
            try {
                const link = doc.createElement("a");
                link.href = url;
                link.download = target.fileName;
                link.click();
            } finally {
                schedule(() => URL.revokeObjectURL(url), 0);
            }
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            noticeDocument(t("Não foi possível descarregar o documento."), false);
        } finally {
            setButtonBusy(e.documentDownload, false);
        }
    }

    /// Sai da edição sem tocar no registo: esconde o formulário e limpa o estado local (nunca o que foi gravado).
    function endDocumentEdit() {
        e.documentEditForm.hidden = true;
        e.documentEditConflict.hidden = true;
        e.documentEditError.textContent = "";
        e.documentNameInput.removeAttribute("aria-invalid");
        e.documentNameInput.removeAttribute("aria-describedby");
        e.documentNameInput.value = "";
        e.documentDescriptionInput.value = "";
        documentBaseline = null;
        documentConflict = null;
        documentEditOperation += 1;
        setDocumentEditBusy(false);
        e.documentEdit.hidden = false;
        if (mode === "edit-document") { mode = "view"; dirty = false; }
    }

    /// Enquanto a gravação está pendente, o formulário não aceita texto novo nem se descarta: o que se escrevesse
    /// agora perder-se-ia quando a gravação terminasse.
    function setDocumentEditBusy(busy) {
        for (const control of [e.documentEditCancel, e.documentNameInput, e.documentDescriptionInput]) control.disabled = busy;
        setButtonBusy(e.documentEditSave, busy, t("A guardar…"));
    }

    /// Fim de uma gravação ou resolução: tudo volta a estar ativo, exceto os campos de texto enquanto o painel de
    /// conflito estiver à vista (não se escreve contra um conflito por resolver).
    function settleDocumentEditControls() {
        setDocumentEditBusy(false);
        if (documentConflict) { e.documentNameInput.disabled = true; e.documentDescriptionInput.disabled = true; }
    }

    function refreshDocumentDirty() {
        dirty = documentBaseline !== null && (
            e.documentNameInput.value !== documentBaseline.fileName
            || e.documentDescriptionInput.value !== documentBaseline.description);
    }

    function openDocumentEdit() {
        if (replacingDocument || state !== "unlocked" || nav !== DOCUMENTS || !selectedDocument || mode !== "view") return;
        // Uma gravação anterior deste documento ainda a decorrer: abrir outra edição sobrepor-se-ia a ela.
        if (documentSavesInFlight.has(selectedDocument.documentId)) { noticeDocument(t("A gravar o documento… tenta daqui a pouco."), false); return; }
        documentOperationStart();
        e.documentNameInput.value = selectedDocument.fileName;
        e.documentDescriptionInput.value = safe(selectedDocument.description);
        documentBaseline = { fileName: e.documentNameInput.value, description: e.documentDescriptionInput.value };
        documentConflict = null;
        e.documentEditConflict.hidden = true;
        e.documentEditError.textContent = "";
        mode = "edit-document";
        dirty = false;
        e.documentEditForm.hidden = false;
        e.documentEdit.hidden = true;
        motion.enter(e.documentEditForm);
        e.documentNameInput.focus?.();
        e.documentNameInput.select?.();
    }

    function cancelDocumentEdit() {
        if (mode !== "edit-document" || (selectedDocument && documentSavesInFlight.has(selectedDocument.documentId))) return;
        return afterDrawerLeave(() => {
            endDocumentEdit();
            e.documentEdit.focus?.();
        });
    }

    /// Guarda a revisão devolvida por uma gravação. Sem revisão devolvida, esquece a anterior (que já não vale):
    /// o documento deixa de poder ser gravado até o cofre ser recarregado, em vez de usar uma revisão errada.
    function rememberDocumentRevision(documentGuid, recordId, written) {
        if (written?.revision === undefined || written?.revision === null) documentRevisions.delete(documentGuid);
        else documentRevisions.set(documentGuid, { recordId, revision: written.revision });
    }

    /// O update falhou com «sessão» (o transporte trata 404 como tal): só é perda de sessão se a lista ainda
    /// responder; se responder e o documento já não estiver lá, foi apagado noutro sítio.
    async function documentIsGone(documentGuid) {
        try { return (await findCurrentRecord(documentsClient, documentGuid)) === null; } catch { return false; }
    }

    /// Mostra o documento já gravado (a versão local ou a do servidor) e substitui-o na lista.
    function finishDocumentEdit(saved, message) {
        documents = byFileName([...documents.filter(item => item.documentId !== saved.documentId), saved]);
        selectedDocument = saved;
        showDocument(saved);
        renderList({ keepFocus: false });
        noticeDocument(message, true);
        e.documentEdit.focus?.();
    }

    function documentOperationStart() { documentEditOperation += 1; }

    /// Depois de gravar: mostra o documento gravado, a não ser que o utilizador tenha escrito mais entretanto
    /// (defesa: os campos estão desativados durante a gravação) — nesse caso o formulário fica aberto com o
    /// texto novo como rascunho por guardar.
    function completeEditSave(saved, message, snapshot) {
        if (e.documentNameInput.value === snapshot.fileName && e.documentDescriptionInput.value === snapshot.description) {
            dirty = false;
            finishDocumentEdit(saved, message);
            return;
        }
        documents = byFileName([...documents.filter(item => item.documentId !== saved.documentId), saved]);
        selectedDocument = saved;
        documentBaseline = { fileName: saved.fileName, description: safe(saved.description) };
        refreshDocumentDirty();
        dirty = true;
        // O conflito (se havia) ficou resolvido pela gravação: o formulário volta a ser um editor normal.
        documentConflict = null;
        e.documentEditConflict.hidden = true;
        e.documentEditError.textContent = "";
        // O cabeçalho do detalhe segue o registo gravado (só textContent/title; showDocument terminaria a edição).
        e.documentName.textContent = saved.fileName;
        e.documentName.title = saved.fileName;
        e.documentMeta.textContent = `${saved.mediaType} · ${formatBytes(saved.sizeBytes)}`;
        renderList({ keepFocus: false });
        noticeDocument(message, true);
    }

    function staleDocumentNotice(target) {
        documentNoticeShow(tf("O documento «{name}» mudou noutro sítio. A gravação não foi aplicada.", { name: target.fileName }));
    }

    /// O utilizador saiu da edição durante a gravação: o registo gravado só entra na lista (e avisa), sem
    /// tocar na seleção, no painel de detalhe nem no formulário.
    function mergeSavedDocument(saved, message) {
        documents = byFileName([...documents.filter(item => item.documentId !== saved.documentId), saved]);
        renderList({ keepFocus: false });
        documentNoticeShow(message);
    }

    async function submitDocumentEdit() {
        if (state !== "unlocked" || mode !== "edit-document" || !selectedDocument || documentConflict || documentSavesInFlight.has(selectedDocument.documentId)) return;
        const target = selectedDocument;
        let edited;
        try {
            edited = withEditedMetadata(target, { fileName: e.documentNameInput.value, description: e.documentDescriptionInput.value }, clock());
        } catch {
            e.documentEditError.textContent = t("O nome é obrigatório, tem no máximo 260 caracteres e não pode conter / \\ ou :");
            e.documentNameInput.setAttribute("aria-invalid", "true");
            e.documentNameInput.setAttribute("aria-describedby", e.documentEditError.id);
            e.documentNameInput.focus?.();
            return;
        }
        clearRequiredFieldError(e.documentNameInput, e.documentEditError);
        if (!dirty) { endDocumentEdit(); e.documentEdit.focus?.(); return; }
        // A revisão conhecida desde o carregamento (ou da última gravação), nunca uma consulta fresca: assim uma
        // alteração feita noutro dispositivo dá 409 em vez de ser sobrescrita em silêncio.
        const known = documentRevisions.get(target.documentId);
        if (!known) { e.documentEditError.textContent = t("Não foi possível guardar as alterações."); return; }
        const snapshot = { fileName: e.documentNameInput.value, description: e.documentDescriptionInput.value };
        const g = generation;
        const operation = documentEditOperation;
        const isCurrent = () => operation === documentEditOperation;
        documentSavesInFlight.add(target.documentId);
        setDocumentEditBusy(true);
        const documentId = guidToIdentifier(target.documentId);
        let envelope;
        try {
            envelope = await session.encryptDocumentMetadata(documentId, edited);
            if (g !== generation || state !== "unlocked" || !isCurrent() || selectedDocument !== target) return;
            const written = await documentsClient.update(vaultIdentifier, known.recordId, known.revision, envelope);
            if (g !== generation || state !== "unlocked") return;
            rememberDocumentRevision(edited.documentId, known.recordId, written);
            if (!isCurrent() || !mayApplyEdit({ sameGeneration: true, state, mode, sameTarget: selectedDocument === target })) {
                mergeSavedDocument(edited, "Documento atualizado.");
                return;
            }
            completeEditSave(edited, "Documento atualizado.", snapshot);
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) {
                const gone = await documentIsGone(target.documentId);
                if (g !== generation || state !== "unlocked") return;
                if (!gone) { signedOut(t(SESSION_ENDED)); return; }
                documentRevisions.delete(target.documentId);
                if (isCurrent()) e.documentEditError.textContent = t("Este documento já não existe.");
                else documentNoticeShow(t("Este documento já não existe."));
                return;
            }
            if (error instanceof VaultRecordConflictError) {
                if (!isCurrent()) { staleDocumentNotice(target); return; }
                if (envelope) {
                    documentConflict = { documentId, plain: edited, envelope, snapshot };
                    e.documentEditConflict.hidden = false;
                    return;
                }
                e.documentEditError.textContent = CONFLICT_MESSAGE;
                return;
            }
            if (isCurrent()) e.documentEditError.textContent = t("Não foi possível guardar as alterações.");
            else documentNoticeShow(t("Não foi possível guardar as alterações."));
        } finally {
            if (g === generation) {
                documentSavesInFlight.delete(target.documentId);
                if (isCurrent() && mode === "edit-document") settleDocumentEditControls();
            }
        }
    }

    // Mesmo padrão da nota: «manter as minhas» repete o envelope já cifrado contra a revisão atual; «usar a
    // do servidor» descarta a edição local. A escolha é sempre do utilizador. O conflito pertence à edição que
    // o criou (documentEditOperation); uma resposta tardia de outra edição nunca toca no editor atual.
    async function resolveDocumentConflict(keepMine) {
        if (!documentConflict || mode !== "edit-document" || !selectedDocument || documentSavesInFlight.has(selectedDocument.documentId)) return;
        const { documentId, plain, envelope, snapshot } = documentConflict;
        const target = selectedDocument;
        const g = generation;
        const operation = documentEditOperation;
        const isCurrent = () => operation === documentEditOperation;
        const applicable = () => isCurrent() && mayApplyEdit({ sameGeneration: g === generation, state, mode, sameTarget: selectedDocument === target });
        documentSavesInFlight.add(target.documentId);
        setDocumentEditBusy(true);
        try {
            const current = await findCurrentRecord(documentsClient, plain.documentId);
            if (g !== generation || state !== "unlocked") return;
            if (!current) {
                documentRevisions.delete(plain.documentId);
                if (isCurrent()) { e.documentEditError.textContent = t("Este documento já não existe."); documentConflict = null; e.documentEditConflict.hidden = true; }
                else documentNoticeShow(t("Este documento já não existe."));
                return;
            }
            if (keepMine) {
                // O utilizador pode ter descartado a edição enquanto a consulta decorria: nada é escrito.
                if (!isCurrent()) { staleDocumentNotice(target); return; }
                // Sobrescrita escolhida pelo utilizador: o mesmo envelope contra a revisão acabada de ler.
                const written = await documentsClient.update(vaultIdentifier, documentId, current.revision, envelope);
                if (g !== generation || state !== "unlocked") return;
                rememberDocumentRevision(plain.documentId, documentId, written);
                if (!applicable()) { mergeSavedDocument(plain, "Documento atualizado."); return; }
                completeEditSave(plain, "Documento atualizado.", snapshot);
            } else {
                const server = await session.decryptDocumentMetadata(current.recordId, current.envelope);
                if (g !== generation || state !== "unlocked") return;
                rememberDocumentRevision(server.documentId, current.recordId, current);
                if (!applicable()) { mergeSavedDocument(server, t("Versão do servidor aberta.")); return; }
                dirty = false;
                finishDocumentEdit(server, t("Versão do servidor aberta."));
            }
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            if (!isCurrent()) {
                documentNoticeShow(error instanceof VaultRecordConflictError ? tf("O documento «{name}» mudou noutro sítio. A gravação não foi aplicada.", { name: target.fileName }) : "Não foi possível resolver o conflito.");
                return;
            }
            e.documentEditError.textContent = error instanceof VaultRecordConflictError
                ? t("Continua a mudar noutro sítio; tenta outra vez.")
                : t("Não foi possível resolver o conflito.");
        } finally {
            if (g === generation) {
                documentSavesInFlight.delete(target.documentId);
                if (isCurrent() && mode === "edit-document") settleDocumentEditControls();
            }
        }
    }

    /// Substitui o conteúdo de um documento já enviado, de forma atómica para o utilizador: o conteúdo novo
    /// sobe PRIMEIRO com um contentId novo; só depois os metadados novos são cifrados e gravados com a
    /// revisão conhecida desde o carregamento ou a última gravação (uma alteração concorrente dá 409). Se o update falhar,
    /// a ligação antiga mantém-se; a nova carga é abortada no conflito ou recolhida mais tarde se o pedido não chegar ao servidor.
    async function replaceSelectedDocument(file) {
        if (state !== "unlocked" || nav !== DOCUMENTS || !selectedDocument || mode !== "view" || replacingDocument || uploadingDocument) return;
        if (documentSavesInFlight.has(selectedDocument.documentId)) { noticeDocument(t("A gravar o documento… tenta daqui a pouco."), false); return; }
        const target = selectedDocument;
        const g = generation;
        replacingDocument = true;
        setButtonBusy(e.documentReplace, true, t("A substituir…"));
        e.documentEdit.disabled = true;
        e.newButton.disabled = true;
        e.documentDelete.disabled = true;
        const documentId = guidToIdentifier(target.documentId);
        const controller = typeof AbortController === "function" ? new AbortController() : null;
        replaceController = controller;
        const applicable = () => mayApplyReplacement({
            sameGeneration: g === generation, state, mode, sameTarget: selectedDocument === target
        });
        // Depois de o envio confirmar o conteúdo, nunca sair em silêncio: o aviso fica na zona de avisos da lista.
        const stale = () => {
            if (g === generation && state === "unlocked") {
                documentNoticeShow(t("O documento mudou entretanto. Tenta substituir outra vez."));
            }
        };
        try {
            const uploaded = await uploadDocumentImpl({
                vaultId: vaultIdentifier, documentId, file, session,
                transport: documentContentClient, signal: controller?.signal
            });
            if (!applicable()) { stale(); return; }
            const replaced = withReplacedContent(target, { ...uploaded, contentId: identifierToGuid(uploaded.contentId) }, file, clock());
            // Revisão conhecida (não uma consulta fresca): uma alteração noutro dispositivo dá 409 e nada é
            // sobrescrito; o servidor aborta a nova carga que ficou sem registo.
            const known = documentRevisions.get(target.documentId);
            if (!known) { noticeDocument(t("Não foi possível substituir o conteúdo."), false); return; }
            const envelope = await session.encryptDocumentMetadata(documentId, replaced);
            if (!applicable()) { stale(); return; }
            const written = await documentsClient.update(vaultIdentifier, known.recordId, known.revision, envelope,
                guidToIdentifier(target.contentId), uploaded.contentId);
            if (g !== generation || state !== "unlocked") return;
            rememberDocumentRevision(replaced.documentId, known.recordId, written);
            if (applicable()) { finishDocumentEdit(replaced, t("Conteúdo substituído.")); return; }
            // O update já foi gravado mas o utilizador mudou de vista: só se atualiza a lista em memória e
            // avisa-se, sem tocar na seleção, no painel de detalhe nem no drawer.
            documents = byFileName([...documents.filter(item => item.documentId !== replaced.documentId), replaced]);
            renderList({ keepFocus: false });
            documentNoticeShow(t("Conteúdo substituído."));
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) {
                if (await documentIsGone(target.documentId)) {
                    if (g !== generation || state !== "unlocked") return;
                    documentRevisions.delete(target.documentId);
                    noticeDocument(t("Este documento já não existe."), false);
                    return;
                }
                if (g !== generation || state !== "unlocked") return;
                signedOut(t(SESSION_ENDED));
                return;
            }
            const message = error instanceof VaultRecordConflictError
                ? t("Este documento mudou noutro sítio. Bloqueia e abre o cofre outra vez.")
                : t("Não foi possível substituir o conteúdo.");
            if (mode === "view" && selectedDocument === target) noticeDocument(message, false);
            else documentNoticeShow(message);
        } finally {
            if (replaceController === controller) replaceController = null;
            if (g === generation) {
                replacingDocument = false;
                setButtonBusy(e.documentReplace, false);
                e.documentEdit.disabled = false;
                e.documentDelete.disabled = false;
                e.newButton.disabled = false;
            }
        }
    }

    async function deleteDocument(target) {
        if (state !== "unlocked") return;
        const g = generation;
        if (!await confirmAction(t("Apagar este documento? Não se pode desfazer."))) return;
        if (g !== generation || state !== "unlocked") return;
        setButtonBusy(e.documentDelete, true, t("A apagar…"));
        try { await deleteDocumentConfirmed(target, g); } finally { setButtonBusy(e.documentDelete, false); }
    }

    async function deleteDocumentConfirmed(target, g) {
        let current;
        try {
            current = await findCurrentRecord(documentsClient, target.documentId);
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            noticeDocument(t("Não foi possível apagar o documento."), false);
            return;
        }
        if (g !== generation || state !== "unlocked" || selectedDocument !== target) return;
        if (!current) { noticeDocument(t("Este documento já não existe."), false); return; }
        try {
            await documentsClient.remove(vaultIdentifier, current.recordId, current.revision, guidToIdentifier(target.contentId));
            if (g !== generation || state !== "unlocked") return;
            documents = documents.filter(item => item.documentId !== target.documentId);
            documentRevisions.delete(target.documentId);
            shrinkTile(target.documentId);
            closeDrawer();
        } catch (error) {
            if (g !== generation || state !== "unlocked") return;
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            noticeDocument(error instanceof VaultRecordConflictError ? CONFLICT_MESSAGE : t("Não foi possível apagar o documento."), false);
        }
    }

    // --- Selecting ---------------------------------------------------------------------------------------------

    function selectEntry(entry, origin = doc.activeElement) {
        if (state !== "unlocked") return;
        return afterDrawerLeave(() => {
            if (mode !== "view") clearDrawer({ preserveOrigin: true });
            if (selectedEntry !== entry) hideSecret();
            selectedEntry = entry;
            selectedNote = null;
            selectedDocument = null;
            showEntry(entry);
            openDrawer(origin);
            renderList({ keepFocus: true });
        });
    }

    /// A document's metadata is already decrypted (loadRecords() does that once, like an entry), so
    /// selecting one is synchronous — nothing here ever touches the content itself.
    function selectDocument(document, origin = doc.activeElement) {
        if (state !== "unlocked" || nav !== DOCUMENTS) return;
        return afterDrawerLeave(() => {
            if (mode !== "view") clearDrawer({ preserveOrigin: true });
            selectedEntry = null;
            selectedNote = null;
            selectedDocument = document;
            showDocument(document);
            openDrawer(origin);
            renderList({ keepFocus: true });
        });
    }

    // Notes are reached from their own section and from inside a folder, where they sit beside the entries.
    const inNotesScope = () => nav === NOTES || (nav === FOLDERS && folder !== null);

    async function selectNote(note, origin = doc.activeElement) {
        if (state !== "unlocked" || !inNotesScope() || !noteSummaries.includes(note)) return;
        return afterDrawerLeave(async () => {
            if (mode !== "view") clearDrawer({ preserveOrigin: true });
            selectedNote = note;
            selectedEntry = null;
            selectedDocument = null;
            const g = generation;
            const r = ++request;
            const stored = noteRecords.find(record => record.id === note.id);
            if (!stored) { locked(t("Não foi possível abrir a nota.")); return; }
            try {
                const full = await session.decryptNote(stored.recordId, stored.envelope);
                if (state !== "unlocked" || !inNotesScope() || g !== generation || r !== request || selectedNote !== note) return;
                showNote(note, full);
                openDrawer(origin);
                renderList({ keepFocus: true });
            } catch {
                if (state === "unlocked" && g === generation) locked("Não foi possível abrir a nota.");
            }
        });
    }

    // --- The grid ----------------------------------------------------------------------------------------------

    /// What the current view shows, best match first: { kind, items } where kind names how to draw them.
    // Pesquisar nas listas procura em tudo (decisão de 2026-12-22); nas Pastas continua limitado a pastas.
    const GROUPS = Object.freeze({ entry: "Passwords", note: "Notas", document: "Documentos" });
    const sectionKind = () => nav === NOTES ? "note" : nav === DOCUMENTS ? "document" : "entry";

    function searchAll() {
        const found = {
            entry: rank(entries, term, { primary: entry => entry.name, secondary: entry => [entry.username, entry.url, entry.category, ...(Array.isArray(entry.tags) ? entry.tags : [])] }),
            note: rank(byRecent(noteSummaries), term, { primary: note => note.title, secondary: note => [note.category] }),
            document: rank(byFileName(documents), term, { primary: document => document.fileName, secondary: document => [document.mediaType, safe(document.description)] })
        };
        const own = sectionKind();
        const order = [own, ...Object.keys(GROUPS).filter(type => type !== own)];
        return { kind: "all", items: order.flatMap(type => found[type].map(value => ({ type, value }))), total: entries.length + noteSummaries.length + documents.length };
    }

    // Um resultado de outra secção leva primeiro a essa secção: o detalhe e as suas ações são os de sempre.
    async function openResult(type, item, select) {
        const target = type === "note" ? NOTES : type === "document" ? DOCUMENTS : ENTRIES;
        if (nav === target || (type === "entry" && nav === FAVORITES)) { await select(); return; }
        if (await setNav(target) === false || nav !== target) return;
        await select();
    }

    function visible() {
        if (term && nav !== FOLDERS) return searchAll();
        if (nav === NOTES) {
            const items = rank(byRecent(noteSummaries), term, { primary: note => note.title, secondary: note => [note.category] });
            return { kind: "note", items, total: noteSummaries.length };
        }
        if (nav === DOCUMENTS) {
            const items = rank(byFileName(documents), term, {
                primary: document => document.fileName,
                secondary: document => [document.mediaType, safe(document.description)]
            });
            return { kind: "document", items, total: documents.length };
        }
        // As pastas guardam só passwords (decisão de 2026-12-22): as notas veem-se em Notas, mesmo que tenham categoria.
        if (nav === FOLDERS && folder === null) {
            const folders = foldersOf(entries);
            const items = rank(folders, term, { primary: item => item.name });
            return { kind: "folder", items, total: folders.length };
        }
        if (nav === FOLDERS) {
            const contents = entries.filter(value => typeof value.category === "string" && value.category.toLocaleLowerCase() === folder.key);
            const items = rank(contents, term, {
                primary: entry => entry.name,
                secondary: entry => [entry.username, entry.url, entry.category, ...(Array.isArray(entry.tags) ? entry.tags : [])]
            });
            return { kind: "entry", items, total: contents.length, summary: countOf(ENTRIES, contents.length) };
        }
        let base = entries;
        if (nav === FAVORITES) base = entries.filter(entry => entry.isFavorite === true);
        const items = rank(base, term, {
            primary: entry => entry.name,
            secondary: entry => [entry.username, entry.url, entry.category, ...(Array.isArray(entry.tags) ? entry.tags : [])]
        });
        return { kind: "entry", items, total: base.length };
    }

    function emptyStateFor(shown) {
        if (shown.total === 0) {
            if (nav === NOTES) return { title: "Sem notas", message: "Não há notas nesta cópia." };
            if (nav === DOCUMENTS && documentsUnavailable) return { title: "Documentos indisponíveis", message: "Não foi possível ler os documentos desta cópia agora." };
            if (nav === DOCUMENTS) return { title: "Sem documentos", message: "Ainda não enviaste nenhum documento." };
            if (nav === FAVORITES) return { title: "Sem favoritos", message: "Nenhuma password foi marcada como favorita." };
            if (nav === FOLDERS && folder === null) return { title: "Sem pastas", message: "Nenhuma password desta cópia tem pasta." };
            if (nav === FOLDERS) return { title: "Pasta vazia", message: "Esta pasta não tem passwords." };
            return { title: "Sem passwords", message: t("Não há passwords nesta cópia."), actions: [{ label: t("Nova password"), onClick: () => workspaceShortcut("new-entry") },
                ...(views ? [{ label: t("Importar"), onClick: () => openPanel("transfer", "transfer") }] : [])] };
        }
        return { title: "Sem resultados", message: t("Nada corresponde à pesquisa.") };
    }

    const rowActions = item => [
        ...(safe(item.password) ? [{ name: "copy-password", icon: "key", label: t("Copiar password") }] : []),
        ...(safe(item.username) ? [{ name: "copy-username", icon: "user", label: t("Copiar utilizador") }] : []),
        { name: "details", icon: "more", label: t("Abrir detalhe") }
    ];

    function tileFor(kind, item, open = select => select()) {
        if (kind === "all") {
            const tile = tileFor(item.type, item.value, select => void openResult(item.type, item.value, select));
            tile.setAttribute("aria-description", t(GROUPS[item.type]));
            return tile;
        }
        if (kind === "folder") {
            const tile = createTile(doc, { kind, title: item.name, subtitle: countOf(ENTRIES, item.count), term, key: item.key });
            tile.addEventListener("click", () => openFolder(item));
            return tile;
        }
        if (kind === "note") {
            const tile = createTile(doc, { kind, title: item.title, subtitle: safe(item.category), selected: item === selectedNote, term, key: item.id });
            tile.addEventListener("click", event => { const origin = event.currentTarget; void open(() => selectNote(item, origin.isConnected === false ? undefined : origin)); });
            return tile;
        }
        if (kind === "document") {
            const subtitle = `${item.mediaType} · ${formatBytes(item.sizeBytes)}`;
            const tile = createTile(doc, { kind, title: item.fileName, subtitle, selected: item === selectedDocument, term, key: item.documentId });
            tile.addEventListener("click", event => { const origin = event.currentTarget; void open(() => selectDocument(item, origin.isConnected === false ? undefined : origin)); });
            return tile;
        }
        const tile = createTile(doc, { kind, title: item.name, website: item.url, subtitle: safe(item.username), category: safe(item.category), selected: item === selectedEntry, favorite: item.isFavorite === true, term, key: item.id, actions: rowActions(item) });
        tile.addEventListener("click", event => {
            const action = event.target?.closest?.("[data-tile-action]")?.getAttribute("data-tile-action") ?? null;
            if (action === "copy-password") void copySelected("password", item);
            else if (action === "copy-username") void copySelected("username", item);
            else { const origin = event.currentTarget; void open(() => selectEntry(item, origin.isConnected === false ? undefined : origin)); }
        });
        return tile;
    }

    /// Draws the header and the tiles for the current view. Cheap enough to run on every keystroke.
    // Mudar de secção (Passwords, Favoritos, Notas...) faz a lista entrar com a mesma curva do resto da interface;
    // só opacity/translate, e 0 ms com movimento reduzido (tokens --motion-*). Atualizar a lista não anima.
    let renderedSection = null;
    // Vistas cuja primeira apresentação já teve cascata (por desbloqueio): pesquisar ou atualizar nunca a repete.
    let cascadedViews = new Set(), cascadeGeneration = -1;
    // Que itens a lista mostrou da última vez (por vista e sessão): serve só para animar os que entram ao filtrar.
    let renderedList = { view: null, keys: new Set(), generation: -1 };
    function renderList({ keepFocus = false } = {}) {
        if (renderedSection !== null && renderedSection !== nav)
            motion.slide(e.list, Math.sign(NAV_ORDER.indexOf(nav) - NAV_ORDER.indexOf(renderedSection)) || 1);
        renderedSection = nav;
        const shown = visible();
        const focused = keepFocus ? doc.activeElement?.getAttribute?.("data-key") ?? null : null;

        e.title.textContent = nav === FOLDERS && folder !== null ? folder.name : t(TITLES[nav]);
        root.dataset.vaultSection = nav;
        const collectionTitle = root.querySelector("[data-vault-collection-title]");
        if (collectionTitle) collectionTitle.textContent = e.title.textContent;
        const inFolder = nav === FOLDERS && folder !== null;
        e.folderBack.hidden = !inFolder;
        e.folderRename.hidden = !inFolder;
        e.folderDelete.hidden = !inFolder;
        const plural = nav === FOLDERS ? FOLDERS : nav;
        e.count.textContent = term ? tf("{n} de {total}", { n: shown.items.length, total: shown.total }) : inFolder ? (shown.summary || countOf(ENTRIES, 0)) : countOf(plural, shown.total);
        e.search.placeholder = nav === NOTES ? "Pesquisar notas" : nav === DOCUMENTS ? "Pesquisar documentos" : nav === FAVORITES ? "Pesquisar favoritos" : nav === FOLDERS && folder === null ? "Pesquisar pastas" : inFolder ? "Pesquisar na pasta" : "Pesquisar passwords";
        e.search.setAttribute("aria-label", e.search.placeholder);
        const newLabel = nav === NOTES ? "Nova nota" : nav === DOCUMENTS ? "Enviar documento" : "Nova password";
        if (!uploadingDocument) {
            const entryShortcutAvailable = nav !== NOTES && nav !== DOCUMENTS;
            e.newButton.setAttribute("aria-label", newLabel);
            const workspaceLabel = WORKSPACE_SHORTCUT_LABELS[nav === NOTES ? "new-note" : nav === DOCUMENTS ? "new-document" : "new-entry"];
            e.newButton.setAttribute("title", entryShortcutAvailable ? `${newLabel} (N na lista; ${workspaceLabel})` : `${newLabel} (${workspaceLabel})`);
            if (entryShortcutAvailable) e.newButton.setAttribute("aria-keyshortcuts", "N"); else e.newButton.removeAttribute("aria-keyshortcuts");
            if (e.newButtonLabel) e.newButtonLabel.textContent = newLabel;
        }
        for (const [key, button] of Object.entries(e.nav)) {
            const on = key === nav && panel === null;
            button.className = on ? "pv-rail__item is-active" : "pv-rail__item";
            button.setAttribute("aria-current", on ? "page" : "false");
        }
        for (const button of root.querySelectorAll("[data-vault-mobile-nav]")) {
            const on = button.dataset.vaultMobileNav === nav && panel === null;
            button.setAttribute("aria-current", on ? "page" : "false");
        }
        for (const button of root.querySelectorAll("[data-vault-panel-open]")) {
            const on = button.dataset.vaultPanelOpen === panel;
            button.setAttribute("aria-current", on ? "page" : "false");
            button.classList?.toggle("is-active", on);
        }
        e.list.setAttribute("aria-label", t(TITLES[nav]));

        if (shown.items.length === 0) {
            // Sem opções, um listbox é ARIA inválido (aria-required-children): o contentor passa a grupo com o estado vazio.
            e.list.setAttribute("role", "group");
            e.list.replaceChildren(createEmptyState(doc, emptyStateFor(shown)));
            renderedList = { view: `${nav}:${folder?.name ?? ""}`, keys: new Set(), generation };
            return;
        }
        let group = null;
        e.list.setAttribute("role", "listbox");
        e.list.replaceChildren(...shown.items.flatMap(item => {
            const tile = tileFor(shown.kind, item);
            if (shown.kind !== "all" || item.type === group) return [tile];
            group = item.type;
            const heading = doc.createElement("div");
            heading.className = "pv-group";
            heading.setAttribute("role", "presentation");
            heading.setAttribute("aria-hidden", "true");
            heading.textContent = t(GROUPS[item.type]);
            return [heading, tile];
        }));
        const options = tiles();
        if (cascadeGeneration !== generation) { cascadedViews = new Set(); cascadeGeneration = generation; }
        const viewKey = `${nav}:${folder?.name ?? ""}`;
        let cascaded = false;
        if (!term && !keepFocus && !cascadedViews.has(viewKey)) {
            cascadedViews.add(viewKey);
            motion.cascade(options);
            cascaded = true;
        }
        // Pesquisar: só os itens que entram na lista filtrada aparecem com fade (100 ms); os que saem não encolhem.
        const keys = new Set(options.map(tile => tile.getAttribute("data-key")));
        if (!cascaded && renderedList.view === viewKey && renderedList.generation === generation)
            motion.fadeIn?.(options.filter(tile => !renderedList.keys.has(tile.getAttribute("data-key"))));
        renderedList = { view: viewKey, keys, generation };
        const active = options.find(tile => focused !== null && tile.getAttribute("data-key") === focused)
            ?? options.find(tile => tile.getAttribute("aria-selected") === "true") ?? options[0];
        for (const tile of options) tile.tabIndex = tile === active ? 0 : -1;
        if (focused !== null) {
            const again = [...e.list.children].find(tile => tile.getAttribute?.("data-key") === focused);
            again?.focus?.();
        }
    }

    // O item apagado encolhe enquanto a gaveta sai; a lista redesenha-se logo a seguir sem ele.
    function shrinkTile(key) {
        const tile = [...e.list.children].find(item => item.getAttribute?.("data-key") === key);
        if (tile) motion.shrink(tile);
    }

    function folderNoticeShow(message) {
        e.folderNotice.textContent = message;
        e.folderNotice.hidden = !message;
    }

    function documentNoticeShow(message) {
        e.documentNotice.textContent = message;
        e.documentNotice.hidden = !message;
    }

    function writeRoute() {
        const win = doc.defaultView;
        const hash = formatRoute({ nav, panel, tab: panelTab });
        if (!hash || !win?.history?.pushState || win.location.hash === hash) return;
        win.history.pushState(null, "", win.location.pathname + win.location.search + hash);
    }

    function closePanel() {
        if (panel === null) return;
        panel = null;
        views?.close();
    }

    function openPanel(name, tab = "security", { push = true } = {}) {
        if (state !== "unlocked" || !views) return false;
        return afterDrawerLeave(() => {
            clearDrawer();
            panel = name;
            panelTab = tab;
            views.show(name, { tab, copy: copyValue, importer, summary: { entries: entries.length, notes: noteSummaries.length, documents: documents.length } });
            renderList();
            if (push) writeRoute();
            return true;
        });
    }

    // Abre a vista do endereço (#perfil, #notas…). Um fragmento que não seja uma vista é ignorado.
    function applyRoute() {
        const route = parseRoute(doc.defaultView?.location?.hash);
        if (!route || state !== "unlocked") return;
        if (route.panel) openPanel(route.panel, route.tab, { push: false });
        else if (route.nav !== nav || panel !== null) setNav(route.nav, { push: false });
    }

    function setNav(next, { push = true } = {}) {
        if (state !== "unlocked") return false;
        return afterDrawerLeave(() => {
            closePanel();
            nav = next;
            folder = null;
            term = "";
            e.search.value = "";
            documentNoticeShow("");
            folderNoticeShow("");
            clearDrawer();
            renderList();
            if (push) writeRoute();
            return true;
        });
    }

    function openFolder(item) {
        if (state !== "unlocked") return;
        return afterDrawerLeave(() => {
            folder = item;
            term = "";
            e.search.value = "";
            folderNoticeShow("");
            clearDrawer();
            renderList();
        });
    }

    function leaveFolder() {
        if (state !== "unlocked" || folder === null) return;
        return afterDrawerLeave(() => {
            folder = null;
            term = "";
            e.search.value = "";
            folderNoticeShow("");
            clearDrawer();
            renderList();
        });
    }

    // --- Renaming and deleting a folder --------------------------------------------------------
    // A folder is not a record — see foldersOf() above — so there is nothing to rename or delete on the
    // server; there is only the category text inside every entry and note that shares it. Both operations read
    // the affected items once, up front, then rewrite each one independently: look up its current revision
    // (each kind is listed once per operation, on first need, so the cost is linear in the folder and not one
    // listing per item; a record changed meanwhile fails the CAS below and is retried by running it again),
    // decrypt its current envelope fresh (never the copy already held in memory, in case something else has
    // changed it meanwhile), skip it if its category no longer matches what this operation is looking for,
    // otherwise seal a new envelope with the new category and write it with that fresh revision as the CAS
    // condition. One item's conflict or failure does not stop the others; running the same rename or delete
    // again afterwards is always safe, because an item already converged no longer matches and is skipped.
    // A note keeps its text and its own last-edited time: moving it between folders is not an edit of its content.
    async function convergeFolder(targets, oldKey, newCategory) {
        if (targets.length === 0) return;
        const g = generation;
        let done = 0, failed = 0;
        const withNotes = targets.some(target => target.type === "note");
        const unit = withNotes ? "itens" : "passwords";
        // One listing per kind, read on first need and indexed by id; a failed listing is not kept, so the next
        // item tries again exactly as when every item listed on its own.
        const listings = new Map();
        const currentRecordOf = async (client, id) => {
            let byId = listings.get(client);
            if (byId === undefined) {
                byId = new Map((await client.list(vaultIdentifier)).map(row => [row.id, row]));
                listings.set(client, byId);
            }
            return byId.get(id) ?? null;
        };
        folderNoticeShow(tf("A atualizar 0 de {total} {unit}…", { total: targets.length, unit: t(unit) }));
        for (const target of targets) {
            if (g !== generation || state !== "unlocked") return;
            try {
                const isNote = target.type === "note";
                const current = await currentRecordOf(isNote ? notesClient : entriesClient, target.value.id);
                if (g !== generation || state !== "unlocked") return;
                if (!current) { failed += 1; continue; }
                const fresh = isNote
                    ? await session.decryptNote(current.recordId, current.envelope)
                    : await session.decryptEntry(current.recordId, current.envelope);
                if (g !== generation || state !== "unlocked") return;
                const freshKey = typeof fresh.category === "string" ? fresh.category.toLocaleLowerCase() : "";
                if (freshKey !== oldKey) continue;
                const updated = Object.freeze({ ...fresh, category: newCategory });
                const envelope = isNote
                    ? await session.encryptNote(current.recordId, updated)
                    : await session.encryptEntry(current.recordId, updated);
                if (g !== generation || state !== "unlocked") return;
                if (isNote) await notesClient.update(vaultIdentifier, current.recordId, current.revision, envelope);
                else await entriesClient.update(vaultIdentifier, current.recordId, current.revision, envelope);
                if (g !== generation || state !== "unlocked") return;
                if (isNote) {
                    const noteId = target.value.id;
                    noteSummaries = byRecent(noteSummaries.map(item => item.id === noteId ? summarize(noteId, updated) : item));
                    noteRecords = noteRecords.map(record => record.id === noteId ? { ...record, recordId: current.recordId, envelope } : record);
                } else {
                    entries = entries.map(item => item.id === updated.id ? updated : item);
                }
                done += 1;
            } catch (error) {
                if (g !== generation || state !== "unlocked") return;
                if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
                failed += 1;
            }
            folderNoticeShow(tf("A atualizar {n} de {total} {unit}…", { n: done + failed, total: targets.length, unit: t(unit) }));
        }
        renderList();
        if (withNotes) {
            folderNoticeShow(failed === 0
                ? `Pronto: ${done} ${done === 1 ? "item atualizado" : "itens atualizados"}.`
                : tf("{done} atualizados, {failed} falharam. Tenta outra vez.", { done, failed }));
            return;
        }
        folderNoticeShow(failed === 0
            ? `Pronto: ${done} ${done === 1 ? "password atualizada" : "passwords atualizadas"}.`
            : tf("{done} atualizadas, {failed} falharam. Tenta outra vez.", { done, failed }));
    }

    function folderTargets(key) {
        const inside = value => typeof value.category === "string" && value.category.toLocaleLowerCase() === key;
        return [
            ...entries.filter(inside).map(value => ({ type: "entry", value })),
            ...noteSummaries.filter(inside).map(value => ({ type: "note", value }))
        ];
    }

    async function renameFolder() {
        if (state !== "unlocked" || nav !== FOLDERS || folder === null) return;
        const g = generation;
        const target = folder;
        const requested = await promptText(tf("Novo nome para a pasta \"{name}\"", { name: target.name }), target.name);
        if (requested === null || g !== generation || state !== "unlocked" || folder !== target) return;
        const newName = requested.trim();
        if (!newName) { folderNoticeShow(t("O nome da pasta não pode ficar vazio.")); return; }
        const oldKey = folder.key;
        if (newName.toLocaleLowerCase() === oldKey) return;
        const targets = folderTargets(oldKey);
        if (!await leaveFolderForRewrite()) return;
        await convergeFolder(targets, oldKey, newName);
    }

    async function deleteFolder() {
        if (state !== "unlocked" || nav !== FOLDERS || folder === null) return;
        const g = generation;
        const target = folder;
        const holdsNotes = noteSummaries.some(note => typeof note.category === "string" && note.category.toLocaleLowerCase() === target.key);
        if (!await confirmAction(tf("Apagar a pasta \"{name}\"? {rest}", { name: target.name, rest: t(holdsNotes ? "As passwords e notas ficam sem pasta." : "As passwords ficam sem pasta.") }))) return;
        if (g !== generation || state !== "unlocked" || folder !== target) return;
        const targets = folderTargets(target.key);
        const oldKey = target.key;
        if (!await leaveFolderForRewrite()) return;
        await convergeFolder(targets, oldKey, null);
    }

    // The rewrite replaces the entry and note objects the drawer and the search refer to, so leave the folder the
    // same way "back" does: close the drawer (asking first when something is unsaved), clear the search box and
    // the notice. Returns false when the user chose to stay.
    async function leaveFolderForRewrite() {
        return await afterDrawerLeave(() => {
            folder = null;
            term = "";
            e.search.value = "";
            folderNoticeShow("");
            clearDrawer();
            renderList();
            return true;
        }) === true;
    }

    // --- Locking ---------------------------------------------------------------------------------------------

    function reset() {
        leaveRequest += 1;
        dialogs.cancel();
        exportDialog.cancel();
        if (pwnedStatus) { pwnedStatus.textContent = ""; pwnedStatus.hidden = true; }
        onboarding.dismissForLock();
        entries = [];
        noteSummaries = [];
        noteRecords = [];
        documents = [];
        documentRevisions.clear();
        documentsUnavailable = false;
        nav = ENTRIES;
        folder = null;
        term = "";
        vaultIdentifier = null;
        uploadController?.abort?.();
        uploadController = null;
        replaceController?.abort?.();
        replaceController = null;
        uploadingDocument = false;
        replacingDocument = false;
        // Controlos que ficaram desativados a meio de uma operação não podem sobreviver ao bloqueio.
        setButtonBusy(e.documentReplace, false);
        setButtonBusy(e.documentDownload, false);
        e.documentReplace.disabled = false;
        e.documentEdit.disabled = false;
        e.documentDelete.disabled = false;
        e.documentDownload.disabled = false;
        documentSavesInFlight.clear();
        documentEditOperation += 1;
        setDocumentEditBusy(false);
        e.newButton.disabled = false;
        request += 1;
    }

    /// Closes the vault and removes everything decrypted from the page. `revoke` is false only for the very
    /// first call, before there is a session to close.
    function locked(message = "", revoke = true) {
        flushPendingDelete();
        hideUndoNotice();
        uploadProgressTimer = clearTimer(uploadProgressTimer);
        e.upload.hidden = true;
        e.uploadText.textContent = "";
        autoLock.disarm();
        closePanel();
        views?.clearIdentity();
        void deps.clipboardCleaner?.flush();
        clearEnrollment();
        // Qualquer password revelada volta a ser ocultada (ver ui/password-visibility.js).
        if (typeof root.dispatchEvent === "function" && typeof CustomEvent === "function") root.dispatchEvent(new CustomEvent(LOCK_EVENT));
        pendingRegistrationMasterPassword = null;
        pendingRegistrationAccountPassword = null;
        pendingRegistrationEmail = null;
        emailWatcher.stop();
        pendingLoginEmail = null;
        initializeNewVault = false;
        e.notice.textContent = "";
        generation += 1;
        state = "locked";
        if (revoke) session.lock();
        busyEntrySave(false);
        busyNoteSave(false);
        reset();
        clearDrawer();
        e.list.replaceChildren();
        e.search.value = "";
        e.title.textContent = t(TITLES[ENTRIES]);
        e.count.textContent = "";
        e.folderBack.hidden = true;
        e.folderRename.hidden = true;
        e.folderDelete.hidden = true;
        folderNoticeShow("");
        documentNoticeShow("");
        e.newButton.disabled = false;
        pane();
        e.status.textContent = message;
        e.password.value = "";
        e.localCreatePassword.value = "";
        e.localCreateConfirm.value = "";
        e.localCreateStatus.textContent = "";
        hidePassword();
        deriving(false);
        e.unlock.disabled = true;
    }

    // --- Loading what the snapshot holds ---------------------------------------------------------------------

    // The snapshot is one immutable encrypted copy: it arrives with the header, so there is no second request
    // that could return a different generation of the vault.
    async function loadRecords(g, snapshot) {
        entries = [];
        noteSummaries = [];
        noteRecords = [];
        documents = [];
        documentRevisions.clear();
        if (identity(snapshot.header?.vaultId) === null) fail();
        vaultIdentifier = snapshot.header.vaultId;
        const decrypted = [];
        for (const stored of snapshot.entries) {
            const entry = await session.decryptEntry(stored.entryId, stored.envelope);
            if (g !== generation) fail();
            decrypted.push(entry);
        }
        entries = byName(decrypted);
        const summaries = [];
        for (const stored of snapshot.notes) {
            const note = await session.decryptNote(stored.noteId, stored.envelope);
            if (g !== generation) fail();
            const id = identifierToGuid(stored.noteId);
            noteRecords.push({ id, recordId: stored.noteId, envelope: stored.envelope });
            summaries.push(summarize(id, note));
        }
        noteSummaries = byRecent(summaries);
        // Ao contrário de entradas e notas, os metadados de documentos não fazem parte da réplica estática:
        // esta é a única lista carregada do endpoint vivo. Uma cópia de produção com Vault:WritesEnabled
        // desligado não tem a rota (404 simples), e isso nunca pode impedir a abertura de entradas e notas;
        // perda real da sessão da conta ou operação obsoleta propagam-se como no resto do módulo.
        documentsUnavailable = false;
        try {
            const documentRows = await documentsClient.list(vaultIdentifier);
            if (g !== generation) fail();
            const decodedDocuments = [];
            const loadedRevisions = [];
            for (const stored of documentRows) {
                const document = await session.decryptDocumentMetadata(stored.recordId, stored.envelope);
                if (g !== generation) fail();
                decodedDocuments.push(document);
                loadedRevisions.push([document.documentId, stored]);
            }
            for (const [documentGuid, stored] of loadedRevisions) rememberDocumentRevision(documentGuid, stored.recordId, stored);
            documents = byFileName(decodedDocuments);
        } catch (error) {
            if (error instanceof BrowserVaultPageError || sessionLost(error)) throw error;
            documents = [];
            documentsUnavailable = true;
        }
    }

    // --- The screens before the vault opens ------------------------------------------------------------------

    // Argon2id at 256 MiB is close to a second of real work. The button says so while it runs, rather than only
    // greying out and leaving the page looking inert.
    // Favorito: estrela interativa (botão aria-pressed); o estado vive só no atributo.
    function setFormFavorite(on) { e.entryFormFavorite.setAttribute("aria-pressed", on ? "true" : "false"); }
    function deriving(on) {
        // Padrão único de botão ocupado (spinner + frase + desativado); o conteúdo original volta a ser reposto no fim.
        setButtonBusy(e.unlock, on, t("A desbloquear…"));
    }
    // Dá um quadro ao browser para pintar o spinner antes de a derivação da chave ocupar o processador.
    function paintFrame() {
        const view = doc.defaultView;
        if (typeof view?.requestAnimationFrame !== "function") return Promise.resolve();
        return new Promise(resolve => { view.requestAnimationFrame(() => resolve()); globalThis.setTimeout(resolve, 80); });
    }

    // A revealed master password is a transient plaintext surface: it never survives a lock.
    function hidePassword() {
        e.password.type = "password";
        e.unlockReveal.setAttribute("aria-pressed", "false");
    }

    function currentPagePath() {
        return doc.defaultView?.location?.pathname?.replace(/\/$/, "") ?? "";
    }

    // O documento é o mesmo ao passar de /criar-conta ou /entrar para /vault: o URL e o título mudam juntos.
    function openVaultRoute() {
        doc.defaultView?.history?.replaceState?.({}, "", "/vault");
        if (typeof doc.title === "string") doc.title = "Cofre | PocketVault";
    }

    function isSignInRoute() { return SIGN_IN_ROUTES.has(currentPagePath().toLowerCase()); }

    // Entre o início de sessão e o registo só o URL muda: o documento é o mesmo.
    function showSigninRoute(path) {
        if (!isSignInRoute() || currentPagePath() === path) return;
        doc.defaultView?.history?.replaceState?.({}, "", path);
        if (typeof doc.title === "string") doc.title = path === "/criar-conta" ? "Criar conta | PocketVault" : "Entrar | PocketVault";
    }

    function clearRegistrationState() {
        pendingRegistration = null;
        pendingEnrollment = null;
        pendingRegistrationMasterPassword = null;
        pendingRegistrationAccountPassword = null;
        pendingRegistrationEmail = null;
        emailWatcher.stop();
        clearEnrollment();
        for (const field of [e.registerPassword, e.registerMasterPassword, e.registerMasterPasswordConfirm]) if (field) field.value = "";
    }

    function clearSigninError() {
        e.signinError.textContent = "";
        e.signinError.hidden = true;
        if (signinErrorField) {
            signinErrorField.removeAttribute?.("aria-invalid");
            signinErrorField.removeAttribute?.("aria-describedby");
            signinErrorField = null;
        }
    }

    // Um erro de entrada ou de registo: anunciado em role="alert", ligado ao campo que o causou e com o foco nele.
    function signinError(message, field = null) {
        clearSigninError();
        e.signinStatus.textContent = "";
        e.signinError.textContent = message;
        e.signinError.hidden = false;
        if (field) {
            field.setAttribute?.("aria-invalid", "true");
            field.setAttribute?.("aria-describedby", SIGNIN_ERROR_ID);
            signinErrorField = field;
            field.focus?.();
        }
    }

    function navigateTo(path) {
        if (currentPagePath() === path) return false;
        const location = doc.defaultView?.location;
        if (typeof location?.replace !== "function") return false;
        location.replace(path);
        return true;
    }

    function loginReturnPath() {
        const location = doc.defaultView?.location;
        if (currentPagePath() !== "/login" || !location) return "/vault";
        const returnUrl = new URLSearchParams(location.search).get("returnUrl");
        if (!returnUrl) return "/vault";
        try {
            const target = new URL(returnUrl, location.origin);
            // Só os fluxos de autorização da própria origem: Desktop (conta) e extensão (I1: a conta vem da sessão Web).
            return target.origin === location.origin && ["/connect/desktop/authorize", "/connect/authorize", "/connect/authorized-apps"].includes(target.pathname)
                ? target.pathname + target.search : "/vault";
        } catch { return "/vault"; }
    }

    // Depois de entrar: uma conta sem prova atual do email segue para a recuperação (as ações da conta ficam recusadas pelo
    // servidor até lá) e um regresso do fluxo Desktop volta a /connect/desktop/authorize. Sem nenhum dos dois, fica na página.
    async function redirectAfterSignIn() {
        if (demoMode || localMode) return false;
        let session;
        try { session = await account.readVaultSession(); } catch { return false; }
        if (session?.authenticated !== true) return false;
        if (session.emailProofRequired === true && navigateTo("/account/recovery")) return true;
        const target = loginReturnPath();
        return target !== "/vault" && navigateTo(target);
    }

    // Which pane is visible follows from two facts: whether this browser holds an account session, and whether
    // the vault is open. The unlock form is never offered without a session.
    // Esqueleto durante o desbloqueio: só se passar de SKELETON_DELAY_MS; nunca mostra dados e sai em erro, bloqueio ou abertura.
    let skeletonDue = false;
    let skeletonTimer = null;
    function updateSkeleton() {
        if (!e.skeleton) return;
        if (state === "unlocking") {
            if (!skeletonDue && skeletonTimer === null) {
                skeletonTimer = schedule(() => { skeletonTimer = null; if (state === "unlocking") { skeletonDue = true; pane(); } }, SKELETON_DELAY_MS);
            }
        } else {
            if (skeletonTimer !== null) { clearTimeout(skeletonTimer); skeletonTimer = null; }
            skeletonDue = false;
        }
        const visible = state === "unlocking" && skeletonDue;
        e.skeleton.hidden = !visible;
        if (visible) e.locked.hidden = true;
    }

    function pane() {
        const loginRoute = isSignInRoute();
        const localGate = localMode && ["checking", "signed-in"].includes(accountState) && state !== "unlocked";
        const setupGate = vaultSetupRequired && !localMode && accountState === "signed-in" && state !== "unlocked";
        e.signin.hidden = loginRoute
            ? !["checking", "signed-out", "passkey-setup"].includes(accountState)
            : !["signed-out", "passkey-setup"].includes(accountState);
        e.upgradeBlocked.hidden = accountState !== "needs-upgrade";
        e.localChecking.hidden = !localGate || localSnapshotState !== "checking";
        e.localCreate.hidden = setupGate ? false : !localGate || localSnapshotState !== "empty";
        e.localError.hidden = !localGate || localSnapshotState !== "error";
        e.localErrorMessage.textContent = localSnapshotError;
        e.localCreateButton.disabled = !(setupGate || (localGate && localSnapshotState === "empty")) || localCreating
            || !e.localCreatePassword.value || e.localCreatePassword.value !== e.localCreateConfirm.value || !lossAcknowledged(e.localCreateForm);
        e.localRetry.disabled = localInspecting;
        e.setupSignOut.hidden = !setupGate;
        e.localCreateTitle.textContent = t(setupGate ? SETUP_COPY.title : LOCAL_CREATE_COPY.title);
        e.localCreateLead.textContent = t(setupGate ? SETUP_COPY.lead : LOCAL_CREATE_COPY.lead);
        if (e.localCreateButton.dataset.busy === undefined) {
            const label = t(setupGate ? SETUP_COPY.button : LOCAL_CREATE_COPY.button);
            if (e.localCreateLabel) e.localCreateLabel.textContent = label; else e.localCreateButton.textContent = label;
        }
        if (e.localCreateStrength) {
            const strength = passwordStrength(e.localCreatePassword.value);
            e.localCreateStrength.hidden = strength.level === 0;
            e.localCreateStrength.dataset.level = String(strength.level);
            e.localCreateStrength.textContent = strength.level === 0 ? "" : `${t("Força da password")}: ${t(strength.label)}`;
        }
        e.locked.hidden = loginRoute || (!["checking", "signed-in"].includes(accountState) || state === "unlocked")
            || (localMode && localSnapshotState !== "existing") || setupGate;
        e.password.disabled = accountState !== "signed-in";
        e.unlock.disabled = accountState !== "signed-in" || state === "unlocking" || !e.password.value;
        e.content.hidden = state !== "unlocked";
        updateSkeleton();
        root.dataset.vaultAccount = accountState;
    }

    // O registo começa no idioma (passo 1 de 4) enquanto o browser não tem idioma guardado; com idioma guardado esse
    // passo fica concluído e começa na conta. A escolha em si é feita por quem monta a página (entries/vault.js).
    const registerEntryStep = () => (deps.languageChosen?.() ?? true) ? "register-credentials" : "register-language";

    // O indicador de passos do registo (ol com aria-current="step"): os passos anteriores ficam concluídos e, na passkey
    // opcional, os quatro estão concluídos e já não há «Passo n de 4».
    const registerStepItems = [...(root.querySelectorAll?.("[data-vault-register-step]") ?? [])];
    function showRegisterProgress(step) {
        if (!step.startsWith("register-")) return;
        const index = REGISTER_STEPS.indexOf(step);
        // A passkey opcional fica entre a password principal e a fotografia: enquanto está à vista, os passos até à password
        // principal estão concluídos e não há «Passo n de N».
        const finished = step === "register-passkey";
        registerStepItems.forEach((item, position) => {
            item.setAttribute("data-state", (finished && position <= REGISTER_STEPS.indexOf("register-master")) || (index >= 0 && position < index) ? "done" : "todo");
            if (position === index) item.setAttribute("aria-current", "step"); else item.removeAttribute("aria-current");
        });
        if (finished) e.registerStepText.textContent = "Passkey (opcional)";
        else if (index >= 0) e.registerStepText.textContent = tf("Passo {i} de {n} · {name}", { i: index + 1, n: REGISTER_STEPS.length, name: t(REGISTER_STEP_NAMES[index]) });
    }

    // Na primeira apresentação (focusTitle falso) o foco vai para o primeiro campo, como sempre; quando o utilizador
    // avança ou recua, vai para o título do passo, que lê o contexto antes do campo.
    function setSigninStep(step, { focusTitle = true } = {}) {
        // Direção do deslize do passo que entra: só entre dois passos do registo; em qualquer outro caso, sem deslize.
        const fromRank = REGISTER_FLOW.indexOf(signinStep), toRank = REGISTER_FLOW.indexOf(step);
        root.dataset.vaultStepDirection = fromRank >= 0 && toRank >= 0 && fromRank !== toRank ? (toRank > fromRank ? "forward" : "back") : "none";
        emailConfirmedPending = false;
        e.registerVerify?.removeAttribute?.("data-confirmed");
        signinStep = step;
        clearSigninError();
        e.loginMethod.hidden = step !== "login";
        e.loginPasswordForm.hidden = step !== "login-password";
        e.loginTotpForm.hidden = step !== "login-totp";
        e.register.hidden = !["register-language", "register-credentials", "register-totp", "register-email", "register-master", "register-passkey", "register-photo"].includes(step);
        e.registerLanguage.hidden = step !== "register-language";
        e.registerCredentials.hidden = step !== "register-credentials";
        e.registerTotp.hidden = step !== "register-totp";
        e.registerMasterForm.hidden = step !== "register-master";
        if (e.registerVerify) e.registerVerify.hidden = step !== "register-email";
        if (step === "register-email") emailWatcher.start(); else emailWatcher.stop();
        e.registerPasskey.hidden = step !== "register-passkey";
        if (e.registerPhoto) e.registerPhoto.hidden = step !== "register-photo";
        root.dataset.vaultSigninStep = step;
        showRegisterProgress(step);
        const [title, lead] = (step === "register-credentials" && root.dataset.academicPublicRegistration === "true"
            ? OPEN_REGISTRATION_CREDENTIALS : SIGN_IN_STEPS[step] ?? SIGN_IN_STEPS.login).map(t);
        e.signinTitle.textContent = title;
        e.signinLead.textContent = lead;
        e.accountEmailEcho.textContent = step === "login-password" || step === "login-totp" ? (pendingLoginEmail ?? "") : "";
        // Só enquanto o passo da password está à vista: é o par que um gestor de passwords guarda ou preenche.
        e.usernameHint.value = step === "login-password" ? (pendingLoginEmail ?? "") : "";
        if (focusTitle) { e.signinTitle.focus?.(); return; }
        const target = step === "login-totp" ? e.code : step === "register-credentials" ? e.registerEmail
            : step === "register-totp" ? e.enrollCode : step === "register-email" ? e.verifyCheck : step === "register-master" ? e.registerMasterPassword
                : step === "login-password" ? e.accountPassword : step === "login" ? e.accountEmail : null;
        target?.focus?.();
    }

    async function checkAccount(message = "") {
        accountState = "checking";
        pane();
        let session = { authenticated: false, requiresUpgrade: false };
        try { session = await account.readVaultSession(); } catch { message = message || t("Não foi possível verificar a sessão."); }
        const signed = session.authenticated;
        if (signed && session.emailProofRequired && !demoMode && !localMode && navigateTo("/account/recovery")) return;
        if (signed && !demoMode && !localMode && navigateTo(loginReturnPath())) return;
        if (!signed && !message && !localMode && !isSignInRoute() && navigateTo("/entrar")) return;
        vaultSetupRequired = signed && !session.requiresUpgrade && !demoMode && !localMode && await serverSaysVaultMissing();
        accountState = signed ? session.requiresUpgrade ? "needs-upgrade" : "signed-in" : "signed-out";
        setSigninStep(!signed && currentPagePath() === "/criar-conta" ? registerEntryStep() : "login", { focusTitle: false });
        // The message goes to whichever pane is about to show, or nobody would read it.
        e.signinStatus.textContent = signed ? "" : message;
        e.status.textContent = signed ? message : "";
        pane();
        if (!signed) applyExternalOutcome();
        if (accountState === "signed-in" && !localMode) (vaultSetupRequired ? e.localCreatePassword : e.password).focus?.();
        motion.enter(localMode ? e.localChecking : vaultSetupRequired ? e.localCreate : signed ? e.locked : e.signin);
    }

    /// Verdadeiro só quando o servidor confirma que a conta ainda não tem cabeçalho do cofre. Qualquer falha (rede,
    /// 401, 409, conta sem direitos) devolve falso: nesse caso a página comporta-se como sempre, nunca oferece criar
    /// um cofre por causa de um erro, e a criação continua a depender da decisão do servidor (409 se já existir).
    async function serverSaysVaultMissing() {
        return await readVaultStatus() === "missing";
    }

    /// «missing» (o servidor deixa criar), «exists» (409 ou há cópia cifrada) ou «unknown» (rede, sem prova de email…).
    /// Uma conta autenticada sem cofre nunca deve cair no «Desbloquear cofre»: quando a rota de criação recusa por outro motivo
    /// que não «já existe», a cópia cifrada decide (404 = não há cofre); só um erro verdadeiro fica «unknown».
    async function readVaultStatus() {
        if (typeof account.readInitialVaultId === "function") {
            try { await account.readInitialVaultId(); return "missing"; }
            catch (error) { if (error?.status === 409) return "exists"; }
        }
        try { await fetchSnapshot(); return "exists"; }
        catch (error) { return isSnapshotMissing(error) ? "missing" : "unknown"; }
    }

    async function inspectLocalSnapshot() {
        if (!localMode || localInspecting) return;
        localInspecting = true;
        localSnapshotState = "checking";
        localSnapshotError = "";
        pane();
        try {
            localSnapshotState = await inspectLocalVaultSnapshot(fetchSnapshot, isSnapshotMissing);
        } catch (error) {
            localSnapshotState = "error";
            localSnapshotError = localVaultErrorMessage(error) ?? t("Não foi possível verificar o armazenamento local. Os dados não foram alterados.");
        } finally {
            localInspecting = false;
            pane();
        }
        if (localSnapshotState === "existing") e.password.focus?.();
        if (localSnapshotState === "empty") e.localCreatePassword.focus?.();
    }

    // Losing the account session mid-way is not a vault error: the vault locks and the page goes back to the
    // sign-in, saying why, instead of leaving an open vault that cannot load.
    function signedOut(message) {
        vaultSetupRequired = false;
        locked("", true);
        if (!demoMode && !localMode && !isSignInRoute() && navigateTo("/entrar")) return;
        accountState = "signed-out";
        e.signinStatus.textContent = message;
        pane();
    }

    const sessionLost = error => error?.name === "VaultRecordSessionError";

    function signinBusy(on, which = "code") {
        signingIn = on;
        if (which === "code") {
            if (on) e.codeSubmit.dataset.busy = ""; else delete e.codeSubmit.dataset.busy;
            e.codeLabel.textContent = on ? "A verificar…" : "Entrar com o código";
        }
        // Todos os botões de submissão visíveis do registo e da entrada mostram o mesmo estado (spinner, aria-busy, sem clique
        // duplo); o texto passa a «A continuar…» / «A confirmar…» quando o botão o declara.
        for (const button of root.querySelectorAll?.("[data-vault-signin] button[type=submit]") ?? []) {
            if (button.closest?.("form")?.hidden) continue;
            if (on) button.dataset.busy = ""; else delete button.dataset.busy;
            button.setAttribute("aria-busy", String(on));
            button.disabled = on;
            const label = button.querySelector?.("[data-busy-label]");
            if (label) { if (on) { label.dataset.idle ??= label.textContent; label.textContent = t(label.dataset.busyText); } else if (label.dataset.idle) { label.textContent = label.dataset.idle; delete label.dataset.idle; } }
        }
        for (const control of [e.codeSubmit, e.passwordSubmit, e.passkeySignIn, e.enrollConfirm, e.passkeyAdd, e.passkeySkip,
            e.loginChangeEmail, e.emailContinue, e.showRegister, e.showLogin, e.recoveryToggle,
            ...root.querySelectorAll("[data-vault-login-back]")]) control.disabled = on;
    }

    // Registering an authenticator. The secret shown here is the account's second factor, so it is
    // drawn only while the user is registering and wiped as soon as they are not.
    function clearEnrollment() {
        pendingEnrollment = null;
        pendingRegistration = null;
        e.qr.replaceChildren();
        e.totpSecret.textContent = "";
        e.totpLink.removeAttribute("href");
        clearOtpCode(e.enrollCode);
        e.registerTotp.hidden = true;
    }

    function showEnrollment(started) {
        pendingEnrollment = started.enrollmentId;
        pendingRegistration = started.registrationId;
        if (!drawQr(e.qr, started.qr, doc)) throw new Error("Request failed.");
        e.totpSecret.textContent = started.secret.match(/.{1,4}/g).join(" ");
        { const href = otpauthHref(started.uri); if (href) e.totpLink.setAttribute("href", href); else e.totpLink.removeAttribute("href"); }
        e.registerTotp.hidden = false;
        e.enrollCode.focus?.();
    }

    function isRegistrationNameUsable(value) {
        const name = typeof value === "string" ? value.trim() : "";
        return name.length >= 1 && name.length <= 64 && !/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}@]/u.test(name);
    }

    async function beginRegistration(event) {
        event?.preventDefault();
        if (accountState === "checking") {
            e.signinStatus.textContent = t("A verificar a sessão…");
            await accountCheck;
            if (signinStep !== "register-credentials") return;
        }
        if (signingIn || accountState !== "signed-out" || !e.registerCredentials.reportValidity()) return;
        const email = e.registerEmail.value;
        const firstName = e.registerFirstName.value;
        const lastName = e.registerLastName.value;
        const password = e.registerPassword.value;
        const academic = root.dataset.academicPublicRegistration === "true";
        if (!email || !password) return;
        // Sem registo aberto não há convite nem código alternativo: o formulário diz só que o registo não está disponível.
        if (!academic) {
            signinError(t("O registo de novas contas não está disponível de momento."), e.registerEmail);
            return;
        }
        e.registerPassword.value = "";
        signinBusy(true, "none");
        clearSigninError();
        e.signinStatus.textContent = "";
        try {
            showEnrollment(await account.beginRegistration(email, password, "", "", true, firstName, lastName));
            pendingRegistrationAccountPassword = password;
            pendingRegistrationEmail = email;
            setSigninStep("register-totp");
        } catch {
            clearEnrollment();
            pendingRegistrationAccountPassword = null;
            pendingRegistrationEmail = null;
            signinError(!isRegistrationNameUsable(firstName) || !isRegistrationNameUsable(lastName)
                ? t("Escreve o teu nome e o teu apelido (até 64 caracteres cada, sem «@»).")
                : t("Não foi possível iniciar o registo. Se o cofre já foi configurado, volta ao início de sessão."),
                !isRegistrationNameUsable(firstName) ? e.registerFirstName : !isRegistrationNameUsable(lastName) ? e.registerLastName : e.registerEmail);
        } finally { signinBusy(false, "none"); }
    }

    async function confirmEnrollment(event) {
        event?.preventDefault();
        if (signingIn || accountState !== "signed-out" || pendingEnrollment === null || pendingRegistration === null) return;
        const code = e.enrollCode.value;
        clearOtpCode(e.enrollCode);
        if (!code.trim()) { signinError(t("Escreve o código que o Authenticator mostra."), e.enrollCode); return; }
        signinBusy(true, "none");
        clearSigninError();
        try {
            await account.confirmRegistration(pendingRegistration, pendingEnrollment, code);
            if (root.dataset.academicPublicRegistration === "true" && e.registerVerify) {
                // Registo público: o assistente continua nesta página. A sessão já existe; o email (passo 4) e a password
                // principal (passo 5) vêm a seguir. A password da conta fica em memória até ao passo da password principal.
                clearEnrollment();
                accountState = "passkey-setup";
                setSigninStep("register-email");
                showEmailStep();
                signinBusy(false, "none");
                pane();
                return;
            }
            if (root.dataset.academicPublicRegistration === "true") {
                // Sem o passo no markup, o fluxo antigo: «Concluir a conta» noutra página.
                pendingRegistrationAccountPassword = null;
                clearEnrollment();
                window.location.assign("/account/setup");
                return;
            }
            pendingRegistration = null;
            pendingEnrollment = null;
            accountState = "passkey-setup";
            setSigninStep("register-master");
            signinBusy(false, "none");
            pane();
        } catch {
            signinBusy(false, "none");
            signinError(t("Código recusado. Confirma a hora do telemóvel e tenta o seguinte. Se já tens conta, inicia sessão; se recomeçaste há menos de 10 minutos, espera."), e.enrollCode);
        }
    }

    // Passo 4 do registo público: confirmar o email. O texto diz o endereço usado; o reenvio e «Já confirmei» são ações
    // explícitas, e o ciclo automático (emailWatcher) avança sozinho quando o endereço fica confirmado.
    function showEmailStep() {
        if (e.verifyText) e.verifyText.textContent = tf("Enviámos uma ligação de confirmação para {email}.", { email: pendingRegistrationEmail ?? "" });
        if (e.verifyStatus) e.verifyStatus.textContent = "";
    }

    async function resendRegistrationEmail() {
        if (signinStep !== "register-email" || !e.verifyResend || e.verifyResend.dataset?.busy !== undefined) return;
        setButtonBusy(e.verifyResend, true, t("A reenviar…"));
        try {
            await account.requestEmailVerification();
            if (e.verifyStatus) e.verifyStatus.textContent = t("Enviámos outra ligação. Consulta o email.");
            resendCooldown(30);
        } catch {
            if (e.verifyStatus) e.verifyStatus.textContent = t("Não foi possível reenviar agora. Tenta outra vez.");
        } finally {
            setButtonBusy(e.verifyResend, false);
            if (e.verifyResend.dataset?.count !== undefined) e.verifyResend.disabled = true;
        }
    }

    // Depois de reenviar, o botão espera e mostra a contagem (no CSS), para não se pedirem emails em série.
    function resendCooldown(seconds) {
        const button = e.verifyResend;
        if (!button?.dataset) return;
        if (seconds <= 0) { delete button.dataset.count; button.disabled = false; return; }
        button.dataset.count = String(seconds);
        button.disabled = true;
        schedule(() => resendCooldown(seconds - 1), 1000);
    }

    async function checkRegistrationEmail() {
        if (signinStep !== "register-email" || !e.verifyCheck || e.verifyCheck.dataset?.busy !== undefined) return;
        setButtonBusy(e.verifyCheck, true, t("A verificar…"));
        if (e.verifyStatus) e.verifyStatus.textContent = "";
        try {
            if (!await emailWatcher.checkNow() && e.verifyStatus && !e.verifyStatus.textContent) e.verifyStatus.textContent = t("O email ainda não está confirmado. Abre a ligação que te enviámos.");
        } finally { setButtonBusy(e.verifyCheck, false); }
    }

    // Passo 5 do registo: a password principal, depois do Authenticator. Compara-se aqui com a da conta (que só ficou em
    // memória para isto) e fica em memória até ao fim do assistente, onde cria o cabeçalho e abre o cofre.
    // A declaração de que a perda da password principal é irrecuperável: só é uma declaração do utilizador, nunca uma prova técnica.
    function lossAcknowledged(form) {
        return form.querySelector?.("[data-vault-loss-ack]")?.checked === true;
    }

    function submitRegistrationMaster(event) {
        event?.preventDefault();
        if (signingIn || accountState !== "passkey-setup" || signinStep !== "register-master" || !e.registerMasterForm.reportValidity() || !lossAcknowledged(e.registerMasterForm)) return;
        const master = e.registerMasterPassword.value;
        const confirmation = e.registerMasterPasswordConfirm.value;
        e.registerMasterPassword.value = "";
        e.registerMasterPasswordConfirm.value = "";
        if (!master) return;
        if (master === pendingRegistrationAccountPassword) {
            signinError(t("A password da conta e a password principal têm de ser diferentes."), e.registerMasterPassword);
            return;
        }
        if (master !== confirmation) {
            signinError(t("As passwords principais não coincidem."), e.registerMasterPasswordConfirm);
            return;
        }
        pendingRegistrationAccountPassword = null;
        pendingRegistrationEmail = null;
        pendingRegistrationMasterPassword = master;
        // Registo público: sem passkey no assistente (fica nas definições da conta); segue para a fotografia opcional.
        if (root.dataset.academicPublicRegistration === "true") { void finishPasskeyStep(); return; }
        setSigninStep("register-passkey");
    }

    async function signInWithCode(event) {
        event?.preventDefault();
        if (signingIn || accountState !== "signed-out" || pendingLoginChallenge === null) return;
        const code = loginRecoveryMode ? e.recoveryCode.value : e.code.value;
        if (loginRecoveryMode) e.recoveryCode.value = "";
        else clearOtpCode(e.code);
        if (!code.trim()) { signinError(loginRecoveryMode ? "Escreve o código de recuperação." : t("Escreve o código do Authenticator."), loginRecoveryMode ? e.recoveryCode : e.code); return; }
        signinBusy(true, "code");
        clearSigninError();
        try {
            if (loginRecoveryMode) await account.completeRecoverySignIn(pendingLoginChallenge, code);
            else await account.completeTotpSignIn(pendingLoginChallenge, code);
            pendingLoginChallenge = null;
            pendingLoginEmail = null;
            e.accountEmail.value = "";
            // O servidor é quem diz se o cofre existe. Pergunta-se antes de mostrar o painel, como no carregamento
            // (checkAccount): sem isto, uma conta sem cofre via «Desbloquear cofre» até recarregar a página.
            vaultSetupRequired = !demoMode && !localMode && await serverSaysVaultMissing();
            signinBusy(false, "code");
            accountState = "signed-in";
            setSigninStep("login", { focusTitle: false });
            e.signinStatus.textContent = "";
            if (await redirectAfterSignIn()) return;
            if (isSignInRoute()) openVaultRoute();
            pane();
            if (!localMode) (vaultSetupRequired ? e.localCreatePassword : e.password).focus?.();
        } catch (error) {
            signinBusy(false, "code");
            if (error?.name === "AccountLockedError") {
                pendingLoginChallenge = null;
                pendingLoginEmail = null;
                setSigninStep("login");
                signinError(t(LOCKED_OUT));
            } else {
                if (!loginRecoveryMode) setOtpInvalid(e.code, true);
                signinError(loginRecoveryMode
                    ? t("Código inválido. Confirma a password e o código de recuperação.")
                    : t("Código recusado. Pode estar errado, expirado ou já usado."), loginRecoveryMode ? e.recoveryCode : e.code);
            }
        }
    }

    function toggleRecoverySignIn() {
        if (signingIn) return;
        loginRecoveryMode = !loginRecoveryMode;
        e.totpField.hidden = loginRecoveryMode;
        e.totpLabel.hidden = loginRecoveryMode;
        e.code.required = !loginRecoveryMode;
        e.recoveryField.hidden = !loginRecoveryMode;
        e.recoveryCode.required = loginRecoveryMode;
        e.recoveryToggle.textContent = loginRecoveryMode ? t("Usar Authenticator") : t("Usar código de recuperação");
        clearSigninError();
        e.signinStatus.textContent = "";
        // O título e a frase acompanham o método: um código de recuperação não é o código de 6 dígitos da aplicação.
        const [title, lead] = (loginRecoveryMode ? RECOVERY_SIGN_IN : SIGN_IN_STEPS["login-totp"]).map(t);
        if (signinStep === "login-totp") { e.signinTitle.textContent = title; e.signinLead.textContent = lead; }
    }

    // Passo 1 de entrar: só o email. Fica em memória (e à vista no passo seguinte) até a entrada acabar.
    async function submitLoginEmail(event) {
        event?.preventDefault();
        if (accountState === "checking") {
            e.signinStatus.textContent = t("A verificar a sessão…");
            await accountCheck;
            if (signinStep !== "login") return;
        }
        if (signingIn || accountState !== "signed-out" || !e.loginEmailForm.reportValidity()) return;
        const email = e.accountEmail.value.trim();
        if (!email) return;
        pendingLoginEmail = email;
        setSigninStep("login-password");
    }

    // ADR-0111: Google. O callback devolve o resultado no fragmento (nunca em query), que aqui se consome e se apaga.
    function applyExternalOutcome() {
        const win = doc.defaultView;
        const match = /^#external=(?:challenge:([0-9a-fA-F-]{36})|(unlinked|failed|conflict))$/.exec(win?.location?.hash ?? "");
        if (!match) return;
        win.history?.replaceState?.(null, "", win.location.pathname + win.location.search);
        if (match[1]) { pendingLoginChallenge = match[1]; setSigninStep("login-totp"); return; }
        signinError(match[2] === "unlinked"
            ? t("Esta conta Google não está ligada a nenhuma conta PocketVault. Entra com o email e liga-a nas definições.")
            : t("Não foi possível entrar. Tenta outra vez ou usa o email."));
    }

    async function initExternalProviders() {
        let providers = [];
        try { providers = await account.listExternalProviders(); } catch { return; }
        const buttons = [...e.loginExternal.querySelectorAll("[data-vault-external]")];
        for (const button of buttons) button.hidden = !providers.some(item => item.provider === button.dataset.vaultExternal);
        e.loginExternal.hidden = buttons.every(button => button.hidden);
    }

    async function externalSignIn(provider) {
        if (signingIn || accountState !== "signed-out") return;
        signinBusy(true, "none");
        try { doc.defaultView.location.assign(await account.startExternal(provider, "signin")); }
        catch { signinError(t("Não foi possível entrar. Tenta outra vez ou usa o email.")); signinBusy(false, "none"); }
    }

    async function beginPasswordSignIn(event) {
        event.preventDefault();
        if (signingIn || accountState !== "signed-out" || !e.loginPasswordForm.reportValidity()) return;
        const email = pendingLoginEmail ?? e.accountEmail.value;
        const password = e.accountPassword.value;
        e.accountPassword.value = "";
        signinBusy(true, "none");
        clearSigninError();
        e.signinStatus.textContent = "";
        try {
            pendingLoginChallenge = await account.beginPasswordSignIn(email, password);
            setSigninStep("login-totp");
        } catch { signinError(t("Não foi possível entrar. Confirma os dados e tenta novamente."), e.accountPassword); }
        finally { signinBusy(false, "none"); }
    }

    async function passkeySignIn() {
        const win = doc.defaultView;
        if (signingIn || accountState !== "signed-out") return;
        if (!win?.navigator?.credentials || typeof win.PublicKeyCredential !== "function") {
            signinError(t("Este browser não disponibiliza passkeys."));
            return;
        }
        signinBusy(true, "none");
        try {
            const started = await account.beginPasskeySignIn();
            const credential = await win.navigator.credentials.get({ publicKey: publicKeyOptionsFromJson(started.options, win, "get") });
            if (!credential) throw new Error("Passkey cancelled.");
            await account.completePasskeySignIn(started.challengeId, credentialToJson(credential, win));
            await checkAccount();
        } catch { signinError(t("Não foi possível entrar com a passkey. Usa o email.")); }
        finally { signinBusy(false, "none"); }
    }

    async function addPasskey() {
        const win = doc.defaultView;
        if (signingIn || accountState !== "passkey-setup") return;
        if (!win?.navigator?.credentials || typeof win.PublicKeyCredential !== "function") {
            signinError(t("Este browser não suporta passkeys. Podes continuar sem."));
            return;
        }
        signinBusy(true, "none");
        try {
            const started = await account.beginPasskeyRegistration();
            const credential = await win.navigator.credentials.create({ publicKey: publicKeyOptionsFromJson(started.options, win, "create") });
            if (!credential) throw new Error("Passkey cancelled.");
            await account.completePasskeyRegistration(started.challengeId, credentialToJson(credential, win));
            e.signinStatus.textContent = t("Passkey configurada neste dispositivo.");
            await finishPasskeyStep();
        } catch (error) {
            signinError(error instanceof PasskeyUnavailableError
                ? t("Passkeys indisponíveis neste endereço. Podes continuar sem.")
                : t("Não foi possível configurar a passkey. Tenta outra vez ou continua sem."));
        }
        finally { signinBusy(false, "none"); }
    }

    // Depois da passkey vem a fotografia (opcional); sem o passo no markup, abre-se logo o cofre.
    let photoZone = null;
    async function finishPasskeyStep() {
        if (accountState !== "passkey-setup") return;
        if (e.registerPhoto && e.registerPhotoZone && doc.createElement) { showPhotoStep(); return; }
        await finishRegistration();
    }

    function showPhotoStep() {
        setSigninStep("register-photo");
        e.signinStatus.textContent = "";
        if (e.photoNote) e.photoNote.textContent = "";
        if (!photoZone) {
            photoZone = mountImageDropZone(doc, e.registerPhotoZone, {
                types: ["image/jpeg", "image/png"], maxBytes: 2 * 1024 * 1024, shape: "circle",
                title: t("Larga a fotografia aqui ou escolhe do dispositivo"), previewLabel: t("Pré-visualização da fotografia de perfil"),
                previewCanvas: e.photoCanvas ?? undefined, showPreviewCanvas: !e.photoCanvas,
                onChange: file => {
                    if (!e.photoCanvas) return;
                    e.photoCanvas.hidden = !file;
                    if (e.photoPlaceholder) e.photoPlaceholder.hidden = Boolean(file);
                },
                onConfirm: async file => {
                    try { await account.replaceProfilePhoto(file); }
                    catch (error) {
                        // 403: a conta ainda não tem o email confirmado (a API só aceita o perfil com a prova do email atual).
                        if (error?.status === 403) throw new Error(t("Confirma primeiro o email para guardares a fotografia. Podes adicioná-la depois, na tua conta."));
                        throw error;
                    }
                    await finishRegistration();
                }
            });
        }
    }

    async function finishRegistration() {
        if (accountState !== "passkey-setup") return;
        const password = pendingRegistrationMasterPassword;
        pendingRegistrationMasterPassword = null;
        pendingRegistrationAccountPassword = null;
        pendingRegistrationEmail = null;
        accountState = "signed-in";
        initializeNewVault = true;
        setSigninStep("login", { focusTitle: false });
        e.signinStatus.textContent = "";
        if (isSignInRoute()) openVaultRoute();
        pane();
        if (password) await unlockWithPassword(password, true);
    }

    async function signOut() {
        if (!["signed-in", "needs-upgrade"].includes(accountState)) return;
        if (localMode) { locked("", false); return; }
        let failed = false;
        try { await account.signOut(); } catch { failed = true; }
        if (failed) { locked("", true); await checkAccount("Não foi possível terminar a sessão."); return; }
        signedOut(t("Sessão terminada."));
    }

    // Only waits while the session check is still running; once it is settled the password leaves the DOM in
    // the same turn as the click.
    async function unlockWithPassword(password, initializeIfMissing = false) {
        if (accountState === "checking") await accountCheck;
        if (accountState !== "signed-in" || state === "unlocking" || !password) return;
        state = "unlocking";
        generation += 1;
        const g = generation;
        e.password.value = "";
        hidePassword();
        e.password.removeAttribute("aria-invalid");
        e.status.textContent = "";
        deriving(true);
        updateSkeleton();
        await paintFrame();
        // Com o cabeçalho já lido, o cofre existe: um erro a seguir (password errada) nunca leva a criá-lo.
        let headerRead = false;
        try {
            let snapshot;
            try {
                snapshot = await fetchSnapshot();
            } catch (error) {
                if (!initializeIfMissing || !isSnapshotMissing(error)) throw error;
                const vaultId = await account.readInitialVaultId();
                const vaultIdentifierBytes = guidToIdentifier(vaultId);
                let initialHeader;
                try { initialHeader = await createInitialVaultHeader(password, vaultIdentifierBytes); }
                finally { vaultIdentifierBytes.fill(0); }
                try { await account.initializeVaultHeader(initialHeader); }
                finally {
                    initialHeader.vaultId.fill(0);
                    initialHeader.vaultKeyId.fill(0);
                    initialHeader.salt.fill(0);
                    initialHeader.wrappedVaultKey.fill(0);
                }
                snapshot = await fetchSnapshot();
            }
            if (g !== generation || state !== "unlocking") fail();
            headerRead = true;
            await session.unlock(password, snapshot.header);
            if (g !== generation || state !== "unlocking") fail();
            await loadRecords(g, snapshot);
            if (g !== generation || state !== "unlocking" || !session.isUnlocked) fail();
            state = "unlocked";
            autoLock.arm();
            e.notice.textContent = copyNoticeText(snapshot.updatedUtc);
            deriving(false);
            pane();
            e.status.textContent = "";
            renderList();
            motion.layer(e.content);
            if (isSignInRoute()) {
                openVaultRoute();
                pane();
            }
            if (!onboarding.maybeShow() && doc.defaultView?.location?.hash === "#primeiros-passos") onboarding.open();
            if (doc.defaultView?.location?.hash === "#primeiros-passos") doc.defaultView.history?.replaceState?.({}, "", doc.defaultView.location.pathname);
            void views?.loadIdentity();
            applyRoute();
        } catch (error) {
            if (g === generation && state === "unlocking") {
                if (sessionLost(error)) signedOut(t(SESSION_ENDED));
                else if (!headerRead && !initializeIfMissing && !localMode && !demoMode && isSnapshotMissing(error)) {
                    // A conta existe mas o cofre nunca foi criado (o assistente não chegou ao passo da password principal):
                    // nunca fica num «Desbloquear» sem cofre, segue para a criação da password principal.
                    locked("", true);
                    vaultSetupRequired = true;
                    pane();
                    e.localCreatePassword.focus?.();
                }
                else if (initializeIfMissing && !localMode && !demoMode) {
                    // A criação do cofre, no fim do registo, não chegou ao fim (rede, servidor). A password principal já
                    // saiu da memória, por isso o utilizador não fica num «Desbloquear» de um cofre que talvez não exista:
                    // volta ao ecrã de criação, e é o servidor que decide se o cabeçalho já existe (201 / 204 / 409).
                    locked("", true);
                    vaultSetupRequired = true;
                    e.localCreateStatus.textContent = t(SETUP_FAILED);
                    pane();
                    e.localCreatePassword.focus?.();
                } else {
                    locked((error?.name === "EncryptedReplicaFallbackError" ? t(LARGE_VAULT_READ_FAILED) : null) ?? kdfAssetErrorMessage(error) ?? (localMode ? localVaultErrorMessage(error) : null) ?? "Não foi possível desbloquear o cofre.");
                    // Password errada: o campo fica vermelho, abana uma vez e mantém o foco, já vazio.
                    e.password.setAttribute("aria-invalid", "true");
                    e.password.focus?.();
                }
            }
        }
    }

    async function unlock() {
        if (!e.password.value) return;
        const password = e.password.value;
        e.password.value = "";
        await unlockWithPassword(password, initializeNewVault);
    }

    // Retoma um registo interrompido: cria o cabeçalho do cofre no browser, com a password principal escolhida agora,
    // exatamente como o assistente de registo (mesma função, mesmo formato, mesmo endpoint). O servidor só aceita
    // um cabeçalho se ainda não existir; «204/409» significa que já existe e então nada foi criado aqui.
    async function createVaultForPendingAccount(event) {
        event.preventDefault();
        if (!vaultSetupRequired || accountState !== "signed-in" || localCreating || state === "unlocking" || !lossAcknowledged(e.localCreateForm)) return;
        const password = e.localCreatePassword.value;
        const confirmation = e.localCreateConfirm.value;
        e.localCreatePassword.value = "";
        e.localCreateConfirm.value = "";
        if (!password || password !== confirmation) {
            e.localCreateStatus.textContent = t("As passwords não coincidem.");
            pane();
            return;
        }

        localCreating = true;
        e.localCreateStatus.textContent = t("A criar o cofre…");
        pane();
        setButtonBusy(e.localCreateButton, true, t("A criar o cofre…"));
        await paintFrame();
        let created = false;
        try {
            const vaultIdentifierBytes = guidToIdentifier(await account.readInitialVaultId());
            let initialHeader;
            try { initialHeader = await buildInitialVaultHeader(password, vaultIdentifierBytes); }
            finally { vaultIdentifierBytes.fill(0); }
            let status;
            try { status = await account.initializeVaultHeader(initialHeader); }
            finally {
                initialHeader.vaultId.fill(0);
                initialHeader.vaultKeyId.fill(0);
                initialHeader.salt.fill(0);
                initialHeader.wrappedVaultKey.fill(0);
            }
            if (status === 201) created = true;
            else {
                // Já havia cabeçalho (outra aba, outro dispositivo): este não foi criado aqui, logo a password
                // escolhida não o abre por definição. Volta-se ao desbloqueio normal sem tentar abrir nada.
                vaultSetupRequired = false;
                e.localCreateStatus.textContent = "";
                e.status.textContent = SETUP_EXISTS;
                return;
            }
        } catch (error) {
            if (sessionLost(error)) { signedOut(t(SESSION_ENDED)); return; }
            e.localCreateStatus.textContent = t(SETUP_FAILED);
            return;
        } finally {
            localCreating = false;
            setButtonBusy(e.localCreateButton, false);
            e.localCreatePassword.value = "";
            e.localCreateConfirm.value = "";
            pane();
        }
        if (created) {
            vaultSetupRequired = false;
            e.localCreateStatus.textContent = "";
            pane();
            await unlockWithPassword(password, false);
        }
    }

    async function createLocalVault(event) {
        event.preventDefault();
        if (!localMode || localSnapshotState !== "empty" || localCreating || state === "unlocking" || !lossAcknowledged(e.localCreateForm)) return;
        const password = e.localCreatePassword.value;
        const confirmation = e.localCreateConfirm.value;
        e.localCreatePassword.value = "";
        e.localCreateConfirm.value = "";
        if (!password || password !== confirmation) {
            e.localCreateStatus.textContent = t("As passwords não coincidem.");
            pane();
            return;
        }

        localCreating = true;
        e.localCreateStatus.textContent = t("A verificar o armazenamento local…");
        pane();
        try {
            const currentState = await inspectLocalVaultSnapshot(fetchSnapshot, isSnapshotMissing);
            if (currentState === "existing") {
                localSnapshotState = "existing";
                e.status.textContent = t("Já existe um cofre local. Escreve a password principal para o abrir.");
                return;
            }

            const vaultIdentifierBytes = guidToIdentifier(await account.readInitialVaultId());
            let initialHeader;
            try { initialHeader = await createInitialVaultHeader(password, vaultIdentifierBytes); }
            finally { vaultIdentifierBytes.fill(0); }
            try { await account.initializeVaultHeader(initialHeader); }
            finally {
                initialHeader.vaultId.fill(0);
                initialHeader.vaultKeyId.fill(0);
                initialHeader.salt.fill(0);
                initialHeader.wrappedVaultKey.fill(0);
            }

            localSnapshotState = "existing";
            e.localCreateStatus.textContent = "";
            pane();
            await unlockWithPassword(password, false);
        } catch (error) {
            try {
                await inspectLocalVaultSnapshot(fetchSnapshot, isSnapshotMissing);
                localSnapshotState = "existing";
                e.status.textContent = t("Já existe um cofre local. Escreve a password principal para o abrir.");
            } catch (snapshotError) {
                if (isSnapshotMissing(snapshotError)) {
                    localSnapshotState = "empty";
                    e.localCreateStatus.textContent = localVaultErrorMessage(error) ?? t("Não foi possível criar o cofre local. Os dados não foram alterados.");
                } else {
                    localSnapshotState = "error";
                    localSnapshotError = localVaultErrorMessage(snapshotError) ?? t("Não foi possível verificar o armazenamento local. Os dados não foram alterados.");
                }
            }
        } finally {
            localCreating = false;
            e.localCreatePassword.value = "";
            e.localCreateConfirm.value = "";
            pane();
        }
    }

    // --- Using an entry --------------------------------------------------------------------------------------

    // The clipboard is the platform's, not ours: there is no reliable way to prove the content is still this
    // password later, so nothing is scheduled to clear it. Writing is all we do — except for one optional
    // extra step: asking the local ClipboardGuard app, if it happens to be running, to remove the
    // entry Win+V just recorded. That request never carries the value itself, and its failure or absence is
    // silent: this remains a plain browser copy whether or not the guard app exists.
    async function copyValue(value, label) {
        if (state !== "unlocked" || !safe(value)) return;
        const g = generation;
        if (typeof clipboard?.writeText !== "function") { notice("Este browser não permite copiar.", false); return; }
        try { await clipboard.writeText(value); } catch {
            if (g === generation && state === "unlocked") notice("Não foi possível copiar.", false);
            return;
        }
        deps.clipboardCleaner?.track(value);
        let clearedFromHistory = false;
        try { clearedFromHistory = await clipboardGuard.clearRecentClipboardHistory(); } catch { /* optional step: absence or failure is silent */ }
        if (g !== generation || state !== "unlocked") return;
        notice(clearedFromHistory ? tf("{label} copiada e removida do histórico do Windows.", { label }) : t("Copiado."), true);
    }

    // O botão e a tecla passam por aqui: é o único sítio que lê o valor da entrada selecionada para o copiar.
    function copySelected(field, row = null) {
        const entry = row ?? selectedEntry;
        if (field === "password") return copyValue(entry?.password, "Password");
        return copyValue(entry?.username, "Utilizador");
    }

    function tick(g, entry) {
        revealTimer = null;
        if (g !== generation || state !== "unlocked" || !revealed || selectedEntry !== entry) return;
        revealLeft -= 1;
        if (revealLeft <= 0) { hideSecret(); return; }
        e.revealTimer.textContent = `${revealLeft} s`;
        revealTimer = schedule(() => tick(g, entry), 1000);
    }

    /// Shows the password for REVEAL_SECONDS with the seconds left beside it, then hides it again by itself.
    function toggleReveal() {
        if (state !== "unlocked" || !selectedEntry || !safe(selectedEntry.password)) return;
        if (revealed) { hideSecret(); return; }
        revealed = true;
        revealLeft = REVEAL_SECONDS;
        e.passwordDisplay.textContent = selectedEntry.password;
        e.passwordDisplay.className = "pv-secret is-revealed";
        markMaskedSecret(false);
        e.revealTimer.textContent = `${revealLeft} s`;
        e.revealTimer.hidden = false;
        setReveal(true);
        revealTimer = clearTimer(revealTimer);
        revealTimer = schedule(() => tick(generation, selectedEntry), 1000);
    }

    function openSelectedUrl() {
        if (state !== "unlocked" || !selectedEntry) return;
        const target = openable(selectedEntry.url);
        if (target === null) return;
        openWindow(target, "_blank", "noopener,noreferrer");
    }

    // --- Keyboard --------------------------------------------------------------------------------------------

    const tiles = () => [...e.list.children].filter(child => child.getAttribute?.("role") === "option");

    function focusTile(index) {
        const all = tiles();
        if (all.length === 0) return;
        const next = all[Math.max(0, Math.min(all.length - 1, index))];
        for (const tile of all) tile.tabIndex = tile === next ? 0 : -1;
        next.focus?.();
    }

    function openFirstResult() {
        const shown = visible();
        const first = shown.items[0];
        if (first === undefined) return;
        if (shown.kind === "all") void openResult(first.type, first.value, () => first.type === "note" ? selectNote(first.value) : first.type === "document" ? selectDocument(first.value) : selectEntry(first.value));
        else if (shown.kind === "folder") openFolder(first);
        else if (shown.kind === "note") void selectNote(first);
        else if (shown.kind === "document") selectDocument(first);
        else selectEntry(first);
    }

    function searchKey(event) {
        if (state !== "unlocked") return;
        if (event.key === "Escape") {
            if (e.search.value) { event.preventDefault(); e.search.value = ""; term = ""; renderList(); }
        } else if (event.key === "ArrowDown") {
            event.preventDefault();
            focusTile(0);
        } else if (event.key === "Enter") {
            event.preventDefault();
            openFirstResult();
        }
    }

    // Copiar só atua com uma entrada selecionada e com o foco nela (na lista) ou no detalhe, em modo de leitura.
    function entryShortcut(action, where) {
        if (mode !== "view" || selectedEntry === null || root.dataset.vaultDetail !== "open") return false;
        if (where === "list") {
            const focused = doc.activeElement;
            if (focused?.getAttribute?.("data-kind") !== "entry" || focused.getAttribute("data-key") !== selectedEntry.id) return false;
        } else if (e.entryPane.hidden) return false;
        void copySelected(action === "copy-password" ? "password" : "username");
        return true;
    }

    // N faz o mesmo que o botão quando este abre uma entrada; em notas e documentos não é atalho.
    function newEntryShortcut() {
        if (nav === NOTES || nav === DOCUMENTS || e.newButton.disabled) return false;
        void openNewEntry({ animate: false });
        return true;
    }

    // Só a lista e o detalhe chamam isto: nunca o documento, e nunca com o foco num campo de texto.
    function shortcutKey(event, where) {
        if (state !== "unlocked") return;
        const action = shortcutFor(event);
        if (action === null || isTextEntry(doc.activeElement) || isTextEntry(event.target)) return;
        const handled = action === "new-entry" ? where === "list" && newEntryShortcut() : entryShortcut(action, where);
        if (handled) event.preventDefault();
    }

    function listKey(event) {
        if (state !== "unlocked") return;
        shortcutKey(event, "list");
        const all = tiles();
        const at = all.indexOf(doc.activeElement);
        if (event.key === "ArrowRight" || event.key === "ArrowDown") { event.preventDefault(); focusTile(at + 1); }
        else if (event.key === "ArrowLeft" || event.key === "ArrowUp") {
            event.preventDefault();
            if (at <= 0) e.search.focus?.(); else focusTile(at - 1);
        } else if (event.key === "Home") { event.preventDefault(); focusTile(0); }
        else if (event.key === "End") { event.preventDefault(); focusTile(all.length - 1); }
    }

    function workspaceShortcut(action) {
        if (state !== "unlocked") return;
        if (action === "lock") { lockByUser(); return; }
        if (action === "generate") {
            // O gerador do cofre Web vive no formulário da password: só atua com ele aberto.
            if (mode === "new-entry" || mode === "edit-entry") e.entryFormGenerate.click?.();
            return;
        }
        if (mode !== "view" || uploadingDocument || replacingDocument) return;
        const target = action === "new-note" ? NOTES : action === "new-document" ? DOCUMENTS : ENTRIES;
        void Promise.resolve(nav === target && panel === null ? true : setNav(target)).then(ok => {
            if (ok === false || state !== "unlocked" || nav !== target) return;
            if (action === "new-note") openNewNote();
            else if (action === "new-document") { e.documentUploadInput.value = ""; e.documentUploadInput.click(); }
            else if (!e.newButton.disabled) openNewEntry({ animate: false });
        });
    }

    // The search box has always advertised Ctrl K; this is where it becomes true. "/" does the same when nothing
    // is being typed, and Escape closes the drawer.
    function globalKey(event) {
        if (state !== "unlocked") return;
        const more = root.querySelector(".pv-mobile-more");
        if (event.key === "Escape" && more?.open) {
            event.preventDefault();
            more.open = false;
            more.querySelector("summary")?.focus();
            return;
        }
        const newMenu = root.querySelector("[data-vault-newmenu]");
        if (event.key === "Escape" && newMenu?.open) {
            event.preventDefault();
            newMenu.open = false;
            newMenu.querySelector("summary")?.focus();
            return;
        }
        if (event.altKey && !event.shiftKey && !event.ctrlKey && !event.metaKey && event.code === "KeyN" && newMenu) {
            event.preventDefault();
            newMenu.open = true;
            newMenu.querySelector("button")?.focus();
            return;
        }
        // O editor de notas ao vivo é um contenteditable: escrever «/» ou usar Ctrl+K nele não pode saltar para a pesquisa.
        const typing = ["INPUT", "TEXTAREA"].includes(doc.activeElement?.tagName) || doc.activeElement?.isContentEditable === true;
        const workspaceAction = workspaceShortcutFor(event);
        if (workspaceAction !== null) {
            // Nunca com o foco num campo, num modal aberto ou fora do cofre desbloqueado; o bloqueio mantém as suas confirmações.
            if (typing || isTextEntry(doc.activeElement) || doc.querySelector("dialog[open]")) return;
            event.preventDefault();
            workspaceShortcut(workspaceAction);
            return;
        }
        if (event.ctrlKey && !event.altKey && !event.shiftKey && !event.metaKey && (event.key === "l" || event.key === "L") && !doc.querySelector("dialog[open]")) {
            // O browser usa Ctrl + L para a barra de endereço; com o cofre aberto, bloqueia.
            event.preventDefault();
            lockByUser();
            return;
        }
        if ((event.ctrlKey || event.metaKey) && (event.key === "s" || event.key === "S")) {
            // Só nos modos de nota: noutros sítios o Ctrl+S continua a ser do browser. Atalhos nunca animam.
            if (mode === "new-note" || mode === "edit-note") {
                event.preventDefault();
                void submitNote();
            } else if (mode === "edit-document") {
                event.preventDefault();
                void submitDocumentEdit();
            }
        } else if ((event.ctrlKey || event.metaKey) && (event.key === "k" || event.key === "K")) {
            event.preventDefault();
            if (panel !== null) setNav(nav);
            e.search.focus?.();
            e.search.select?.();
        } else if (event.key === "/" && !typing) {
            event.preventDefault();
            if (panel !== null) setNav(nav);
            e.search.focus?.();
        } else if (event.key === "F2" && !typing && mode === "view" && !replacingDocument && selectedDocument && nav === DOCUMENTS && root.dataset.vaultDetail === "open") {
            event.preventDefault();
            openDocumentEdit();
        } else if (event.key === "Escape" && mode === "edit-document") {
            // Esc descarta só a edição; o painel do documento fica aberto.
            event.preventDefault();
            cancelDocumentEdit();
        } else if (event.key === "Escape" && root.dataset.vaultDetail === "open") {
            event.preventDefault();
            closeDrawer();
        }
    }

    // --- Wiring ----------------------------------------------------------------------------------------------

    const passkeysAvailable = typeof doc.defaultView?.PublicKeyCredential === "function" && Boolean(doc.defaultView?.navigator?.credentials);
    e.loginPasskey.hidden = !passkeysAvailable;
    e.emailContinue.className = passkeysAvailable ? "pv-button" : "pv-button pv-button--primary";
    for (const button of e.loginExternal.querySelectorAll("[data-vault-external]"))
        button.addEventListener("click", () => void externalSignIn(button.dataset.vaultExternal));
    void initExternalProviders();
    e.loginEmailForm.addEventListener("submit", event => submitLoginEmail(event));
    e.loginPasswordForm.addEventListener("submit", event => void beginPasswordSignIn(event));
    e.loginTotpForm.addEventListener("submit", event => void signInWithCode(event));
    e.registerCredentials.addEventListener("submit", event => void beginRegistration(event));
    e.registerTotp.addEventListener("submit", event => void confirmEnrollment(event));
    e.registerMasterForm.addEventListener("submit", event => submitRegistrationMaster(event));
    e.loginChangeEmail.addEventListener("click", () => { if (signingIn) return; pendingLoginEmail = null; e.accountPassword.value = ""; setSigninStep("login"); });
    // Escrever num campo com erro limpa o erro: o aviso deixa de ser verdade.
    for (const field of [e.accountEmail, e.accountPassword, e.code, e.recoveryCode, e.enrollCode, e.registerEmail, e.registerFirstName, e.registerLastName, e.registerPassword,
        e.registerMasterPassword, e.registerMasterPasswordConfirm]) {
        field?.addEventListener("input", () => { if (signinErrorField === field) clearSigninError(); });
    }
    e.showRegister.addEventListener("click", () => { if (signingIn) return; setSigninStep(registerEntryStep()); showSigninRoute("/criar-conta"); e.signinStatus.textContent = ""; });
    e.showLogin.addEventListener("click", () => { if (signingIn) return; clearRegistrationState(); setSigninStep("login"); showSigninRoute("/entrar"); e.signinStatus.textContent = ""; });
    e.upgradeSignout.addEventListener("click", () => void signOut());
    for (const back of root.querySelectorAll("[data-vault-login-back]")) back.addEventListener("click", () => { if (signingIn) return; pendingLoginChallenge = null; if (loginRecoveryMode) toggleRecoverySignIn(); setSigninStep("login-password"); });
    e.recoveryToggle.addEventListener("click", toggleRecoverySignIn);
    e.passkeySkip.addEventListener("click", () => void finishPasskeyStep());
    e.photoSkip?.addEventListener("click", () => void finishRegistration());
    e.verifyResend?.addEventListener("click", () => void resendRegistrationEmail());
    e.verifyCheck?.addEventListener("click", () => void checkRegistrationEmail());
    e.passkeySignIn.addEventListener("click", () => void passkeySignIn());
    e.passkeyAdd.addEventListener("click", () => void addPasskey());
    e.lockedSignOut.addEventListener("click", () => void signOut());
    e.unlockReveal.addEventListener("click", () => {
        const showing = e.password.type === "text";
        e.password.type = showing ? "password" : "text";
        e.unlockReveal.setAttribute("aria-pressed", showing ? "false" : "true");
        e.password.focus();
    });
    e.password.addEventListener("input", () => { e.password.removeAttribute("aria-invalid"); e.unlock.disabled = accountState !== "signed-in" || state === "unlocking" || !e.password.value; });
    e.password.addEventListener("keydown", event => { if (event.key === "Enter") { event.preventDefault(); void unlock(); } });
    e.unlock.addEventListener("click", () => void unlock());
    e.localCreateForm.addEventListener("submit", event => void (vaultSetupRequired ? createVaultForPendingAccount(event) : createLocalVault(event)));
    e.setupSignOut.addEventListener("click", () => void signOut());
    e.localCreatePassword.addEventListener("input", pane);
    e.localCreateConfirm.addEventListener("input", pane);
    e.localCreateForm.querySelector("[data-vault-loss-ack]")?.addEventListener("change", pane);
    e.localRetry.addEventListener("click", () => void inspectLocalSnapshot());

    const lockByUser = () => {
        const decision = savingEntry || (savingNote && !autoSavingNote) || (selectedDocument && documentSavesInFlight.has(selectedDocument.documentId))
            ? (deps.confirmDiscard ?? (message => dialogs.confirm(message, t("Bloquear o cofre?"), "Bloquear")))(
                t("Há uma gravação em curso. Bloquear agora?"))
            : confirmLeaveDrawer();
        return afterLeaveDecision(decision, () => locked());
    };
    e.lock.addEventListener("click", lockByUser);
    root.querySelector("[data-vault-mobile-lock]")?.addEventListener("click", lockByUser);
    for (const link of root.querySelectorAll("[data-vault-content] a[href]")) {
        link.addEventListener("click", event => {
            const decision = confirmLeaveDrawer();
            if (decision === true) return;
            event.preventDefault();
            void afterLeaveDecision(decision, () => {
                if (event.ctrlKey || event.metaKey || event.shiftKey || link.target === "_blank") openWindow(link.href, "_blank", "noopener");
                else doc.defaultView.location.assign(link.href);
            });
        });
    }
    for (const button of root.querySelectorAll("[data-vault-mobile-nav]")) {
        button.addEventListener("click", async () => {
            const more = button.closest("details");
            if (await setNav(button.dataset.vaultMobileNav) && more) {
                more.open = false;
                more.querySelector("summary")?.focus();
            }
        });
    }
    for (const [key, button] of Object.entries(e.nav)) button.addEventListener("click", () => setNav(key));
    for (const button of root.querySelectorAll("[data-vault-panel-open]")) {
        button.addEventListener("click", async () => {
            const more = button.closest?.("details");
            const name = button.dataset.vaultPanelOpen;
            if (await openPanel(name, name === "profile" ? "profile" : "security") && more) more.open = false;
        });
    }
    for (const button of root.querySelectorAll("[data-vault-settings-tab]"))
        button.addEventListener("click", () => openPanel("settings", button.dataset.vaultSettingsTab));
    for (const button of root.querySelectorAll("[data-vault-rail-signout]"))
        button.addEventListener("click", () => void afterLeaveDecision(confirmLeaveDrawer(), () => signOut()));
    const routeChanged = () => applyRoute();
    doc.defaultView?.addEventListener?.("hashchange", routeChanged);
    e.folderBack.addEventListener("click", leaveFolder);
    e.folderRename.addEventListener("click", () => void renameFolder());
    e.folderDelete.addEventListener("click", () => void deleteFolder());
    e.drawerClose.addEventListener("click", closeDrawer);
    e.drawer.addEventListener("keydown", event => {
        if (drawerModal) trapDrawerTab(event, e.drawer, doc);
        shortcutKey(event, "detail");
    });
    e.noteClose.addEventListener("click", closeDrawer);
    e.documentClose.addEventListener("click", closeDrawer);
    e.newButton.addEventListener("click", () => {
        if (nav === NOTES) { openNewNote(); return; }
        if (nav === DOCUMENTS) {
            if (state !== "unlocked" || uploadingDocument || replacingDocument) return;
            e.documentUploadInput.value = "";
            e.documentUploadInput.click();
            return;
        }
        openNewEntry();
    });
    e.documentUploadInput.addEventListener("change", () => {
        const file = e.documentUploadInput.files?.[0] ?? null;
        e.documentUploadInput.value = "";
        if (file) void uploadDocumentFlow(file);
    });
    e.entryFormCancel.addEventListener("click", closeDrawer);
    e.noteFormCancel.addEventListener("click", closeDrawer);
    e.noteEditorLock.addEventListener("click", lockByUser);
    e.entryForm.addEventListener("submit", event => { event.preventDefault(); void submitEntry(); });
    e.noteForm.addEventListener("submit", event => { event.preventDefault(); void submitNote(); });
    e.entryFormConflictMine.addEventListener("click", () => void resolveEntryConflict(true));
    e.entryFormConflictTheirs.addEventListener("click", () => void resolveEntryConflict(false));
    e.noteFormConflictMine.addEventListener("click", () => void resolveNoteConflict(true));
    e.noteFormConflictTheirs.addEventListener("click", () => void resolveNoteConflict(false));
    e.entryEdit.addEventListener("click", () => { if (selectedEntry) void openEditEntry(selectedEntry); });
    // Partilha entre contas (ADR-0100): o botão só existe quando a funcionalidade está ligada; a página limita-se a entregar a entrada escolhida.
    root.querySelector("[data-vault-entry-share]")?.addEventListener("click", () => { if (selectedEntry) root.dispatchEvent(new CustomEvent("pocketvault:share-entry", { detail: { entry: selectedEntry } })); });
    e.entryDelete.addEventListener("click", () => { if (selectedEntry) deleteEntry(selectedEntry); });
    e.undoAction.addEventListener("click", undoPendingDelete);
    // Fechar ou recarregar a página com um apagamento pendente: o pedido sai já; se o browser o cortar, o registo fica onde estava.
    doc.defaultView?.addEventListener?.("pagehide", flushPendingDelete);
    e.noteEdit.addEventListener("click", () => { if (selectedNote) void openEditNote(selectedNote); });
    e.noteDelete.addEventListener("click", () => { if (selectedNote) void deleteNote(selectedNote); });
    e.documentDownload.addEventListener("click", () => { if (selectedDocument) void downloadSelectedDocument(selectedDocument); });
    e.documentDelete.addEventListener("click", () => { if (selectedDocument) void deleteDocument(selectedDocument); });
    e.documentEdit.addEventListener("click", openDocumentEdit);
    e.documentReplace.addEventListener("click", () => {
        if (state !== "unlocked" || replacingDocument || uploadingDocument || mode !== "view") return;
        e.documentReplaceInput.value = "";
        e.documentReplaceInput.click();
    });
    e.documentReplaceInput.addEventListener("change", () => {
        const file = e.documentReplaceInput.files?.[0] ?? null;
        e.documentReplaceInput.value = "";
        if (file) void replaceSelectedDocument(file);
    });
    e.documentEditSave.addEventListener("click", () => void submitDocumentEdit());
    e.documentEditCancel.addEventListener("click", cancelDocumentEdit);
    e.documentEditForm.addEventListener("submit", event => { event.preventDefault(); void submitDocumentEdit(); });
    e.documentNameInput.addEventListener("keydown", event => {
        if (event.key === "Enter") { event.preventDefault(); void submitDocumentEdit(); }
    });
    for (const field of [e.documentNameInput, e.documentDescriptionInput]) {
        field.addEventListener("input", () => {
            refreshDocumentDirty();
            if (field === e.documentNameInput && field.value.trim()) clearRequiredFieldError(field, e.documentEditError);
        });
    }
    e.documentEditConflictMine.addEventListener("click", () => void resolveDocumentConflict(true));
    e.documentEditConflictTheirs.addEventListener("click", () => void resolveDocumentConflict(false));
    e.entryFormPasswordReveal.addEventListener("click", () => {
        const showing = e.entryFormPassword.type === "text";
        e.entryFormPassword.type = showing ? "password" : "text";
        setEntryFormPasswordReveal(!showing);
    });
    e.entryFormGenerate.addEventListener("click", () => {
        try {
            const generated = generatePasswordImpl();
            e.entryFormPassword.value = generated;
            e.entryFormPassword.type = "text";
            setEntryFormPasswordReveal(true);
            dirty = true;
        } catch { /* no secure random source: leave the field exactly as it was */ }
    });
    for (const field of [e.entryFormName, e.entryFormUsername, e.entryFormPassword, e.entryFormUrl, e.entryFormCategory, e.entryFormNotes]) {
        field.addEventListener("input", () => {
            dirty = true;
            if (field === e.entryFormName || field === e.entryFormUrl) refreshEntryFormIcon();
            if (field === e.entryFormName && field.value.trim()) clearRequiredFieldError(field, e.entryFormError);
        });
    }
    e.entryFormFavorite.addEventListener("click", () => {
        const on = e.entryFormFavorite.getAttribute("aria-pressed") !== "true";
        setFormFavorite(on);
        dirty = true;
        // A estrela dá um pequeno salto com mola ao ficar favorita (sem movimento com movimento reduzido).
        if (on) motion.pop?.(e.entryFormFavorite.querySelector(".pv-star-toggle__filled") ?? e.entryFormFavorite);
    });
    for (const field of [e.noteFormTitle, e.noteFormCategory]) {
        field.addEventListener("input", () => {
            refreshNoteDirty();
            if (field === e.noteFormTitle && field.value.trim()) clearRequiredFieldError(field, e.noteFormError);
        });
    }
    e.search.addEventListener("input", () => {
        if (state !== "unlocked") return;
        const requested = e.search.value;
        e.search.value = term;
        void afterDrawerLeave(() => {
            term = normalizeTerm(requested);
            e.search.value = requested;
            clearDrawer();
            renderList();
        });
    });
    e.search.addEventListener("keydown", searchKey);
    e.list.addEventListener("keydown", listKey);
    const newMenu = root.querySelector("[data-vault-newmenu]");
    for (const button of root.querySelectorAll("[data-vault-create]"))
        button.addEventListener("click", () => {
            if (newMenu) newMenu.open = false;
            const sheet = root.querySelector(".pv-mobile-create");
            if (sheet) sheet.open = false;
            workspaceShortcut(button.dataset.vaultCreate);
        });
    e.copyUser.addEventListener("click", () => void copySelected("username"));
    e.copyPassword.addEventListener("click", () => void copySelected("password"));
    e.reveal.addEventListener("click", toggleReveal);
    e.openUrl.addEventListener("click", openSelectedUrl);
    keyboardTarget?.addEventListener?.("keydown", globalKey);
    // A page that is no longer in front is not somewhere to leave a password showing.
    function pageVisibilityChanged() {
        if (doc.visibilityState === "hidden") hideSecret();
    }
    doc.addEventListener?.("visibilitychange", pageVisibilityChanged);
    // Voltar do segundo plano (também em modo instalado): bloqueio julgado pelo relógio e sessão reconfirmada.
    const resumeGuard = createResumeGuard({
        doc,
        isUnlocked: () => state === "unlocked" && !demoMode && !localMode,
        checkAutoLock: () => autoLock.check(),
        readSession: () => account.readVaultSession(),
        onSessionLost: () => { locked(t("A sessão terminou. Entra outra vez.")); void checkAccount(t("A sessão terminou. Entra outra vez.")); }
    });

    locked("", false);
    if (demoMode) initializeNewVault = true;
    accountCheck = checkAccount().then(async () => {
        if (localMode && accountState === "signed-in") await inspectLocalSnapshot();
    });

    return Object.freeze({
        get isUnlocked() { return state === "unlocked" && session.isUnlocked; },
        get accountState() { return accountState; },
        get ready() { return accountCheck; },
        unlock,
        signInWithCode,
        confirmEnrollment,
        signOut,
        lock: locked,
        dispose() {
            if (disposed) return;
            disposed = true;
            removeDrawerResizeListener();
            doc.defaultView?.removeEventListener?.("hashchange", routeChanged);
            keyboardTarget?.removeEventListener?.("keydown", globalKey);
            doc.removeEventListener?.("visibilitychange", pageVisibilityChanged);
            resumeGuard.dispose();
            autoLock.dispose();
            locked();
            session.dispose();
            deps.close?.();
        }
    });
}
