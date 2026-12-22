// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// The account layer authorises one Web vault. Identity receives the account password over
// HTTPS and stores only its hash; the separate master password stays in the browser for local unlock.
// The MK, VEK and plaintext never enter this module or any API request. /account and /vault share this boundary.
import { currentLanguage, t, tf } from "../i18n/i18n.js";
const antiforgeryHeader = "RequestVerificationToken";
const encodeBase64Url = bytes => {
    let binary = "";
    for (const byte of bytes) binary += String.fromCharCode(byte);
    return btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replace(/=+$/g, "");
};

/// Five wrong codes lock the account for a while. The page says so instead of "wrong code",
/// which would invite the sixth.
export class AccountLockedError extends Error {
    constructor() { super("The account is locked."); this.name = "AccountLockedError"; }
}

export class PasskeyUnavailableError extends Error {
    constructor() { super("Passkeys are not configured for this server."); this.name = "PasskeyUnavailableError"; }
}

const OTPAUTH_PREFIX = "otpauth://totp/";

// What registering an authenticator returns: an id, the secret to type, the URI a phone can open, and
// the rows of the QR code. Anything else is refused, since this is shown to the user and drawn.
function readEnrollment(value) {
    const rows = value?.qr;
    const valid = typeof value?.enrollmentId === "string" && /^[0-9a-fA-F-]{36}$/.test(value.enrollmentId)
        && typeof value.secret === "string" && /^[A-Z2-7]{16,64}$/.test(value.secret)
        && typeof value.uri === "string" && value.uri.startsWith(OTPAUTH_PREFIX) && value.uri.length <= 512
        && Array.isArray(rows) && rows.length > 0 && rows.length <= 200 && rows.every(row => typeof row === "string" && row.length === rows.length && /^[01]+$/.test(row));
    if (!valid) throw new Error("Request failed.");
    return Object.freeze({ enrollmentId: value.enrollmentId, secret: value.secret, uri: value.uri, qr: Object.freeze([...rows]) });
}

