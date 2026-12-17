// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { AccountLockedError, createAccountSession } from "../../src/PocketVault.Web/Client/security/account-session.js";
import { createAccountPageCoordinator } from "../../src/PocketVault.Web/Client/security/account-page.js";
import { drawQr, pathOf, readModules } from "../../src/PocketVault.Web/Client/ui/qr.js";

const ENROLLMENT_ID = "11111111-1111-1111-1111-111111111111";
const rows = size => Array.from({ length: size }, (_, row) => "10".repeat(size).slice(row % 2, (row % 2) + size));
const started = { enrollmentId: ENROLLMENT_ID, secret: "JBSWY3DPEHPK3PXP", uri: "otpauth://totp/PocketVault:Owner?secret=JBSWY3DPEHPK3PXP", qr: rows(21) };

function json(body, status = 200) { return { ok: status >= 200 && status < 300, status, json: async () => body }; }

// A fetch that answers the antiforgery call and records what is posted, in order.
function server(answers) {
    const posts = [];
    return {
        posts,
        fetch: async (path, init = {}) => {
            if (path === "/api/auth/antiforgery") return json({ requestToken: "csrf" });
            posts.push({ path, headers: init.headers, body: init.body === undefined ? undefined : JSON.parse(init.body) });
            const answer = answers[path];
            return typeof answer === "function" ? answer() : answer ?? json(null, 404);
        }
    };
}

// The account layer.
{
    const api = server({ "/api/auth/login/totp": json(null, 204) });
    const account = createAccountSession({ fetch: api.fetch, credentials: undefined });
    await account.signInWithCode("123456");
    assert.deepEqual(api.posts[0].body, { code: "123456" });
    assert.equal(api.posts[0].headers.RequestVerificationToken, "csrf", "a code is posted with the antiforgery token");
}

{
    const wrong = createAccountSession({ fetch: server({ "/api/auth/login/totp": json(null, 401) }).fetch });
    await assert.rejects(() => wrong.signInWithCode("000000"), error => error.message === "Request failed." && !(error instanceof AccountLockedError));
    const locked = createAccountSession({ fetch: server({ "/api/auth/login/totp": json(null, 429) }).fetch });
    await assert.rejects(() => locked.signInWithCode("000000"), AccountLockedError, "a lock is not reported as a wrong code");
}

{
    const api = server({ "/api/auth/totp/enroll/begin": json(started), "/api/auth/totp/enroll/confirm": json(null, 204) });
    const account = createAccountSession({ fetch: api.fetch });
    const result = await account.beginEnrollment("synthetic-bootstrap-secret");
    assert.deepEqual(api.posts[0].body, { secret: "synthetic-bootstrap-secret" });
    assert.equal(result.secret, "JBSWY3DPEHPK3PXP");
    assert.equal(result.qr.length, 21);
    assert.equal(Object.isFrozen(result), true);

    await account.beginEnrollment();
    assert.deepEqual(api.posts[1].body, { secret: null }, "an authenticated session sends no secret");

    await account.confirmEnrollment(ENROLLMENT_ID, "123456");
    assert.deepEqual(api.posts[2].body, { enrollmentId: ENROLLMENT_ID, code: "123456" });
}

{
    // What is shown and drawn must be what the server sends; anything else is refused.
    const bad = [
        { ...started, uri: "https://example.test/otpauth://totp/x" },
        { ...started, uri: "javascript:alert(1)" },
        { ...started, secret: "not base32!" },
        { ...started, enrollmentId: "nope" },
        { ...started, qr: [] },
        { ...started, qr: ["10", "1"] },
        { ...started, qr: ["1x", "01"] },
        { ...started, qr: rows(201) },
        null
    ];
    for (const body of bad) {
        const account = createAccountSession({ fetch: server({ "/api/auth/totp/enroll/begin": json(body) }).fetch });
        await assert.rejects(() => account.beginEnrollment("s"), Error, `refused: ${JSON.stringify(body)?.slice(0, 50)}`);
    }
    const refused = createAccountSession({ fetch: server({ "/api/auth/totp/enroll/begin": json(null, 404) }).fetch });
    await assert.rejects(() => refused.beginEnrollment("wrong"), Error);
}

