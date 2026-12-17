// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { REVEAL_SECONDS, createVaultPageCoordinator } from "../../src/PocketVault.Web/Client/security/vault-page.js";
import { guidToIdentifier, identifierToGuid, VaultRecordConflictError, VaultRecordSessionError } from "../../src/PocketVault.Web/Client/security/vault-records-transport.js";
import { EncryptedReplicaSessionError, BrowserEncryptedReplicaError } from "../../src/PocketVault.Web/Client/security/encrypted-vault-replica-transport.js";

// A document that can be driven by hand. Only what the page uses: elements with handlers, a focus, a text.

class Element {
    constructor(doc, tagName = "DIV") {
        this.doc = doc; this.ownerDocument = doc; this.tagName = tagName;
        this.hidden = false; this.disabled = false; this.value = ""; this.textContent = ""; this.className = ""; this.type = ""; this.placeholder = ""; this.open = false; this.checked = false;
        this.dataset = {}; this.attributes = new Map(); this.children = []; this.handlers = new Map(); this.selected = false;
    }
    addEventListener(type, handler) { const list = this.handlers.get(type) ?? []; list.push(handler); this.handlers.set(type, list); }
    removeEventListener(type, handler) { this.handlers.set(type, (this.handlers.get(type) ?? []).filter(item => item !== handler)); }
    emit(type, event = {}) {
        const full = { key: "", ctrlKey: false, metaKey: false, prevented: false, preventDefault() { this.prevented = true; }, ...event };
        for (const handler of this.handlers.get(type) ?? []) handler(full);
        return full;
    }
    click() { return this.emit("click"); }
    input() { return this.emit("input"); }
    check(value = true) { this.checked = value; return this.emit("change"); }
    key(key, extra = {}) { return this.emit("keydown", { key, ...extra }); }
    setAttribute(name, value) { this.attributes.set(name, String(value)); }
    querySelector() { return null; }
    querySelectorAll() { return []; }
    getAttribute(name) { return this.attributes.get(name) ?? null; }
    removeAttribute(name) { this.attributes.delete(name); }
    get textContent() { return this._textContent ?? ""; }
    set textContent(value) { this._textContent = String(value); this.children = []; }
    reportValidity() { return true; }
    replaceChildren(...nodes) { this.textContent = ""; this.children = nodes; }
    append(...nodes) { this.children.push(...nodes); }
    focus() { this.doc.activeElement = this; }
    select() { this.selected = true; }
    setSelectionRange(start, end) { this.selectionStart = start; this.selectionEnd = end; }
    get text() { return this.textContent + this.children.map(child => child.text ?? child.data ?? "").join(""); }
}

const INPUTS = new Set([
    "local-create-password", "local-create-confirm",
    "search", "code", "bootstrap-secret", "enroll-code", "password",
    "account-email", "account-password", "account-username-hint",
    "recovery-code", "register-email", "register-first-name", "register-last-name", "register-password", "register-master-password",
    "register-master-password-confirm", "register-bootstrap-code",
    "entry-form-name", "entry-form-username", "entry-form-password", "entry-form-url", "entry-form-category", "entry-form-notes", "entry-form-favorite",
    "note-form-title", "note-form-category", "note-form-content",
    "document-upload-input", "document-replace-input", "document-name-input", "document-description-input"
]);
const NAMES = [
    "entry-folder-select", "entry-folder-custom", "note-folder-select", "note-folder-custom",
    "local-checking", "local-create", "local-create-form", "local-create-password", "local-create-confirm",
    "local-create-button", "local-create-status", "local-error", "local-error-message", "local-retry",
    "local-create-title", "local-create-lead", "setup-signout", "account-username-hint",
    "entry-form-submit", "note-form-submit", "note-editor-lock", "note-editor-toolbar", "note-toolbar-overflow",
    "note-live", "note-stats", "note-announce", "note-language", "note-heading", "note-editor-status",
    // Editor de notas: menu de tabela e painel de procurar/substituir.
    "table-menu", "note-find", "note-find-input", "note-find-count", "note-find-previous", "note-find-next", "note-find-case", "note-find-word",
    "note-find-close", "note-find-replace-row", "note-replace-input", "note-replace-one", "note-replace-all",
    "signin", "signin-status", "code", "code-submit", "code-label", "bootstrap", "bootstrap-secret", "bootstrap-submit", "enroll", "qr", "totp-secret", "totp-link", "enroll-code", "enroll-confirm",
    "account-email", "account-password", "login-back", "login-password", "login-totp",
    "passkey-add", "passkey-signin", "passkey-skip", "password-submit", "recovery-code", "recovery-field", "recovery-toggle",
    "register-bootstrap-code", "register-invite-code", "register-invite-details", "register-credentials", "register-email", "register-first-name", "register-last-name", "register-master-password-confirm", "register-master-password", "register-passkey", "register-password", "register-totp", "register",
    "show-register", "show-login", "login-method", "login-passkey", "email-continue", "register-bootstrap-details", "register-steps", "register-step-text", "signin-title", "signin-lead", "signin-error", "login-email", "account-email-echo", "login-change-email", "register-master", "totp-field", "totp-label", "upgrade-blocked", "upgrade-signout",
    "locked", "locked-signout", "password", "unlock", "unlock-label", "password-reveal", "status",
    "content", "lock", "title", "count", "folder-back", "folder-rename", "folder-delete", "folder-notice", "document-notice", "search", "copy-notice", "list", "new", "new-label", "document-upload-input",
    "drawer", "drawer-close", "drawer-close-note", "drawer-close-document", "entry", "note", "avatar", "name", "category", "username", "password-display", "reveal-timer", "reveal", "reveal-show", "reveal-hide",
    "copy-username", "copy-password", "url", "open-url", "notes", "tags", "feedback", "entry-edit", "entry-delete",
    "note-title", "note-category", "note-updated", "note-content", "note-feedback", "note-edit", "note-delete",
    "document", "document-name", "document-meta", "document-description-row", "document-description", "document-download", "document-delete", "document-feedback",
    "entry-form", "entry-form-heading", "entry-form-cancel", "entry-form-name", "entry-form-username", "entry-form-password",
    "entry-form-password-reveal", "entry-form-password-reveal-show", "entry-form-password-reveal-hide", "entry-form-generate",
    "entry-form-url", "entry-form-category", "entry-form-notes", "entry-form-favorite", "entry-form-save", "entry-form-save-label", "entry-form-error",
    "entry-form-conflict", "entry-form-conflict-mine", "entry-form-conflict-theirs",
    "note-form", "note-form-heading", "note-form-cancel", "note-form-title", "note-form-category", "note-form-content", "note-form-save", "note-form-save-label", "note-form-error",
    "note-form-conflict", "note-form-conflict-mine", "note-form-conflict-theirs",
    "document-edit", "document-replace", "document-edit-form", "document-edit-error", "document-edit-save", "document-edit-cancel",
    "document-edit-conflict", "document-edit-conflict-mine", "document-edit-conflict-theirs",
    "document-replace-input", "document-name-input", "document-description-input"
];

function harness({ pathname = "/vault", search = "", origin = "https://pocketvault.example.test", canNavigate = false, supportsReplace = false, passkeys = false } = {}) {
    const location = { pathname, search, origin, replacedPath: null };
    // A real page can be sent elsewhere with location.replace; the fake one only records where, and only when a test asks.
    const navigations = [];
    location.assign = path => { navigations.push(path); };
    if (canNavigate || supportsReplace) location.replace = function (path) { navigations.push(path); this.replacedPath = path; };
    const doc = { activeElement: null, visibilityState: "visible", handlers: new Map(), defaultView: { location, history: { replaceState(_state, _title, path) { location.pathname = path; } } } };
    // Um browser com passkeys tem PublicKeyCredential e navigator.credentials; o da página de teste não, a menos que se peça.
    if (passkeys) { doc.defaultView.PublicKeyCredential = function PublicKeyCredential() {}; doc.defaultView.navigator = { credentials: {} }; }
    doc.createElement = name => new Element(doc, name.toUpperCase());
    doc.createElementNS = (_, name) => new Element(doc, name);
    doc.createDocumentFragment = () => new Element(doc, "#document-fragment");
    doc.createTextNode = data => ({ data });
    doc.addEventListener = (type, handler) => { const list = doc.handlers.get(type) ?? []; list.push(handler); doc.handlers.set(type, list); };
    doc.emit = (type, event = {}) => {
        const full = { key: "", ctrlKey: false, metaKey: false, prevented: false, preventDefault() { this.prevented = true; }, ...event };
        for (const handler of doc.handlers.get(type) ?? []) handler(full);
        return full;
    };

    const elements = new Map();
    const make = (selector, tag) => { const element = new Element(doc, tag); elements.set(selector, element); return element; };
    for (const name of NAMES) make(`[data-vault-${name}]`, INPUTS.has(name) ? "INPUT" : "DIV");
    for (const kind of ["entry", "note"]) {
        const form = elements.get(`[data-vault-${kind}-form-submit]`);
        elements.get(`[data-vault-${kind}-form-save]`).addEventListener("click", () => form.emit("submit"));
    }
    make(".pv-rail", "NAV");
    make(".pv-main", "MAIN");
    for (const key of ["entries", "favorites", "folders", "notes", "documents"]) make(`[data-vault-nav=${key}]`, "BUTTON");
    for (const key of ["username", "password", "url", "notes", "tags"]) make(`[data-vault-row=${key}]`, "DIV");
    const loginBackButtons = [elements.get("[data-vault-login-back]"), new Element(doc, "BUTTON")];
    const registerSteps = [new Element(doc, "LI"), new Element(doc, "LI"), new Element(doc, "LI")];
    const contentLink = new Element(doc, "A");
    contentLink.href = "/account";
    const root = {
        dataset: { vaultDetail: "closed" },
        ownerDocument: doc,
        lockEvents: [],
        dispatchEvent(event) { this.lockEvents.push(event.type); return true; },
        querySelector: selector => elements.get(selector) ?? null,
        querySelectorAll: selector => selector === "[data-vault-content] a[href]" ? [contentLink] : selector === "[data-vault-login-back]" ? loginBackButtons : selector === "[data-vault-register-step]" ? registerSteps : []
    };
    const tiles = () => elements.get("[data-vault-list]").children.filter(child => child.getAttribute?.("role") === "option");
    return {
        doc, root, elements, tiles, navigations, registerSteps, contentLink,
        el: name => elements.get(`[data-vault-${name}]`),
        nav: key => elements.get(`[data-vault-nav=${key}]`),
        row: key => elements.get(`[data-vault-row=${key}]`),
        titles: () => tiles().map(tile => tile.children[1].children[0].text)
    };
}

// A clock and a scheduler that only move when the test says so, running whatever falls due in order.
function timeline() {
    let now = 1_000_000;
    let next = 1;
    const timers = new Map();
    return {
        now: () => now,
        setTimeout: (callback, wait) => { const id = next++; timers.set(id, { callback, at: now + wait }); return id; },
        clearTimeout: id => { timers.delete(id); },
        pending: () => timers.size,
        advance(milliseconds) {
            const target = now + milliseconds;
            for (;;) {
                const due = [...timers.entries()].filter(([, timer]) => timer.at <= target).sort((a, b) => a[1].at - b[1].at)[0];
                if (!due) break;
                timers.delete(due[0]);
                now = Math.max(now, due[1].at);
                due[1].callback();
            }
            now = target;
        }
    };
}

const VAULT_IDENTIFIER = Uint8Array.from({ length: 16 }, (_, index) => index + 1);
const guid = index => `00000000-0000-0000-0000-${String(index).padStart(12, "0")}`;
const idBytes = (base, index) => Uint8Array.from({ length: 16 }, (_, at) => (at === 15 ? index + 1 : base + at));

function entry(name, username = `${name.toLowerCase().replaceAll(" ", ".")}@example.test`, overrides = {}) {
    return { name, username, password: `synthetic-password-of-${name.toLowerCase().replaceAll(" ", "-")}`, url: `https://${name.toLowerCase().replaceAll(" ", "-")}.example.test`, notes: `${name} notes`, category: "Trabalho", tags: [], isFavorite: false, ...overrides };
}
const note = (title, content, category = "Casa", updatedUtc = 1_700_000_000_000) => ({ title, category, content, updatedUtc });
function documentMetadata(fileName, overrides = {}) {
    return {
        documentId: guid(200), contentId: guid(300), fileName,
        description: null, mediaType: "application/pdf", sizeBytes: 12_345,
        contentSha256: new Uint8Array(32), totalChunks: 1,
        createdUtc: 1_700_000_000_000, updatedUtc: 1_700_000_000_000,
        linkedEntryIds: [], ciphertextBytes: 0,
        ...overrides
    };
}

function account(options = {}) {
    let signed = options.signed ?? true;
    return {
        calls: [],
        async readVaultSession() {
            this.calls.push("read");
            if (options.readFails) throw new Error("synthetic session failure");
            return { authenticated: signed, requiresUpgrade: options.requiresUpgrade ?? false, emailProofRequired: options.emailProofRequired ?? false };
        },
        async signInWithCode(code) { this.calls.push(`code:${code}`); if (options.codeError) throw options.codeError; signed = true; },
        async beginPasswordSignIn(email, password) { this.calls.push(`password:${email}:${password}`); if (options.passwordError) throw options.passwordError; return "00000000-0000-0000-0000-000000000002"; },
        async completeTotpSignIn(challengeId, code) { this.calls.push(`totp:${challengeId}:${code}`); if (options.codeError) throw options.codeError; signed = true; },
        async completeRecoverySignIn(challengeId, code) { this.calls.push(`recovery:${challengeId}:${code}`); if (options.codeError) throw options.codeError; signed = true; },
        async beginRegistration(email, password, bootstrapCode) {
            this.calls.push(`register:${email}:${bootstrapCode}`);
            if (options.beginError) throw options.beginError;
            const size = 21;
            return Object.freeze({ registrationId: "00000000-0000-0000-0000-000000000003", enrollmentId: "00000000-0000-0000-0000-000000000001", secret: "JBSWY3DPEHPK3PXP", uri: "otpauth://totp/PocketVault:Owner?secret=JBSWY3DPEHPK3PXP", qr: Object.freeze(Array.from({ length: size }, (_, row) => "10".repeat(size).slice(row % 2, (row % 2) + size))) });
        },
        async confirmRegistration(registrationId, enrollmentId, code) { this.calls.push(`registration-confirm:${registrationId}:${enrollmentId}:${code}`); if (options.confirmError) throw options.confirmError; signed = true; },
        async beginEnrollment(secret) {
            this.calls.push(`begin:${secret}`);
            if (options.beginError) throw options.beginError;
            const size = 21;
            return Object.freeze({ enrollmentId: "00000000-0000-0000-0000-000000000001", secret: "JBSWY3DPEHPK3PXP", uri: "otpauth://totp/PocketVault:Owner?secret=JBSWY3DPEHPK3PXP", qr: Object.freeze(Array.from({ length: size }, (_, row) => "10".repeat(size).slice(row % 2, (row % 2) + size))) });
        },
        async confirmEnrollment(id, code) { this.calls.push(`confirm:${id}:${code}`); if (options.confirmError) throw options.confirmError; signed = true; },
        // O servidor só responde «pode inicializar» quando a conta não tem cabeçalho do cofre (GET /api/vault/initialize).
        async readInitialVaultId() {
            this.calls.push("initial-vault-id");
            if (options.canInitialize !== true) throw new Error("synthetic: o cofre já existe");
            return "00000000-0000-0000-0000-0000000000aa";
        },
        async initializeVaultHeader(header) {
            this.calls.push(`initialize-header:${header.synthetic}`);
            if (options.initializeError) throw options.initializeError;
            return options.initializeStatus ?? 201;
        },
        async signOut() { this.calls.push("signOut"); if (options.signOutFails) throw new Error("synthetic sign-out failure"); signed = false; }
    };
}

/// One vault page over a synthetic snapshot: the entries and notes it holds, a session that opens them, the
/// clock, the clipboard and the motion recorder. Everything the page reaches for is in here.
function vault({ entries = [], notes = [], documents = [], updatedUtc = null, ...options } = {}) {
    const view = harness({ pathname: options.pathname ?? "/vault", search: options.search ?? "", origin: options.origin,
        canNavigate: options.canNavigate, supportsReplace: options.supportsReplace ?? false, passkeys: options.passkeys });
    const time = timeline();
    const sealed = new Map();
    let unlocked = false;
    const seal = (kind, index, value) => { sealed.set(`${kind}-${index}`, value); return Uint8Array.of(kind === "entry" ? 1 : 2, index); };
    const rows = entries.map((value, index) => ({ ...value, id: value.id ?? guid(index + 1) }));
    const snapshot = Object.freeze({
        version: 2,
        header: Object.freeze({ vaultId: VAULT_IDENTIFIER }),
        updatedUtc,
        entries: Object.freeze(rows.map((value, index) => Object.freeze({ entryId: idBytes(0x20, index), envelope: seal("entry", index, value) }))),
        notes: Object.freeze(notes.map((value, index) => Object.freeze({ noteId: idBytes(0x40, index), envelope: seal("note", index, value) })))
    });
    const open = (kind, envelope) => {
        if (!unlocked) throw new Error("locked");
        if (envelope?.sealed === kind) return envelope.plain;
        const value = sealed.get(`${kind}-${envelope[1]}`);
        if (!value) throw new Error("unknown envelope");
        return value;
    };
    const session = {
        get isUnlocked() { return unlocked; },
        unlocks: 0, locks: 0,
        async unlock() { this.unlocks += 1; unlocked = true; },
        async decryptEntry(_, envelope) { return options.decryptEntry ? options.decryptEntry(envelope) : open("entry", envelope); },
        async decryptNote(_, envelope) { return options.decryptNote ? options.decryptNote(() => open("note", envelope), envelope) : open("note", envelope); },
        async decryptDocumentMetadata(_, envelope) { return options.decryptDocumentMetadata ? options.decryptDocumentMetadata(envelope) : open("document", envelope); },
        // A fake seal: what matters for a create-entry/note/document test is that the plaintext object reaches
        // the right place, not that it is authenticated ciphertext (that guarantee is vault-entry-encryption's
        // and vault-document-encryption's, proven against the Desktop oracle elsewhere; this fixture is not
        // where that is tested again).
        async encryptEntry(id, plain) { if (!unlocked) throw new Error("locked"); return options.encryptEntry ? options.encryptEntry(id, plain) : { sealed: "entry", plain }; },
        async encryptNote(id, plain) { if (!unlocked) throw new Error("locked"); return options.encryptNote ? options.encryptNote(id, plain) : { sealed: "note", plain }; },
        async encryptDocumentMetadata(id, plain) { if (!unlocked) throw new Error("locked"); return options.encryptDocumentMetadata ? options.encryptDocumentMetadata(id, plain) : { sealed: "document", plain }; },
        onLock: null,
        lock() { this.locks += 1; unlocked = false; this.onLock?.(); },
        dispose() { unlocked = false; }
    };
    const clipboard = options.clipboard === undefined ? { writes: [], async writeText(text) { this.writes.push(text); } } : options.clipboard;
    // Absent by default (returns false), exactly like a real page with no ClipboardGuard app installed —
    // this is why the plain "copiada." assertions above never had to change when the guard was added.
    const clipboardGuard = options.clipboardGuard === undefined
        ? { calls: 0, async clearRecentClipboardHistory() { this.calls += 1; return false; } }
        : options.clipboardGuard;
    const opened = [];
    const motion = { calls: [], enter(target) { this.calls.push(["enter", target]); }, layer(target) { this.calls.push(["layer", target]); }, leave(target, done) { this.calls.push(["leave", target]); done?.(); }, dialog(target) { this.calls.push(["dialog", target]); }, list(targets) { this.calls.push(["list", targets]); } };
    const acct = options.account ?? account();
    // A fake write-side store, distinct from the read-only snapshot above: editing or deleting a
    // record looks its revision up here first, and a record only in the snapshot (never seeded here) is
    // "not yet in the store", exactly like a vault with no imported replica.
    function fakeRecordsClient(seed = [], hooks = {}) {
        const rows = new Map(seed.map(row => [row.id, { recordId: row.recordId, revision: BigInt(row.revision ?? 1), envelope: row.envelope ?? null }]));
        const client = {
            calls: [],
            async list() {
                client.calls.push({ op: "list" });
                if (hooks.beforeList) await hooks.beforeList();
                if (hooks.listError) throw hooks.listError;
                return [...rows.entries()].map(([id, row]) => Object.freeze({ id, recordId: row.recordId, revision: row.revision, envelope: row.envelope }));
            },
            async create(vaultId, id, envelope) {
                const guid = identifierToGuid(id);
                client.calls.push({ vaultId, id, envelope });
                if (hooks.createError) throw hooks.createError;
                rows.set(guid, { recordId: id, revision: 1n, envelope });
                return { id: guid, revision: 1n };
            },
            async update(vaultId, id, expectedRevision, envelope) {
                client.calls.push({ vaultId, id, expectedRevision, envelope });
                if (hooks.beforeUpdate) await hooks.beforeUpdate(identifierToGuid(id));
                if (hooks.updateError) throw hooks.updateError;
                const guid = identifierToGuid(id);
                // Como o servidor: um registo que já não existe é «sessão» (404) e uma revisão que já não é a
                // atual é um 409 — nunca uma sobrescrita silenciosa.
                const row = rows.get(guid);
                if (!row) throw new VaultRecordSessionError();
                if (row.revision !== expectedRevision) throw new VaultRecordConflictError();
                const next = BigInt(expectedRevision) + 1n;
                rows.set(guid, { recordId: id, revision: next, envelope });
                return { id: guid, revision: next };
            },
            async remove(vaultId, id, expectedRevision) {
                client.calls.push({ vaultId, id, expectedRevision });
                if (hooks.removeError) throw hooks.removeError;
                rows.delete(identifierToGuid(id));
            },
            // Outro dispositivo alterou (ou apagou) o registo: a revisão sobe e o envelope muda.
            externalChange(guid, envelope) { const row = rows.get(guid); rows.set(guid, { ...row, revision: row.revision + 1n, envelope: envelope ?? row.envelope }); },
            externalDelete(guid) { rows.delete(guid); }
        };
        return client;
    }
    // By default, every entry and note the snapshot carries is also "already in the store" (revision 1), so
    // ordinary edit/delete tests do not have to seed it by hand; a test for the not-yet-imported edge case
    // passes its own entriesClient/notesClient instead, with a deliberately empty or partial store.
    // The write store's recordId bytes must be the same identity as the entry's own .id string (guidToIdentifier
    // is identifierToGuid's inverse): otherwise the coordinator's own recordId->guid conversion after a save
    // would mint a second, different id for what is supposed to be the same record. Its envelope is the same
    // sealed bytes the snapshot carries for that entry: a real write-side row is never missing one, and
    // renaming/deleting a folder decrypts this envelope fresh before touching an entry, exactly
    // like production does, so a test that never calls update() first still has something real to decrypt.
    const entriesSeed = rows.map((value, index) => ({ id: value.id, recordId: guidToIdentifier(value.id), envelope: Uint8Array.of(1, index) }));
    const noteSeed = notes.map((value, index) => ({ id: identifierToGuid(idBytes(0x40, index)), recordId: idBytes(0x40, index), envelope: Uint8Array.of(2, index) }));
    const entriesClient = options.entriesClient ?? fakeRecordsClient(entriesSeed, {
        createError: options.entryCreateError, updateError: options.entryUpdateError, removeError: options.entryRemoveError, listError: options.entryListError
    });
    const notesClient = options.notesClient ?? fakeRecordsClient(noteSeed, {
        createError: options.noteCreateError, updateError: options.noteUpdateError, removeError: options.noteRemoveError, listError: options.noteListError
    });
    // Unlike an entry or a note, a document was never part of the snapshot above (it did not exist when that
    // format was designed): its metadata only ever lives in this write-side store, seeded here the same way.
    const documentSeed = documents.map((value, index) => {
        const id = value.id ?? guid(200 + index);
        sealed.set(`document-${index}`, { ...value, documentId: id });
        return { id, recordId: guidToIdentifier(id), envelope: Uint8Array.of(3, index) };
    });
    const documentsClient = options.documentsClient ?? fakeRecordsClient(documentSeed, {
        createError: options.documentCreateError, updateError: options.documentUpdateError, removeError: options.documentRemoveError, listError: options.documentListError,
        beforeUpdate: options.documentBeforeUpdate, beforeList: options.documentBeforeList
    });
    // Cifra falsa de um documento «do servidor» para os testes de «usar a versão do servidor».
    const sealDocument = (index, value) => { sealed.set(`document-${index}`, value); return Uint8Array.of(3, index); };
    const uploadDocument = options.uploadDocument ?? (async ({ file }) => ({
        contentId: idBytes(0x60, 0), totalChunks: 1, totalContentBytes: file.size, plaintextSha256: new Uint8Array(32)
    }));
    const downloadDocument = options.downloadDocument ?? (async () => new Blob(["synthetic content"]));
    const generatePasswordCalls = [];
    const generatePassword = options.generatePassword ?? (() => { generatePasswordCalls.push(1); return "generated-Pa55word!"; });
    const confirmDiscardCalls = [];
    const confirmDiscardDecision = options.confirmDiscard ?? (() => true);
    const confirmDiscard = message => { confirmDiscardCalls.push(message); return confirmDiscardDecision(message); };
    const promptTextCalls = [];
    const promptTextDecision = options.promptText ?? (() => null);
    const promptText = (message, defaultValue) => { promptTextCalls.push(message); return promptTextDecision(message, defaultValue); };
    const coordinator = createVaultPageCoordinator(view.root, {
        account: acct, clipboard, clipboardGuard, motion,
        openWindow: (...args) => opened.push(args),
        createSession: options => { session.onLock = options?.onLock ?? null; return session; },
        fetchSnapshot: options.fetchSnapshot ?? (async () => snapshot),
        // O KDF real (Argon2id, 256 MiB) não corre aqui: o formato do cabeçalho tem os seus próprios testes.
        createInitialVaultHeader: options.createInitialVaultHeader ?? (async (password, vaultIdentifierBytes) => ({
            synthetic: `${password.length}:${vaultIdentifierBytes.length}`,
            vaultId: new Uint8Array(16), vaultKeyId: new Uint8Array(16), salt: new Uint8Array(16), wrappedVaultKey: new Uint8Array(126)
        })),
        now: time.now, setTimeout: time.setTimeout, clearTimeout: time.clearTimeout,
        entriesClient, notesClient, documentsClient, uploadDocument, downloadDocument,
        generatePassword, confirmDiscard, promptText
    });
    return { ...view, sealDocument, coordinator, session, clipboard, clipboardGuard, opened, motion, time, account: acct, snapshot, entriesClient, notesClient, documentsClient, generatePasswordCalls, confirmDiscardCalls, promptTextCalls };
}

