// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from "node:assert/strict";
import { createPlanBillingPanel, describePlan, formatQuota, renderPlanBilling } from "../../src/PocketVault.Web/Client/account/plan-billing-panel.js";

// DOM mínimo: o componente só usa createElement(NS), className, textContent, append/prepend/replaceChildren,
// setAttribute, addEventListener, type e disabled. Nada de innerHTML.
class Node {
    constructor(tag) { this.tag = tag; this.className = ""; this.textContent = ""; this.children = []; this.attrs = {}; this.listeners = {}; this.disabled = false; this.dataset = {}; }
    append(...nodes) { this.children.push(...nodes); }
    prepend(...nodes) { this.children.unshift(...nodes); }
    replaceChildren(...nodes) { this.children = nodes; }
    setAttribute(name, value) { this.attrs[name] = String(value); }
    removeAttribute(name) { delete this.attrs[name]; }
    addEventListener(type, listener) { this.listeners[type] = listener; }
    text() { return [this.textContent, ...this.children.map(child => child.text())].join(" ").trim(); }
    find(predicate) { if (predicate(this)) return this; for (const child of this.children) { const hit = child.find(predicate); if (hit) return hit; } return null; }
}
const document = { createElement: tag => new Node(tag), createElementNS: (_ns, tag) => new Node(tag) };
const NOW = new Date("2026-11-05T12:00:00Z");
const paid = (over = {}) => ({ lifetimeLocal: false, proCloud: { active: true, state: "Active", paidThroughUtc: "2026-12-01T00:00:00Z", cancelAtPeriodEnd: false,
    quotaBytes: 5_000_000_000, syncAllowed: true, webReadExportRecovery: false, paymentActionNeeded: false, reviewRequired: false, ...over }, desktopOfflineWindowDays: 7, familyEligible: false });

// Quota em GB decimais (1 GB = 10^9 B) e nunca valores inventados.
assert.equal(formatQuota(5_000_000_000), "5 GB");
assert.equal(formatQuota(15_000_000_000), "15 GB");
assert.equal(formatQuota(0), null);
assert.equal(formatQuota(Number.NaN), null);

{   // Pro Cloud ativo
    const view = describePlan(paid(), NOW);
    assert.equal(view.plan, "Pro Cloud");
    assert.equal(view.state.label, "Em dia");
    assert.equal(view.canManage, true);
    assert.ok(view.rows.some(row => row.label === "Período pago até" && /dezembro de 2026/.test(row.value)));
    assert.ok(view.rows.some(row => row.label === "Quota Cloud contratada" && row.value === "5 GB"));
    assert.ok(view.rows.some(row => row.label === "Utilização efetiva" && /Ainda não disponível/.test(row.value)), "utilização nunca simulada");
}
{   // Free: nenhum botão, nenhuma data nem quota inventadas
    const view = describePlan({ lifetimeLocal: false, proCloud: { active: false, state: "None", quotaBytes: 0 } }, NOW);
    assert.equal(view.plan, "Gratuito");
    assert.equal(view.canManage, false);
    assert.ok(!view.rows.some(row => /Período|termina/.test(row.label)));
    assert.ok(view.rows.some(row => row.value === "Sem Cloud ativa"));
}
{   // Lifetime sem Cloud não ganha Cloud
    const view = describePlan({ lifetimeLocal: true, proCloud: { active: false, state: "None" } }, NOW);
    assert.equal(view.plan, "Lifetime Local");
    assert.ok(view.rows.some(row => row.label === "Lifetime Local" && row.value === "Ativo"));
    assert.equal(view.syncAllowed, false);
}
{   // Pagamento em atraso / falhado
    const view = describePlan(paid({ state: "PaymentPastDue", paymentActionNeeded: true }), NOW);
    assert.equal(view.state.tone, "danger");
    assert.ok(view.notes.some(note => /pagamento falhou/.test(note)));
    assert.equal(describePlan(paid({ state: "Unpaid", paymentActionNeeded: true }), NOW).state.label, "Pagamento falhado");
}
{   // Cancelamento agendado e cancelada: «termina em», acesso mantém-se
    assert.ok(describePlan(paid({ state: "CancelScheduled", cancelAtPeriodEnd: true }), NOW).rows.some(row => row.label === "O acesso termina em"));
    assert.ok(describePlan(paid({ state: "Canceled" }), NOW).rows.some(row => row.label === "O acesso termina em"));
}
{   // Expirada: recuperação de 30 dias e garantia de acesso local
    const view = describePlan(paid({ active: false, state: "Canceled", paidThroughUtc: "2026-11-01T00:00:00Z", quotaBytes: 0, syncAllowed: false, webReadExportRecovery: true }), NOW);
    assert.ok(view.rows.some(row => row.label === "O acesso pago terminou em"));
    assert.ok(view.notes.some(note => /30 dias/.test(note)));
    assert.ok(view.notes.some(note => /cofres locais não dependem/.test(note)));
    assert.equal(view.plan, "Gratuito");
}
{   // Revogado
    assert.equal(describePlan(paid({ active: false, state: "Revoked" }), NOW).state.label, "Acesso revogado");
}
{   // Estado desconhecido nunca vira texto do servidor
    assert.equal(describePlan(paid({ state: "<img src=x onerror=alert(1)>" }), NOW).state.label, "Sem subscrição");
}
{   // Renderização: todo o texto por textContent; botão só com subscrição
    const container = new Node("div");
    renderPlanBilling(document, container, paid(), { onManage: () => {}, now: NOW });
    assert.ok(container.find(node => node.tag === "button" && node.text() === "Gerir subscrição"));
    const free = new Node("div");
    renderPlanBilling(document, free, { lifetimeLocal: false, proCloud: { state: "None" } }, { onManage: () => {}, now: NOW });
    assert.equal(free.find(node => node.tag === "button"), null);
}

