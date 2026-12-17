// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import { createAccountPageCoordinator } from "../../src/PocketVault.Web/Client/security/account-page.js";
import { createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";

class Element {
    constructor() { this.hidden = false; this.disabled = false; this.value = ""; this.textContent = ""; this.dataset = {}; this.listeners = new Map(); }
    addEventListener(type, listener) { this.listeners.set(type, listener); }
    click() { return this.listeners.get("click")?.(); }
    removeEventListener(type, listener) { if (this.listeners.get(type) === listener) this.listeners.delete(type); }
    focus() { this.focused = true; }
}
function view() {
    const elements = new Map(["loading", "anonymous", "authenticated", "description", "status", "logout", "email-settings", "email-confirmation", "email-confirmation-submit", "email-verification-resend"].map(name => [`[data-account-${name}]`, new Element()]));
    return { elements, root: { dataset: {}, querySelector: selector => elements.get(selector) ?? null } };
}
const json = (body, ok = true) => ({ ok, json: async () => body });

{
    const page = view();
    let attempts = 0;
    const coordinator = createAccountPageCoordinator(page.root, { account: {
        readSession: async () => true,
        signOut: async () => { attempts++; if (attempts === 1) throw new Error('offline'); }
    }});
    await coordinator.refresh();
    await coordinator.logout();
    assert.equal(page.root.dataset.accountState, 'authenticated');
    assert.equal(page.elements.get('[data-account-authenticated]').hidden, false);
    assert.match(page.elements.get('[data-account-status]').textContent, /Não foi possível terminar/);
    await coordinator.logout();
    assert.equal(page.root.dataset.accountState, 'anonymous');
}

{
    const page = view();
    const list = new Element();
    list.replaceChildren = (...items) => { list.children = items; };
    const field = new Element();
    page.elements.set("[data-account-recovery-list]", list);
    page.elements.set("[data-account-recovery-totp]", field);
    const confirmation = new Element();
    confirmation.checked = false;
    page.elements.set("[data-account-recovery-confirm]", confirmation);
    page.root.ownerDocument = { createElement: () => new Element() };
    let issued = 0;
    const coordinator = createAccountPageCoordinator(page.root, { account: {
        readSession: async () => true,
        issueRecoveryCodes: async () => { issued++; return ["código-sintético"]; },
        signOut: async () => { throw new Error("offline"); }
    }});
    await coordinator.refresh();
    field.value = "123456";
    await coordinator.generateRecoveryCodes();
    assert.equal(issued, 0, "não substitui códigos sem confirmação explícita");
    assert.equal(field.value, "", "limpa o código mesmo quando falta a confirmação");
    confirmation.checked = true;
    field.value = "123456";
    await coordinator.generateRecoveryCodes();
    assert.equal(issued, 1);
    assert.equal(confirmation.checked, false);
    assert.equal(list.hidden, false);
    await coordinator.logout();
    assert.equal(list.hidden, true);
    assert.deepEqual(list.children, []);
    assert.equal(page.root.dataset.accountState, "authenticated");
}

{
    // Signed out, the page sends the user to the one place that signs in.
    const page = view();
    const coordinator = createAccountPageCoordinator(page.root, { fetch: async path => path === "/api/auth/session" ? json({ authenticated: false }) : json(null, false) });
    await coordinator.refresh();
    assert.equal(page.root.dataset.accountState, "anonymous");
    assert.equal(page.elements.get("[data-account-anonymous]").hidden, false);
    assert.equal(page.elements.get("[data-account-authenticated]").hidden, true);
    assert.equal(page.elements.get("[data-account-email-settings]").hidden, true, "anonymous users cannot see an empty resend action");
    assert.match(page.elements.get("[data-account-description]").textContent, /password e o Authenticator/);
}

{
    // Signed in, and signing out.
    const page = view();
    const calls = [];
    const coordinator = createAccountPageCoordinator(page.root, {
        fetch: async (path, init = {}) => {
            calls.push([path, init]);
            if (path === "/api/auth/session") return json({ authenticated: true });
            if (path === "/api/auth/antiforgery") return json({ requestToken: "csrf" });
            return { ok: true, json: async () => null };
        }
    });
    await coordinator.refresh();
    assert.equal(page.root.dataset.accountState, "authenticated");
    await coordinator.logout();
    assert.equal(page.root.dataset.accountState, "anonymous");
    const logout = calls.find(call => call[0] === "/api/auth/logout");
    assert.equal(logout[1].method, "POST");
    assert.equal(logout[1].headers.RequestVerificationToken, "csrf", "signing out needs the antiforgery token");
}

{
    // A session check that fails is not the same as being signed in.
    const page = view();
    const coordinator = createAccountPageCoordinator(page.root, { fetch: async () => { throw new Error("offline"); } });
    await coordinator.refresh();
    assert.equal(page.root.dataset.accountState, "anonymous");
    assert.match(page.elements.get("[data-account-status]").textContent, /Não foi possível verificar a sessão/);
}

{
    // The account layer exposes account, profile photo, recovery, passkey, and vault-bootstrap operations.
    const account = createAccountSession({ fetch: async () => json(null) });
    assert.deepEqual(Object.keys(account).sort(), [
        "beginEnrollment", "deleteAccount", "listDesktopClients", "revokeDesktopClient", "beginPasskeyRegistration", "beginPasskeySignIn", "beginPasswordSignIn", "beginRegistration",
        "completePasskeyRegistration", "completePasskeySignIn", "completePasswordReset", "completeRecoverySignIn", "completeTotpSignIn", "confirmEmail",
        "confirmEnrollment", "confirmRegistration", "initializeVaultHeader", "issueRecoveryCodes", "readInitialVaultId",
        "readSession", "readVaultSession", "removeProfilePhoto", "replaceProfilePhoto", "requestEmailVerification", "requestPasswordReset", "revokeOtherSessions", "signInWithCode", "signOut"
    ].sort());
}

function recoveryView() {
    const page = view();
    for (const name of ["recovery-list", "recovery-totp", "recovery-confirm", "recovery-hide", "recovery-generate", "totp-begin", "enroll", "qr", "totp-secret", "totp-link", "enroll-code", "enroll-confirm", "enroll-cancel"]) {
        const element = new Element(); element.children = [];
        element.replaceChildren = (...items) => { element.children = items; };
        element.append = (...items) => element.children.push(...items);
        element.setAttribute = (name, value) => { element[name] = value; };
        element.removeAttribute = name => { delete element[name]; };
        page.elements.set(`[data-account-${name}]`, element);
    }
    const win = new EventTarget();
    const makeNode = () => {
        const node = new Element();node.children = [];
        node.setAttribute = (name, value) => { node[name] = value; };
        node.append = (...items) => node.children.push(...items);
        return node;
    };
    page.root.ownerDocument = { createElement: makeNode, createElementNS: makeNode, defaultView: win };
    page.el = name => page.elements.get(`[data-account-${name}]`);
    return page;
}
{
    const page = recoveryView(); let finish;
    const pending = new Promise(resolve => { finish = resolve; });
    let authenticated = true;
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: async () => authenticated, issueRecoveryCodes: () => pending } });
    await coordinator.refresh();page.el("recovery-confirm").checked = true;page.el("recovery-totp").value = "123456";
    const generating = coordinator.generateRecoveryCodes();
    authenticated = false;await coordinator.refresh();finish(["synthetic-recovery-only"]);await generating;
    assert.equal(page.el("recovery-list").hidden, true, "late recovery response cannot reveal codes after sign-out");
    assert.deepEqual(page.el("recovery-list").children, []);
}
{
    const page = recoveryView();let finish;
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: async () => true, signOut: () => new Promise(resolve => { finish = resolve; }) } });
    await coordinator.refresh();page.el("recovery-list").replaceChildren(new Element());page.el("recovery-list").hidden = false;
    page.el("totp-secret").textContent = "synthetic-enrollment-only";
    const signingOut = coordinator.logout();
    assert.equal(page.el("recovery-list").hidden, true, "logout clears codes before waiting for the network");
    assert.equal(page.el("totp-secret").textContent, "");finish();await signingOut;
}