const flush = () => new Promise(resolve => setImmediate(resolve));

const ERROR_ID = "vault-signin-error";
const stepOf = context => context.root.dataset.vaultSigninStep;
const pathOf = context => context.doc.defaultView.location.pathname;

/// Entrada por email: passo do email e passo da password; devolve com a conta à espera do código do Authenticator.
async function loginUntilCode(context, email = "synthetic@example.test", password = "synthetic-account-password") {
    context.el("account-email").value = email;
    context.el("login-email").emit("submit");
    context.el("account-password").value = password;
    context.el("login-password").emit("submit");
    await flush();
}

{
    let rejectRequest;
    const pending = new Promise((_, reject) => { rejectRequest = reject; });
    const acct = account({ signed: false });
    acct.beginPasswordSignIn = () => pending;
    const context = vault({ account: acct, pathname: "/entrar" });
    await context.coordinator.ready;
    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    context.el("account-password").value = "password-sintetica";
    context.el("login-password").emit("submit");
    assert.equal(context.el("login-change-email").disabled, true);
    context.el("login-change-email").click();
    assert.equal(stepOf(context), "login-password");
    rejectRequest(new Error("falha sintética"));
    await flush();
    assert.equal(context.el("login-change-email").disabled, false);
    context.el("login-change-email").click();
    assert.equal(stepOf(context), "login");
}

{
    let rejectRequest;
    const pending = new Promise((_, reject) => { rejectRequest = reject; });
    const acct = account({ signed: false });
    acct.beginRegistration = () => pending;
    const context = vault({ account: acct, pathname: "/criar-conta" });
    await context.coordinator.ready;
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "password-sintetica";
    context.el("register-bootstrap-code").value = "A".repeat(43);
    context.el("register-credentials").emit("submit");
    assert.equal(context.el("show-login").disabled, true);
    context.el("show-login").click();
    assert.equal(stepOf(context), "register-credentials");
    rejectRequest(new Error("falha sintética"));
    await flush();
    assert.equal(context.el("show-login").disabled, false);
}

{
    let finishRequest;
    const pending = new Promise(resolve => { finishRequest = resolve; });
    const acct = account({ signed: false });
    acct.beginPasswordSignIn = () => pending;
    const context = vault({ account: acct, pathname: "/entrar" });
    await context.coordinator.ready;
    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    context.el("account-password").value = "password-sintetica";
    context.el("login-password").emit("submit");
    context.el("login-change-email").click();
    finishRequest("00000000-0000-0000-0000-000000000002");
    await flush();
    assert.equal(stepOf(context), "login-totp");
    assert.equal(context.el("login-change-email").disabled, false);
}

{
    let finishRequest;
    const pending = new Promise(resolve => { finishRequest = resolve; });
    const acct = account({ signed: false });
    const begin = acct.beginRegistration.bind(acct);
    acct.beginRegistration = async (...args) => { await pending; return begin(...args); };
    const context = vault({ account: acct, pathname: "/criar-conta" });
    await context.coordinator.ready;
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "password-sintetica";
    context.el("register-bootstrap-code").value = "A".repeat(43);
    context.el("register-credentials").emit("submit");
    context.el("show-login").click();
    finishRequest();
    await flush();
    assert.equal(stepOf(context), "register-totp");
    assert.equal(context.el("show-login").disabled, false);
}

{
    let rejectRequest;
    const pending = new Promise((_, reject) => { rejectRequest = reject; });
    const acct = account({ signed: false });
    acct.completeTotpSignIn = () => pending;
    const context = vault({ account: acct, pathname: "/entrar" });
    await context.coordinator.ready;
    await loginUntilCode(context);
    const initialHidden = context.el("recovery-field").hidden;
    context.el("code").value = "123456";
    context.el("login-totp").emit("submit");
    assert.equal(context.el("recovery-toggle").disabled, true);
    context.el("recovery-toggle").click();
    assert.equal(context.el("recovery-field").hidden, initialHidden);
    rejectRequest(new Error("falha sintética"));
    await flush();
    assert.equal(context.el("recovery-toggle").disabled, false);
    context.el("recovery-toggle").click();
    assert.equal(context.el("recovery-field").hidden, false);
}

async function unlockIt(context) {
    await context.coordinator.ready;
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    await flush();
    return context;
}

const openVault = async options => unlockIt(vault(options));

const MASK = "\u2022".repeat(12);
const PLAINTEXT_FIELDS = ["name", "username", "url", "notes", "avatar", "category", "note-title", "note-category", "note-updated", "note-content", "feedback", "reveal-timer"];
// The password field of the drawer holds a mask of a fixed length or nothing, never the password.
const maskedOrEmpty = context => [ "", MASK ].includes(context.el("password-display").text);
const everything = context => [...context.elements.values()].map(element => element.text ?? "");
const showing = (context, text) => everything(context).some(value => value.includes(text));

// Opening the vault

// (O pedido de registo da conta sai antes de existir password principal: a regra «têm de ser diferentes» é coberta pelo teste do passo «register-master».)
{
    const context = await openVault({ entries: [entry("Correio"), entry("Atlas"), entry("Banco", undefined, { isFavorite: true })], updatedUtc: Date.UTC(2026, 8, 23, 12) });
    assert.equal(context.coordinator.isUnlocked, true);
    assert.equal(context.el("content").hidden, false, "the open vault is showing");
    assert.equal(context.el("locked").hidden, true);
    assert.deepEqual(context.titles(), ["Atlas", "Banco", "Correio"], "the tiles are sorted by name");
    assert.equal(context.el("title").text, "Passwords");
    assert.equal(context.el("count").text, "3 passwords");
    assert.ok(context.el("copy-notice").text.startsWith("Dados do cofre carregados."));
    assert.ok(context.el("copy-notice").text.includes("Atualização em 23/09/2026."), "the age of the copy is on screen");
    assert.equal(context.nav("entries").getAttribute("aria-current"), "page");
    assert.equal(context.nav("favorites").getAttribute("aria-current"), "false");
    assert.equal(context.root.dataset.vaultDetail, "closed", "nothing is selected, so the drawer is closed");
    assert.ok(context.tiles()[1].children.some(child => child.className === "pv-tile__star"), "a favourite has its star");
    assert.equal(context.tiles()[0].children.some(child => child.className === "pv-tile__star"), false);
    assert.equal(context.tiles()[0].children[2].className, "pv-tile__category");
    assert.equal(context.motion.calls.some(([name]) => name === "list"), false, "as linhas ficam disponíveis sem uma cascata de entrada");
    assert.ok(context.motion.calls.some(([name]) => name === "layer"), "and the vault with the layer motion");
}

{
    // A tile's avatar follows its name, so the same service is always the same colour.
    const context = await openVault({ entries: [entry("GitHub"), entry("Atlas")] });
    for (const tile of context.tiles()) assert.match(tile.children[0].className, /^pv-avatar pv-service-avatar pv-service-(?:fallback-)?[0-9]+$/);
}

{
    // Nothing to show is an invitation, not a blank screen.
    const context = await openVault({});
    assert.equal(context.tiles().length, 0);
    assert.equal(context.el("list").children[0].className, "pv-empty");
    assert.equal(context.el("list").children[0].children[0].textContent, "Sem passwords");
    assert.equal(context.el("count").text, "0 passwords");
    // Um listbox sem opções é ARIA inválido: com o estado vazio o contentor é um grupo (auditoria de acessibilidade 2026-11-10).
    assert.equal(context.el("list").getAttribute("role"), "group");
}
{
    const context = await openVault({ entries: [entry("Atlas")] });
    assert.equal(context.el("list").getAttribute("role"), "listbox", "com opções volta a ser um listbox");
}

// The drawer

{
    const context = await openVault({ entries: [entry("Atlas", "atlas@example.test", { category: "Trabalho", tags: ["cloud", "shared"], notes: "recovery hint" }), entry("Vazio", "", { password: "", url: "", notes: "", category: null })] });
    context.tiles()[0].click();
    assert.equal(context.root.dataset.vaultDetail, "open", "choosing a tile opens the drawer");
    assert.equal(context.el("name").text, "Atlas");
    assert.equal(context.el("username").text, "atlas@example.test");
    assert.equal(context.el("url").text, "https://atlas.example.test");
    assert.equal(context.el("notes").text, "recovery hint");
    assert.equal(context.el("category").text, "Trabalho");
    assert.equal(context.el("category").hidden, false);
    assert.deepEqual(context.el("tags").children.map(chip => chip.textContent), ["cloud", "shared"], "the tags are visible, not only searchable");
    assert.equal(context.el("avatar").text, "A");
    assert.equal(context.el("entry").hidden, false);
    assert.equal(context.el("note").hidden, true);
    assert.equal(context.tiles()[0].getAttribute("aria-selected"), "true", "the chosen tile is marked");
    assert.equal(context.tiles()[1].getAttribute("aria-selected"), "false");
    assert.ok(context.motion.calls.filter(([name]) => name === "layer").length >= 2, "the drawer opens with the layer motion");
    assert.equal(context.el("password-display").text, "•".repeat(12), "the password is masked by default");

    // An entry with little in it hides the rows that would be empty, and disables what cannot be used.
    context.tiles()[1].click();
    assert.equal(context.el("name").text, "Vazio");
    assert.equal(context.el("category").hidden, true, "no folder, no chip");
    for (const key of ["username", "password", "url", "notes", "tags"]) assert.equal(context.row(key).hidden, true, `an empty ${key} row is not drawn`);
    assert.equal(context.el("copy-username").disabled, true);
    assert.equal(context.el("copy-password").disabled, true);
    assert.equal(context.el("reveal").disabled, true);
    assert.equal(context.el("open-url").disabled, true);

    // Closed, nothing is left of what was shown.
    context.el("drawer-close").click();
    assert.equal(context.root.dataset.vaultDetail, "closed");
    for (const field of PLAINTEXT_FIELDS) assert.equal(context.el(field).text, "", `${field} is empty once the drawer closes`);
    assert.equal(context.el("tags").children.length, 0);
    assert.equal(maskedOrEmpty(context), true, "the password field is a mask or nothing");
    assert.equal(context.tiles().every(tile => tile.getAttribute("aria-selected") === "false"), true, "and nothing stays selected");
}

{
    // The password is never in the document until it is revealed.
    const context = await openVault({ entries: [entry("Atlas", undefined, { password: "unmistakable-synthetic-secret" })] });
    context.tiles()[0].click();
    assert.equal(showing(context, "unmistakable-synthetic-secret"), false, "selecting an entry does not put its password on the page");
    context.el("copy-password").click();
    await flush();
    assert.equal(showing(context, "unmistakable-synthetic-secret"), false, "copying it does not either");
    context.el("reveal").click();
    assert.equal(everything(context).filter(text => text.includes("unmistakable-synthetic-secret")).length, 1, "revealing shows it in exactly one place");
    context.el("reveal").click();
    assert.equal(showing(context, "unmistakable-synthetic-secret"), false, "and hiding takes it away again");
}

// Revealing, with the seconds left

{
    const context = await openVault({ entries: [entry("Atlas", undefined, { password: "synthetic-P4ss" }), entry("Banco")] });
    context.tiles()[0].click();
    context.el("reveal").click();
    assert.equal(context.el("password-display").text, "synthetic-P4ss");
    assert.equal(context.el("password-display").className, "pv-secret is-revealed");
    assert.equal(context.el("reveal-timer").hidden, false);
    assert.equal(context.el("reveal-timer").text, `${REVEAL_SECONDS} s`, "the count starts at the full time");
    assert.equal(context.el("reveal").getAttribute("aria-pressed"), "true");
    assert.equal(context.el("password-display").getAttribute("role"), null, "revelada, a password é texto simples");
    assert.notEqual(context.el("reveal").getAttribute("aria-label"), "Esconder a password", "o nome do botão não muda com o estado");
    assert.equal(context.el("reveal-show").hidden, true);
    assert.equal(context.el("reveal-hide").hidden, false);

    context.time.advance(3000);
    assert.equal(context.el("reveal-timer").text, `${REVEAL_SECONDS - 3} s`, "it counts down a second at a time");
    context.time.advance((REVEAL_SECONDS - 4) * 1000);
    assert.equal(context.el("password-display").text, "synthetic-P4ss", "with one second left it is still there");
    context.time.advance(1000);
    assert.equal(context.el("password-display").text, "•".repeat(12), "and when the time is up it hides itself");
    assert.equal(context.el("reveal-timer").hidden, true);
    assert.equal(context.el("reveal").getAttribute("aria-pressed"), "false");
    assert.equal(context.el("password-display").getAttribute("role"), "img", "mascarada, tem nome acessível em vez de doze pontos");
    assert.equal(context.el("password-display").getAttribute("aria-label"), "Password oculta");
    assert.equal(context.el("reveal-show").hidden, false);
}

{
    // Every way out of the entry hides the password at once, without waiting for the count, and no timer
    // left behind brings it back.
    const ways = [
        ["closing the drawer", context => context.el("drawer-close").click()],
        ["choosing another tile", context => context.tiles()[1].click()],
        ["locking", context => context.coordinator.lock()],
        ["the page going to the background", context => { context.doc.visibilityState = "hidden"; context.doc.emit("visibilitychange"); }],
        ["searching", context => { context.el("search").value = "b"; context.el("search").input(); }],
        ["changing place", context => context.nav("favorites").click()]
    ];
    for (const [name, leave] of ways) {
        const context = await openVault({ entries: [entry("Atlas", undefined, { password: "synthetic-P4ss" }), entry("Banco")] });
        context.tiles()[0].click();
        context.el("reveal").click();
        assert.equal(showing(context, "synthetic-P4ss"), true, `revealed before ${name}`);
        leave(context);
        assert.equal(showing(context, "synthetic-P4ss"), false, `the password is gone after ${name}`);
        context.time.advance(60_000);
        assert.equal(showing(context, "synthetic-P4ss"), false, `and no timer brings it back after ${name}`);
    }
}

{
    // Revealing again after it hid starts the full count over, and a stale tick from before does not shorten it.
    const context = await openVault({ entries: [entry("Atlas", undefined, { password: "synthetic-P4ss" })] });
    context.tiles()[0].click();
    context.el("reveal").click();
    context.time.advance(5000);
    context.el("reveal").click();
    context.el("reveal").click();
    assert.equal(context.el("reveal-timer").text, `${REVEAL_SECONDS} s`, "a new reveal counts from the top");
    context.time.advance(2000);
    assert.equal(context.el("reveal-timer").text, `${REVEAL_SECONDS - 2} s`);
}

// Copying and opening

{
    const context = await openVault({ entries: [entry("Atlas", "atlas@example.test", { password: "synthetic-P4ss", url: "https://atlas.example.test/sign-in" })] });
    context.tiles()[0].click();
    context.el("copy-username").click();
    await flush();
    assert.deepEqual(context.clipboard.writes, ["atlas@example.test"]);
    assert.equal(context.el("feedback").text, "Utilizador copiada.");
    assert.equal(context.el("feedback").className, "pv-feedback is-positive");
    context.el("copy-password").click();
    await flush();
    assert.deepEqual(context.clipboard.writes, ["atlas@example.test", "synthetic-P4ss"], "copy uses the decrypted value, never the mask");
    context.time.advance(2500);
    assert.equal(context.el("feedback").text, "", "the notice goes away by itself");

    context.el("open-url").click();
    assert.deepEqual(context.opened, [["https://atlas.example.test/sign-in", "_blank", "noopener,noreferrer"]], "a site opens in a new tab and carries no referrer");
}

{
    const inert = await openVault({ entries: [entry("Inerte", "u", { url: "javascript:alert(1)" })] });
    inert.tiles()[0].click();
    assert.equal(inert.el("open-url").disabled, true, "a URL that is not http or https cannot be opened");
    inert.el("open-url").click();
    assert.deepEqual(inert.opened, [], "and is never handed to the browser");

    const refused = await openVault({ entries: [entry("Atlas")], clipboard: { async writeText() { throw new Error("denied"); } } });
    refused.tiles()[0].click();
    refused.el("copy-username").click();
    await flush();
    assert.equal(refused.el("feedback").text, "Não foi possível copiar.", "a refused clipboard fails cleanly");
    assert.equal(refused.el("feedback").className, "pv-feedback");

    const none = await openVault({ entries: [entry("Atlas")], clipboard: null });
    none.tiles()[0].click();
    none.el("copy-username").click();
    await flush();
    assert.equal(none.el("feedback").text, "Este browser não permite copiar.");
}

{
    // The guard app is present and reports success: the notice says so, and never before the copy itself
    // has already landed on the clipboard.
    const guarded = await openVault({
        entries: [entry("Atlas", "atlas@example.test", { password: "synthetic-P4ss" })],
        clipboardGuard: { calls: 0, async clearRecentClipboardHistory() { this.calls += 1; return true; } }
    });
    guarded.tiles()[0].click();
    guarded.el("copy-password").click();
    await flush();
    assert.deepEqual(guarded.clipboard.writes, ["synthetic-P4ss"]);
    assert.equal(guarded.clipboardGuard.calls, 1);
    assert.equal(guarded.el("feedback").text, "Password copiada e removida do histórico do Windows.");

    // Absent, refused, or too slow — none of it ever blocks or fails the copy the user already has;
    // it only falls back to the plain notice, silently.
    const absent = await openVault({
        entries: [entry("Atlas", "atlas@example.test", { password: "synthetic-P4ss" })],
        clipboardGuard: { async clearRecentClipboardHistory() { return false; } }
    });
    absent.tiles()[0].click();
    absent.el("copy-password").click();
    await flush();
    assert.equal(absent.el("feedback").text, "Password copiada.");

    const flaky = await openVault({
        entries: [entry("Atlas", "atlas@example.test", { password: "synthetic-P4ss" })],
        clipboardGuard: { async clearRecentClipboardHistory() { throw new Error("synthetic timeout"); } }
    });
    flaky.tiles()[0].click();
    await assert.doesNotReject(async () => {
        flaky.el("copy-password").click();
        await flush();
    }, "a clipboardGuard that throws must never surface as a copy failure");
    assert.equal(flaky.el("feedback").text, "Password copiada.");
}