export function createAccountSession(dependencies = {}) {
    const fetchImpl = dependencies.fetch ?? globalThis.fetch.bind(globalThis);

    async function antiforgery() {
        const response = await fetchImpl("/api/auth/antiforgery", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw new Error("Request failed.");
        const result = await response.json();
        if (typeof result?.requestToken !== "string") throw new Error("Request failed.");
        return result.requestToken;
    }

    async function post(path, body) {
        const token = await antiforgery();
        return await fetchImpl(path, { method: "POST", credentials: "same-origin", cache: "no-store", headers: { [antiforgeryHeader]: token, "Content-Type": "application/json" }, body: body === undefined ? undefined : JSON.stringify(body) });
    }

    /// True when this browser holds a live account session. The cookie is HttpOnly, so the
    /// server is the only one who can say.
    /// As instalações Desktop ligadas à conta (GET /api/auth/desktop/clients); só as ativas, com forma validada.
    async function listDesktopClients() {
        const response = await fetchImpl("/api/auth/desktop/clients", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw new Error("Request failed.");
        const list = await response.json();
        if (!Array.isArray(list)) throw new Error("Request failed.");
        const now = Date.now();
        return list.filter(item => typeof item?.clientId === "string" && /^[0-9a-fA-F-]{36}$/.test(item.clientId)
            && typeof item.displayName === "string" && item.revokedUtc == null && Date.parse(item.expiresUtc) > now)
            .map(item => Object.freeze({ clientId: item.clientId, displayName: item.displayName.slice(0, 128), createdUtc: item.createdUtc }));
    }

    async function revokeDesktopClient(clientId) {
        if (typeof clientId !== "string" || !/^[0-9a-fA-F-]{36}$/.test(clientId)) throw new Error("Request failed.");
        const token = await antiforgery();
        const response = await fetchImpl(`/api/auth/desktop/clients/${clientId}`, { method: "DELETE", credentials: "same-origin", cache: "no-store", headers: { [antiforgeryHeader]: token } });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function replaceProfilePhoto(file) {
        if (!file || typeof file.size !== "number" || file.size < 1 || file.size > 2 * 1024 * 1024)
            throw Object.assign(new Error(t("A fotografia tem de ter entre 1 byte e 2 MiB.")), { status: 413 });
        const token = await antiforgery();
        const response = await fetchImpl("/api/account/profile/photo", {
            method: "PUT", credentials: "same-origin", cache: "no-store", headers: { [antiforgeryHeader]: token }, body: file
        });
        if (!response.ok) {
            let detail = t("Não foi possível guardar a fotografia.");
            try {
                const value = await response.json();
                if (typeof value?.error === "string" && value.error.length <= 240) detail = value.error;
            } catch { }
            throw Object.assign(new Error(detail), { status: response.status });
        }
    }

    async function removeProfilePhoto() {
        const token = await antiforgery();
        const response = await fetchImpl("/api/account/profile/photo", {
            method: "DELETE", credentials: "same-origin", cache: "no-store", headers: { [antiforgeryHeader]: token }
        });
        if (!response.ok) throw Object.assign(new Error(t("Não foi possível remover a fotografia.")), { status: response.status });
    }

    async function readSession() {
        const response = await fetchImpl("/api/auth/session", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw new Error("Request failed.");
        const state = await response.json();
        return state?.authenticated === true;
    }

    async function readVaultSession() {
        const response = await fetchImpl("/api/auth/session", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw new Error("Request failed.");
        const state = await response.json();
        return Object.freeze({ authenticated: state?.authenticated === true, requiresUpgrade: state?.requiresUpgrade === true,
            hasTotp: typeof state?.hasTotp === "boolean" ? state.hasTotp : null,
            emailProofRequired: state?.emailProofRequired === true, emailVerified: state?.emailVerified === true });
    }

    async function readInitialVaultId() {
        const response = await fetchImpl("/api/vault/initialize", { credentials: "same-origin", cache: "no-store" });
        if (!response.ok) throw Object.assign(new Error("Request failed."), { status: response.status });
        const value = await response.json();
        if (value?.canInitialize !== true || typeof value?.vaultId !== "string"
            || !/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/.test(value.vaultId)) throw new Error("Request failed.");
        return value.vaultId;
    }

    async function initializeVaultHeader(header) {
        const response = await post("/api/vault/initialize", {
            formatVersion: header.formatVersion,
            schemaVersion: header.schemaVersion,
            vaultId: encodeBase64Url(header.vaultId),
            kdfAlgorithm: header.kdfAlgorithm,
            kdfMemoryKiB: header.kdfParameters.memoryKiB,
            kdfIterations: header.kdfParameters.iterations,
            kdfParallelism: header.kdfParameters.parallelism,
            salt: encodeBase64Url(header.salt),
            vaultKeyId: encodeBase64Url(header.vaultKeyId),
            wrappedVaultKey: encodeBase64Url(header.wrappedVaultKey)
        });
        if (!response.ok && response.status !== 409) throw new Error("Request failed.");
        return response.status;
    }

    async function signOut() {
        const response = await post("/api/auth/logout");
        if (!response.ok) throw new Error("Request failed.");
    }

    /// A code from the authenticator app opens the account session.
    async function signInWithCode(code) {
        const response = await post("/api/auth/login/totp", { code });
        if (response.status === 429) throw new AccountLockedError();
        if (!response.ok) throw new Error("Request failed.");
    }

    /// Starts registering an authenticator. The bootstrap secret is needed only when there is no session.
    async function beginEnrollment(secret) {
        const response = await post("/api/auth/totp/enroll/begin", { secret: typeof secret === "string" && secret.length > 0 ? secret : null });
        if (!response.ok) throw new Error("Request failed.");
        return readEnrollment(await response.json());
    }

    /// Finishes it with a code from the app just set up, which also signs the caller in.
    /// Substituir o autenticador exige provar o atual (TOTP anterior ou um código de recuperação): uma sessão sozinha não basta.
    async function confirmEnrollment(enrollmentId, code, currentTotpCode, recoveryCode) {
        const response = await post("/api/auth/totp/enroll/confirm", { enrollmentId, code, currentTotpCode, recoveryCode });
        if (!response.ok) throw new Error("Request failed.");
    }

    // Nome e Apelido (P-12): cada parte tem 1 a 64 caracteres depois de aparada, sem controlo nem «@». O servidor valida de novo;
    // aqui evita-se o pedido e a mensagem confusa de «registo recusado» por um nome em falta.
    function registrationName(value) {
        if (typeof value !== "string") throw new Error("Request failed.");
        const name = value.trim().normalize("NFC");
        if (name.length < 1 || name.length > 64 || /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}@]/u.test(name)) throw new Error("Request failed.");
        return name;
    }

    async function beginRegistration(email, password, bootstrapCode, inviteCode, academic, firstName, lastName) {
        if (academic !== undefined && (academic !== true || inviteCode || bootstrapCode)) throw new Error("Request failed.");
        const names = { firstName: registrationName(firstName), lastName: registrationName(lastName) };
        const body = academic === true ? { email, password, academic: true, ...names }
            : inviteCode ? { email, password, inviteCode, ...names } : { email, password, bootstrapCode, ...names };
        const response = await post("/api/auth/register/begin", body);
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (typeof value?.registrationId !== "string" || !/^[0-9a-fA-F-]{36}$/.test(value.registrationId)) throw new Error("Request failed.");
        const enrollment = readEnrollment(value);
        return Object.freeze({ registrationId: value.registrationId, ...enrollment });
    }

    async function confirmRegistration(registrationId, enrollmentId, code) {
        const response = await post("/api/auth/register/confirm", { registrationId, enrollmentId, code, language: currentLanguage() });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function beginPasswordSignIn(email, password) {
        const response = await post("/api/auth/login/password", { email, password });
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (typeof value?.challengeId !== "string" || !/^[0-9a-fA-F-]{36}$/.test(value.challengeId)) throw new Error("Request failed.");
        return value.challengeId;
    }

    async function completeTotpSignIn(challengeId, code) {
        const response = await post("/api/auth/login/totp", { challengeId, code });
        if (response.status === 429) throw new AccountLockedError();
        if (!response.ok) throw new Error("Request failed.");
    }

    async function completeRecoverySignIn(challengeId, code) {
        const response = await post("/api/auth/login/recovery", { challengeId, code });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function revokeOtherSessions() {
        const response = await post("/api/auth/sessions/revoke-others");
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (!Number.isInteger(value?.revoked) || value.revoked < 0) throw new Error("Request failed.");
        return value.revoked;
    }

    /// Eliminação definitiva da conta. Falha com o estado HTTP em `status`, sem corpo nem mensagem do servidor.
    async function deleteAccount({ currentPassword, totpCode, recoveryCode, confirmation }) {
        const response = await post("/api/auth/account/delete", { currentPassword, totpCode, recoveryCode, confirmation });
        if (!response.ok) throw Object.assign(new Error("Request failed."), { status: response.status });
    }

    async function issueRecoveryCodes(totpCode) {
        const response = await post("/api/auth/recovery-codes", { totpCode });
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (!Array.isArray(value?.codes) || value.codes.length !== 8
            || value.codes.some(code => typeof code !== "string" || !/^[A-Za-z0-9_-]{43}$/.test(code)))
            throw new Error("Request failed.");
        return Object.freeze([...value.codes]);
    }

    async function confirmEmail(token, purpose) {
        if (typeof token !== "string" || !/^[A-Za-z0-9_-]{43}$/.test(token)
            || !["verify", "change-email"].includes(purpose)) throw new Error("Request failed.");
        const path = purpose === "verify" ? "/api/auth/email/verify" : "/api/auth/email/change/confirm";
        const response = await post(path, { token });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function requestEmailVerification() {
        const response = await post("/api/auth/email/verification/resend", { language: currentLanguage() });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function requestPasswordReset(email, language = currentLanguage()) {
        const response = await post("/api/auth/password-reset/request", { email, language });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function completePasswordReset(token, newPassword, language = currentLanguage()) {
        const response = await post("/api/auth/password-reset/complete", { token, newPassword, language });
        if (response.status === 400) return false;
        if (!response.ok) throw new Error("Request failed.");
        return true;
    }

    async function beginPasskeyRegistration() {
        const response = await post("/api/auth/passkey/register/begin");
        if (response.status === 503) throw new PasskeyUnavailableError();
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (typeof value?.challengeId !== "string" || !/^[0-9a-fA-F-]{36}$/.test(value.challengeId) || !value.options || typeof value.options !== "object") throw new Error("Request failed.");
        return Object.freeze({ challengeId: value.challengeId, options: value.options });
    }

    async function completePasskeyRegistration(challengeId, credentialJson, currentTotpCode, recoveryCode) {
        const response = await post("/api/auth/passkey/register/complete", { challengeId, credentialJson, currentTotpCode, recoveryCode });
        if (!response.ok) throw new Error("Request failed.");
    }

    async function beginPasskeySignIn() {
        const response = await post("/api/auth/login/passkey/begin");
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        if (typeof value?.challengeId !== "string" || !/^[0-9a-fA-F-]{36}$/.test(value.challengeId) || !value.options || typeof value.options !== "object") throw new Error("Request failed.");
        return Object.freeze({ challengeId: value.challengeId, options: value.options });
    }

    async function completePasskeySignIn(challengeId, credentialJson) {
        const response = await post("/api/auth/login/passkey/complete", { challengeId, credentialJson });
        if (!response.ok) throw new Error("Request failed.");
    }

    // ADR-0111: Google. Os destinos são validados aqui e o servidor só devolve os dois endereços conhecidos.
    const EXTERNAL_PROVIDERS = new Set(["google"]);
    const EXTERNAL_HOSTS = new Set(["accounts.google.com"]);

    async function listExternalProviders() {
        const response = await fetchImpl("/api/auth/external/providers", { credentials: "same-origin", cache: "no-store" });
        if (response.status === 404) return Object.freeze([]);
        if (!response.ok) throw new Error("Request failed.");
        const list = await response.json();
        if (!Array.isArray(list)) throw new Error("Request failed.");
        return Object.freeze(list.filter(item => EXTERNAL_PROVIDERS.has(item?.provider))
            .map(item => Object.freeze({ provider: item.provider, linked: item.linked === true })));
    }

    async function startExternal(provider, purpose, code = "") {
        if (!EXTERNAL_PROVIDERS.has(provider) || !["signin", "link"].includes(purpose)) throw new Error("Request failed.");
        const body = { purpose };
        if (purpose === "link") body.currentTotpCode = String(code).trim();
        const response = await post(`/api/auth/external/${provider}/start`, body);
        if (!response.ok) throw new Error("Request failed.");
        const value = await response.json();
        let url;
        try { url = new URL(value?.url); } catch { throw new Error("Request failed."); }
        if (url.protocol !== "https:" || !EXTERNAL_HOSTS.has(url.hostname)) throw new Error("Request failed.");
        return url.href;
    }

    async function unlinkExternal(provider, code) {
        if (!EXTERNAL_PROVIDERS.has(provider)) throw new Error("Request failed.");
        const response = await post(`/api/auth/external/${provider}/unlink`, { currentTotpCode: String(code).trim() });
        if (!response.ok) throw new Error("Request failed.");
    }

    /// Relé de verificação de passwords expostas (ADR-0113): envia só o prefixo de 5 caracteres; lança em qualquer falha.
    async function pwnedRange(prefix) {
        if (typeof prefix !== "string" || !/^[0-9A-F]{5}$/.test(prefix)) throw new Error("Request failed.");
        const response = await post("/api/account/security/pwned-range", { prefix });
        if (!response.ok) throw new Error("Request failed.");
        const text = await response.text();
        if (text.length > 2 * 1024 * 1024) throw new Error("Request failed.");
        return text;
    }

    return Object.freeze({
        pwnedRange,
        listExternalProviders,
        startExternal,
        unlinkExternal,
        listDesktopClients,
        revokeDesktopClient,
        replaceProfilePhoto,
        removeProfilePhoto,
        readSession,
        readVaultSession,
        readInitialVaultId,
        initializeVaultHeader,
        signInWithCode,
        beginEnrollment,
        confirmEnrollment,
        beginRegistration,
        confirmRegistration,
        beginPasswordSignIn,
        completeTotpSignIn,
        completeRecoverySignIn,
        confirmEmail,
        requestEmailVerification,
        requestPasswordReset,
        completePasswordReset,
        revokeOtherSessions,
        deleteAccount,
        issueRecoveryCodes,
        beginPasskeyRegistration,
        completePasskeyRegistration,
        beginPasskeySignIn,
        completePasskeySignIn,
        signOut
    });
}
