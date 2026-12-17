// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { test } from "node:test";
import { credentialMatchesPage } from "../src/autofill/site-match.js";

test("site matching is exact by default and permits a real subdomain only by explicit opt-in", () => {
    assert.equal(credentialMatchesPage("https://example.com/login", "https://example.com/account"), true);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://app.example.com/account"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://app.example.com/account", { allowSubdomains: true }), true);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://example-login.com/account"), false);
    assert.equal(credentialMatchesPage("https://example.co.uk/login", "https://app.example.co.uk/account"), false);
    assert.equal(credentialMatchesPage("https://example.co.uk/login", "https://app.example.co.uk/account", { allowSubdomains: true }), true);
    assert.equal(credentialMatchesPage("https://example.co.uk/login", "https://example.co.uk.evil.test/account"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "http://example.com/account"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://user@example.com/account"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://example.com:8443/account"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "https://example.com.evil.test/account", { allowSubdomains: true }), false);
    assert.equal(credentialMatchesPage("https://alice.github.io", "https://bob.github.io", { allowSubdomains: true }), false);
    assert.equal(credentialMatchesPage("https://paypal.com", "https://pаypal.com", { allowSubdomains: true }), false);
});

// ---- Endereços guardados sem esquema, upgrade http->https e «www.» (ADR-0109) ----
test("an address saved without a scheme is read as HTTPS on that exact host", () => {
    assert.equal(credentialMatchesPage("example.com", "https://example.com/login"), true);
    assert.equal(credentialMatchesPage("example.com/entrar?next=1", "https://example.com/conta"), true);
    assert.equal(credentialMatchesPage("Example.COM", "https://example.com/"), true);
    assert.equal(credentialMatchesPage("example.com:8443", "https://example.com:8443/"), true);
    assert.equal(credentialMatchesPage("example.com", "https://example.com:8443/"), false);
    assert.equal(credentialMatchesPage("example.com", "https://app.example.com/"), false);
    assert.equal(credentialMatchesPage("example.com", "https://app.example.com/", { allowSubdomains: true }), true);
    assert.equal(credentialMatchesPage("example.com", "https://example.com.evil.test/"), false);
});

test("things that are not an address are never promoted to one", () => {
    for (const value of ["", "   ", "localhost", "not a url", "javascript:alert(1)", "user@example.com", "//example.com", "ftp://example.com", "example", "exa mple.com", "https://", "a/b.com"]) {
        assert.equal(credentialMatchesPage(value, "https://example.com/"), false, JSON.stringify(value));
    }
    assert.equal(credentialMatchesPage("user:pw@example.com", "https://example.com/"), false);
});

test("a credential saved for http fills the same host over https but an http page never receives anything", () => {
    assert.equal(credentialMatchesPage("http://example.com/login", "https://example.com/login"), true);
    assert.equal(credentialMatchesPage("http://example.com:8080/login", "https://example.com/login"), false);
    assert.equal(credentialMatchesPage("http://example.com/login", "https://example.org/login"), false);
    assert.equal(credentialMatchesPage("http://example.com/login", "http://example.com/login"), false);
    assert.equal(credentialMatchesPage("https://example.com/login", "http://example.com/login"), false);
});

test("www. is the same site as its bare registrable domain, in both directions, but never for public suffixes or lookalikes", () => {
    assert.equal(credentialMatchesPage("https://www.example.com/", "https://example.com/"), true);
    assert.equal(credentialMatchesPage("https://example.com/", "https://www.example.com/"), true);
    assert.equal(credentialMatchesPage("example.com", "https://www.example.com/"), true);
    assert.equal(credentialMatchesPage("https://www.example.com/", "https://app.example.com/"), false);
    assert.equal(credentialMatchesPage("https://www.example.com/", "https://www.example.org/"), false);
    assert.equal(credentialMatchesPage("https://github.io/", "https://www.github.io/"), false);
    assert.equal(credentialMatchesPage("https://www.example.co.uk/", "https://example.co.uk/"), true);
    assert.equal(credentialMatchesPage("https://www.co.uk/", "https://co.uk/"), false);
});