// Searching, and moving with the keyboard

{
    const context = await openVault({
        entries: [
            entry("Atlas", "root@example.test", { tags: ["work"], password: "zzz-secret", notes: "zzz-notes" }),
            entry("Banco Atlas", "b@example.test"),
            entry("Correio", "atlas@example.test"),
            entry("Domínio", "d@example.test", { tags: ["atlas"] }),
            entry("Estúdio", "e@example.test", { category: "Casa", url: "https://atlas-web.test" })
        ]
    });
    const search = text => { context.el("search").value = text; context.el("search").input(); };

    search("atlas");
    assert.deepEqual(context.titles(), ["Atlas", "Banco Atlas", "Correio", "Domínio", "Estúdio"], "a title that starts with it, then one that contains it, then user, tag and URL matches");
    assert.equal(context.el("count").text, "5 de 5");
    assert.ok(context.tiles()[0].children[1].children[0].children.some(part => part.tagName === "MARK"), "the match is marked in the title");

    search("zzz");
    assert.equal(context.tiles().length, 0, "the password and the notes are never searched");
    assert.equal(context.el("list").children[0].children[0].textContent, "Sem resultados");
    assert.equal(context.el("count").text, "0 de 5");

    search("  CASA ");
    assert.deepEqual(context.titles(), ["Estúdio"], "the folder is searched, without regard to case or spaces");
    search("");
    assert.equal(context.tiles().length, 5, "clearing the search brings everything back");
    assert.equal(context.el("count").text, "5 passwords");

    // Searching closes whatever the drawer was showing: a result list and a stale detail must never disagree.
    context.tiles()[0].click();
    assert.equal(context.root.dataset.vaultDetail, "open");
    search("banco");
    assert.equal(context.root.dataset.vaultDetail, "closed");
    assert.equal(context.el("name").text, "");
}

{
    const context = await openVault({ entries: [entry("Atlas"), entry("Banco"), entry("Correio")] });

    assert.deepEqual(context.tiles().map(tile => tile.tabIndex), [0, -1, -1], "uma única opção entra na ordem Tab");

    // Ctrl K, Cmd K and "/" find the search box; "/" leaves a text field alone.
    let event = context.doc.emit("keydown", { key: "k", ctrlKey: true });
    assert.equal(event.prevented, true);
    assert.equal(context.doc.activeElement, context.el("search"));
    assert.equal(context.el("search").selected, true, "what was there is selected, ready to be typed over");
    context.doc.activeElement = null;
    context.doc.emit("keydown", { key: "K", metaKey: true });
    assert.equal(context.doc.activeElement, context.el("search"));
    context.doc.activeElement = null;
    context.doc.emit("keydown", { key: "/" });
    assert.equal(context.doc.activeElement, context.el("search"));
    event = context.doc.emit("keydown", { key: "/" });
    assert.equal(event.prevented, false, "while typing in the search box, a slash is a slash");
    // O editor de notas ao vivo é um contenteditable (não INPUT/TEXTAREA): a barra também lhe pertence.
    context.doc.activeElement = { tagName: "DIV", isContentEditable: true };
    event = context.doc.emit("keydown", { key: "/" });
    assert.equal(event.prevented, false, "num contenteditable a barra também é uma barra");
    context.doc.activeElement = null;

    // From the box: Down goes to the first tile, and Enter opens the best match.
    context.el("search").key("ArrowDown");
    assert.equal(context.doc.activeElement, context.tiles()[0]);
    context.el("list").key("ArrowDown");
    assert.equal(context.doc.activeElement, context.tiles()[1]);
    assert.deepEqual(context.tiles().map(tile => tile.tabIndex), [-1, 0, -1], "o foco móvel preserva uma única paragem Tab");
    context.el("search").value = "corr";
    context.el("search").input();
    context.el("search").key("Enter");
    assert.equal(context.el("name").text, "Correio", "Enter opens the first result");
    assert.equal(context.root.dataset.vaultDetail, "open");

    // Escape clears a search first, and then closes the drawer.
    context.el("search").key("Escape");
    assert.equal(context.el("search").value, "");
    assert.equal(context.tiles().length, 3);
    context.doc.activeElement = null;
    context.doc.emit("keydown", { key: "Escape" });
    assert.equal(context.root.dataset.vaultDetail, "closed", "Escape closes the drawer");

    // Arrows move between tiles, Home and End jump, and Up from the first goes back to the box.
    const list = context.el("list");
    context.tiles()[0].focus();
    list.key("ArrowRight");
    assert.equal(context.doc.activeElement, context.tiles()[1]);
    list.key("ArrowDown");
    assert.equal(context.doc.activeElement, context.tiles()[2]);
    list.key("ArrowDown");
    assert.equal(context.doc.activeElement, context.tiles()[2], "it stops at the end");
    list.key("Home");
    assert.equal(context.doc.activeElement, context.tiles()[0]);
    list.key("End");
    assert.equal(context.doc.activeElement, context.tiles()[2]);
    list.key("ArrowLeft");
    assert.equal(context.doc.activeElement, context.tiles()[1]);
    context.tiles()[0].focus();
    list.key("ArrowUp");
    assert.equal(context.doc.activeElement, context.el("search"), "Up from the first tile goes back to the search box");

    // Selecting keeps the focus on the tile rather than losing it to the redraw.
    context.tiles()[1].focus();
    const key = context.tiles()[1].getAttribute("data-key");
    context.tiles()[1].click();
    assert.equal(context.doc.activeElement.getAttribute("data-key"), key, "the redraw returns focus to the same tile");
}

// Favourites, folders and notes

{
    const context = await openVault({
        entries: [
            entry("Atlas", undefined, { category: "Trabalho", isFavorite: true }),
            entry("Banco", undefined, { category: "Casa" }),
            entry("Correio", undefined, { category: "trabalho", isFavorite: true }),
            entry("Solto", undefined, { category: null })
        ],
        notes: [note("Antiga", "conteúdo antigo", "Casa", 1_600_000_000_000), note("Recente", "conteúdo recente", "Trabalho", 1_700_000_000_000)]
    });

    context.nav("favorites").click();
    assert.equal(context.el("title").text, "Favoritos");
    assert.deepEqual(context.titles(), ["Atlas", "Correio"]);
    assert.equal(context.el("count").text, "2 favoritos");
    assert.equal(context.nav("favorites").getAttribute("aria-current"), "page");
    assert.equal(context.nav("entries").getAttribute("aria-current"), "false");

    context.nav("folders").click();
    assert.equal(context.el("title").text, "Pastas");
    assert.deepEqual(context.titles(), ["Casa", "Trabalho"], "a folder is a category, the same one whatever its case");
    assert.deepEqual(context.tiles().map(tile => tile.children[1].children[1].text), ["1 password · 1 nota", "2 passwords · 1 nota"], "notes share the folders of the entries");
    assert.equal(context.tiles()[0].getAttribute("data-kind"), "folder");
    assert.equal(context.el("folder-back").hidden, true);

    context.tiles()[1].click();
    assert.equal(context.el("title").text, "Trabalho", "opening a folder is titled with its name");
    assert.deepEqual(context.titles(), ["Atlas", "Correio", "Recente"], "entries first, then the folder's notes");
    assert.equal(context.el("folder-back").hidden, false, "and there is a way back");
    assert.equal(context.el("count").text, "2 passwords · 1 nota");
    context.tiles()[0].click();
    assert.equal(context.el("name").text, "Atlas", "an entry opens from inside a folder");
    context.el("folder-back").click();
    assert.equal(context.el("title").text, "Pastas");
    assert.equal(context.root.dataset.vaultDetail, "closed", "leaving the folder closes the drawer");
    assert.equal(context.el("folder-back").hidden, true);

    // A different place starts a fresh search, and closes the drawer.
    context.el("search").value = "x";
    context.el("search").input();
    context.nav("notes").click();
    assert.equal(context.el("search").value, "");
    assert.equal(context.el("title").text, "Notas");
    assert.equal(context.el("new-label").textContent, context.el("new").getAttribute("aria-label"), "o rótulo visível acompanha a ação contextual");
    assert.deepEqual(context.titles(), ["Recente", "Antiga"], "notes come newest first");
    assert.equal(context.el("count").text, "2 notas");
    assert.equal(context.el("search").placeholder, "Pesquisar notas");
    assert.equal(context.tiles()[0].getAttribute("data-kind"), "note");

    context.tiles()[0].click();
    await flush();
    assert.equal(context.root.dataset.vaultDetail, "open");
    assert.equal(context.el("note").hidden, false);
    assert.equal(context.el("entry").hidden, true);
    assert.equal(context.el("note-title").text, "Recente");
    assert.equal(context.el("note-content").text, "conteúdo recente", "a note's text is decrypted only when it is opened");
    assert.equal(context.el("note-category").text, "Trabalho");
    assert.equal(context.el("note-updated").text, new Date(1_700_000_000_000).toLocaleDateString("pt-PT"));
    context.el("drawer-close-note").click();
    assert.equal(context.el("note-content").text, "", "closing the note removes its text");
    assert.equal(context.root.dataset.vaultDetail, "closed");

    context.nav("entries").click();
    assert.equal(context.tiles().length, 4);
    assert.equal(context.el("note").hidden, true);
}

{
    // O nome mostrado de uma pasta com variantes de maiúsculas é determinístico:
    // a variante mais frequente entre entradas e notas; em empate, a primeira por ordem alfabética (código de
    // caracteres, sem depender do idioma) — nunca a do primeiro item que calhou ser lido.
    const nameOf = async (entries, notes = []) => {
        const context = await openVault({ entries, notes });
        context.nav("folders").click();
        assert.equal(context.tiles().length, 1, "as variantes são a mesma pasta");
        return context.titles()[0];
    };
    const inFolder = names => names.map((category, index) => entry(`Item ${index}`, undefined, { category }));

    assert.equal(await nameOf(inFolder(["trabalho", "Trabalho", "Trabalho"])), "Trabalho", "a variante mais frequente vence, mesmo vindo depois");
    assert.equal(await nameOf(inFolder(["Trabalho", "trabalho", "trabalho"])), "trabalho", "e vence a minúscula quando é a mais frequente");
    assert.equal(await nameOf(inFolder(["trabalho", "Trabalho"])), "Trabalho", "em empate, a primeira por ordem alfabética");
    assert.equal(await nameOf(inFolder(["Trabalho", "trabalho"])), "Trabalho", "o empate não depende da ordem de leitura");
    assert.equal(await nameOf(inFolder(["TRABALHO", "trabalho", "Trabalho"])), "TRABALHO", "empate a três: ordem de código de caracteres");
    assert.equal(
        await nameOf(inFolder(["trabalho"]), [note("A", "x", "Trabalho"), note("B", "x", "Trabalho")]),
        "Trabalho", "as notas também contam para a variante mais frequente");
}

// Renaming and deleting a folder: rewrites the category of every entry that was in it

{
    const context = await openVault({
        entries: [
            entry("Atlas", undefined, { category: "Trabalho" }),
            entry("Correio", undefined, { category: "trabalho" }),
            entry("Banco", undefined, { category: "Casa" })
        ],
        promptText: () => "Escritório"
    });
    context.nav("folders").click();
    assert.deepEqual(context.titles(), ["Casa", "Trabalho"]);
    assert.equal(context.el("folder-rename").hidden, true, "no folder open yet");
    assert.equal(context.el("folder-delete").hidden, true);

    context.tiles()[1].click();
    assert.equal(context.el("title").text, "Trabalho");
    assert.equal(context.el("folder-rename").hidden, false, "opening a folder reveals rename and delete");
    assert.equal(context.el("folder-delete").hidden, false);

    context.el("folder-rename").click();
    await flush();
    assert.equal(context.promptTextCalls.length, 1);
    assert.match(context.promptTextCalls[0], /Trabalho/, "the prompt names the folder being renamed");
    assert.equal(context.el("title").text, "Pastas", "renaming leaves the (now gone) folder");
    assert.equal(context.el("folder-notice").text, "Pronto: 2 passwords atualizadas.");
    assert.deepEqual(context.titles(), ["Casa", "Escritório"], "both entries moved to the new name, case included");

    context.tiles()[1].click();
    assert.equal(context.el("title").text, "Escritório");
    assert.deepEqual(context.titles(), ["Atlas", "Correio"]);
    const atlas = context.el("list").children.find(tile => tile.children[1].children[0].text === "Atlas");
    atlas.click();
    assert.equal(context.el("category").text, "Escritório", "the entry itself carries the new category");
}

{
    // Renaming to the same name, or cancelling the prompt, does nothing and asks no write at all.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        promptText: () => null
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("title").text, "Trabalho", "a cancelled prompt leaves the folder open");
    assert.equal(context.entriesClient.calls.filter(call => "expectedRevision" in call).length, 0, "and never writes");
}

{
    // Deleting a folder asks first, then clears the category on every entry that was in it; entries themselves
    // are never removed.
    const context = await openVault({
        entries: [
            entry("Atlas", undefined, { category: "Trabalho" }),
            entry("Banco", undefined, { category: "Casa" })
        ],
        confirmDiscard: () => true
    });
    context.nav("folders").click();
    context.tiles()[1].click();
    assert.equal(context.el("title").text, "Trabalho");

    context.el("folder-delete").click();
    await flush();
    assert.equal(context.confirmDiscardCalls.length, 1);
    assert.match(context.confirmDiscardCalls[0], /Apagar a pasta "Trabalho"/);
    assert.equal(context.el("title").text, "Pastas");
    assert.deepEqual(context.titles(), ["Casa"], "the folder is gone because nothing is in it any more");
    assert.equal(context.el("folder-notice").text, "Pronto: 1 password atualizada.");

    context.nav("entries").click();
    assert.deepEqual(context.titles(), ["Atlas", "Banco"], "the entry survives, just without a folder");
    const atlas = context.el("list").children.find(tile => tile.children[1].children[0].text === "Atlas");
    atlas.click();
    assert.equal(context.el("category").hidden, true, "no folder left to show");
}

{
    // Declining the confirmation leaves the folder and its entries untouched.
    const context = await openVault({ entries: [entry("Atlas", undefined, { category: "Trabalho" })], confirmDiscard: () => false });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("folder-delete").click();
    await flush();
    assert.equal(context.el("title").text, "Trabalho", "still inside the folder");
    assert.equal(context.entriesClient.calls.filter(call => "expectedRevision" in call).length, 0);
}

{
    // One entry conflicting mid-rename does not stop the others, and the notice says so; re-running the same
    // rename afterwards only touches what is still left, because a converged entry no longer matches.
    const context = await openVault({
        entries: [
            entry("Atlas", undefined, { category: "Trabalho" }),
            entry("Correio", undefined, { category: "Trabalho" })
        ],
        promptText: () => "Escritório",
        entryUpdateError: undefined
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    let failNext = true;
    const realUpdate = context.entriesClient.update.bind(context.entriesClient);
    context.entriesClient.update = async (...args) => {
        if (failNext) { failNext = false; throw new VaultRecordConflictError("synthetic conflict"); }
        return realUpdate(...args);
    };
    context.el("folder-rename").click();
    await flush();
    assert.match(context.el("folder-notice").text, /1 atualizada, 1 não foi possível/, "one failed, one did not");

    // The one that failed is still "Trabalho": running the rename again on it (from the still-existing folder)
    // finishes the job.
    assert.deepEqual(context.titles(), ["Escritório", "Trabalho"]);
    context.promptTextCalls.length = 0;
    context.tiles()[1].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 1 password atualizada.");
    assert.deepEqual(context.titles(), ["Escritório"]);
}

{
    // If something else changed an entry's folder before the rename reaches it, the freshest read decides,
    // not the copy already sitting in memory: the entry is left alone rather than overwritten.
    const movedEnvelope = Uint8Array.of(9, 9);
    const updateCalls = [];
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        promptText: () => "Escritório",
        decryptEntry: envelope => ({
            id: guid(1), name: "Atlas", username: "atlas@example.test", password: "synthetic-password-of-atlas",
            url: "https://atlas.example.test", notes: "Atlas notes",
            category: (envelope[0] === 9 && envelope[1] === 9) ? "Casa" : "Trabalho", tags: [], isFavorite: false
        }),
        entriesClient: {
            calls: [],
            async list() { return [{ id: guid(1), recordId: guidToIdentifier(guid(1)), revision: 1n, envelope: movedEnvelope }]; },
            async update(...args) { updateCalls.push(args); return { id: guid(1), revision: "2" }; },
            async remove() {}
        }
    });
    context.nav("folders").click();
    assert.deepEqual(context.titles(), ["Trabalho"], "the in-memory copy still shows the old folder");
    context.tiles()[0].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(updateCalls.length, 0, "nothing is written once the fresh read no longer matches");
    assert.equal(context.el("folder-notice").text, "Pronto: 0 passwords atualizadas.");
}

// Folders hold notes as well as entries (plan, phase 2): listing, opening, renaming and deleting

{
    // A folder that exists only through a note is listed; opening a mixed folder shows entries then notes, and a
    // note opens from inside it.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Diário", "texto do diário", "Pessoal", 1_600_000_000_000), note("Reunião", "texto da reunião", "Trabalho", 1_700_000_000_000)]
    });
    context.nav("folders").click();
    assert.deepEqual(context.titles(), ["Pessoal", "Trabalho"]);
    assert.deepEqual(context.tiles().map(tile => tile.children[1].children[1].text), ["1 nota", "1 password · 1 nota"]);
    context.tiles()[1].click();
    assert.deepEqual(context.tiles().map(tile => tile.getAttribute("data-kind")), ["entry", "note"]);
    assert.equal(context.el("count").text, "1 password · 1 nota");
    context.tiles()[1].click();
    await flush();
    assert.equal(context.el("note").hidden, false, "a note opens from inside its folder");
    assert.equal(context.el("note-title").text, "Reunião");
    context.el("folder-back").click();
    context.tiles()[0].click();
    assert.deepEqual(context.titles(), ["Diário"]);
    assert.equal(context.el("count").text, "1 nota");
}

{
    // Searching inside a folder looks at both kinds.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto", "Trabalho"), note("Outra", "texto", "Trabalho")]
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("search").value = "reuni";
    context.el("search").input();
    assert.deepEqual(context.titles(), ["Reunião"]);
    assert.equal(context.el("count").text, "1 de 3");
}

{
    // Renaming rewrites entries and notes, each with its freshly read revision; the notice counts items.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto da reunião", "Trabalho", 1_700_000_000_000)],
        promptText: () => "Escritório"
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 2 itens atualizados.");
    assert.deepEqual(context.titles(), ["Escritório"]);
    assert.deepEqual(context.tiles().map(tile => tile.children[1].children[1].text), ["1 password · 1 nota"]);
    const writes = context.notesClient.calls.filter(call => "expectedRevision" in call);
    assert.equal(writes.length, 1, "the note is written once");
    assert.equal(writes[0].expectedRevision, 1n, "with the revision read just before");
    assert.equal(writes[0].envelope.plain.category, "Escritório");
    assert.equal(writes[0].envelope.plain.content, "texto da reunião", "its text is carried over untouched");
    assert.equal(writes[0].envelope.plain.updatedUtc, 1_700_000_000_000, "renaming a folder is not an edit of the note");
    context.nav("notes").click();
    context.tiles()[0].click();
    await flush();
    assert.equal(context.el("note-category").text, "Escritório");
}

{
    // A folder with notes only can be renamed too.
    const context = await openVault({ notes: [note("Diário", "texto", "Pessoal")], promptText: () => "Privado" });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 1 item atualizado.");
    assert.deepEqual(context.titles(), ["Privado"]);
}

{
    // Deleting a folder clears the category of its entries and notes; nothing is removed.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto", "Trabalho")],
        confirmDiscard: () => true
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el("folder-delete").click();
    await flush();
    assert.match(context.confirmDiscardCalls[0], /passwords e notas ficam sem pasta/);
    assert.equal(context.el("folder-notice").text, "Pronto: 2 itens atualizados.");
    assert.equal(context.notesClient.calls.filter(call => "envelope" in call && "expectedRevision" in call && call.envelope.plain.category === null).length, 1);
    assert.equal(context.notesClient.calls.some(call => call.op === undefined && !("expectedRevision" in call) && !("envelope" in call)), false, "no note is removed");
    context.nav("notes").click();
    assert.deepEqual(context.titles(), ["Reunião"], "the note survives, just without a folder");
    context.nav("folders").click();
    assert.equal(context.tiles().length, 0);
}

{
    // Mil itens numa pasta não podem custar mil listagens: cada tipo é listado
    // uma só vez por operação, e cada escrita continua condicionada pela revisão lida nessa listagem.
    const listsOf = client => client.calls.filter(call => call.op === "list").length;
    const context = await openVault({
        entries: [
            entry("Atlas", undefined, { category: "Trabalho" }), entry("Correio", undefined, { category: "Trabalho" }),
            entry("Agenda", undefined, { category: "Trabalho" }), entry("Banco", undefined, { category: "Casa" })
        ],
        notes: [note("Reunião", "texto da reunião", "Trabalho", 1_700_000_000_000), note("Plano", "texto do plano", "Trabalho", 1_650_000_000_000)],
        promptText: () => "Escritório"
    });
    context.nav("folders").click();
    context.tiles()[1].click();
    const entryLists = listsOf(context.entriesClient), noteLists = listsOf(context.notesClient);
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 5 itens atualizados.");
    assert.equal(listsOf(context.entriesClient) - entryLists, 1, "as entradas são listadas uma só vez por renomeação");
    assert.equal(listsOf(context.notesClient) - noteLists, 1, "as notas são listadas uma só vez por renomeação");
    const entryWrites = context.entriesClient.calls.filter(call => "expectedRevision" in call);
    const noteWrites = context.notesClient.calls.filter(call => "expectedRevision" in call);
    assert.equal(entryWrites.length, 3);
    assert.equal(noteWrites.length, 2);
    assert.ok([...entryWrites, ...noteWrites].every(call => call.expectedRevision === 1n), "cada escrita usa a revisão da listagem como condição");
    assert.deepEqual(noteWrites.map(call => call.envelope.plain.updatedUtc).sort(), [1_650_000_000_000, 1_700_000_000_000], "mover de pasta não é editar a nota");
}

