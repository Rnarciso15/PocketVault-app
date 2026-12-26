// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Cliente da partilha direta entre contas (ADR-0100). Toda a criptografia corre aqui: o servidor só recebe chaves públicas, o blob das
// privadas já cifrado e envolventes opacas. As chaves privadas só existem em memória enquanto a sessão do cofre está desbloqueada
// (`wipe()` ao bloquear). Nunca regista nada na consola nem guarda segredos em armazenamento do browser.
import * as envelopes from "@pocketvault/browser-core/sharing/share-envelope";
import * as identities from "@pocketvault/browser-core/sharing/sharing-identity";

const ANTIFORGERY = "RequestVerificationToken";
const encoder = new TextEncoder();
const decoder = new TextDecoder();

export const toBase64 = bytes => { let text = ""; for (const byte of bytes) text += String.fromCharCode(byte); return btoa(text); };
export const fromBase64 = text => Uint8Array.from(atob(text), char => char.charCodeAt(0));

export class SharingClientError extends Error {
    constructor(code, status) { super(code); this.name = "SharingClientError"; this.code = code; this.status = status; }
}

/** Estados do utilizador perante a sua identidade: ready, unavailable (disponível mas não recuperável neste cofre) ou disabled. */
export function createSharingClient({ session, fetchImpl = globalThis.fetch.bind(globalThis), storage = globalThis.localStorage, now = () => Date.now() }) {
    let accountId = null;
    let own = null;          // identidade completa (com privadas) — só em memória
    let ownPublic = null;
    let trust = null;
    let signingKey = null;

    async function antiforgery() {
        const response = await fetchImpl("/api/auth/antiforgery", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw new SharingClientError("request-failed", response.status);
        const result = await response.json();
        if (typeof result?.requestToken !== "string") throw new SharingClientError("request-failed", 0);
        return result.requestToken;
    }

    async function read(path) {
        return fetchImpl(`/api/account/sharing${path}`, { credentials: "same-origin", cache: "no-store" });
    }

    async function write(method, path, body) {
        const token = await antiforgery();
        return fetchImpl(`/api/account/sharing${path}`, {
            method, credentials: "same-origin", cache: "no-store",
            headers: { [ANTIFORGERY]: token, ...(body === undefined ? {} : { "Content-Type": "application/json" }) },
            body: body === undefined ? undefined : JSON.stringify(body)
        });
    }

    const publicOf = identity => ({
        accountId: identity.accountId, signingPublicKey: identity.signing.publicKey, encapsulationPublicKey: identity.encapsulation.publicKey,
        keyVersion: identity.keyVersion, selfSignature: identity.selfSignature
    });

    const parseIdentity = dto => ({
        accountId: dto.accountId, keyVersion: dto.keyVersion, signingPublicKey: fromBase64(dto.signingPublicKey),
        encapsulationPublicKey: fromBase64(dto.encapsulationPublicKey), selfSignature: fromBase64(dto.selfSignature)
    });

    /** Deteta se a funcionalidade existe neste servidor (404 quando desligada) e quem é esta conta. */
    async function detect() {
        try {
            const response = await read("/me");
            if (!response.ok) return null;
            const body = await response.json();
            accountId = String(body.accountId).toLowerCase();
            trust = identities.createContactTrust(identities.createLocalContactStore(accountId, storage));
            return accountId;
        } catch { return null; }
    }

    async function publish(identity, blob) {
        const response = await write("PUT", "/identity", {
            signingPublicKey: toBase64(identity.signing.publicKey), encapsulationPublicKey: toBase64(identity.encapsulation.publicKey),
            keyVersion: identity.keyVersion, selfSignature: toBase64(identity.selfSignature), wrappedPrivate: toBase64(blob)
        });
        if (!response.ok) throw new SharingClientError(response.status === 409 ? "key-version-conflict" : "identity-rejected", response.status);
    }

    async function adopt(identity) {
        wipe(true);
        own = identity;
        ownPublic = publicOf(identity);
        signingKey = await envelopes.importSigningPrivateKey(identity.signing.privateKey, identity.signing.publicKey);
    }

    /**
     * Garante a identidade desta conta com a sessão do cofre desbloqueada: cria-a (e protege-a) na primeira utilização, ou recupera-a
     * do blob cifrado (novo dispositivo, reinstalação, mudança da password). Devolve "ready" ou "unrecoverable" — nunca substitui
     * uma identidade existente em silêncio (rodar é uma ação explícita, `rotateIdentity`).
     */
    async function ensureIdentity() {
        if (own) return "ready";
        if (!accountId && !await detect()) throw new SharingClientError("disabled", 404);
        const response = await read("/identity");
        if (response.status === 404) {
            const fresh = await identities.generateIdentity(accountId, 1);
            await publish(fresh, await session.protectSharingIdentity(fresh));
            await adopt(fresh);
            return "ready";
        }
        if (!response.ok) throw new SharingClientError("request-failed", response.status);
        const dto = await response.json();
        if (typeof dto.wrappedPrivate !== "string") return "unrecoverable";
        const published = parseIdentity(dto);
        try {
            await adopt(await session.recoverSharingIdentity(fromBase64(dto.wrappedPrivate), published));
            return "ready";
        } catch { return "unrecoverable"; }
    }

    /** Nova identidade (versão seguinte). O servidor revoga as partilhas enviadas com a chave anterior. Pede confirmação à interface. */
    async function rotateIdentity() {
        if (!accountId) throw new SharingClientError("disabled", 404);
        const current = await read("/identity");
        const version = current.ok ? (await current.json()).keyVersion + 1 : 1;
        const fresh = await identities.generateIdentity(accountId, version);
        await publish(fresh, await session.protectSharingIdentity(fresh));
        await adopt(fresh);
        await cleanObsolete().catch(() => 0);
        return "ready";
    }

    /** Revisão B7: depois de rodar a identidade, as partilhas recebidas com a chave anterior já não abrem; recusam-se para libertar a quota do remetente. */
    async function cleanObsolete() {
        requireReady();
        let removed = 0;
        for (const share of await list("/shares/received")) {
            if (share.recipientKeyVersion === own.keyVersion) continue;
            if (await act("DELETE", `/shares/received/${share.shareId}`)) removed++;
        }
        return removed;
    }

    const requireReady = () => { if (!own) throw new SharingClientError("identity-unavailable", 0); };

    const ownContactCode = async () => { requireReady(); return identities.contactCode(ownPublic); };

    /** Procura um contacto pelo código; o código autentica a identidade devolvida pelo servidor (que nunca é aceite por si só). */
    async function lookupContact(code) {
        requireReady();
        const parsed = identities.parseContactCode(code);
        if (!parsed) throw new SharingClientError("invalid-code", 0);
        if (parsed.accountId === accountId) throw new SharingClientError("self", 0);
        const response = await read(`/contacts/${parsed.accountId}`);
        if (!response.ok) throw new SharingClientError("contact-unavailable", response.status);
        const identity = parseIdentity(await response.json());
        if (identity.accountId.toLowerCase() !== parsed.accountId || !await identities.verifySelfCertification(identity)
            || !await identities.contactCodeMatches(code, identity))
            throw new SharingClientError("identity-mismatch", 0);
        return describeContact(identity);
    }

    /** Identidade do remetente de uma partilha recebida (sem código): fica por verificar com o número de segurança. */
    async function lookupSender(accountIdOfSender) {
        requireReady();
        const response = await read(`/contacts/${accountIdOfSender}`);
        if (!response.ok) throw new SharingClientError("contact-unavailable", response.status);
        const identity = parseIdentity(await response.json());
        if (identity.accountId.toLowerCase() !== String(accountIdOfSender).toLowerCase() || !await identities.verifySelfCertification(identity))
            throw new SharingClientError("identity-mismatch", 0);
        return describeContact(identity);
    }

    async function describeContact(identity) {
        const evaluation = await trust.evaluate(identity);
        return { identity, state: evaluation.state, safetyNumber: await identities.safetyNumber(ownPublic, identity) };
    }

    /** Só chamar depois de a pessoa confirmar o número de segurança por outro canal. */
    const confirmContact = identity => trust.verify(identity);
    const forgetContact = id => trust.forget(id);

    /** Verificação por colagem: o código de contacto que o remetente comunicou por outro canal tem de corresponder à identidade que o servidor devolve. */
    async function verifySenderByCode(senderAccountId, code) {
        const sender = await lookupSender(senderAccountId);
        if (!await identities.contactCodeMatches(code, sender.identity)) throw new SharingClientError("identity-mismatch", 0);
        await trust.verify(sender.identity);
        return describeContact(sender.identity);
    }

    // As notas podem guardar códigos de recuperação ou PIN: só seguem quando a pessoa o pede.
    function contentOf(entry, includeNotes) {
        const allowed = includeNotes ? ["name", "username", "password", "url", "notes"] : ["name", "username", "password", "url"];
        const content = {};
        for (const key of allowed) if (typeof entry[key] === "string" && entry[key] !== "") content[key] = entry[key];
        return encoder.encode(JSON.stringify(content));
    }

    /** Partilha uma credencial (visualizar e usar). Recusa contactos não verificados ou com identidade alterada. */
    async function shareCredential({ entry, contact, expiresInDays = null, includeNotes = false }) {
        requireReady();
        const fresh = await trust.evaluate(contact.identity);
        if (!trust.canShare(fresh.state)) throw new SharingClientError(fresh.state === "changed" ? "identity-changed" : "contact-unverified", 0);
        const content = contentOf(entry, includeNotes);
        const shareId = crypto.randomUUID();
        // Formato 2: a expiração (segundos Unix) e as versões de chave vão assinadas; o servidor guarda exatamente isto.
        const expiresUnix = expiresInDays ? Math.floor(now() / 1000) + expiresInDays * 86_400 : 0;
        const sealed = await envelopes.seal({
            shareId, ownerAccountId: accountId, recipientAccountId: contact.identity.accountId, itemType: envelopes.ShareItemType.credential,
            itemVersion: 1, content, recipientEncapsulationPublicKey: contact.identity.encapsulationPublicKey, senderSigningKey: signingKey,
            ownerKeyVersion: own.keyVersion, recipientKeyVersion: contact.identity.keyVersion, expiresUnix
        });
        content.fill(0);
        const expiresUtc = expiresUnix ? new Date(expiresUnix * 1000).toISOString() : null;
        const response = await write("POST", "/shares", {
            shareId, recipientAccountId: contact.identity.accountId, itemType: sealed.itemType, itemVersion: sealed.itemVersion,
            ownerKeyVersion: own.keyVersion, recipientKeyVersion: contact.identity.keyVersion, enc: toBase64(sealed.enc),
            wrappedItemKey: toBase64(sealed.wrappedItemKey), nonce: toBase64(sealed.nonce), payload: toBase64(sealed.payload),
            signature: toBase64(sealed.signature), expiresUtc
        });
        if (response.status === 201) return { shareId };
        const code = response.status === 413 ? "storage-quota-exceeded" : response.status === 409 ? "sent-limit-reached" : response.status === 404 ? "recipient-unavailable" : "share-failed";
        throw new SharingClientError(code, response.status);
    }

    const list = async path => {
        const response = await read(path);
        if (!response.ok) throw new SharingClientError("request-failed", response.status);
        return response.json();
    };
    const listSent = () => list("/shares/sent");
    const listReceived = () => list("/shares/received");

    async function act(method, path) {
        const response = await write(method, path);
        if (response.status === 204) return true;
        if (response.status === 404) return false;
        throw new SharingClientError("request-failed", response.status);
    }
    const revoke = shareId => act("DELETE", `/shares/${shareId}`);
    const decline = shareId => act("DELETE", `/shares/received/${shareId}`);
    const accept = shareId => act("POST", `/shares/received/${shareId}/accept`);
    const blockSender = senderId => act("PUT", `/blocks/${senderId}`);
    const unblockSender = senderId => act("DELETE", `/blocks/${senderId}`);
    const listBlocked = () => list("/blocks");

    /** Abre uma partilha recebida. Só com o remetente verificado e a mesma versão de chaves; devolve os campos em memória. */
    async function open(share) {
        requireReady();
        // Revisão B1: a expiração ainda não está assinada, mas o cliente nunca abre o que já expirou segundo o seu relógio.
        if (share.expiresUtc && Date.parse(share.expiresUtc) <= now()) throw new SharingClientError("share-expired", 0);
        const sender = await lookupSender(share.ownerAccountId);
        if (sender.state === "changed") throw new SharingClientError("identity-changed", 0);
        if (sender.state !== "verified") throw new SharingClientError("contact-unverified", 0);
        if (sender.identity.keyVersion !== share.ownerKeyVersion || own.keyVersion !== share.recipientKeyVersion) throw new SharingClientError("keys-outdated", 0);
        let plaintext;
        try {
            plaintext = await envelopes.open({
                format: share.format, shareId: share.shareId, ownerAccountId: share.ownerAccountId, recipientAccountId: accountId,
                itemType: share.itemType, itemVersion: share.itemVersion,
                ownerKeyVersion: share.ownerKeyVersion, recipientKeyVersion: share.recipientKeyVersion,
                expiresUnix: share.expiresUtc ? Math.floor(Date.parse(share.expiresUtc) / 1000) : 0, enc: fromBase64(share.enc), wrappedItemKey: fromBase64(share.wrappedItemKey),
                nonce: fromBase64(share.nonce), payload: fromBase64(share.payload), signature: fromBase64(share.signature)
            }, {
                expectedRecipient: accountId, recipientPrivateKey: own.encapsulation.privateKey, recipientPublicKey: own.encapsulation.publicKey,
                senderSigningPublicKey: sender.identity.signingPublicKey, now: now()
            });
        } catch { throw new SharingClientError("share-invalid", 0); }
        try { return JSON.parse(decoder.decode(plaintext)); } finally { plaintext.fill(0); }
    }

    /** Ao bloquear, terminar a sessão ou expirar: as privadas deixam de existir em memória. */
    function wipe(keepAccount = false) {
        if (own) identities.wipeIdentity(own);
        own = null; ownPublic = null; signingKey = null;
        if (!keepAccount) { accountId = null; trust = null; }
    }

    return Object.freeze({ detect, ensureIdentity, rotateIdentity, ownContactCode, lookupContact, lookupSender, confirmContact, forgetContact, verifySenderByCode, cleanObsolete, blockSender, unblockSender, listBlocked, shareCredential, listSent, listReceived, revoke, decline, accept, open, wipe,
        get ready() { return own !== null; }, get accountId() { return accountId; } });
}
