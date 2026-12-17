// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createAccountSession, createVaultApi } from "../auth/account-session.js";
import { createEntryUpload, ENTRY_WRITE_SCOPE } from "../auth/entry-upload.js";
import { ENTRY_WRITES_CONFIGURED } from "../auth/deployment-config.js";
import { createPkceClient } from "../auth/pkce-client.js";
import { CONFIGURED_SERVER_ORIGIN, PUBLIC_CLIENT_ID } from "../auth/server-origin.js";
import { createWorkerMessageRouter } from "./message-router.js";
import { createOffscreenClient } from "./offscreen-client.js";
import { availableVaultModes, createVaultModeStore } from "../mode/vault-mode.js";
import { createAutofillService } from "./autofill-service.js";
import { createSavePromptService } from "../save-prompt/save-prompt-service.js";
import { createNeverList } from "../save-prompt/never-list.js";
import { createInlineMenuClaims } from "./inline-menu-claims.js";
import { createInlineIconRegistration, createInlinePasswordDelivery } from "./inline-icon-wiring.js";
import { SHORTCUT_COMMAND, createShortcutFill } from "./shortcut-fill.js";
import { createCandidateLookup, createCredentialWriter, createSavePromptRegistration } from "./save-prompt-wiring.js";

const api = globalThis.chrome;
if (api?.runtime && api?.storage?.session) {
    const account = createAccountSession({ storage: api.storage, fetch: globalThis.fetch });
    const modeStore = createVaultModeStore({ storage: api.storage });
    let vaultApi = null;
    let pkceClient = null;
    let generation = 0;
    let autofill = null;
    const serverOrigin = CONFIGURED_SERVER_ORIGIN;
    const accountReady = account.initialize();
    void accountReady.catch(() => {});

    function getVaultApi() {
        if (!vaultApi) vaultApi = createVaultApi({ account, fetch: globalThis.fetch, serverOrigin });
        return vaultApi;
    }

    const offscreenUrl = api.runtime.getURL("offscreen/index.html");
    const offscreen = createOffscreenClient({ runtime: api.runtime, offscreen: api.offscreen, getGeneration: () => generation });
    const closeOffscreen = () => offscreen.close();
    async function lockForSignedOutAccount() {
        if ((await account.accountStatus()).status === "SIGNED_OUT") {
            generation++;
            try { await sendOffscreen("LOCK_VAULT"); } catch {}
            await closeOffscreen().catch(() => {});
        }
    }
    const sendOffscreen = (type, fields = {}, create = false) => offscreen.send(type, fields, { create });

    autofill = createAutofillService({
        tabs: api.tabs,
        scripting: api.scripting,
        runtime: api.runtime,
        getGeneration: () => generation,
        getVaultStatus: async () => {
            if (!(await account.getAccessToken())) return { vaultStatus: "LOCKED", generation };
            const status = await sendOffscreen("GET_VAULT_STATUS");
            if (status?.type === "VAULT_STATUS" && Number.isSafeInteger(status.generation) && status.generation >= generation) generation = status.generation;
            return { vaultStatus: status?.state === "UNLOCKED" ? "UNLOCKED" : "LOCKED", generation: status?.generation ?? generation };
        },
        listVaults: async ({ signal, onBytesRead } = {}) => (await getVaultApi()).listVaults({ signal, onBytesRead }),
        listVaultEntryPage: async (vaultId, after, { signal } = {}) => (await getVaultApi()).listVaultEntryPage(vaultId, after, { signal }),
        sendOffscreen: (type, fields) => sendOffscreen(type, fields)
    });

    async function readVaultStatus() {
        if (!(await account.getAccessToken()) || await account.getAccessScope() !== ENTRY_WRITE_SCOPE) return { unlocked: false, vaultId: null };
        const status = await sendOffscreen("GET_VAULT_STATUS");
        if (status?.type === "VAULT_STATUS" && Number.isSafeInteger(status.generation) && status.generation >= generation) generation = status.generation;
        const unlocked = status?.type === "VAULT_STATUS" && status.state === "UNLOCKED" && typeof status.vaultId === "string";
        return { unlocked, vaultId: unlocked ? status.vaultId : null };
    }

    // Builds dormentes não capturam passwords; ligar exige revisão e concessão estreita no servidor.
    let entryWriteAvailable = false;
    const upload = ENTRY_WRITES_CONFIGURED ? createEntryUpload({ account, serverOrigin, getScope: () => account.getAccessScope() }) : null;
    const credentialWriter = createCredentialWriter({ sendOffscreen: (type, fields) => sendOffscreen(type, fields), upload });
    async function refreshEntryWriteCapability() {
        entryWriteAvailable = ENTRY_WRITES_CONFIGURED && await account.getAccessScope() === ENTRY_WRITE_SCOPE;
    }
    const neverList = createNeverList({ storage: api.storage });
    let savePrompt;
    const savePromptRegistration = createSavePromptRegistration({
        scripting: api.scripting, permissions: api.permissions, serverOrigin, isWriteAvailable: () => credentialWriter !== null && entryWriteAvailable,
        onBeforeDisable: () => savePrompt.invalidate()
    });
    savePrompt = createSavePromptService({
        runtime: api.runtime, tabs: api.tabs, neverList, writer: credentialWriter,
        isEnabled: () => savePromptRegistration.isEnabled(),
        isExcludedOrigin: origin => origin === serverOrigin,
        getContext: async () => {
            await accountReady;
            const mode = await modeStore.get();
            const authenticated = !!(await account.getAccessToken());
            const vault = authenticated ? await readVaultStatus() : { unlocked: false, vaultId: null };
            return { mode, authenticated, unlocked: vault.unlocked, vaultId: vault.vaultId, generation };
        },
        findExisting: createCandidateLookup({
            listVaultEntryPage: async (vaultId, after) => (await getVaultApi()).listVaultEntryPage(vaultId, after),
            sendOffscreen: (type, fields) => sendOffscreen(type, fields)
        })
    });
    const inlineIcon = createInlineIconRegistration({ scripting: api.scripting, permissions: api.permissions, serverOrigin });
    const inlineMenuClaims = createInlineMenuClaims({ runtime: api.runtime });
    api.tabs?.onRemoved?.addListener?.(tabId => inlineMenuClaims.release(tabId));
    const deliverInlinePassword = createInlinePasswordDelivery({ tabs: api.tabs });
    void accountReady.then(refreshEntryWriteCapability).then(() => savePromptRegistration.reconcile()).catch(() => {});
    api.permissions?.onRemoved?.addListener?.(() => { void savePromptRegistration.reconcile(); void inlineIcon.reconcile(); });
    void inlineIcon.reconcile();

    // Atalho de teclado «preencher» (ADR-0109): o gesto do utilizador é o comando; o serviço de preenchimento faz o resto.
    const shortcutFill = createShortcutFill({
        autofill, action: api.action, openPopup: () => api.action.openPopup(),
        getContext: async () => {
            await accountReady;
            if (!(await account.getAccessToken())) return { authenticated: false, unlocked: false, vaultId: null };
            const status = await sendOffscreen("GET_VAULT_STATUS");
            if (status?.type === "VAULT_STATUS" && Number.isSafeInteger(status.generation) && status.generation >= generation) generation = status.generation;
            if (status?.type !== "VAULT_STATUS" || status.state !== "UNLOCKED") return { authenticated: true, unlocked: false, vaultId: null };
            if (typeof status.vaultId === "string" && status.vaultId) return { authenticated: true, unlocked: true, vaultId: status.vaultId };
            const vaults = await (await getVaultApi()).listVaults();
            return { authenticated: true, unlocked: true, vaultId: Array.isArray(vaults) && vaults.length === 1 && typeof vaults[0]?.vaultId === "string" ? vaults[0].vaultId : null };
        }
    });
    api.commands?.onCommand?.addListener?.(command => { if (command === SHORTCUT_COMMAND) void shortcutFill.run(); });

    const handlers = {
        SAVE_PROMPT_SETTINGS: async () => {
            await accountReady; await refreshEntryWriteCapability();
            return { enabled: await savePromptRegistration.isEnabled(), available: credentialWriter !== null && entryWriteAvailable, neverSites: await neverList.list() };
        },
        SAVE_PROMPT_SET_ENABLED: async message => {
            await refreshEntryWriteCapability();
            if (message.enabled) return { state: await savePromptRegistration.enable() };
            await savePromptRegistration.disable();
            savePrompt.invalidate();
            return { state: "DISABLED" };
        },
        SAVE_PROMPT_NEVER_REMOVE: async message => { await neverList.remove(message.host); return { neverSites: await neverList.list() }; },
        INLINE_ICON_SETTINGS: async () => ({ enabled: await inlineIcon.isEnabled(), available: inlineIcon.available }),
        INLINE_ICON_SET_ENABLED: async message => {
            if (message.enabled) return { state: await inlineIcon.enable() };
            await inlineIcon.disable();
            return { state: "DISABLED" };
        },
        INLINE_FILL_PASSWORD: async (message, source) => deliverInlinePassword({ tabId: source?.tabId, password: message.password, documentId: inlineMenuClaims.binding(source)?.topDocumentId }),
        GET_VAULT_MODE: async () => ({ mode: await modeStore.get(), available: availableVaultModes() }),
        SELECT_VAULT_MODE: async (message) => ({ mode: await modeStore.select(message.mode), available: availableVaultModes() }),
        GET_STATUS: async () => { await accountReady; return account.accountStatus(); },
        GET_VAULT_STATUS: async () => {
            await accountReady;
            if (!(await account.getAccessToken())) { await closeOffscreen().catch(() => {}); return { state: "LOCKED", generation }; }
            const status = await sendOffscreen("GET_VAULT_STATUS");
            if (status?.type === "VAULT_STATUS" && Number.isSafeInteger(status.generation) && status.generation >= generation) generation = status.generation;
            return status;
        },
        LIST_VAULTS: async () => {
            await accountReady;
            try { return await (await getVaultApi()).listVaults(); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        LIST_MATCHING_CREDENTIALS: async (message, source) => {
            await accountReady;
            try { return await autofill.listMatchingCredentials(message.vaultId, message.allowSubdomains, { requiredTabId: source?.via === "inline-menu" ? source.tabId : null }); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        FILL_CREDENTIAL: async (message, source) => {
            await accountReady;
            try { return await autofill.fillCredential(message.vaultId, message.entryId, message.allowSubdomains, { requiredTabId: source?.via === "inline-menu" ? source.tabId : null }); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        COPY_CREDENTIAL_PASSWORD: async message => {
            await accountReady;
            try { return await autofill.copyCredentialPassword(message.vaultId, message.entryId, message.allowSubdomains); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        SEARCH_CREDENTIALS: async message => {
            await accountReady;
            try { return await autofill.searchCredentials(message.vaultId, message.query); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        COPY_SEARCH_PASSWORD: async message => {
            await accountReady;
            try { return await autofill.copySearchPassword(message.vaultId, message.entryId); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
        },
        AUTH_START: async () => {
            await accountReady;
            if (!pkceClient) pkceClient = createPkceClient({ identity: api.identity, permissions: api.permissions, storage: api.storage, fetch: globalThis.fetch, runtime: api.runtime, clientId: PUBLIC_CLIENT_ID, account });
            return pkceClient.prepareAuthorization({ serverOrigin, entryWrites: ENTRY_WRITES_CONFIGURED });
        },
        AUTH_COMPLETE: async message => {
            await accountReady;
            if (!pkceClient) pkceClient = createPkceClient({ identity: api.identity, permissions: api.permissions, storage: api.storage, fetch: globalThis.fetch, runtime: api.runtime, clientId: PUBLIC_CLIENT_ID, account });
            const result = await pkceClient.completeAuthorization(message);
            await refreshEntryWriteCapability();
            return result;
        },
        AUTH_CANCEL: async message => {
            if (pkceClient) await pkceClient.cancelAuthorization(message.operationId ?? null);
        },
        AUTH_LOGOUT: async () => {
            await accountReady;
            entryWriteAvailable = false;
            try { await savePromptRegistration.disable(); } catch { /* Falha de scripting não interrompe a limpeza local do logout. */ }
            await pkceClient?.cancelAuthorization(null).catch(() => {});
            autofill.invalidate();
            savePrompt.invalidate();
            generation++;
            try { await sendOffscreen("LOCK_VAULT"); } catch {}
            await closeOffscreen().catch(() => {});
            await account.logout({ revoke: true, serverOrigin });
        },
        PREPARE_VAULT_UNLOCK: async (message, operation) => {
            await accountReady;
            let header;
            try { header = await (await getVaultApi()).getVaultHeader(message.vaultId); }
            catch (error) { await lockForSignedOutAccount(); throw error; }
            if (!operation.isCurrent()) throw new Error("OPERATION_STALE");
            return sendOffscreen("PREPARE_VAULT_UNLOCK", {
                operationId: message.operationId, generation: message.generation, expiresAt: message.expiresAt,
                vaultId: message.vaultId, header
            }, true);
        },
        CANCEL_PREPARED_UNLOCK: async () => {
            try { await sendOffscreen("LOCK_VAULT"); } catch {}
            await closeOffscreen().catch(() => {});
            return { ok: true, state: "LOCKED" };
        },
        VAULT_UNLOCK: async (message) => {
            let password = message.password;
            const pending = sendOffscreen("UNLOCK_VAULT", { generation: message.generation, operationId: message.operationId, password });
            password = "";
            return pending;
        },
        LOCK: async () => {
            try { await sendOffscreen("LOCK_VAULT"); } catch { /* Contexto ausente equivale a LOCKED. */ }
            await closeOffscreen().catch(() => {});
        }
    };

    const router = createWorkerMessageRouter({
        runtime: api.runtime,
        getGeneration: () => generation,
        isInlineMenuEnabled: () => inlineIcon.isEnabled(),
        getMenuBinding: source => inlineMenuClaims.binding(source),
        invalidateGeneration: () => { generation++; autofill.invalidate(); savePrompt.invalidate(); vaultApi?.cancelPending(); },
        handlers
    });

    api.runtime.onMessage.addListener((message, sender, sendResponse) => {
        if (message?.type === "CONTENT_FILL_READY") {
            void autofill.handleContentReady(message, sender).then(sendResponse, () => sendResponse({ ok: false }));
            return true;
        }
        if (inlineMenuClaims.handles(message)) {
            void inlineIcon.isEnabled().catch(() => false).then(enabled => enabled ? inlineMenuClaims.handle(message, sender) : { ok: false, requestId: "" }).then(sendResponse, () => sendResponse({ ok: false, requestId: "" }));
            return true;
        }
        if (message?.type === "SESSION_IDLE_EXPIRED") {
            if (sender?.id !== api.runtime.id || sender.url !== offscreenUrl || sender.tab !== undefined || !Number.isSafeInteger(message.generation) || message.generation < generation) return false;
            generation = Math.max(generation, message.generation) + 1;
            autofill.invalidate();
            savePrompt.invalidate();
            vaultApi?.cancelPending();
            void closeOffscreen().catch(() => {});
            return false;
        }
        // Mensagens do content script e da barra: o serviço valida o remetente (frame de topo ou bar.html).
        if (savePrompt.handles(message)) {
            void savePrompt.handleMessage(message, sender).then(sendResponse, () => sendResponse({ ok: false }));
            return true;
        }
        void router(message, sender).then(sendResponse, () => sendResponse({ ok: false, requestId: "", error: "OPERATION_FAILED" }));
        return true;
    });
}