{
    // O mesmo ao apagar a pasta; uma pasta só com notas nem sequer lista as entradas.
    const listsOf = client => client.calls.filter(call => call.op === "list").length;
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" }), entry("Correio", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto", "Trabalho"), note("Plano", "texto", "Trabalho"), note("Diário", "texto", "Pessoal")],
        confirmDiscard: () => true
    });
    context.nav("folders").click();
    context.tiles()[1].click();
    const entryLists = listsOf(context.entriesClient), noteLists = listsOf(context.notesClient);
    context.el("folder-delete").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 4 itens atualizados.");
    assert.equal(listsOf(context.entriesClient) - entryLists, 1, "as entradas são listadas uma só vez por remoção de pasta");
    assert.equal(listsOf(context.notesClient) - noteLists, 1, "as notas são listadas uma só vez por remoção de pasta");

    context.nav("folders").click();
    context.tiles()[0].click();
    const entryListsAfter = listsOf(context.entriesClient);
    context.el("folder-delete").click();
    await flush();
    assert.equal(listsOf(context.entriesClient), entryListsAfter, "uma pasta só com notas não lista as entradas");
}

{
    // A listagem reutilizada não enfraquece o CAS: se o registo mudar entre a listagem e a escrita, é um conflito
    // contado como falha (e a repetição converge), nunca uma sobrescrita silenciosa.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" }), entry("Correio", undefined, { category: "Trabalho" })],
        promptText: () => "Escritório"
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    let changed = false;
    const realUpdate = context.entriesClient.update.bind(context.entriesClient);
    context.entriesClient.update = async (vaultId, recordId, expectedRevision, envelope) => {
        if (!changed) { changed = true; context.entriesClient.externalChange(identifierToGuid(recordId)); }
        return realUpdate(vaultId, recordId, expectedRevision, envelope);
    };
    context.el("folder-rename").click();
    await flush();
    assert.match(context.el("folder-notice").text, /1 atualizada, 1 não foi possível/);
}

{
    // A note that conflicts mid-rename does not stop the entry; the notice says so and re-running converges.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto", "Trabalho")],
        promptText: () => "Escritório"
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    let failNext = true;
    const realUpdate = context.notesClient.update.bind(context.notesClient);
    context.notesClient.update = async (...args) => {
        if (failNext) { failNext = false; throw new VaultRecordConflictError("synthetic conflict"); }
        return realUpdate(...args);
    };
    context.el("folder-rename").click();
    await flush();
    assert.match(context.el("folder-notice").text, /1 atualizado, 1 não foi possível/);
    assert.deepEqual(context.titles(), ["Escritório", "Trabalho"]);
    context.tiles()[1].click();
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.el("folder-notice").text, "Pronto: 1 item atualizado.");
    assert.deepEqual(context.titles(), ["Escritório"]);
}

{
    // A note whose fresh read no longer matches the folder is left alone, like an entry.
    const context = await openVault({
        notes: [note("Reunião", "texto", "Trabalho")],
        promptText: () => "Escritório",
        decryptNote: (open, envelope) => envelope[0] === 9
            ? { title: "Reunião", category: "Casa", content: "texto", updatedUtc: 1_700_000_000_000 }
            : open()
    });
    const [record] = await context.notesClient.list();
    context.nav("folders").click();
    context.tiles()[0].click();
    context.notesClient.externalChange(record.id, Uint8Array.of(9, 9));
    context.el("folder-rename").click();
    await flush();
    assert.equal(context.notesClient.calls.filter(call => "expectedRevision" in call).length, 0);
    assert.equal(context.el("folder-notice").text, "Pronto: 0 itens atualizados.");
}

for (const action of ["rename", "delete"]) {
    // Independent review (2026-11-10): renaming or deleting a folder while one of its notes is open in the drawer must
    // close the drawer (the note summary is replaced) and clear the search typed inside the folder.
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        notes: [note("Reunião", "texto da reunião", "Trabalho")],
        promptText: () => "Escritório",
        confirmDiscard: () => true
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.tiles()[1].click();
    await flush();
    assert.equal(context.el("note").hidden, false, `${action}: the note is open before the change`);
    context.el("search").value = "reuni";
    context.el("search").input();

    context.el(action === "rename" ? "folder-rename" : "folder-delete").click();
    await flush();

    assert.equal(context.root.dataset.vaultDetail, "closed", `${action}: the stale drawer is closed`);
    assert.equal(context.el("note").hidden, true, `${action}: the old note is no longer shown`);
    assert.equal(context.el("search").value, "", `${action}: the folder search does not survive`);
    assert.equal(context.el("title").text, "Pastas");
}

{
    // A note that is still being decrypted when the vault locks never lands on the page.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    let slow = false;
    const context = await openVault({ notes: [note("Nota", "conteúdo secreto")], decryptNote: async open => { const value = open(); if (slow) await gate; return value; } });
    slow = true;
    context.nav("notes").click();
    context.tiles()[0].click();
    context.coordinator.lock();
    release();
    await flush();
    assert.equal(showing(context, "conteúdo secreto"), false, "a late decryption is thrown away");
    assert.equal(context.root.dataset.vaultDetail, "closed");
}

{
    // A slow decryption of one note must not overwrite a note chosen after it.
    let releaseFirst;
    const first = new Promise(resolve => { releaseFirst = resolve; });
    let calls = 0;
    const context = await openVault({
        notes: [note("Primeira", "texto da primeira", "Casa", 1_700_000_000_000), note("Segunda", "texto da segunda", "Casa", 1_600_000_000_000)],
        decryptNote: async open => { const value = open(); calls += 1; if (calls === 3 && !value.settled) await first; return value; }
    });
    calls = 2;
    context.nav("notes").click();
    context.tiles()[0].click();
    context.tiles()[1].click();
    await flush();
    assert.equal(context.el("note-title").text, "Segunda", "the note chosen last is the one shown");
    releaseFirst();
    await flush();
    assert.equal(context.el("note-title").text, "Segunda", "a slower earlier decryption does not replace it");
    assert.equal(context.el("note-content").text, "texto da segunda");
    assert.equal(showing(context, "texto da primeira"), false, "and the first note's text never reached the page");
}

{
    // A decryption that outlives a lock and a fresh unlock belongs to a vault that has closed: it is dropped even
    // though the page is unlocked and on the notes again by the time it arrives.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    let slow = false;
    const context = await openVault({ notes: [note("Nota", "conteúdo do cofre antigo")], decryptNote: async open => { const value = open(); if (slow) { slow = false; await gate; } return value; } });
    slow = true;
    context.nav("notes").click();
    context.tiles()[0].click();
    context.coordinator.lock();
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    await flush();
    context.nav("notes").click();
    release();
    await flush();
    assert.equal(context.root.dataset.vaultDetail, "closed", "nothing from the closed vault opens in the new one");
    assert.equal(showing(context, "conteúdo do cofre antigo"), false);
}

// Locking takes everything out

{
    const context = await openVault({ entries: [entry("Atlas", undefined, { tags: ["cloud"], password: "synthetic-P4ss", isFavorite: true })], notes: [note("Nota", "texto")], updatedUtc: Date.UTC(2026, 8, 23, 12) });
    context.tiles()[0].click();
    context.el("reveal").click();
    context.el("copy-username").click();
    await flush();

    context.coordinator.lock();
    assert.equal(context.coordinator.isUnlocked, false);
    assert.equal(context.session.locks >= 1, true, "the session's keys are dropped");
    assert.equal(context.el("content").hidden, true);
    assert.equal(context.el("locked").hidden, false, "the master password is asked for again");
    assert.equal(context.el("list").children.length, 0, "no tile survives");
    for (const field of PLAINTEXT_FIELDS) assert.equal(context.el(field).text, "", `${field} is empty after a lock`);
    assert.equal(context.el("tags").children.length, 0);
    assert.equal(context.el("copy-notice").text, "");
    assert.equal(context.el("search").value, "");
    assert.equal(context.el("title").text, "Passwords");
    assert.equal(context.root.dataset.vaultDetail, "closed");
    assert.equal(context.el("password").value, "");
    assert.equal(maskedOrEmpty(context), true);
    assert.equal(showing(context, "synthetic-P4ss") || showing(context, "Atlas"), false, "nothing decrypted is left anywhere in the document");

    // Unlocking again starts from the top: the first view, nothing selected, nothing revealed.
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    await flush();
    assert.equal(context.coordinator.isUnlocked, true);
    assert.equal(context.el("title").text, "Passwords");
    assert.equal(context.root.dataset.vaultDetail, "closed");
    assert.equal(maskedOrEmpty(context), true);
}

{
    // Locking while the master password is still being stretched wins: the late result is not shown.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const late = { version: 2, header: { vaultId: VAULT_IDENTIFIER }, updatedUtc: null, entries: [], notes: [] };
    const context = vault({ fetchSnapshot: async () => { await gate; return late; } });
    await context.coordinator.ready;
    context.el("password").value = "synthetic-master-password";
    const unlocking = context.coordinator.unlock();
    await flush();
    assert.equal(context.el("password").value, "", "the password leaves the field as soon as the button is pressed");
    context.coordinator.lock();
    release();
    await unlocking;
    await flush();
    assert.equal(context.coordinator.isUnlocked, false, "a lock that came in first is not undone by a slow unlock");
    assert.equal(context.el("content").hidden, true);
}

{
    // A decryption that fails leaves the vault locked, with a message that says so and nothing else.
    const context = vault({ entries: [entry("Atlas")], decryptEntry: () => { throw new Error("synthetic decryption failure"); } });
    await unlockIt(context);
    assert.equal(context.coordinator.isUnlocked, false);
    assert.equal(context.el("status").text, "Não foi possível desbloquear o cofre.", "one generic message, never the reason");
    assert.equal(context.el("locked").hidden, false);
    assert.equal(context.el("unlock").disabled, true, "the button waits for a new password");
}

{
    // An account session that ended is not a vault error: back to the sign-in, with the reason.
    const context = vault({ fetchSnapshot: async () => { throw new EncryptedReplicaSessionError(); } });
    await context.coordinator.ready;
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    assert.equal(context.coordinator.isUnlocked, false);
    assert.equal(context.coordinator.accountState, "signed-out");
    assert.match(context.el("signin-status").text, /sessão da conta terminou/i);
    assert.equal(context.el("signin").hidden, false);
    assert.equal(context.el("content").hidden, true);
    assert.equal(context.el("locked").hidden, true);

    // Any other failure keeps the account session: the copy is unavailable, not the account.
    const unavailable = vault({ fetchSnapshot: async () => { throw new BrowserEncryptedReplicaError(); } });
    await unavailable.coordinator.ready;
    unavailable.el("password").value = "synthetic-master-password";
    await unavailable.coordinator.unlock();
    assert.equal(unavailable.coordinator.accountState, "signed-in");
    assert.match(unavailable.el("status").text, /Não foi possível desbloquear/);
}

{
    // Nothing is left to time out when the vault is closed: the idle lock and the reveal count are both cleared.
    const context = await openVault({ entries: [entry("Atlas", undefined, { password: "synthetic-P4ss" })] });
    context.tiles()[0].click();
    context.el("reveal").click();
    context.coordinator.lock();
    assert.equal(context.time.pending(), 0, "no timer is left running after a lock");
}

// The idle lock and the page going away
// Invariante de segurança: qualquer bloqueio emite o evento que volta a ocultar passwords reveladas (ui/password-visibility.js).
for (const [how, lock] of [
    ["botão Bloquear", context => context.el("lock").click()],
    ["bloqueio da sessão criptográfica", context => context.session.lock()],
    ["ausência prolongada", context => {
        context.doc.visibilityState = "hidden"; context.doc.emit("visibilitychange");
        context.time.advance(61_000);
        context.doc.visibilityState = "visible"; context.doc.emit("visibilitychange");
    }]
]) {
    const context = await openVault({ entries: [entry("Atlas")], confirmDiscard: () => true });
    const before = context.root.lockEvents.length; // o arranque também passa por locked() uma vez
    lock(context);
    assert.equal(context.coordinator.isUnlocked, false, `${how} bloqueia`);
    assert.ok(context.root.lockEvents.length > before && context.root.lockEvents.at(-1) === "pocketvault:lock", `${how} emite pocketvault:lock`);
}


{
    const context = await openVault({ entries: [entry("Atlas")] });
    context.session.lock();
    assert.equal(context.coordinator.isUnlocked, false, "a crypto-session lock closes the page state too");
    assert.equal(context.el("content").hidden, true, "decrypted content is removed from the visible page");
    assert.equal(context.tiles().length, 0, "decrypted entry tiles are cleared immediately");
}

{
    const context = await openVault({ entries: [entry("Atlas")] });
    context.doc.visibilityState = "hidden";
    context.doc.emit("visibilitychange");
    context.time.advance(30_000);
    context.doc.visibilityState = "visible";
    context.doc.emit("visibilitychange");
    assert.equal(context.coordinator.isUnlocked, true, "a short trip to paste a password does not lock it");

    context.doc.visibilityState = "hidden";
    context.doc.emit("visibilitychange");
    context.time.advance(61_000);
    context.doc.visibilityState = "visible";
    context.doc.emit("visibilitychange");
    assert.equal(context.coordinator.isUnlocked, false, "a longer absence locks it");
    assert.match(context.el("status").text, /bloqueado por inatividade/i, "and says why");
    assert.equal(context.tiles().length, 0);
}

// Session state and the vault lock

{
    let finishCheck;
    const pending = new Promise(resolve => { finishCheck = resolve; });
    const acct = account({ signed: false });
    acct.readVaultSession = () => pending;
    const context = vault({ account: acct, pathname: "/entrar", canNavigate: true });
    context.el("account-email").value = "utilizador@example.test";
    context.el("login-email").emit("submit");
    finishCheck({ authenticated: false, requiresUpgrade: false });
    await context.coordinator.ready;
    await flush();
    assert.equal(context.root.dataset.vaultSigninStep, "login-password", "o pedido de entrada aguarda a verificação da sessão");
}

{
    let finishCheck;
    const pending = new Promise(resolve => { finishCheck = resolve; });
    const acct = account({ signed: false });
    acct.readVaultSession = () => pending;
    const context = vault({ account: acct, pathname: "/criar-conta", canNavigate: true });
    context.el("register-email").value = "utilizador@example.test";
    context.el("register-password").value = "password-sintetica";
    context.el("register-bootstrap-code").value = "A".repeat(43);
    context.el("register-credentials").emit("submit");
    finishCheck({ authenticated: false, requiresUpgrade: false });
    await context.coordinator.ready;
    await flush();
    assert.ok(acct.calls.some(call => call.startsWith("register:")), "o registo aguarda a verificação da sessão");
}

{
    const returnPath = "/connect/desktop/authorize?client_id=pocketvault-desktop-public";
    const context = vault({ pathname: "/login", search: `?returnUrl=${encodeURIComponent(returnPath)}`, supportsReplace: true });
    await context.coordinator.ready;
    assert.equal(context.doc.defaultView.location.replacedPath, returnPath,
        "a signed-in Web session returns only to the Desktop authorization endpoint");
}

for (const returnUrl of ["https://attacker.example.test/connect/desktop/authorize", "/account", "//attacker.example.test/connect/desktop/authorize"]) {
    const context = vault({ pathname: "/login", search: `?returnUrl=${encodeURIComponent(returnUrl)}`, supportsReplace: true });
    await context.coordinator.ready;
    assert.equal(context.doc.defaultView.location.replacedPath, "/vault",
        "external and unrelated return URLs cannot redirect the login flow");
}

{
    const context = vault({ account: account({ signed: false }), entries: [entry("Atlas")] });
    await context.coordinator.ready;
    assert.equal(context.coordinator.accountState, "signed-out");
    assert.equal(context.el("signin").hidden, false, "without a session the sign-in is showing");
    assert.equal(context.el("locked").hidden, true, "the master-password pane stays hidden while signed out");

    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    assert.equal(context.coordinator.isUnlocked, false, "unlocking without a session is refused outright");
    assert.equal(context.session.unlocks, 0, "the vault session never receives the password");
}

{
    const context = vault({ account: account({ signed: true, emailProofRequired: true }), pathname: "/login" });
    context.doc.defaultView.location.replace = function (path) { this.pathname = path; };
    await context.coordinator.ready;
    assert.equal(context.doc.defaultView.location.pathname, "/account/recovery");
}

{
    const client = account({ signed: false, emailProofRequired: true });
    const context = vault({ account: client, pathname: "/login" });
    context.doc.defaultView.location.replace = function (path) { this.pathname = path; };
    await context.coordinator.ready;
    context.el("account-email").value = "legacy@example.test";
    context.el("account-password").value = "Synthetic account password 123!";
    context.el("login-password").emit("submit");
    await flush();
    context.el("code").value = "123456";
    await context.coordinator.signInWithCode();
    assert.equal(context.doc.defaultView.location.pathname, "/account/recovery");
}

{
    const client = account({ signed: false });
    const context = vault({ account: client });
    await context.coordinator.ready;
    context.el("account-email").value = "owner@example.test";
    context.el("account-password").value = "Synthetic account password 123!";
    context.el("login-password").emit("submit");
    await flush();
    context.el("recovery-toggle").click();
    context.el("recovery-code").value = "R".repeat(43);

    await context.coordinator.signInWithCode();

    assert.equal(client.calls.some(call => call.startsWith("recovery:")), true,
        "the recovery code authenticates the account");
    assert.equal(context.coordinator.accountState, "signed-in");
    assert.equal(context.session.unlocks, 0, "account recovery never supplies a master password to vault unlock");
    assert.equal(context.coordinator.isUnlocked, false);
}

{
    const context = vault({ account: account({ readFails: true }) });
    await context.coordinator.ready;
    assert.equal(context.coordinator.accountState, "signed-out", "an unknown session is treated as signed out");
    assert.match(context.el("signin-status").text, /Não foi possível verificar a sessão/);
}

{
    // Rotas de entrada: /criar-conta abre no registo; /entrar e o nome antigo /login abrem no início de sessão.
    for (const [pathname, step] of [["/criar-conta", "register-credentials"], ["/entrar", "login"], ["/login", "login"]]) {
        const context = vault({ account: account({ signed: false }), pathname, canNavigate: true });
        await context.coordinator.ready;
        assert.deepEqual(context.navigations, [], `${pathname} já é uma rota de entrada: não se reencaminha`);
        assert.equal(context.root.dataset.vaultSigninStep, step, `${pathname} começa em ${step}`);
        assert.equal(context.el("signin").hidden, false, `${pathname} mostra a entrada`);
        assert.equal(context.el("locked").hidden, true, `${pathname} não mostra o desbloqueio`);
    }
}

{
    // Sem sessão, /vault leva a /entrar (e não ao nome antigo).
    const context = vault({ account: account({ signed: false }), pathname: "/vault", canNavigate: true });
    await context.coordinator.ready;
    assert.deepEqual(context.navigations, ["/entrar"]);
}

{
    // Entre o início de sessão e o registo o documento é o mesmo: só o URL muda, sem recarregar (a password principal do
    // registo só existe em memória). Voltar atrás deixa o registo sem rasto.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar", canNavigate: true });
    await context.coordinator.ready;
    const where = () => context.doc.defaultView.location.pathname;
    context.el("show-register").click();
    assert.equal(where(), "/criar-conta");
    assert.equal(context.root.dataset.vaultSigninStep, "register-credentials");
    context.el("show-login").click();
    assert.equal(where(), "/entrar");
    assert.equal(context.root.dataset.vaultSigninStep, "login");
    assert.deepEqual(context.navigations, [], "nenhuma destas passagens recarrega a página");
}

{
    // Com a sessão aberta, desbloquear numa rota de entrada deixa o URL em /vault.
    for (const pathname of ["/entrar", "/criar-conta", "/login"]) {
        const context = vault({ entries: [entry("Atlas")], pathname });
        await unlockIt(context);
        assert.equal(context.coordinator.isUnlocked, true);
        assert.equal(context.doc.defaultView.location.pathname, "/vault", `${pathname} passa a /vault ao desbloquear`);
    }
}

{
    // Conta antiga: já não há formulários de atualização; fica um ecrã mínimo com «Terminar sessão».
    const context = vault({ account: account({ signed: true, requiresUpgrade: true }), pathname: "/entrar" });
    await context.coordinator.ready;
    assert.equal(context.coordinator.accountState, "needs-upgrade");
    assert.equal(context.el("upgrade-blocked").hidden, false, "o ecrã mínimo aparece");
    assert.equal(context.el("signin").hidden, true, "sem formulários de entrada");
    assert.equal(context.el("locked").hidden, true, "sem desbloqueio");
    context.el("upgrade-signout").click();
    await flush();
    assert.ok(context.account.calls.includes("signOut"), "terminar sessão chama o servidor");
    assert.equal(context.coordinator.accountState, "signed-out");
    assert.equal(context.el("upgrade-blocked").hidden, true);
}

// Entrar em três passos e criar conta em três passos mais a passkey

{
    // Email, password da conta e código: um assunto por ecrã, com título próprio e o foco no título quando o passo muda.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    assert.equal(stepOf(context), "login");
    assert.equal(context.el("login-method").hidden, false);
    assert.equal(context.el("login-password").hidden, true);
    assert.equal(context.el("login-totp").hidden, true);
    assert.equal(context.el("signin-title").text, "Entrar no PocketVault");

    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    assert.equal(stepOf(context), "login-password");
    assert.equal(context.el("login-method").hidden, true);
    assert.equal(context.el("login-password").hidden, false);
    assert.equal(context.el("account-email-echo").text, "synthetic@example.test", "o email fica à vista no passo da password");
    assert.equal(context.el("signin-title").text, "Password da conta");
    assert.equal(context.doc.activeElement, context.el("signin-title"), "o foco vai para o título do novo passo");

    context.el("account-password").value = "synthetic-account-password";
    context.el("login-password").emit("submit");
    await flush();
    assert.deepEqual(context.account.calls.filter(call => call.startsWith("password:")), ["password:synthetic@example.test:synthetic-account-password"]);
    assert.equal(context.el("account-password").value, "", "a password da conta sai do campo logo que é enviada");
    assert.equal(stepOf(context), "login-totp");
    assert.equal(context.el("signin-title").text, "Confirma com o Authenticator");

    context.el("code").value = "123456";
    context.el("login-totp").emit("submit");
    await flush();
    assert.ok(context.account.calls.includes("totp:00000000-0000-0000-0000-000000000002:123456"));
    assert.equal(context.coordinator.accountState, "signed-in");
    assert.equal(pathOf(context), "/vault", "depois de entrar o URL passa a /vault");
    assert.equal(context.el("code").value, "");
}