const startedEnrollment = () => ({ enrollmentId: "synthetic-enrollment", secret: "JBSWY3DPEHPK3PXP", uri: "otpauth://totp/Synthetic?secret=JBSWY3DPEHPK3PXP", qr: Array.from({ length: 21 }, () => "0".repeat(21)) });
const flushPage = () => new Promise(resolve => setImmediate(resolve));
{
    const page = recoveryView();let finish;
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: async () => true, beginEnrollment: () => new Promise(resolve => { finish = resolve; }) } });
    await coordinator.refresh();const enrolling = coordinator.beginEnrollment();
    page.root.ownerDocument.defaultView.dispatchEvent(new Event("pagehide"));finish(startedEnrollment());await enrolling;
    assert.equal(page.el("totp-secret").textContent, "");assert.deepEqual(page.el("qr").children, []);
    assert.equal(page.el("totp-link").href, undefined);assert.equal(page.el("enroll").hidden, true);
    assert.equal(page.root.dataset.accountState, "loading");
    const restored = new Event("pageshow");Object.defineProperty(restored, "persisted", { value: true });
    page.root.ownerDocument.defaultView.dispatchEvent(restored);await flushPage();
    assert.equal(page.root.dataset.accountState, "authenticated");assert.equal(page.el("recovery-generate").disabled, false);
    assert.equal(page.el("totp-secret").textContent, "");
}
{
    const page = recoveryView();let finish;let reads = 0;
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: async () => { reads++; return true; }, issueRecoveryCodes: () => new Promise(resolve => { finish = resolve; }) } });
    await coordinator.refresh();page.el("recovery-totp").value = "123456";page.el("recovery-confirm").checked = true;
    const generating = coordinator.generateRecoveryCodes();coordinator.dispose();coordinator.dispose();finish(["synthetic-recovery-only"]);await generating;
    assert.deepEqual(page.el("recovery-list").children, []);assert.equal(page.el("recovery-hide").hidden, true);
    page.el("recovery-generate").click();const restored = new Event("pageshow");Object.defineProperty(restored,"persisted",{ value:true });
    page.root.ownerDocument.defaultView.dispatchEvent(restored);await flushPage();assert.equal(reads,1);
}
{
    const page = recoveryView();const replies=[];
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: () => new Promise(resolve=>replies.push(resolve)) } });
    const first=coordinator.refresh();const second=coordinator.refresh();replies[1](false);await second;replies[0](true);await first;
    assert.equal(page.root.dataset.accountState,"anonymous","older session check cannot authenticate the newer anonymous state");
}
{
    const page = recoveryView();let codeReply,sessionReply,reads=0;
    const coordinator = createAccountPageCoordinator(page.root, { account: { readSession: () => ++reads===1 ? Promise.resolve(true) : new Promise(resolve=>{sessionReply=resolve;}), issueRecoveryCodes: () => new Promise(resolve=>{codeReply=resolve;}) } });
    await coordinator.refresh();page.el("recovery-totp").value="123456";page.el("recovery-confirm").checked=true;
    const generating=coordinator.generateRecoveryCodes();const checking=coordinator.refresh();codeReply(["synthetic-recovery-only"]);await generating;
    assert.equal(coordinator.isBusy,true,"late finally cannot enable controls during a newer session check");
    assert.equal(page.el("recovery-generate").disabled,true);sessionReply(false);await checking;
}
{
    const page = recoveryView();
    const coordinator=createAccountPageCoordinator(page.root,{account:{readSession:async()=>true,beginEnrollment:async()=>startedEnrollment(),issueRecoveryCodes:async()=>["synthetic-recovery-only"]}});
    await coordinator.refresh();await coordinator.beginEnrollment();assert.ok(page.el("totp-secret").textContent.length>0);
    page.el("enroll-cancel").click();assert.equal(page.el("totp-secret").textContent,"");assert.deepEqual(page.el("qr").children,[]);assert.equal(page.el("totp-begin").focused,true);
    page.el("recovery-totp").value="123456";page.el("recovery-confirm").checked=true;await coordinator.generateRecoveryCodes();
    assert.equal(page.el("recovery-hide").hidden,false);page.el("recovery-hide").click();
    assert.equal(page.el("recovery-list").hidden,true);assert.deepEqual(page.el("recovery-list").children,[]);assert.equal(page.el("recovery-generate").focused,true);
}
{
    const page=recoveryView();let finish;
    const coordinator=createAccountPageCoordinator(page.root,{account:{readSession:async()=>true,issueRecoveryCodes:()=>new Promise(resolve=>{finish=resolve;})}});
    await coordinator.refresh();page.el("recovery-confirm").checked=true;page.el("recovery-totp").value="123456";
    page.el("recovery-list").replaceChildren(new Element());page.el("recovery-list").hidden=false;
    const generating=coordinator.generateRecoveryCodes();assert.equal(page.el("recovery-list").hidden,true,"old codes are hidden before a replacement request");
    page.root.isConnected=false;finish(["synthetic-recovery-only"]);await generating;
    assert.deepEqual(page.el("recovery-list").children,[],"detached root cannot receive a late secret");
}