// The QR drawing.
{
    assert.equal(readModules(rows(21)).length, 21);
    for (const invalid of [null, [], ["1"].concat(["11"]), ["ab", "cd"], rows(201), "1111"]) assert.equal(readModules(invalid), null);

    assert.equal(pathOf(["110", "011"]), "M0 0h2v1h-2zM1 1h2v1h-2z", "each run of dark modules is one segment");
    assert.equal(pathOf(["000"]), "", "an empty row draws nothing");

    class Node {
        constructor(name) { this.name = name; this.attributes = new Map(); this.children = []; }
        setAttribute(key, value) { this.attributes.set(key, value); }
        append(...nodes) { this.children.push(...nodes); }
        replaceChildren(...nodes) { this.children = nodes; }
    }
    const doc = { createElementNS: (namespace, name) => { assert.equal(namespace, "http://www.w3.org/2000/svg"); return new Node(name); } };
    const container = new Node("div");
    assert.equal(drawQr(container, rows(21), doc), true);
    const [svg] = container.children;
    assert.equal(svg.attributes.get("viewBox"), "0 0 21 21");
    assert.equal(svg.attributes.get("role"), "img");
    assert.deepEqual(svg.children.map(child => child.name), ["rect", "path"]);
    assert.equal(svg.children[0].attributes.get("class"), "qr-light", "colour comes from a class, never an inline style");
    assert.equal([...svg.attributes.keys(), ...svg.children.flatMap(child => [...child.attributes.keys()])].includes("style"), false);

    assert.equal(drawQr(container, ["ab"], doc), false, "a malformed matrix draws nothing");
    assert.equal(container.children.length, 0, "and clears what was there");
}

// The account page: registering from a session.
{
    class Element {
        constructor() { this.hidden = false; this.disabled = false; this.value = ""; this.textContent = ""; this.dataset = {}; this.listeners = new Map(); this.attributes = new Map(); this.children = []; }
        addEventListener(type, listener) { this.listeners.set(type, listener); }
        click() { return this.listeners.get("click")?.(); }
        setAttribute(key, value) { this.attributes.set(key, value); }
        getAttribute(key) { return this.attributes.get(key) ?? null; }
        removeAttribute(key) { this.attributes.delete(key); }
        replaceChildren(...nodes) { this.children = nodes; }
        append(...nodes) { this.children.push(...nodes); }
    }
    const names = ["loading", "anonymous", "authenticated", "description", "status", "login", "logout", "bootstrap-submit", "bootstrap-secret", "totp-begin", "enroll", "qr", "totp-secret", "totp-link", "enroll-code", "enroll-confirm"];
    const elements = new Map(names.map(name => [`[data-account-${name}]`, new Element()]));
    const root = { dataset: {}, ownerDocument: { createElementNS: () => new Element() }, querySelector: selector => elements.get(selector) ?? null };
    const at = name => elements.get(`[data-account-${name}]`);

    const calls = [];
    const account = {
        async readSession() { return true; },
        async beginEnrollment(secret) { calls.push(["begin", secret]); return started; },
        async confirmEnrollment(id, code) { calls.push(["confirm", id, code]); },
        async signOut() {}
    };
    const page = createAccountPageCoordinator(root, { account });
    await page.refresh();
    assert.equal(at("authenticated").hidden, false);

    await page.beginEnrollment();
    assert.deepEqual(calls[0], ["begin", undefined], "a session registers without the bootstrap secret");
    assert.equal(at("enroll").hidden, false);
    assert.equal(at("totp-secret").textContent, "JBSW Y3DP EHPK 3PXP");
    assert.equal(at("qr").children.length, 1);

    at("enroll-code").value = "654321";
    await page.confirmEnrollment();
    assert.deepEqual(calls[1], ["confirm", ENROLLMENT_ID, "654321"]);
    assert.equal(at("enroll-code").value, "", "the code leaves the field at once");
    assert.equal(at("enroll").hidden, true, "registered: the QR and the key are gone");
    assert.equal(at("totp-secret").textContent, "");
    assert.match(at("status").textContent, /Authenticator registado/);

    // Signing out closes a registration that was left open.
    await page.beginEnrollment();
    account.readSession = async () => false;
    await page.refresh();
    assert.equal(at("enroll").hidden, true, "no secret stays on a page that is signed out");
    assert.equal(at("totp-secret").textContent, "");
}

console.log("Authenticator tests passed.");