{
    // Corrida pós-entrada (validação visual de 2026-11-25): a conta existe mas o cofre ainda não. Depois do código do
    // Authenticator a página tem de perguntar ao servidor, como no carregamento, em vez de oferecer «Desbloquear cofre»
    // (que nunca poderia funcionar) até um recarregamento.
    const context = vault({ account: account({ signed: false, canInitialize: true }), pathname: "/entrar" });
    await context.coordinator.ready;
    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    context.el("account-password").value = "synthetic-account-password";
    context.el("login-password").emit("submit");
    await flush();
    context.el("code").value = "123456";
    context.el("login-totp").emit("submit");
    await flush(); await flush();
    assert.equal(context.coordinator.accountState, "signed-in");
    assert.equal(context.el("locked").hidden, true, "sem cofre, o desbloqueio não é oferecido depois de entrar");
    assert.equal(context.el("local-create").hidden, false, "depois de entrar, oferece-se terminar a criação do cofre");
    assert.equal(context.el("local-create-title").text, "Termina a criação do cofre");
    assert.equal(context.doc.activeElement, context.el("local-create-password"), "o foco vai para o primeiro campo");
}

{
    // Com cofre já criado, entrar continua a abrir o desbloqueio.
    const context = vault({ account: account({ signed: false, canInitialize: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    context.el("account-password").value = "synthetic-account-password";
    context.el("login-password").emit("submit");
    await flush();
    context.el("code").value = "123456";
    context.el("login-totp").emit("submit");
    await flush(); await flush();
    assert.equal(context.el("locked").hidden, false);
    assert.equal(context.el("local-create").hidden, true);
}

{
    // «Voltar» no código regressa à password; «Alterar» regressa ao email e esquece-o.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    await loginUntilCode(context);
    assert.equal(stepOf(context), "login-totp");
    context.el("login-back").click();
    assert.equal(stepOf(context), "login-password");
    context.el("login-change-email").click();
    assert.equal(stepOf(context), "login");
    assert.equal(context.el("account-email-echo").text, "", "o email anterior deixa de estar à vista");
}

{
    // Erro de password: anunciado em role="alert", ligado ao campo, e some assim que o utilizador escreve.
    const context = vault({ account: account({ signed: false, passwordError: new Error("synthetic") }), pathname: "/entrar" });
    await context.coordinator.ready;
    await loginUntilCode(context);
    assert.equal(stepOf(context), "login-password", "uma password recusada não avança");
    assert.equal(context.el("signin-error").hidden, false);
    assert.match(context.el("signin-error").text, /Não foi possível entrar/);
    assert.equal(context.el("account-password").getAttribute("aria-invalid"), "true");
    assert.equal(context.el("account-password").getAttribute("aria-describedby"), ERROR_ID);
    assert.equal(context.doc.activeElement, context.el("account-password"), "o foco volta ao campo com erro");
    context.el("account-password").value = "x";
    context.el("account-password").input();
    assert.equal(context.el("signin-error").hidden, true, "escrever limpa o erro");
    assert.equal(context.el("account-password").getAttribute("aria-invalid"), null);
    assert.equal(context.el("account-password").getAttribute("aria-describedby"), null);
}

{
    // Código recusado: erro no campo do código, sem sair do passo.
    const context = vault({ account: account({ signed: false, codeError: new Error("synthetic") }), pathname: "/entrar" });
    await context.coordinator.ready;
    await loginUntilCode(context);
    context.el("code").value = "000000";
    context.el("login-totp").emit("submit");
    await flush();
    assert.equal(stepOf(context), "login-totp");
    assert.match(context.el("signin-error").text, /O código não foi aceite/);
    assert.equal(context.el("code").getAttribute("aria-describedby"), ERROR_ID);
    assert.equal(context.coordinator.accountState, "signed-out");
}

{
    // Criar conta: a password principal só é pedida depois do Authenticator, e só aí se compara com a da conta.
    const context = vault({ account: account({ signed: false }), entries: [entry("Atlas")], pathname: "/criar-conta" });
    await context.coordinator.ready;
    assert.equal(stepOf(context), "register-credentials");
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "synthetic-account-password";
    context.el("register-bootstrap-code").value = "synthetic-bootstrap-code";
    context.el("register-credentials").emit("submit");
    await flush();
    assert.ok(context.account.calls.includes("register:synthetic@example.test:synthetic-bootstrap-code"));
    assert.equal(stepOf(context), "register-totp");
    assert.equal(context.el("register-password").value, "");
    assert.equal(context.el("signin-title").text, "Liga o Authenticator");

    context.el("enroll-code").value = "123456";
    context.el("register-totp").emit("submit");
    await flush();
    assert.equal(stepOf(context), "register-master", "depois do Authenticator vem a password principal");
    assert.equal(context.coordinator.accountState, "passkey-setup");
    assert.equal(context.el("register-master").hidden, false);
    assert.equal(context.el("signin-title").text, "Define a password principal");

    // Igual à password da conta: recusada no campo, sem avançar.
    context.el("register-master-password").value = "synthetic-account-password";
    context.el("register-master-password-confirm").value = "synthetic-account-password";
    context.el("register-master").emit("submit");
    assert.equal(stepOf(context), "register-master");
    assert.match(context.el("signin-error").text, /têm de ser diferentes/);
    assert.equal(context.el("register-master-password").getAttribute("aria-describedby"), ERROR_ID);
    assert.equal(context.el("register-master-password").value, "", "as passwords saem dos campos mesmo quando recusadas");

    // Confirmação diferente: recusada no campo da confirmação.
    context.el("register-master-password").value = "synthetic-master-password";
    context.el("register-master-password-confirm").value = "another-master-password";
    context.el("register-master").emit("submit");
    assert.equal(stepOf(context), "register-master");
    assert.match(context.el("signin-error").text, /não coincidem/);
    assert.equal(context.el("register-master-password-confirm").getAttribute("aria-describedby"), ERROR_ID);

    // Válida: avança para a passkey opcional; o cofre ainda não foi criado.
    context.el("register-master-password").value = "synthetic-master-password";
    context.el("register-master-password-confirm").value = "synthetic-master-password";
    context.el("register-master").emit("submit");
    assert.equal(stepOf(context), "register-passkey");
    assert.equal(context.session.unlocks, 0, "o cofre só se abre no fim do assistente");
    for (const name of ["register-master-password", "register-master-password-confirm", "register-password"]) assert.equal(context.el(name).value, "");

    // Sem passkey: cria e abre o cofre no mesmo documento, com a password principal que ficou em memória.
    context.el("passkey-skip").click();
    await flush();
    assert.equal(context.session.unlocks, 1);
    assert.equal(context.coordinator.isUnlocked, true);
    assert.equal(pathOf(context), "/vault");
}

{
    // «Já tenho conta» a meio do registo esquece tudo o que estava em memória.
    const context = vault({ account: account({ signed: false }), pathname: "/criar-conta" });
    await context.coordinator.ready;
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "synthetic-account-password";
    context.el("register-bootstrap-code").value = "synthetic-bootstrap-code";
    context.el("register-credentials").emit("submit");
    await flush();
    assert.equal(stepOf(context), "register-totp");
    context.el("show-login").click();
    assert.equal(stepOf(context), "login");
    for (const name of ["register-password", "register-master-password", "register-master-password-confirm", "register-bootstrap-code"]) assert.equal(context.el(name).value, "");
}

{
    const context = await openVault({ account: account({ signOutFails: true }), entries: [entry("Atlas")] });
    await context.coordinator.signOut();
    assert.equal(context.coordinator.isUnlocked, false, "the vault locks even when server sign-out fails");
    assert.equal(context.coordinator.accountState, "signed-in", "the server still holds the session");
    assert.equal(context.el("locked").hidden, false, "the password pane is shown again");
    assert.match(context.el("status").text, /Não foi possível terminar a sessão/);
    assert.equal(showing(context, "Atlas"), false, "decrypted text does not survive the failed sign-out");
}

{
    const context = await openVault({ entries: [entry("Atlas")] });
    context.el("password-reveal").click();
    assert.equal(context.el("password").type, "text");
    context.coordinator.lock();
    assert.equal(context.el("password").type, "password", "locking hides the master password again");
}
// Creating an entry or a note

function fillEntryForm(context, fields = {}) {
    context.el("entry-form-name").value = fields.name ?? "Nova Loja";
    context.el("entry-form-name").input();
    context.el("entry-form-username").value = fields.username ?? "eu@example.test";
    context.el("entry-form-username").input();
    context.el("entry-form-password").value = fields.password ?? "s3nh4-sintetica";
    context.el("entry-form-password").input();
    context.el("entry-form-url").value = fields.url ?? "https://nova-loja.example.test";
    context.el("entry-form-url").input();
    context.el("entry-form-category").value = fields.category ?? "";
    context.el("entry-form-category").input();
    context.el("entry-form-notes").value = fields.notes ?? "";
    context.el("entry-form-notes").input();
    if (fields.favorite) context.el("entry-form-favorite").check(true);
}

{
    // The "+" button opens a blank entry form, in the drawer, over an empty grid.
    const context = await openVault({});
    context.el("new").click();
    assert.equal(context.root.dataset.vaultDetail, "open", "the drawer opens");
    assert.equal(context.el("entry-form").hidden, false);
    assert.equal(context.el("entry").hidden, true, "the read-only pane is not the one showing");
    assert.equal(context.el("entry-form-name").value, "", "a blank form, not a stale one");
    assert.equal(context.doc.activeElement, context.el("entry-form-name"), "the name field takes focus");
}

{
    // Saving fills in the plaintext exactly, seals it, sends only the seal, and the new entry appears at once —
    // sorted into the grid, selected, and shown in the drawer, without a second round trip to fetch it back.
    const context = await openVault({});
    context.el("new").click();
    fillEntryForm(context, { name: "Nova Loja", username: "eu@example.test", password: "s3nh4-sintetica", url: "https://nova-loja.example.test", category: "Compras", favorite: true });
    context.el("entry-form-save").click();
    await flush();

    assert.equal(context.entriesClient.calls.length, 1);
    const [call] = context.entriesClient.calls;
    assert.deepEqual(call.vaultId, VAULT_IDENTIFIER);
    assert.equal(call.id.length, 16, "a fresh 16-byte identifier, not a caller-supplied one");
    assert.deepEqual(call.envelope, {
        sealed: "entry",
        plain: {
            id: identifierToGuid(call.id), name: "Nova Loja", username: "eu@example.test", password: "s3nh4-sintetica",
            url: "https://nova-loja.example.test", notes: "", category: "Compras", tags: [], isFavorite: true
        }
    }, "the sealed plaintext matches the form exactly, tags empty, category trimmed and kept");

    assert.equal(context.el("entry-form").hidden, true, "the form closes on success");
    assert.equal(context.el("entry").hidden, false, "and the read pane shows the new entry");
    assert.equal(context.el("name").text, "Nova Loja");
    assert.deepEqual(context.titles(), ["Nova Loja"], "the new entry is in the grid");
    assert.equal(context.el("count").text, "1 password");
}

{
    // A blank category becomes null, matching what the decoder already normalises for an existing entry.
    const context = await openVault({});
    context.el("new").click();
    fillEntryForm(context, { category: "   " });
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.entriesClient.calls[0].envelope.plain.category, null);
}

{
    // A blank name is never sent: the field is required, and the button never gets to try.
    const context = await openVault({});
    context.el("new").click();
    fillEntryForm(context, { name: "   " });
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.entriesClient.calls.length, 0);
    assert.match(context.el("entry-form-error").text, /nome é obrigatório/);
}

{
    // A server that refuses the write leaves the form open with what was typed, so nothing is lost.
    const context = await openVault({});
    context.el("new").click();
    fillEntryForm(context, { name: "Nova Loja" });
    Object.assign(context.entriesClient, { async create() { throw new Error("synthetic transport failure"); } });
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.el("entry-form").hidden, false, "the form stays open");
    assert.equal(context.el("entry-form-name").value, "Nova Loja", "nothing typed is lost");
    assert.match(context.el("entry-form-error").text, /Não foi possível guardar/);
    assert.equal(context.titles().length, 0, "nothing was added on failure");
}

{
    // A session lost mid-save (401/404 from the transport) locks out to sign-in, like everywhere else it happens.
    const context = await openVault({});
    context.el("new").click();
    fillEntryForm(context);
    const lost = new Error("session"); lost.name = "VaultRecordSessionError";
    Object.assign(context.entriesClient, { async create() { throw lost; } });
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.coordinator.isUnlocked, false);
    assert.equal(context.coordinator.accountState, "signed-out");
}

{
    // The generator fills the password field and reveals it, so what was generated is immediately checkable.
    const context = await openVault({});
    context.el("new").click();
    context.el("entry-form-generate").click();
    assert.equal(context.el("entry-form-password").value, "generated-Pa55word!");
    assert.equal(context.el("entry-form-password").type, "text", "revealed, so it is not typed blind into a mask");
    assert.equal(context.generatePasswordCalls.length, 1);
}

{
    // Cancelling a blank, untouched form never asks: there is nothing to lose.
    const context = await openVault({});
    context.el("new").click();
    context.el("entry-form-cancel").click();
    assert.equal(context.confirmDiscardCalls.length, 0);
    assert.equal(context.root.dataset.vaultDetail, "closed");
}

{
    // Declining the confirm keeps the drawer open with the draft; accepting it discards and closes.
    let allow = false;
    const context = await openVault({ confirmDiscard: () => allow });
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho" });

    context.el("entry-form-cancel").click();
    assert.equal(context.confirmDiscardCalls.length, 1, "asked, because the form is dirty");
    assert.equal(context.el("entry-form").hidden, false, "declined: the form stays open");
    assert.equal(context.el("entry-form-name").value, "Rascunho", "and the draft is untouched");

    allow = true;
    context.el("entry-form-cancel").click();
    assert.equal(context.el("entry-form").hidden, true, "accepted: the form closes");
    assert.equal(context.root.dataset.vaultDetail, "closed");
}

{
    // Switching a nav tab and selecting a tile are "leaving the drawer" too: a dirty entry form guards both,
    // not only the cancel button.
    const context = await openVault({ confirmDiscard: () => false, entries: [entry("Atlas")] });
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho" });

    context.nav("notes").click();
    assert.equal(context.el("entry-form").hidden, false, "declined: still on the form");
    context.tiles()[0]?.click();
    assert.equal(context.el("entry-form").hidden, false, "declined: a tile click did not steal the drawer either");
}

function fillNoteForm(context, fields = {}) {
    context.el("note-form-title").value = fields.title ?? "Wi-Fi de casa";
    context.el("note-form-title").input();
    context.el("note-form-category").value = fields.category ?? "";
    context.el("note-form-category").input();
    context.el("note-form-content").value = fields.content ?? "SSID e password no router.";
    context.el("note-form-content").input();
}

{
    let allow = false;
    const context = await openVault({ confirmDiscard: () => allow });
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho" });
    context.el("lock").click();
    assert.equal(context.coordinator.isUnlocked, true);
    assert.equal(context.el("entry-form-name").value, "Rascunho");
    allow = true;
    context.el("lock").click();
    assert.equal(context.coordinator.isUnlocked, false);
}

{
    const context = await openVault({ confirmDiscard: () => true });
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho", password: "sintetica" });
    context.el("entry-form-password-reveal").click();
    context.el("lock").click();
    assert.equal(context.el("entry-form-password").value, "");
    assert.equal(context.el("entry-form-password").type, "password");
    assert.equal(context.el("entry-form-name").value, "");
}

for (const kind of ["entry", "note"]) {
    let allow = false;
    const context = await openVault({ confirmDiscard: () => allow });
    if (kind === "note") context.nav("notes").click();
    context.el("new").click();
    if (kind === "note") fillNoteForm(context, { title: "Rascunho" });
    else fillEntryForm(context, { name: "Rascunho" });
    context.el("search").value = "teste";
    context.el("search").input();
    assert.equal(context.el(`${kind}-form`).hidden, false);
    assert.equal(context.el("search").value, "");
    assert.equal(context.confirmDiscardCalls.length, 1);
    allow = true;
    context.el("search").value = "teste";
    context.el("search").input();
    assert.equal(context.el(`${kind}-form`).hidden, true);
    assert.equal(context.el("search").value, "teste");
}

{
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await openVault({ confirmDiscard: () => true });
    const create = context.entriesClient.create;
    context.entriesClient.create = async (...args) => { await gate; return create(...args); };
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho" });
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.el("entry-form-name").disabled, true);
    assert.equal(context.el("entry-form-password").disabled, true);
    assert.equal(context.el("entry-form-error").textContent, "A guardar…");
    context.nav("notes").click();
    assert.equal(context.el("entry-form").hidden, false);
    release();
    await flush();
}

{
    let rejectWrite;
    const gate = new Promise((_, reject) => { rejectWrite = reject; });
    const context = await openVault({ confirmDiscard: () => true });
    context.notesClient.create = async () => gate;
    context.nav("notes").click();
    context.el("new").click();
    fillNoteForm(context, { title: "Rascunho", content: "Conteúdo sintético" });
    context.el("note-form-save").click();
    await flush();
    assert.equal(context.el("note-form-content").disabled, true);
    assert.equal(context.el("note-editor-toolbar").inert, true);
    context.nav("entries").click();
    assert.equal(context.el("note-form").hidden, false);
    rejectWrite(new Error("falha sintética"));
    await flush();
    assert.equal(context.el("note-form-content").disabled, false);
    assert.equal(context.el("note-form-content").value, "Conteúdo sintético");
    assert.match(context.el("note-form-error").textContent, /Não foi possível guardar/);
}

{
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await openVault({ entries: [entry("Atlas")], confirmDiscard: () => true });
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    const update = context.entriesClient.update;
    context.entriesClient.update = async (...args) => { await gate; return update(...args); };
    context.el("entry-form-save").click();
    await flush();
    context.nav("notes").click();
    assert.equal(context.el("entry-form").hidden, false);
    release();
    await flush();
}

{
    // The "+" button opens the note form when the Notes tab is the current one.
    const context = await openVault({});
    context.nav("notes").click();
    context.el("new").click();
    assert.equal(context.el("note-form").hidden, false);
    assert.equal(context.el("entry-form").hidden, true);
    assert.equal(context.doc.activeElement, context.el("note-form-title"));
}

{
    // Saving a note seals it, sends the seal, and the note is selected and shown without a second fetch.
    const context = await openVault({});
    context.nav("notes").click();
    context.el("new").click();
    fillNoteForm(context, { title: "Wi-Fi de casa", category: "Casa", content: "SSID: casa\nPassword: sintetica" });
    context.el("note-form-save").click();
    await flush();

    assert.equal(context.notesClient.calls.length, 1);
    const [call] = context.notesClient.calls;
    assert.deepEqual(call.vaultId, VAULT_IDENTIFIER);
    assert.equal(call.envelope.sealed, "note");
    assert.equal(call.envelope.plain.title, "Wi-Fi de casa");
    assert.equal(call.envelope.plain.category, "Casa");
    assert.equal(call.envelope.plain.content, "SSID: casa\nPassword: sintetica");
    assert.equal(call.envelope.plain.createdUtc, call.envelope.plain.updatedUtc, "a brand new note: created and updated are the same instant");
    assert.equal(typeof call.envelope.plain.createdUtc, "number");

    assert.equal(context.el("note-form").hidden, true);
    assert.equal(context.el("note").hidden, false);
    assert.equal(context.el("note-title").text, "Wi-Fi de casa");
    assert.deepEqual(context.titles(), ["Wi-Fi de casa"]);
}

{
    // A blank title is never sent.
    const context = await openVault({});
    context.nav("notes").click();
    context.el("new").click();
    fillNoteForm(context, { title: " " });
    context.el("note-form-save").click();
    await flush();
    assert.equal(context.notesClient.calls.length, 0);
    assert.match(context.el("note-form-error").text, /título é obrigatório/);
}

{
    // A server failure on a note save leaves the draft in place too.
    const context = await openVault({});
    context.nav("notes").click();
    context.el("new").click();
    fillNoteForm(context, { title: "Wi-Fi de casa" });
    Object.assign(context.notesClient, { async create() { throw new Error("synthetic transport failure"); } });
    context.el("note-form-save").click();
    await flush();
    assert.equal(context.el("note-form").hidden, false);
    assert.equal(context.el("note-form-title").value, "Wi-Fi de casa");
    assert.match(context.el("note-form-error").text, /Não foi possível guardar/);
}

{
    // A mensagem de falha ao guardar uma nota diz a causa e o passo seguinte, e o foco volta ao editor (os campos
    // desativam-se enquanto guarda e o foco cairia no corpo da página).
    const { VaultRecordTransportError } = await import("../../src/PocketVault.Web/Client/security/vault-records-transport.js");
    const cases = [
        [new VaultRecordTransportError({ network: true }), /sem ligação ao servidor.*verifica a ligação/s],
        [new VaultRecordTransportError({ status: 503 }), /servidor não respondeu bem agora.*tenta outra vez dentro de instantes/s],
        [new VaultRecordTransportError({ status: 413 }), /grande de mais.*encurta o texto/s],
        [new VaultRecordTransportError({ status: 429 }), /demasiados pedidos.*espera um minuto/s]
    ];
    for (const [failure, expected] of cases) {
        const context = await openVault({});
        context.nav("notes").click();
        context.el("new").click();
        fillNoteForm(context, { title: "Wi-Fi de casa", content: "Conteúdo sintético" });
        Object.assign(context.notesClient, { async create() { throw failure; } });
        context.el("note-form-save").click();
        await flush();
        assert.match(context.el("note-form-error").text, expected);
        assert.match(context.el("note-form-error").text, /O texto continua aqui/);
        assert.equal(context.el("note-form-content").value, "Conteúdo sintético", "o texto não se perde");
        assert.notEqual(context.doc.activeElement, null);
        assert.ok([context.el("note-form-content"), context.el("note-live")].includes(context.doc.activeElement), "o foco volta ao editor");
    }
}

{
    // Depois de guardar, o editor fecha e o foco segue para o título da nota guardada (não para o corpo da página).
    const context = await openVault({});
    context.nav("notes").click();
    context.el("new").click();
    fillNoteForm(context, { title: "Wi-Fi de casa", content: "Conteúdo sintético" });
    context.el("note-form-save").click();
    await flush(); await flush();
    assert.equal(context.el("note-form").hidden, true);
    assert.equal(context.doc.activeElement, context.el("note-title"));
}

// Editing and deleting an entry or note