{
    const page=recoveryView();page.elements.set('[data-account-totp-description]',new Element());page.elements.set('[data-account-recovery-prerequisite]',new Element());
    let hasTotp=true,starts=0;
    const coordinator=createAccountPageCoordinator(page.root,{account:{readVaultSession:async()=>({authenticated:true,hasTotp}),beginEnrollment:async()=>{starts++;return startedEnrollment();}}});
    await coordinator.refresh();assert.equal(page.el('totp-begin').hidden,true,'existing authenticator is presented as configured');
    await coordinator.beginEnrollment();assert.equal(starts,0,'configured account cannot start duplicate enrollment');
    hasTotp=false;await coordinator.refresh();assert.equal(page.el('totp-begin').hidden,false);
    assert.equal(page.el('recovery-generate').disabled,true);assert.equal(page.el('recovery-prerequisite').hidden,false);
}
{
    const state=await createAccountSession({fetch:async()=>json({authenticated:true,requiresUpgrade:false,hasTotp:true})}).readVaultSession();
    assert.equal(state.hasTotp,true,'session adapter preserves authoritative MFA state');
}

for (const hasTotp of [undefined, null, "true", 1, true, false]) {
    const state=await createAccountSession({fetch:async()=>json({authenticated:true,hasTotp})}).readVaultSession();
    assert.equal(state.hasTotp,typeof hasTotp==="boolean"?hasTotp:null,"unknown/malformed legacy MFA metadata is not coerced to a configured state");
}