function panel(fetchImpl, navigate = () => {}) {
    const status = new Node("p"); const body = new Node("div");
    const root = { dataset: {}, querySelector: selector => selector === "[data-plan-status]" ? status : selector === "[data-plan-body]" ? body : null };
    return { status, body, root, api: createPlanBillingPanel(root, { fetchImpl, navigate, document }) };
}
const json = (body, ok = true, status = 200) => ({ ok, status, json: async () => body });

{   // Falha de rede/503: mensagem honesta, sem dados e sem tocar nos cofres
    const page = panel(async () => json(null, false, 503));
    await page.api.refresh();
    assert.equal(page.root.dataset.planState, "error");
    assert.match(page.status.textContent, /cofres locais não são afetados/);
    assert.equal(page.body.children.length, 0);
}
{   // Sem sessão
    const page = panel(async () => json(null, false, 401));
    await page.api.refresh();
    assert.equal(page.root.dataset.planState, "anonymous");
}
{   // Portal: CSRF + POST e só segue billing.stripe.com
    const calls = []; const visited = [];
    const page = panel(async (path, init = {}) => {
        calls.push([path, init.method ?? "GET", init.headers?.RequestVerificationToken]);
        if (path === "/api/billing/entitlements") return json(paid());
        if (path === "/api/auth/antiforgery") return json({ requestToken: "csrf-token" });
        return json({ portalUrl: "https://billing.stripe.com/p/session/test_x" });
    }, url => visited.push(url));
    await page.api.refresh();
    const button = page.body.find(node => node.tag === "button");
    await button.listeners.click(button);
    assert.deepEqual(visited, ["https://billing.stripe.com/p/session/test_x"]);
    assert.ok(calls.some(([path, method, token]) => path === "/api/billing/portal" && method === "POST" && token === "csrf-token"));
}
{   // URL hostil nunca é seguido
    const visited = [];
    const page = panel(async path => path === "/api/billing/entitlements" ? json(paid())
        : path === "/api/auth/antiforgery" ? json({ requestToken: "t" }) : json({ portalUrl: "https://evil.example/phish" }), url => visited.push(url));
    await page.api.refresh();
    const button = page.body.find(node => node.tag === "button");
    await button.listeners.click(button);
    assert.deepEqual(visited, []);
    assert.match(page.status.textContent, /portal de faturação não está disponível/);
    assert.equal(button.disabled, false);
}
console.log("plan-billing-panel: ok");