{
    const latest = note("Nota atual", "Texto recebido de outro cliente");
    const context = await openVault({ notes: [note("Nota antiga", "Texto antigo")],
        decryptNote: (open, envelope) => envelope[0] === 9 ? latest : open() });
    const [record] = await context.notesClient.list();
    context.notesClient.externalChange(record.id, Uint8Array.of(9, 9));
    context.nav("notes").click();
    context.tiles()[0].click();
    await flush();
    context.el("note-edit").click();
    await flush();
    assert.equal(context.el("note-form-title").value, latest.title, "a nota atual não pode ser substituída pelo snapshot antigo");
    context.el("note-form-title").value = "Título local";
    context.el("note-form-title").input();
    context.el("note-form-save").click();
    await flush();
    const update = context.notesClient.calls.at(-1);
    assert.equal(update.expectedRevision, 2n);
    assert.equal(update.envelope.plain.content, latest.content);
}

{
    const original = { ...entry("Versão antiga", "old@example.test", { tags: ["antiga"] }), id: guid(1) };
    const latest = { ...entry("Versão atual", "current@example.test", { tags: ["recebida", "Desktop"] }), id: guid(1) };
    const context = await openVault({ entries: [original], decryptEntry: envelope => envelope[0] === 9 ? latest : original });
    context.entriesClient.externalChange(guid(1), Uint8Array.of(9, 9));
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    assert.equal(context.el("entry-form-name").value, latest.name, "a revisão atual tem de acompanhar o payload atual");
    context.el("entry-form-name").value = "Alteração local";
    context.el("entry-form-name").input();
    context.el("entry-form-save").click();
    await flush();
    const update = context.entriesClient.calls.at(-1);
    assert.equal(update.expectedRevision, 2n);
    assert.equal(update.envelope.plain.username, latest.username);
    assert.deepEqual(update.envelope.plain.tags, latest.tags);
}

{
    // Editing pre-fills the form from the entry on screen, looks the current revision up in the write store
    // first (never trusts one from the read-only snapshot, which does not carry one at all), and saving sends
    // an update conditioned on exactly that revision.
    const context = await openVault({ entries: [entry("Atlas", "root@example.test", { url: "https://atlas.example.test", notes: "old notes", category: "Trabalho", tags: ["trabalho", "email"], isFavorite: false })] });
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();

    assert.equal(context.el("entry-form").hidden, false);
    assert.equal(context.el("entry-form-heading").text, "Editar password");
    assert.equal(context.el("entry-form-name").value, "Atlas");
    assert.equal(context.el("entry-form-username").value, "root@example.test");
    assert.equal(context.el("entry-form-category").value, "Trabalho");
    const listCall = context.entriesClient.calls.find(call => call.op === "list");
    assert.ok(listCall, "the current revision was looked up before editing");

    context.el("entry-form-name").value = "Atlas Corp";
    context.el("entry-form-name").input();
    context.el("entry-form-save").click();
    await flush();

    const update = context.entriesClient.calls.at(-1);
    assert.equal(update.expectedRevision, 1n, "conditioned on the revision the lookup found, not a guess");
    assert.equal(update.envelope.plain.name, "Atlas Corp");
    assert.equal(update.envelope.plain.username, "root@example.test", "fields not touched in the form keep their value");
    assert.deepEqual(update.envelope.plain.tags, ["trabalho", "email"], "editar um campo visível não apaga as etiquetas sem editor");
    assert.equal(context.el("entry-form").hidden, true);
    assert.deepEqual(context.titles(), ["Atlas Corp"], "the grid shows the edit at once");
}

{
    // An entry that exists only in the read-only snapshot — never imported into the write store — cannot be
    // edited yet: the page says so instead of guessing a revision or silently doing nothing.
    const context = await openVault({ entries: [entry("Atlas")], entriesClient: (() => {
        const client = { calls: [], async list() { return []; }, async create() { throw new Error("unused"); }, async update() { throw new Error("unused"); }, async remove() { throw new Error("unused"); } };
        return client;
    })() });
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    assert.equal(context.el("entry-form").hidden, true, "no form opens");
    assert.match(context.el("feedback").text, /ainda não pode ser editada/);
}

{
    // Deleting asks first, looks the revision up, removes it from the server and the grid, and closes the drawer.
    const context = await openVault({ entries: [entry("Atlas"), entry("Banco")], confirmDiscard: () => true });
    context.tiles().find(tile => tile.children[1].children[0].text === "Atlas").click();
    context.el("entry-delete").click();
    await flush();

    assert.equal(context.confirmDiscardCalls.length, 1);
    assert.match(context.confirmDiscardCalls[0], /Apagar esta password/);
    assert.equal(context.entriesClient.calls.some(call => call.expectedRevision !== undefined), true, "a remove call went out");
    assert.deepEqual(context.titles(), ["Banco"], "Atlas is gone from the grid");
    assert.equal(context.root.dataset.vaultDetail, "closed", "the drawer closes");
}

{
    // Declining the confirmation deletes nothing.
    const context = await openVault({ entries: [entry("Atlas")], confirmDiscard: () => false });
    context.tiles()[0].click();
    context.el("entry-delete").click();
    await flush();
    assert.deepEqual(context.titles(), ["Atlas"], "still there");
    assert.equal(context.entriesClient.calls.length, 0, "never even looked up: declined before any network call");
}

{
    // A 409 on an update opens the conflict banner instead of a plain error, and never silently discards or
    // overwrites anything on its own.
    const context = await openVault({ entries: [entry("Atlas")] });
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    Object.assign(context.entriesClient, { async update() { throw new VaultRecordConflictError(); } });
    context.el("entry-form-name").value = "Atlas Two";
    context.el("entry-form-name").input();
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.el("entry-form").hidden, false, "the form stays open: nothing was silently lost");
    assert.equal(context.el("entry-form-conflict").hidden, false, "the conflict banner shows instead of a plain error");
    assert.deepEqual(context.titles(), ["Atlas"], "the grid keeps the old value: no silent overwrite");
}

{
    // "Keep mine" looks the revision up again and retries against THAT one — not the one the edit started
    // with, which is exactly the one the server just refused — without asking the session to re-encrypt: the
    // same sealed envelope goes out again.
    const context = await openVault({ entries: [entry("Atlas", "root@example.test")] });
    const editedId = guid(1);
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    // openEditEntry already looked the revision up once, through the seeded client, before this override is
    // installed (it saw 1). From here on, every lookup — the one the conflict resolution makes — sees 7, a
    // stand-in for "someone else's edit landed while this one was in flight".
    let updateCalls = 0;
    Object.assign(context.entriesClient, {
        async list() {
            return [Object.freeze({ id: editedId, recordId: guidToIdentifier(editedId), revision: 7n, envelope: null })];
        },
        async update(vaultId, id, expectedRevision, envelope) {
            updateCalls++;
            if (updateCalls === 1) throw new VaultRecordConflictError();
            this.calls.push({ vaultId, id, expectedRevision, envelope });
            return { id, revision: (expectedRevision + 1n).toString() };
        }
    });
    context.el("entry-form-name").value = "Atlas Two";
    context.el("entry-form-name").input();
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.el("entry-form-conflict").hidden, false);

    context.el("entry-form-conflict-mine").click();
    await flush();

    assert.equal(updateCalls, 2, "retried once");
    const retry = context.entriesClient.calls.at(-1);
    assert.equal(retry.expectedRevision, 7n, "against the freshly looked-up revision, not the stale one the edit started with");
    assert.equal(context.el("entry-form").hidden, true, "resolved: the form closes");
    assert.deepEqual(context.titles(), ["Atlas Two"], "the grid shows what was kept");
}

{
    // "Use the server's" throws the local edit away and shows what decrypting the server's current envelope
    // gives back — never a guess, and never what was locally typed.
    const context = await openVault({ entries: [entry("Atlas", "root@example.test")] });
    const editedId = guid(1); // the one entry's id, per the fixture's own numbering
    context.tiles()[0].click();
    context.el("entry-edit").click();
    await flush();
    const serverPlain = entry("Atlas", "someone-else@example.test", { url: "https://changed.example.test" });
    const serverEnvelope = { serverSealed: true };
    Object.assign(context.entriesClient, {
        async update() { throw new VaultRecordConflictError(); },
        async list() { return [Object.freeze({ id: editedId, recordId: Uint8Array.of(9, 9), revision: 5n, envelope: serverEnvelope })]; }
    });
    context.session.decryptEntry = async (recordId, envelope) => {
        assert.deepEqual(recordId, Uint8Array.of(9, 9));
        assert.equal(envelope, serverEnvelope, "decrypts exactly what the lookup returned, nothing locally cached");
        return serverPlain;
    };
    context.el("entry-form-name").value = "My Local Edit";
    context.el("entry-form-name").input();
    context.el("entry-form-save").click();
    await flush();
    assert.equal(context.el("entry-form-conflict").hidden, false);

    context.el("entry-form-conflict-theirs").click();
    await flush();

    assert.equal(context.el("entry-form").hidden, true, "resolved: the form closes");
    assert.deepEqual(context.titles(), ["Atlas"], "shows the server's name, not the locally-typed one");
    assert.equal(context.el("username").text, "someone-else@example.test", "and the server's other fields too");
}

{
    // The same shape for a note: pre-filled, revision looked up, the original creation instant kept.
    const context = await openVault({ notes: [{ title: "Wi-Fi", category: "Casa", content: "SSID antigo", createdUtc: 1_650_000_000_000, updatedUtc: 1_700_000_000_000 }] });
    context.nav("notes").click();
    context.tiles()[0].click();
    context.el("note-edit").click();
    await flush();

    assert.equal(context.el("note-form").hidden, false);
    assert.equal(context.el("note-form-heading").text, "Editar nota");
    assert.equal(context.el("note-form-title").value, "Wi-Fi");
    assert.equal(context.el("note-form-content").value, "SSID antigo");

    context.el("note-form-content").value = "SSID novo";
    context.el("note-form-content").input();
    context.el("note-form-save").click();
    await flush();

    const update = context.notesClient.calls.at(-1);
    assert.equal(update.envelope.plain.content, "SSID novo");
    assert.equal(update.envelope.plain.createdUtc, 1_650_000_000_000, "the original creation instant survives an edit");
    assert.notEqual(update.envelope.plain.updatedUtc, 1_700_000_000_000, "but the update instant moves");
    assert.equal(context.el("note-form").hidden, true);
}

{
    // Deleting a note asks, removes it, and closes the drawer.
    const context = await openVault({ notes: [note("Wi-Fi", "conteúdo")] });
    context.nav("notes").click();
    context.tiles()[0].click();
    context.el("note-delete").click();
    await flush();
    assert.deepEqual(context.titles(), []);
    assert.equal(context.root.dataset.vaultDetail, "closed");
}

// Documents: a third record type, metadata only. The content itself is a separate
// exchange, already proven in document-upload.js/document-download.js; this only has to prove the
// page wires that content to the right metadata record, and never leaks a plaintext field.

{
    // Switching to the documents tab lists what loadRecords already decrypted at unlock.
    const context = await openVault({ documents: [documentMetadata("Contrato.pdf"), documentMetadata("Fatura.pdf", { id: guid(201) })] });
    context.nav("documents").click();
    assert.deepEqual(context.titles().sort(), ["Contrato.pdf", "Fatura.pdf"]);
    assert.equal(context.el("count").text, "2 documentos");
}

{
    // A regression this bug-fix exists for: on a production copy with Vault:WritesEnabled still off,
    // /api/vaults/{id}/records/documents is not mapped at all, so listing documents fails outright.
    // That alone must never keep entries or notes — which never touched this route — from opening.
    const context = await openVault({
        entries: [entry("Atlas")],
        notes: [note("Wi-Fi", "conteudo")],
        documentListError: new Error("synthetic: route not mapped (Vault:WritesEnabled is off)")
    });
    assert.equal(context.session.isUnlocked, true, "the vault still opens");
    assert.deepEqual(context.titles(), ["Atlas"], "entries still load");
    context.nav("notes").click();
    assert.deepEqual(context.titles(), ["Wi-Fi"], "notes still load");
    context.nav("documents").click();
    assert.deepEqual(context.titles(), []);
    assert.match(context.el("list").children[0].text, /indisponíveis/i, "the empty state says unavailable, not empty");
}

{
    // Selecting a document shows its metadata, never triggers a decrypt (it was already decrypted).
    const context = await openVault({ documents: [documentMetadata("Contrato.pdf", { mediaType: "application/pdf", sizeBytes: 2048, description: "Arrendamento" })] });
    context.nav("documents").click();
    context.tiles()[0].click();
    assert.equal(context.el("document-name").text, "Contrato.pdf");
    assert.match(context.el("document-meta").text, /application\/pdf/);
    assert.equal(context.el("document-description").text, "Arrendamento");
    assert.equal(context.el("document-description-row").hidden, false);
    assert.equal(context.root.dataset.vaultDetail, "open");
}

{
    // A document without a description hides that row rather than showing an empty one.
    const context = await openVault({ documents: [documentMetadata("Sem-descricao.pdf")] });
    context.nav("documents").click();
    context.tiles()[0].click();
    assert.equal(context.el("document-description-row").hidden, true);
}

{
    // Uploading: the "+" button opens the hidden file picker while on the documents tab.
    const context = await openVault({});
    context.nav("documents").click();
    const clicks = [];
    context.el("document-upload-input").addEventListener("click", () => clicks.push(1));
    context.el("new").click();
    assert.equal(clicks.length, 1);
}

{
    // Choosing a file uploads it, then seals and creates the metadata record — never the plaintext object.
    const context = await openVault({});
    context.nav("documents").click();
    const file = { name: "Recibo.pdf", type: "application/pdf", size: 4096 };
    context.el("document-upload-input").files = [file];
    context.el("document-upload-input").emit("change");
    await flush();
    assert.deepEqual(context.titles(), ["Recibo.pdf"]);
    const writes = context.documentsClient.calls.filter(call => call.op !== "list");
    assert.equal(writes.length, 1);
    const [call] = writes;
    assert.equal(call.envelope.sealed, "document");
    assert.equal(call.envelope.plain.fileName, "Recibo.pdf");
    assert.equal(call.envelope.plain.mediaType, "application/pdf");
    assert.equal(call.envelope.plain.sizeBytes, 4096);
    assert.equal(call.envelope.plain.linkedEntryIds.length, 0);
}

{
    // A file's own name never carries a path: a hostile or unusual name is sanitised, not rejected outright.
    const context = await openVault({});
    context.nav("documents").click();
    context.el("document-upload-input").files = [{ name: "a/b\\c:d.pdf", type: "", size: 10 }];
    context.el("document-upload-input").emit("change");
    await flush();
    const created = context.documentsClient.calls.find(call => call.op !== "list");
    assert.equal(created.envelope.plain.fileName, "a_b_c_d.pdf");
    assert.equal(created.envelope.plain.mediaType, "application/octet-stream", "an unknown MIME type gets a safe default");
}

{
    // A failed upload leaves the list untouched and says so, without locking the vault.
    const context = await openVault({ uploadDocument: async () => { throw new Error("synthetic upload failure"); } });
    context.nav("documents").click();
    context.el("document-upload-input").files = [{ name: "Falha.pdf", type: "application/pdf", size: 10 }];
    context.el("document-upload-input").emit("change");
    await flush();
    assert.deepEqual(context.titles(), []);
    assert.equal(context.el("document-notice").hidden, false);
    assert.equal(context.session.isUnlocked, true);
}

{
    // Downloading a selected document asks the transport for its content and hands the result to a
    // real download link — never re-fetches or re-derives anything the page does not already hold.
    let requested = null;
    const context = await openVault({
        documents: [documentMetadata("Contrato.pdf", { contentId: guid(301) })],
        downloadDocument: async request => { requested = request; return new Blob(["conteudo"]); }
    });
    context.nav("documents").click();
    context.tiles()[0].click();
    context.el("document-download").click();
    await flush();
    assert.equal(identifierToGuid(requested.documentId), guid(200));
    assert.equal(identifierToGuid(requested.contentId), guid(301));
    assert.equal(requested.mimeType, "application/pdf");
}

{
    // A download failure is told apart from the vault itself being unavailable, and never lands as a crash.
    const context = await openVault({
        documents: [documentMetadata("Contrato.pdf")],
        downloadDocument: async () => { throw new Error("synthetic download failure"); }
    });
    context.nav("documents").click();
    context.tiles()[0].click();
    context.el("document-download").click();
    await flush();
    assert.equal(context.el("document-feedback").text, "Não foi possível descarregar o documento.");
    assert.equal(context.session.isUnlocked, true);
}

{
    // Deleting a document asks, removes it from the write store with its looked-up revision, and closes the drawer.
    const context = await openVault({ documents: [documentMetadata("Contrato.pdf")] });
    context.nav("documents").click();
    context.tiles()[0].click();
    context.el("document-delete").click();
    await flush();
    assert.deepEqual(context.titles(), []);
    assert.equal(context.root.dataset.vaultDetail, "closed");
    assert.equal(context.documentsClient.calls.some(call => "expectedRevision" in call), true, "a remove call went out, conditioned on a revision");
}

{
    // Declining the confirmation keeps the document and never even looks its revision up.
    const context = await openVault({ documents: [documentMetadata("Contrato.pdf")], confirmDiscard: () => false });
    context.nav("documents").click();
    context.tiles()[0].click();
    context.el("document-delete").click();
    await flush();
    assert.deepEqual(context.titles(), ["Contrato.pdf"]);
    assert.equal(context.documentsClient.calls.every(call => call.op === "list"), true, "never even looked up: declined before any network call");
}

// Documents — editing, replacing and the known revision (branch edicao-notas-documentos). Everything below drives the
// real coordinator against a fake write store that, like the server, answers 409 when the revision is not the
// current one: a change made elsewhere must never be overwritten in silence.

const DOC_A = guid(200);
const DOC_B = guid(201);

async function documentsVault(options = {}) {
    const context = await openVault({
        documents: [documentMetadata("Alfa.pdf"), documentMetadata("Beta.pdf", { id: DOC_B })],
        ...options
    });
    context.nav("documents").click();
    return context;
}

{
    const context = await documentsVault();
    context.el("search").value = "Alfa";
    context.el("search").input();
    context.el("search").key("Enter");
    assert.equal(context.el("document").hidden, false);
    assert.equal(context.el("document-name").textContent, "Alfa.pdf");
}

{
    let allow = false;
    const context = await documentsVault({ confirmDiscard: () => allow });
    context.tiles()[0].click();
    context.el("document-edit").click();
    context.el("document-name-input").value = "Novo.pdf";
    context.el("document-name-input").input();
    context.el("search").value = "Alfa";
    context.el("search").input();
    assert.equal(context.el("document-edit-form").hidden, false);
    assert.equal(context.el("document-name-input").value, "Novo.pdf");
    assert.equal(context.el("search").value, "");
    allow = true;
    context.el("search").value = "Alfa";
    context.el("search").input();
    assert.equal(context.el("document-edit-form").hidden, true);
}
const selectDocument = (context, title) => context.tiles().find(tile => tile.children[1].children[0].text === title).click();
const revisionOf = async (context, id) => (await context.documentsClient.list()).find(row => row.id === id).revision;
const updatesOf = context => context.documentsClient.calls.filter(call => "expectedRevision" in call && "envelope" in call);
const editName = (context, value) => { context.el("document-name-input").value = value; context.el("document-name-input").input(); };
const noticeText = context => context.el("document-notice").text;