{
    const calls = [];
    const account = createAccountSession({ fetch: async (path, init = {}) => {
        calls.push([path, init]);
        return path === "/api/auth/antiforgery" ? json({ requestToken: "csrf" }) : { ok: true };
    } });
    await account.confirmEmail("A".repeat(43), "verify");
    const confirmation = calls.find(([path]) => path === "/api/auth/email/verify");
    assert.equal(confirmation[1].headers.RequestVerificationToken, "csrf");
    assert.deepEqual(JSON.parse(confirmation[1].body), { token: "A".repeat(43) });
    await account.requestEmailVerification();
    const resend = calls.find(([path]) => path === "/api/auth/email/verification/resend");
    assert.equal(resend[1].headers.RequestVerificationToken, "csrf");
    assert.deepEqual(JSON.parse(resend[1].body), {});
}

{
    const account = createAccountSession({ fetch: async () => json({ authenticated: true, requiresUpgrade: false, emailProofRequired: true }) });
    assert.equal((await account.readVaultSession()).emailProofRequired, true);
}

{
    // Email confirmation consumes the fragment only after removing it from browser history.
    const token = "A".repeat(43);
    const calls = [];
    const location = { hash: `#verify=${token}`, pathname: "/account/recovery", search: "" };
    const page = view();
    let authenticated = true;
    const account = {
        confirmEmail: async (received, purpose) => {
            assert.equal(location.hash, "", "the bearer token must be removed before the request");
            calls.push([received, purpose]);
            authenticated = false;
        },
        readSession: async () => authenticated
    };
    const coordinator = createAccountPageCoordinator(page.root, {
        account,
        location,
        history: { replaceState: (_state, _title, url) => { location.hash = new URL(url, "https://pocketvault.pt").hash; } }
    });
    await coordinator.refresh();
    assert.equal(page.root.dataset.accountState, "authenticated");
    assert.deepEqual(calls, [], "loading a mail scanner preview must not consume the token");
    assert.equal(page.elements.get("[data-account-email-confirmation]").hidden, false);
    await page.elements.get("[data-account-email-confirmation-submit]").click();
    assert.deepEqual(calls, [[token, "verify"]]);
    assert.equal(location.hash, "");
    assert.equal(page.root.dataset.accountState, "anonymous", "confirmation must re-read a session that may have been revoked server-side");
    assert.match(page.elements.get("[data-account-status]").textContent, /confirmado/i);
}

{
    const page = view();
    let calls = 0;
    const coordinator = createAccountPageCoordinator(page.root, {
        account: { readSession: async () => true, requestEmailVerification: async () => { calls++; } }
    });
    await coordinator.refresh();
    await page.elements.get("[data-account-email-verification-resend]").click();
    assert.equal(calls, 1);
    assert.match(page.elements.get("[data-account-status]").textContent, /se houver.*será enviada/i);
}

const source = (await readFile(new URL("../../src/PocketVault.Web/Client/security/account-page.js", import.meta.url), "utf8")) + (await readFile(new URL("../../src/PocketVault.Web/Client/security/account-session.js", import.meta.url), "utf8"));
for (const forbidden of ["localStorage", "sessionStorage", "indexedDB", "document.cookie", "console.", "innerHTML", "eval(", "new Function"]) assert.equal(source.includes(forbidden), false, `account UI must not contain ${forbidden}`);
// The passkey is gone from the client: no WebAuthn call, no credential helper.
for (const gone of ["navigator?.credentials", "navigator.credentials", "credentials.create", "credentials.get", "PublicKeyCredential", "toCreationOptions", "assertionResponse"]) assert.equal(source.includes(gone), false, `the account layer must not contain ${gone}`);
console.log("Browser account UI tests passed.");