{
    // Success: the sealed metadata goes out conditioned on the revision known since load, the list and the
    // detail follow, and the next save is conditioned on the revision the write returned.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    assert.equal(context.el("document-edit-form").hidden, false);
    editName(context, "Alfa renomeado.pdf");
    context.el("document-edit-save").click();
    await flush();
    const [first] = updatesOf(context);
    assert.equal(first.expectedRevision, 1n, "the revision known since load is the one sent");
    assert.equal(first.envelope.plain.fileName, "Alfa renomeado.pdf");
    assert.equal(first.envelope.plain.contentId, guid(300), "the content is untouched by a rename");
    assert.deepEqual(context.titles(), ["Alfa renomeado.pdf", "Beta.pdf"]);
    assert.equal(context.el("document-name").text, "Alfa renomeado.pdf");
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.equal(await revisionOf(context, DOC_A), 2n);
    context.el("document-edit").click();
    editName(context, "Alfa final.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(updatesOf(context)[1].expectedRevision, 2n, "the revision returned by the first write conditions the second");
}

{
    // A change made on another device between load and save: 409, the conflict panel, and nothing was overwritten.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalChange(DOC_A);
    context.el("document-edit").click();
    editName(context, "Minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(context.el("document-edit-conflict").hidden, false, "the conflict panel shows");
    assert.equal(await revisionOf(context, DOC_A), 2n, "the stale write was refused, the stored revision is the other device's");
    assert.deepEqual(context.titles(), ["Alfa.pdf", "Beta.pdf"], "the list still shows the version before the conflict");
    assert.equal(context.el("document-edit-form").hidden, false, "the edit stays open for the owner to choose");
    // Keep mine: the same sealed envelope against the revision just read — the owner's explicit choice.
    context.el("document-edit-conflict-mine").click();
    await flush();
    const mine = updatesOf(context).at(-1);
    assert.equal(mine.expectedRevision, 2n);
    assert.equal(mine.envelope.plain.fileName, "Minha.pdf");
    assert.deepEqual(context.titles(), ["Beta.pdf", "Minha.pdf"]);
    assert.equal(await revisionOf(context, DOC_A), 3n);
    context.el("document-edit").click();
    editName(context, "Minha 2.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(updatesOf(context).at(-1).expectedRevision, 3n, "the stored revision follows the overwrite the owner chose");
}

{
    // Use the server's version: the page shows what the server holds and adopts its revision.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    const serverVersion = context.sealDocument(7, documentMetadata("Do servidor.pdf", { documentId: DOC_A, description: "Alterado noutro sítio" }));
    context.documentsClient.externalChange(DOC_A, serverVersion);
    context.el("document-edit").click();
    editName(context, "Minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(context.el("document-edit-conflict").hidden, false);
    context.el("document-edit-conflict-theirs").click();
    await flush();
    assert.equal(context.el("document-name").text, "Do servidor.pdf");
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.deepEqual(context.titles(), ["Beta.pdf", "Do servidor.pdf"]);
    context.el("document-edit").click();
    editName(context, "Seguinte.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(updatesOf(context).at(-1).expectedRevision, 2n, "the server's revision was adopted");
    assert.equal(updatesOf(context).filter(call => call.expectedRevision === 1n).length, 1, "only the refused first attempt used the old revision");
}

{
    // Invalid names are refused before anything is sent; an unchanged form closes without a write.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "a/b.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(updatesOf(context).length, 0);
    assert.match(context.el("document-edit-error").text, /não pode conter/);
    editName(context, "Alfa.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(updatesOf(context).length, 0, "nothing changed: nothing written");
    assert.equal(context.el("document-edit-form").hidden, true);
}

{
    // Keyboard: F2 opens the edit, Ctrl+S saves it, Escape discards it (only the edit; the pane stays open).
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.doc.activeElement = null;
    context.doc.emit("keydown", { key: "F2" });
    assert.equal(context.el("document-edit-form").hidden, false);
    editName(context, "Teclado.pdf");
    const ctrlS = context.doc.emit("keydown", { key: "s", ctrlKey: true });
    await flush();
    assert.equal(ctrlS.prevented, true);
    assert.equal(updatesOf(context).length, 1);
    context.doc.emit("keydown", { key: "F2" });
    assert.equal(context.el("document-edit-form").hidden, false);
    context.doc.emit("keydown", { key: "Escape" });
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.equal(context.root.dataset.vaultDetail, "open", "Escape discarded the edit but left the pane open");
    assert.equal(updatesOf(context).length, 1);
}

{
    // Replace: the new content is uploaded FIRST, then the metadata update carries the new content and the known revision.
    const order = [];
    const context = await documentsVault({
        uploadDocument: async ({ file }) => { order.push("upload"); return { contentId: idBytes(0x70, 1), totalChunks: 2, totalContentBytes: file.size, plaintextSha256: new Uint8Array(32).fill(9) }; },
        documentBeforeUpdate: async () => { order.push("update"); }
    });
    selectDocument(context, "Alfa.pdf");
    context.el("document-replace-input").files = [{ name: "novo.png", type: "image/png", size: 777 }];
    context.el("document-replace-input").emit("change");
    await flush();
    assert.deepEqual(order, ["upload", "update"]);
    const [update] = updatesOf(context);
    assert.equal(update.expectedRevision, 1n);
    assert.equal(update.envelope.plain.contentId, identifierToGuid(idBytes(0x70, 1)));
    assert.equal(update.envelope.plain.sizeBytes, 777);
    assert.equal(update.envelope.plain.mediaType, "image/png");
    assert.equal(update.envelope.plain.fileName, "Alfa.pdf", "the owner's name is kept, not the new file's");
    assert.equal(context.el("document-feedback").text, "Conteúdo substituído.");
    assert.equal(await revisionOf(context, DOC_A), 2n);
}

{
    // A failed upload never touches the record: the old document stays as it was.
    const context = await documentsVault({ uploadDocument: async () => { throw new Error("synthetic upload failure"); } });
    selectDocument(context, "Alfa.pdf");
    context.el("document-replace-input").files = [{ name: "novo.png", type: "image/png", size: 5 }];
    context.el("document-replace-input").emit("change");
    await flush();
    assert.equal(updatesOf(context).length, 0);
    assert.equal(context.el("document-feedback").text, "Não foi possível substituir o conteúdo.");
    assert.equal(context.el("document-name").text, "Alfa.pdf");
    assert.equal(context.el("document-replace").disabled, false);
    assert.equal(context.el("document-delete").disabled, false);
    assert.equal(context.session.isUnlocked, true);
}

{
    // The record moved elsewhere: 409, no retry, the old document intact, and a message that tells the way out.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalChange(DOC_A);
    context.el("document-replace-input").files = [{ name: "novo.png", type: "image/png", size: 5 }];
    context.el("document-replace-input").emit("change");
    await flush();
    assert.equal(updatesOf(context).length, 1, "no automatic retry");
    assert.match(context.el("document-feedback").text, /Bloqueia e volta a abrir o cofre/);
    assert.doesNotMatch(context.el("document-feedback").text, /Tenta outra vez/);
    assert.equal(context.el("document-name").text, "Alfa.pdf");
    assert.equal(await revisionOf(context, DOC_A), 2n, "the other device's version is untouched");
    assert.equal(context.el("document-replace").disabled, false);
}

{
    // While a replace runs, «Apagar» is disabled; a lock in the middle resets every button.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({
        uploadDocument: async ({ file }) => { await gate; return { contentId: idBytes(0x70, 2), totalChunks: 1, totalContentBytes: file.size, plaintextSha256: new Uint8Array(32) }; }
    });
    selectDocument(context, "Alfa.pdf");
    context.el("document-replace-input").files = [{ name: "novo.png", type: "image/png", size: 5 }];
    context.el("document-replace-input").emit("change");
    await flush();
    assert.equal(context.el("document-delete").disabled, true, "Apagar is disabled during the replace");
    assert.equal(context.el("document-replace").disabled, true);
    assert.equal(context.el("document-edit").disabled, true);
    context.coordinator.lock();
    release();
    await flush();
    for (const name of ["document-delete", "document-replace", "document-edit", "document-download", "new"])
        assert.equal(context.el(name).disabled, false, `${name} is re-enabled by the lock`);
    assert.equal(updatesOf(context).length, 0, "nothing is written after the lock");
}

{
    // The record was deleted on another device: editing says so instead of signing the owner out.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalDelete(DOC_A);
    context.el("document-edit").click();
    editName(context, "Fantasma.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(context.session.isUnlocked, true);
    assert.equal(context.el("document-edit-error").text, "Este documento já não existe.");
}

{
    // The owner leaves the edit while the PUT is in flight: the saved record joins the list, the pane
    // they moved to is not pulled back, and the visible notice says it was saved.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Alfa nova.pdf");
    context.el("document-edit-save").click();
    await flush();
    selectDocument(context, "Beta.pdf");
    assert.match(context.confirmDiscardCalls.at(-1), /gravação continua/i);
    assert.equal(context.el("document-name").text, "Beta.pdf");
    release();
    await flush();
    assert.equal(context.el("document-name").text, "Beta.pdf", "the pane stays on the document the owner chose");
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.deepEqual(context.titles(), ["Alfa nova.pdf", "Beta.pdf"], "the saved record is in the list");
    assert.equal(noticeText(context), "Documento atualizado.");
    assert.equal(await revisionOf(context, DOC_A), 2n);
}

{
    // Review finding A: a delayed 409 from document A must never install A's conflict in B's editor.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Alfa minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    context.documentsClient.externalChange(DOC_A);
    selectDocument(context, "Beta.pdf");
    context.el("document-edit").click();
    editName(context, "Beta rascunho.pdf");
    release();
    await flush();
    assert.equal(context.el("document-edit-conflict").hidden, true, "A's conflict is not installed in B's editor");
    assert.equal(context.el("document-edit-form").hidden, false, "B's editor is untouched");
    assert.equal(context.el("document-name-input").value, "Beta rascunho.pdf", "B's draft survives");
    assert.equal(context.el("document-name-input").disabled, false, "B's editor is not left busy");
    assert.equal(context.el("document-edit-save").disabled, false);
    assert.match(noticeText(context), /Alfa\.pdf.*alterado noutro sítio/);
    // And saving B still goes to B, with B's own revision.
    context.el("document-edit-save").click();
    await flush();
    const last = updatesOf(context).at(-1);
    assert.equal(last.envelope.plain.documentId, DOC_B);
    assert.equal(last.expectedRevision, 1n);
    assert.equal(last.envelope.plain.fileName, "Beta rascunho.pdf");
}

{
    // Review finding B: while the save is pending the form is locked (no text can be lost); a second save
    // does not overlap it, and Escape/Descartar do nothing.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Alfa dois.pdf");
    context.el("document-edit-save").click();
    await flush();
    for (const name of ["document-name-input", "document-description-input", "document-edit-save", "document-edit-cancel"])
        assert.equal(context.el(name).disabled, true, `${name} is disabled while saving`);
    context.el("document-edit-save").click();
    context.doc.emit("keydown", { key: "s", ctrlKey: true });
    context.doc.emit("keydown", { key: "Escape" });
    context.el("document-edit-cancel").click();
    assert.equal(context.el("document-edit-form").hidden, false, "the pending edit cannot be discarded");
    release();
    await flush();
    assert.equal(updatesOf(context).length, 1, "no overlapping second save");
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.equal(context.el("document-name-input").disabled, false, "the form is usable again afterwards");
}

{
    // Review finding B, defence: text that still got into the fields while saving is kept as an unsaved draft.
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Alfa tres.pdf");
    context.el("document-edit-save").click();
    await flush();
    context.el("document-name-input").value = "Escrito durante a gravação.pdf";
    release();
    await flush();
    assert.equal(context.el("document-edit-form").hidden, false, "the form stays open");
    assert.equal(context.el("document-name-input").value, "Escrito durante a gravação.pdf", "the newer text is kept");
    assert.equal(await revisionOf(context, DOC_A), 2n, "what was submitted was saved");
    context.el("document-edit-save").click();
    await flush();
    const last = updatesOf(context).at(-1);
    assert.equal(last.expectedRevision, 2n, "the draft is saved against the revision the first write returned");
    assert.equal(last.envelope.plain.fileName, "Escrito durante a gravação.pdf");
}

{
    // Opening another edit of the SAME document while its save is in flight is refused (no overlap).
    let release;
    const gate = new Promise(resolve => { release = resolve; });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Alfa quatro.pdf");
    context.el("document-edit-save").click();
    await flush();
    selectDocument(context, "Beta.pdf");
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    assert.equal(context.el("document-edit-form").hidden, true, "no second edit of a document that is being saved");
    release();
    await flush();
    context.el("document-edit").click();
    assert.equal(context.el("document-edit-form").hidden, false, "available again once the save finished");
}

{
    // Review: with the conflict panel showing the text fields are locked (no draft against a pending conflict);
    // «Manter as minhas» then works as before.
    const context = await documentsVault();
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalChange(DOC_A);
    context.el("document-edit").click();
    editName(context, "Minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    assert.equal(context.el("document-edit-conflict").hidden, false);
    assert.equal(context.el("document-name-input").disabled, true, "name is locked while the conflict is pending");
    assert.equal(context.el("document-description-input").disabled, true);
    assert.equal(context.el("document-edit-save").disabled, false);
    context.el("document-edit-conflict-mine").click();
    await flush();
    assert.equal(updatesOf(context).at(-1).envelope.plain.fileName, "Minha.pdf");
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.equal(context.el("document-name-input").disabled, false, "unlocked again once resolved");
    // Discarding with the conflict pending also unlocks the fields.
    context.documentsClient.externalChange(DOC_A);
    context.el("document-edit").click();
    editName(context, "Outra.pdf");
    context.el("document-edit-save").click();
    await flush();
    context.el("document-edit-cancel").click();
    assert.equal(context.el("document-edit-form").hidden, true);
    assert.equal(context.el("document-name-input").disabled, false);
    assert.equal(context.el("document-edit-conflict").hidden, true);
}

{
    // Review, defence: text that gets into the fields while «Manter as minhas» is in flight becomes a normal
    // dirty draft — the conflict panel is gone and the next save uses the revision the overwrite returned.
    let gate = null;
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalChange(DOC_A);
    context.el("document-edit").click();
    editName(context, "Minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    let release;
    gate = new Promise(resolve => { release = resolve; });
    context.el("document-edit-conflict-mine").click();
    await flush();
    context.el("document-name-input").value = "Rascunho novo.pdf";
    release();
    gate = null;
    await flush();
    assert.equal(context.el("document-edit-form").hidden, false, "the form stays open");
    assert.equal(context.el("document-edit-conflict").hidden, true, "the conflict panel is gone");
    assert.equal(context.el("document-name-input").disabled, false);
    assert.equal(context.el("document-name").text, "Minha.pdf", "the detail header follows the saved record");
    context.el("document-edit-save").click();
    await flush();
    const last = updatesOf(context).at(-1);
    assert.equal(last.envelope.plain.fileName, "Rascunho novo.pdf", "Guardar sends the NEW text");
    assert.equal(last.expectedRevision, 3n, "against the revision the overwrite returned");
    assert.deepEqual(context.titles(), ["Beta.pdf", "Rascunho novo.pdf"]);
}

{
    // Review: if the owner leaves the edit while «Manter as minhas» is still looking the record up, nothing is overwritten.
    let gate = null;
    const context = await documentsVault({ documentBeforeList: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.documentsClient.externalChange(DOC_A);
    context.el("document-edit").click();
    editName(context, "Minha.pdf");
    context.el("document-edit-save").click();
    await flush();
    let release;
    gate = new Promise(resolve => { release = resolve; });
    context.el("document-edit-conflict-mine").click();
    await flush();
    selectDocument(context, "Beta.pdf");
    const before = updatesOf(context).length;
    release();
    gate = null;
    await flush();
    assert.equal(updatesOf(context).length, before, "no overwrite went out");
    assert.equal(await revisionOf(context, DOC_A), 2n);
    assert.match(noticeText(context), /Alfa\.pdf.*alterado noutro sítio/);
    assert.equal(context.el("document-name").text, "Beta.pdf");
}

{
    // Review: locking the vault in the middle of a metadata save leaves every control enabled and no stale flag.
    // The pending write fails after the lock (rejected gate), so the store keeps its original record.
    let release;
    const gate = new Promise((_, reject) => { release = () => reject(new Error("synthetic: connection dropped")); });
    const context = await documentsVault({ documentBeforeUpdate: () => gate });
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    editName(context, "Durante o bloqueio.pdf");
    context.el("document-edit-save").click();
    await flush();
    for (const name of ["document-name-input", "document-description-input", "document-edit-save", "document-edit-cancel"])
        assert.equal(context.el(name).disabled, true, `${name} busy during the save`);
    context.coordinator.lock();
    for (const name of ["document-name-input", "document-description-input", "document-edit-save", "document-edit-cancel"])
        assert.equal(context.el(name).disabled, false, `${name} reset by the lock`);
    release();
    await flush();
    assert.equal(context.session.isUnlocked, false);
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    await flush();
    context.nav("documents").click();
    selectDocument(context, "Alfa.pdf");
    context.el("document-edit").click();
    assert.equal(context.el("document-edit-form").hidden, false, "no stale in-flight flag blocks a new edit after unlocking");
    assert.equal(context.el("document-name-input").disabled, false);
}

// What the page is made of

const source = await readFile(new URL("../../src/PocketVault.Web/Client/security/vault-page.js", import.meta.url), "utf8");
// the page now creates entries and notes, but still only through the shared transport (never a
// hand-rolled fetch), and still never names an HTTP verb or a route directly — that vocabulary lives entirely
// in vault-records-transport.js, exactly as it did before this phase.
assert.match(source, /createVaultRecordsClient/, "the vault page creates its record clients through the shared transport");
assert.doesNotMatch(source, /["'](POST|PUT|DELETE|PATCH)["']/, "the vault page still names no HTTP write verb directly");
assert.doesNotMatch(source, /\/api\/vaults\//, "the vault page still reaches no record route directly");
// A write only ever leaves as what the session sealed, never the plaintext object built for it.
assert.match(source, /await session\.encryptEntry\(entryId, plain\)/, "an entry is sealed before anything is sent");
assert.match(source, /await session\.encryptNote\(noteId, plain\)/, "same for a note");
assert.match(source, /entriesClient\.create\(vaultIdentifier, entryId, envelope\)/, "a created entry is sent as its sealed envelope");
assert.match(source, /notesClient\.create\(vaultIdentifier, noteId, envelope\)/, "a created note is sent as its sealed envelope");
assert.doesNotMatch(source, /entriesClient\.create\([^)]*\bplain\b/, "the plaintext entry object never reaches the transport call");
assert.doesNotMatch(source, /notesClient\.create\([^)]*\bplain\b/, "the plaintext note object never reaches the transport call");
// Editing and deleting exist now, but only after looking the record's current revision up in the write store —
// never against the read-only snapshot's own (nonexistent) revision — and an edit's envelope is held to the
// same "never the plaintext" rule as a create's.
assert.match(source, /entriesClient\.update\(vaultIdentifier, entryId, editingRevision, envelope\)/, "an edit is sent as its sealed envelope, conditioned on the looked-up revision");
assert.match(source, /entriesClient\.remove\(vaultIdentifier, current\.recordId, current\.revision\)/, "a delete is conditioned on a freshly looked-up revision, never a stale one");
assert.match(source, /notesClient\.update\(vaultIdentifier, noteId, editingRevision, envelope\)/, "same for editing a note");
assert.match(source, /notesClient\.remove\(vaultIdentifier, current\.recordId, current\.revision\)/, "same for deleting a note");
assert.doesNotMatch(source, /entriesClient\.update\([^)]*\bplain\b/, "the plaintext entry object never reaches an update call either");
assert.doesNotMatch(source, /notesClient\.update\([^)]*\bplain\b/, "the plaintext note object never reaches an update call either");
// A document's metadata record follows the exact same "sealed, never plaintext" rule. Editing and
// replacing a document also go through update (behavioural tests above); the content upload/download never
// goes through vault-records-transport at all.
assert.match(source, /await session\.encryptDocumentMetadata\(documentId, plain\)/, "a document's metadata is sealed before anything is sent");
assert.match(source, /documentsClient\.create\(vaultIdentifier, documentId, envelope, uploaded\.contentId\)/, "a created document's sealed metadata is sent with its opaque content reference");
assert.match(source, /documentsClient\.remove\(vaultIdentifier, current\.recordId, current\.revision, guidToIdentifier\(target\.contentId\)\)/, "deleting a document is conditioned on a freshly looked-up revision and its content reference");
assert.doesNotMatch(source, /documentsClient\.create\([^)]*\bplain\b/, "the plaintext document object never reaches the transport call");
// Resolving a 409 conflict with a choice in the interface is not implemented yet: a refused write fails with a
// message, never a silent overwrite and never a guess at which version the owner wants.
assert.match(source, /VaultRecordConflictError/, "a 409 is told apart from an ordinary transport failure");
for (const forbidden of ["innerHTML", "outerHTML", "insertAdjacentHTML", "document.write", "eval(", "new Function", "localStorage", "sessionStorage", "indexedDB", "document.cookie", "console."]) {
    assert.equal(source.includes(forbidden), false, `the vault page must not contain ${forbidden}`);
}

// T6 (código de configuração recolhido), T7 (passkey primeiro) e T9 (indicador de passos)

{
    // o convite está recolhido e já não é «required» (um campo obrigatório dentro de um
    // <details> fechado bloqueia o envio sem mostrar nada). Sem convite nem código de configuração, o registo abre o campo do convite e diz o que falta.
    const context = vault({ account: account({ signed: false }), pathname: "/criar-conta" });
    await context.coordinator.ready;
    assert.equal(context.el("register-invite-details").open, false, "recolhido ao início");
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "synthetic-account-password";
    context.el("register-credentials").emit("submit");
    await flush();
    assert.equal(context.account.calls.some(call => call.startsWith("register:")), false, "sem código não há pedido ao servidor");
    assert.equal(stepOf(context), "register-credentials");
    assert.equal(context.el("register-invite-details").open, true, "o campo abre-se");
    assert.equal(context.doc.activeElement, context.el("register-invite-code"), "com o foco nele");
    assert.match(context.el("signin-error").text, /código do convite/);
    assert.equal(context.el("register-invite-code").getAttribute("aria-describedby"), ERROR_ID);
    assert.equal(context.el("register-password").value, "synthetic-account-password", "o utilizador não tem de reescrever a password da conta");
}

{
    // sem PublicKeyCredential não há botão de passkey e o email é a primeira ação.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    assert.equal(context.el("login-passkey").hidden, true, "sem suporte, sem passkey");
    assert.equal(context.el("email-continue").className, "pv-button pv-button--primary", "o email passa a ser a ação principal");
}

{
    // com suporte, a passkey vem primeiro e é a ação principal; «Continuar» com email passa a secundária.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar", passkeys: true });
    await context.coordinator.ready;
    assert.equal(context.el("login-passkey").hidden, false);
    assert.equal(context.el("email-continue").className, "pv-button");
}

{
    // o indicador de passos acompanha o registo e deixa de contar quando chega à passkey opcional.
    const context = vault({ account: account({ signed: false }), pathname: "/criar-conta" });
    await context.coordinator.ready;
    const [first, second, third] = context.registerSteps;
    const state = item => `${item.getAttribute("aria-current") ?? "-"}/${item.getAttribute("data-state") ?? "-"}`;
    assert.equal(context.el("register-step-text").text, "Passo 1 de 3 · Conta");
    assert.deepEqual([state(first), state(second), state(third)], ["step/todo", "-/todo", "-/todo"]);

    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "synthetic-account-password";
    context.el("register-bootstrap-code").value = "synthetic-bootstrap-code";
    context.el("register-credentials").emit("submit");
    await flush();
    assert.equal(context.el("register-step-text").text, "Passo 2 de 3 · Authenticator");
    assert.deepEqual([state(first), state(second), state(third)], ["-/done", "step/todo", "-/todo"]);

    context.el("enroll-code").value = "123456";
    context.el("register-totp").emit("submit");
    await flush();
    assert.equal(context.el("register-step-text").text, "Passo 3 de 3 · Password principal");
    assert.deepEqual([state(first), state(second), state(third)], ["-/done", "-/done", "step/todo"]);

    context.el("register-master-password").value = "synthetic-master-password";
    context.el("register-master-password-confirm").value = "synthetic-master-password";
    context.el("register-master").emit("submit");
    assert.equal(context.el("register-step-text").text, "Passkey (opcional)");
    assert.deepEqual([state(first), state(second), state(third)], ["-/done", "-/done", "-/done"], "os três passos ficam concluídos");
}

// Registo interrompido entre o Authenticator e a password principal: conta e sessão existem, o cofre não.
// O servidor é quem diz que o cofre falta (GET /api/vault/initialize só responde «pode inicializar» sem cabeçalho);
// a página oferece criá-lo com uma password principal nova em vez de um «Desbloquear» que nunca poderia funcionar.

{
    const context = vault({ account: account({ signed: true, canInitialize: true }), pathname: "/vault" });
    await context.coordinator.ready;
    assert.equal(context.el("local-create").hidden, false, "sem cabeçalho, a página oferece criar o cofre");
    assert.equal(context.el("locked").hidden, true, "o formulário de desbloqueio não é oferecido para um cofre que não existe");
    assert.equal(context.el("local-create-title").text, "Termina a criação do cofre");
    assert.match(context.el("local-create-lead").text, /conta está criada/);
    assert.equal(context.el("local-create-button").text, "Criar cofre");
    assert.equal(context.el("local-create-button").disabled, true, "sem password não há ação");
    assert.equal(context.session.unlocks, 0, "nada foi desbloqueado nem derivado");
    assert.equal(context.account.calls.some(call => call.startsWith("initialize-header")), false, "nada é criado sem a ação do utilizador");
    assert.equal(context.doc.activeElement, context.el("local-create-password"), "o foco vai para o primeiro campo");

    // Passwords diferentes: nada vai ao servidor e os campos ficam vazios.
    context.el("local-create-password").value = "synthetic-master-password";
    context.el("local-create-confirm").value = "another-master-password";
    context.el("local-create-form").emit("submit");
    await flush();
    assert.equal(context.el("local-create-status").text, "As passwords não coincidem.");
    assert.equal(context.account.calls.some(call => call.startsWith("initialize-header")), false);
    assert.equal(context.el("local-create-password").value, "");
    assert.equal(context.el("local-create-confirm").value, "");

    // Passwords iguais: o cabeçalho é criado com a identidade do cofre dada pelo servidor e o cofre abre.
    context.el("local-create-password").value = "synthetic-master-password";
    context.el("local-create-confirm").value = "synthetic-master-password";
    context.el("local-create-form").emit("submit");
    await flush(); await flush();
    assert.deepEqual(context.account.calls.filter(call => call.startsWith("initialize-header")), ["initialize-header:25:16"]);
    assert.equal(context.coordinator.isUnlocked, true, "o cofre recém-criado abre");
    assert.equal(context.el("local-create").hidden, true);
    assert.equal(context.el("content").hidden, false);
    assert.equal(context.el("local-create-password").value, "");
    assert.equal(context.el("local-create-confirm").value, "");
}

{
    // O cofre já existe no servidor (outra aba ou um registo anterior): nunca se oferece criar.
    const context = vault({ account: account({ signed: true, canInitialize: false }), pathname: "/vault" });
    await context.coordinator.ready;
    assert.equal(context.el("local-create").hidden, true);
    assert.equal(context.el("locked").hidden, false, "com cofre, o desbloqueio de sempre");
}

{
    // Corrida: entretanto alguém criou o cabeçalho. O servidor responde que já existe; a página não abre nem sobrescreve
    // nada e volta ao desbloqueio normal, com a explicação.
    for (const initializeStatus of [204, 409]) {
        const context = vault({ account: account({ signed: true, canInitialize: true, initializeStatus }), pathname: "/vault" });
        await context.coordinator.ready;
        context.el("local-create-password").value = "synthetic-master-password";
        context.el("local-create-confirm").value = "synthetic-master-password";
        context.el("local-create-form").emit("submit");
        await flush(); await flush();
        assert.equal(context.session.unlocks, 0, `${initializeStatus}: não se abre um cofre que não foi criado agora`);
        assert.equal(context.el("local-create").hidden, true, `${initializeStatus}: deixa de se oferecer a criação`);
        assert.equal(context.el("locked").hidden, false);
        assert.match(context.el("status").text, /já existe/);
        assert.equal(context.el("local-create-password").value, "");
    }
}

{
    // Falha ao criar: a conta fica como estava, os campos limpos e o utilizador pode tentar outra vez.
    const context = vault({ account: account({ signed: true, canInitialize: true, initializeError: new Error("synthetic failure") }), pathname: "/vault" });
    await context.coordinator.ready;
    context.el("local-create-password").value = "synthetic-master-password";
    context.el("local-create-confirm").value = "synthetic-master-password";
    context.el("local-create-form").emit("submit");
    await flush(); await flush();
    assert.equal(context.coordinator.isUnlocked, false);
    assert.equal(context.el("local-create").hidden, false, "continua a poder tentar");
    assert.match(context.el("local-create-status").text, /Não foi possível criar o cofre/);
    assert.equal(context.el("local-create-password").value, "");
    assert.equal(context.el("local-create-confirm").value, "");
}

{
    // A pessoa nunca fica presa neste ecrã: pode terminar a sessão e a conta continua válida.
    const context = vault({ account: account({ signed: true, canInitialize: true }), pathname: "/vault" });
    await context.coordinator.ready;
    context.el("setup-signout").click();
    await flush();
    assert.ok(context.account.calls.includes("signOut"));
    assert.equal(context.el("local-create").hidden, true);
}

for (const gone of ["data-vault-legacy","data-vault-login-legacy", "data-vault-upgrade-email", "signInLegacyWithCode", "upgradeLegacyAccount", 'navigateTo("/login")']) {
    assert.equal(source.includes(gone), false, `a atualização de conta antiga e o nome /login saíram de vault-page.js (o alias /login só existe em SIGN_IN_ROUTES): ${gone}`);
}
assert.equal(/from ["']gsap/.test(source) || /motion\.js/.test(source), false, "the page takes motion as a dependency and never imports it");

{
    // o código de recuperação de uso único tem o seu próprio título e frase (antes ficavam os do Authenticator).
    const context = vault({ account: account({ signed: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    await loginUntilCode(context);
    assert.equal(context.el("signin-title").text, "Confirma com o Authenticator");
    context.el("recovery-toggle").click();
    assert.equal(context.el("signin-title").text, "Usa um código de recuperação");
    assert.match(context.el("signin-lead").text, /uso único/);
    context.el("login-totp").emit("submit");
    await flush();
    assert.equal(context.el("signin-error").text, "Escreve o código de recuperação.");
    context.el("recovery-toggle").click();
    assert.equal(context.el("signin-title").text, "Confirma com o Authenticator", "voltar ao Authenticator repõe o texto");
}

{
    // gestores de passwords com o email e a password em ecrãs diferentes — o passo da password leva o utilizador
    // (campo fora do ecrã, autocomplete=username) e só enquanto esse passo está à vista.
    const context = vault({ account: account({ signed: false }), pathname: "/entrar" });
    await context.coordinator.ready;
    assert.equal(context.el("account-username-hint").value ?? "", "");
    context.el("account-email").value = "synthetic@example.test";
    context.el("login-email").emit("submit");
    assert.equal(stepOf(context), "login-password");
    assert.equal(context.el("account-username-hint").value, "synthetic@example.test");
    context.el("login-change-email").click();
    assert.equal(context.el("account-username-hint").value, "", "ao alterar o email o campo esvazia");
    context.el("login-email").emit("submit");
    context.el("account-password").value = "synthetic-account-password";
    context.el("login-password").emit("submit");
    await flush();
    assert.equal(stepOf(context), "login-totp");
    assert.equal(context.el("account-username-hint").value, "", "no passo do código já não há par para guardar");
}

{
    // a criação do cofre no fim do registo falha (rede): em vez de um «Desbloquear» de um cofre que pode não
    // existir, volta-se ao ecrã de criação com o motivo; nada foi criado nem aberto.
    const context = vault({
        account: account({ signed: false, canInitialize: false }), pathname: "/criar-conta", passkeys: true,
        fetchSnapshot: async () => { throw new TypeError("synthetic network failure"); }
    });
    await context.coordinator.ready;
    context.el("register-email").value = "synthetic@example.test";
    context.el("register-password").value = "synthetic-account-password";
    context.el("register-bootstrap-code").value = "synthetic-bootstrap-code";
    context.el("register-credentials").emit("submit");
    await flush();
    context.el("enroll-code").value = "123456";
    context.el("register-totp").emit("submit");
    await flush();
    context.el("register-master-password").value = "synthetic-master-password";
    context.el("register-master-password-confirm").value = "synthetic-master-password";
    context.el("register-master").emit("submit");
    assert.equal(stepOf(context), "register-passkey");
    context.el("passkey-skip").click();
    await flush(); await flush();
    assert.equal(context.session.unlocks, 0);
    assert.equal(context.el("local-create").hidden, false, "volta ao ecrã de criação");
    assert.equal(context.el("locked").hidden, true);
    assert.match(context.el("local-create-status").text, /Não foi possível criar o cofre/);
    assert.equal(context.el("password").value, "");
}

// Uma confirmação assíncrona não pode aplicar alterações depois de bloquear o cofre.
for (const action of ["folder-rename", "folder-delete"]) {
    let answer;
    const pending = new Promise(resolve => { answer = resolve; });
    const context = await openVault({
        entries: [entry("Atlas", undefined, { category: "Trabalho" })],
        promptText: () => pending,
        confirmDiscard: () => pending
    });
    context.nav("folders").click();
    context.tiles()[0].click();
    context.el(action).click();
    await flush();
    context.coordinator.lock();
    answer(action === "folder-rename" ? "Casa" : true);
    await flush();
    assert.equal(context.entriesClient.calls.filter(call => "expectedRevision" in call).length, 0,
        "a late folder confirmation cannot write after lock");
    assert.equal(context.el("title").text, "Passwords");
}

for (const kind of ["entry", "note", "document"]) {
    let answer;
    const pending = new Promise(resolve => { answer = resolve; });
    const context = await openVault({
        entries: [entry("Atlas")], notes: [note("Nota sintética")],
        documents: [documentMetadata("Documento.pdf")], confirmDiscard: () => pending
    });
    if (kind !== "entry") context.nav(kind === "note" ? "notes" : "documents").click();
    context.tiles()[0].click();
    const client = context[kind === "entry" ? "entriesClient" : kind === "note" ? "notesClient" : "documentsClient"];
    context.el(`${kind}-delete`).click();
    await flush();
    const before = client.calls.length;
    context.coordinator.lock(); answer(true);
    await flush();
    assert.equal(client.calls.length, before, "late deletion confirmation cannot even fetch a revision after lock");
}

// Nenhuma saída pode tratar uma confirmação pendente como autorização.
for (const action of ["close", "nav", "new", "search", "lock", "select"]) {
    let answer;
    const pending = new Promise(resolve => { answer = resolve; });
    const context = await openVault({ entries: [entry("Atlas")], confirmDiscard: () => pending });
    context.el("new").click();
    fillEntryForm(context, { name: "Rascunho sintético" });
    if (action === "close") context.el("entry-form-cancel").click();
    if (action === "nav") context.nav("notes").click();
    if (action === "new") context.el("new").click();
    if (action === "search") { context.el("search").value = "Atlas"; context.el("search").input(); }
    if (action === "lock") context.el("lock").click();
    if (action === "select") context.tiles()[0].click();
    assert.equal(context.el("entry-form").hidden, false, `${action} must wait for consent`);
    assert.equal(context.el("entry-form-name").value, "Rascunho sintético");
    answer(false); await flush();
    assert.equal(context.el("entry-form").hidden, false, `${action} cancellation preserves draft`);
    assert.equal(context.coordinator.isUnlocked, true);
}

for (const action of ["close", "nav", "new", "search", "lock", "select"]) {
    let answer;
    const pending = new Promise(resolve => { answer = resolve; });
    const context = await openVault({ entries: [entry("Atlas")], confirmDiscard: () => pending });
    context.el("new").click(); fillEntryForm(context, { name: "Rascunho sintético" });
    if (action === "close") context.el("entry-form-cancel").click();
    if (action === "nav") context.nav("notes").click();
    if (action === "new") context.el("new").click();
    if (action === "search") { context.el("search").value = "Atlas"; context.el("search").input(); }
    if (action === "lock") context.el("lock").click();
    if (action === "select") context.tiles()[0].click();
    answer(true); await flush();
    if (action === "lock") assert.equal(context.coordinator.isUnlocked, false);
    else if (action === "new") assert.equal(context.el("entry-form-name").value, "");
    else assert.equal(context.el("entry-form").hidden, true, `${action} proceeds only after consent`);
    if (action === "nav") assert.equal(context.el("title").text, "Notas");
    if (action === "search") assert.equal(context.el("search").value, "Atlas");
}
{
    const answers = [];
    const context = await openVault({ confirmDiscard: () => new Promise(resolve => answers.push(resolve)) });
    context.el("new").click(); fillEntryForm(context, { name: "Rascunho sintético" });
    context.nav("notes").click(); context.nav("documents").click();
    answers[0](true); await flush();
    assert.equal(context.el("entry-form").hidden, false, "superseded consent cannot navigate");
    answers[1](true); await flush(); assert.equal(context.el("title").text, "Documentos");
}
{
    let answer;
    const context = await openVault({ confirmDiscard: () => new Promise(resolve => { answer = resolve; }) });
    context.el("new").click(); fillEntryForm(context, { name: "Rascunho sintético" });
    context.nav("notes").click(); context.coordinator.lock();
    context.el("password").value = "synthetic-master-password";
    await context.coordinator.unlock();
    await flush();
    context.el("new").click(); fillEntryForm(context, { name: "Novo rascunho sintético" });
    answer(true); await flush();
    assert.equal(context.el("entry-form").hidden, false, "old consent cannot alter a new unlocked session");
    assert.equal(context.el("entry-form-name").value, "Novo rascunho sintético");
}

for (const allow of [false, true]) {
    let answer;
    const context = await openVault({ confirmDiscard: () => new Promise(resolve => { answer = resolve; }) });
    context.el("new").click(); fillEntryForm(context, { name: "Rascunho sintético" });
    const event = context.contentLink.click();
    assert.equal(event.prevented, true, "browser navigation must be stopped synchronously");
    assert.deepEqual(context.navigations, []);
    answer(allow); await flush();
    assert.deepEqual(context.navigations, allow ? ["/account"] : []);
    if (!allow) assert.equal(context.el("entry-form-name").value, "Rascunho sintético");
}
{
    const context = await openVault({});
    assert.equal(context.contentLink.click().prevented, false, "clean navigation preserves the browser default");
}
{
    let answer;
    const context = await openVault({ confirmDiscard: () => new Promise(resolve => { answer = resolve; }) });
    context.el("new").click(); fillEntryForm(context, { name: "Rascunho sintético" });
    context.contentLink.click(); context.coordinator.lock(); answer(true); await flush();
    assert.deepEqual(context.navigations, [], "late consent cannot navigate after lock");
}

{
    const context = await openVault({ entries: [entry("Atlas", undefined, { category: "Trabalho" })], notes: [note("Nota", "Texto", { category: "Casa" })] });
    context.el("new").click();
    const select = context.el("entry-folder-select");
    assert.ok(select.children.some(option => option.textContent === "Trabalho"), "existing entry folders must be selectable");
    select.value = select.children.find(option => option.textContent === "Trabalho").value;
    select.emit("change");
    assert.equal(context.el("entry-form-category").value, "Trabalho");
    assert.equal(context.el("entry-folder-custom").hidden, true);
    select.value = "new"; select.emit("change");
    assert.equal(context.el("entry-folder-custom").hidden, false);
    context.coordinator.lock();
    assert.equal(select.children.length, 0, "lock clears decrypted folder suggestions");
    assert.equal(context.el("entry-form-category").value, "");
}
{
    const context = await openVault({ entries: [entry("Atlas", undefined, { category: "Trabalho" })] });
    context.nav("folders").click();context.tiles()[0].click();context.el("new").click();
    assert.equal(context.el("entry-form-category").value, "Trabalho", "create inside a folder defaults to that folder");
}

{
    const context = await openVault({ entries: [entry("Atlas", undefined, { category: "Trabalho" })] });
    context.nav("notes").click();context.el("new").click();
    const select = context.el("note-folder-select");
    const option = select.children.find(item => item.textContent === "Trabalho");
    assert.ok(option, "notes can reuse an existing folder name");
    select.value = option.value;select.emit("change");
    context.el("note-form-title").value = "Nota sintética";context.el("note-form-title").input();
    context.el("note-form-submit").emit("submit");await flush();
    assert.equal(context.notesClient.calls.find(call => call.envelope && !("expectedRevision" in call)).envelope.plain.category, "Trabalho");
    context.coordinator.lock();assert.equal(select.children.length, 0);
}

// Atalhos de uma só tecla (C copia a password, U o utilizador, N nova entrada): WCAG 2.1.4, só com o foco no componente.
{
    const secret = "synthetic-shortcut-secret";
    const attributesOf = context => [...context.elements.values()].flatMap(element => [...element.attributes.values(), element.title ?? "", ...Object.values(element.dataset)]);
    const open = options => openVault({ entries: [entry("Atlas", "atlas@example.test", { password: secret }), entry("Banco")], ...options });
    const select = (context, index = 0) => { const tile = context.tiles()[index]; tile.click(); tile.focus(); return tile; };
    const press = (context, target, key, extra = {}) => context.el(target).key(key, extra);

    // Com o foco na entrada selecionada, C e U copiam pelo caminho de sempre; o aviso é o de sempre.
    {
        const context = await open({ clipboardGuard: { calls: 0, async clearRecentClipboardHistory() { this.calls += 1; return true; } } });
        select(context);
        const animations = context.motion.calls.length;
        const event = press(context, "list", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, [secret], "C copia a password da entrada selecionada");
        assert.equal(context.clipboardGuard.calls, 1, "o mesmo passo de remover do histórico do Windows");
        assert.equal(context.el("feedback").text, "Password copiada e removida do histórico do Windows.");
        assert.equal(context.el("feedback").className, "pv-feedback is-positive");
        assert.equal(event.prevented, true, "a tecla tratada não faz mais nada no browser");
        assert.equal(context.motion.calls.length, animations, "copiar por atalho não anima");
        assert.equal(showing(context, secret), false, "a password não vai para o documento");
        assert.equal(attributesOf(context).some(value => String(value).includes(secret)), false, "nem para atributos");
        press(context, "list", "U");
        await flush();
        assert.deepEqual(context.clipboard.writes, [secret, "atlas@example.test"], "U copia o utilizador (maiúscula com Caps Lock)");
        context.time.advance(2500);
        assert.equal(context.el("feedback").text, "", "o aviso desaparece sozinho, como no botão");
    }

    // Com o foco no detalhe (um botão do detalhe), as mesmas teclas; um clipboard recusado falha como no botão.
    {
        const context = await open();
        select(context);
        context.el("reveal").focus();
        press(context, "drawer", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, [secret]);
        const refused = await open({ clipboard: { async writeText() { throw new Error("denied"); } } });
        select(refused);
        press(refused, "list", "c");
        await flush();
        assert.equal(refused.el("feedback").text, "Não foi possível copiar.");
    }

    // Sem entrada selecionada, ou com o foco noutra entrada que não a selecionada, nenhuma tecla copia.
    {
        const context = await open();
        context.tiles()[0].focus();
        for (const key of ["c", "u", "C", "U"]) press(context, "list", key);
        await flush();
        assert.deepEqual(context.clipboard.writes, [], "sem seleção nada é copiado");
        select(context, 0);
        context.tiles()[1].focus();
        press(context, "list", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, [], "foco numa entrada que não é a selecionada: nada é copiado");
        context.el("drawer-close").click();
        context.tiles()[0].focus();
        press(context, "list", "c");
        press(context, "drawer", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, [], "com o detalhe fechado nada é copiado");
    }

    // Uma nota selecionada não deixa copiar a password da entrada anterior.
    {
        const context = await open({ notes: [note("Cofre de casa", "texto")] });
        select(context);
        context.nav("notes").click();
        context.tiles()[0].click();
        context.tiles()[0].focus();
        press(context, "list", "c");
        context.el("note-edit").focus();
        press(context, "drawer", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, []);
    }

    // Foco num campo de texto, modificadores do browser, composição e repetição: nada acontece.
    {
        const context = await open();
        select(context);
        for (const typing of [{ tagName: "INPUT" }, { tagName: "TEXTAREA" }, { tagName: "SELECT" }, { tagName: "DIV", isContentEditable: true }, { tagName: "DIV", getAttribute: name => (name === "role" ? "textbox" : null) }]) {
            context.doc.activeElement = typing;
            press(context, "list", "c");
            press(context, "drawer", "u");
            press(context, "list", "n");
        }
        context.tiles()[0].focus();
        for (const extra of [{ ctrlKey: true }, { altKey: true }, { metaKey: true }, { ctrlKey: true, altKey: true }, { shiftKey: true }, { isComposing: true }, { keyCode: 229 }, { repeat: true }]) {
            press(context, "list", "c", extra);
            press(context, "list", "n", extra);
        }
        await flush();
        assert.deepEqual(context.clipboard.writes, [], "nenhuma destas combinações copia");
        assert.equal(context.el("entry-form-heading").text, "", "nem abre a nova entrada");
    }

    // Em edição o detalhe não copia, mesmo com o foco num botão do formulário ou na lista.
    {
        const context = await open();
        select(context);
        context.el("entry-edit").click();
        await flush();
        assert.equal(context.el("entry-form-heading").text, "Editar password", "o formulário de edição está mesmo aberto");
        context.el("entry-form-cancel").focus();
        press(context, "drawer", "c");
        context.tiles()[0].focus();
        press(context, "list", "c");
        await flush();
        assert.deepEqual(context.clipboard.writes, [], "com o formulário de edição aberto as teclas não copiam");
    }

    // N: nova entrada, só com o foco na lista, sem animar, e só onde o botão abre uma entrada.
    {
        const context = await open({ notes: [note("Cofre de casa", "texto")] });
        context.tiles()[0].focus();
        const animations = context.motion.calls.length;
        const event = press(context, "list", "n");
        assert.equal(event.prevented, true);
        assert.equal(context.el("entry-form-heading").text, "Nova password", "N abre a nova entrada");
        assert.equal(context.root.dataset.vaultDetail, "open");
        assert.equal(context.motion.calls.length, animations, "abrir por atalho não anima a gaveta");
        context.el("entry-form-cancel").click();
        context.el("new").click();
        assert.ok(context.motion.calls.length > animations, "o botão abre com o movimento de sempre");
        context.el("entry-form-cancel").click();

        context.el("search").focus();
        context.el("search").key("n");
        assert.equal(context.root.dataset.vaultDetail, "closed", "na pesquisa N é só uma letra");

        context.nav("notes").click();
        await flush();
        context.tiles()[0].focus();
        context.el("list").key("n");
        assert.equal(context.root.dataset.vaultDetail, "closed", "em notas N não abre uma entrada");
        context.nav("documents").click();
        await flush();
        context.doc.activeElement = null;
        context.el("list").key("n");
        assert.equal(context.root.dataset.vaultDetail, "closed", "em notas e documentos N não abre uma entrada");
    }

    // Bloqueada a página, as teclas deixam de fazer seja o que for.
    {
        const context = await open();
        select(context);
        context.coordinator.lock();
        press(context, "list", "c");
        press(context, "list", "n");
        await flush();
        assert.deepEqual(context.clipboard.writes, []);
    }
}

console.log("Browser vault page lifecycle tests passed.");
