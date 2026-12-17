// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { hasPermission, hasRecentMfa } from "./api.js";

const labels = {
    pt: {
        loading: "A carregar…", failed: "Não foi possível concluir a operação.", unavailable: "O serviço está temporariamente indisponível.",
        mfa: "Confirma novamente o MFA para esta operação.", noRead: "Esta conta não tem permissão para consultar o beta.",
        noOperate: "Consulta apenas. Esta conta não pode criar nem revogar convites.", saved: "Alteração guardada.",
        usage: "Utilização", accounts: "Contas verificadas", unverified: "Contas por verificar", ceiling: "Teto de contas", pending: "Convites pendentes", used: "Convites usados",
        expired: "Convites expirados", revoked: "Convites revogados", storage: "Armazenamento usado", storageCeiling: "Teto de armazenamento (GB)",
        stopOff: "Registo e uploads abertos", stopOn: "Interruptor de emergência ATIVO: registo e uploads parados",
        stopSet: "Ativar interruptor de emergência", stopClear: "Desativar interruptor de emergência",
        confirmStop: "Parar o registo e os uploads de documentos? Podes desativar o interruptor a qualquer momento.",
        invitations: "Convites", create: "Criar convite", email: "Email do destinatário", label: "Etiqueta (opcional, só para ti, até 64 caracteres)",
        delivery: "Entrega", byEmail: "Enviar por email", byLink: "Mostrar a ligação uma só vez",
        linkOnce: "Ligação do convite. Aparece apenas agora: copia-a e envia-a por outro canal. Não fica guardada nem pode ser mostrada de novo.",
        copy: "Copiar ligação", dismiss: "Já copiei, fechar", sent: "Convite criado e email colocado na fila de envio.",
        empty: "Ainda não há convites.", status: "Estado", createdUtc: "Criado", expiresUtc: "Expira", account: "Conta",
        pendingS: "Pendente", usedS: "Usado", expiredS: "Expirado", revokedS: "Revogado",
        revoke: "Revogar", resend: "Reenviar", confirmRevoke: "Revogar este convite? O código deixa de funcionar de imediato.",
        resendEmail: "Email para reenviar (cria um novo convite e revoga este)", send: "Reenviar",
        limits: "Limites do beta", save: "Guardar limites", audit: "Auditoria recente",
        confirmRenew: "Renovar a demonstração desta conta?", previous: "Anterior", next: "Seguinte", date: "Data", action: "Ação",
        "account-ceiling-reached": "O teto de contas ativas foi atingido. Aumenta o teto ou espera que haja vagas antes de convidar mais pessoas.",
        "registration-stopped": "O interruptor de emergência está ativo: não é possível criar convites enquanto o registo estiver parado.",
        "email-queue-full": "A fila de emails está cheia. O convite não foi criado; tenta mais tarde ou usa a ligação de uso único.",
        "invite-not-pending": "Este convite já não está pendente.", "invite-not-replaceable": "Só se reenvia um convite ainda pendente.",
        "invalid-request": "Verifica o email e a etiqueta.", "invalid-limits": "Valores de limite inválidos.",
        "demo-term-changed": "O prazo mudou entretanto. Recarrega a lista.", "recent-mfa-required": "Confirma novamente o MFA para esta operação."
    },
    en: {
        loading: "Loading…", failed: "The operation could not be completed.", unavailable: "The service is temporarily unavailable.",
        mfa: "Confirm MFA again for this operation.", noRead: "This account cannot read the beta controls.",
        noOperate: "Read only. This account cannot create or revoke invitations.", saved: "Change saved.",
        usage: "Usage", accounts: "Verified accounts", unverified: "Unverified accounts", ceiling: "Account ceiling", pending: "Pending invitations", used: "Used invitations",
        expired: "Expired invitations", revoked: "Revoked invitations", storage: "Storage used", storageCeiling: "Storage ceiling (GB)",
        stopOff: "Registration and uploads open", stopOn: "Emergency stop ACTIVE: registration and uploads halted",
        stopSet: "Turn on emergency stop", stopClear: "Turn off emergency stop",
        confirmStop: "Stop registration and document uploads? You can turn the switch off at any time.",
        invitations: "Invitations", create: "Create invitation", email: "Recipient email", label: "Label (optional, for you only, up to 64 characters)",
        delivery: "Delivery", byEmail: "Send by email", byLink: "Show the link once",
        linkOnce: "Invitation link. It is shown only now: copy it and send it through another channel. It is not stored and cannot be shown again.",
        copy: "Copy link", dismiss: "Copied, close", sent: "Invitation created and the email was queued.",
        empty: "No invitations yet.", status: "Status", createdUtc: "Created", expiresUtc: "Expires", account: "Account",
        pendingS: "Pending", usedS: "Used", expiredS: "Expired", revokedS: "Revoked",
        revoke: "Revoke", resend: "Resend", confirmRevoke: "Revoke this invitation? The code stops working immediately.",
        resendEmail: "Email to resend to (creates a new invitation and revokes this one)", send: "Resend",
        limits: "Beta limits", save: "Save limits", audit: "Recent audit",
        confirmRenew: "Renew this account's demonstration?", previous: "Previous", next: "Next", date: "Date", action: "Action",
        "account-ceiling-reached": "The active account ceiling was reached. Raise the ceiling or wait for free places before inviting more people.",
        "registration-stopped": "The emergency stop is on: invitations cannot be created while registration is halted.",
        "email-queue-full": "The email queue is full. The invitation was not created; try later or use the one-time link.",
        "invite-not-pending": "This invitation is no longer pending.", "invite-not-replaceable": "Only a pending invitation can be resent.",
        "invalid-request": "Check the email and the label.", "invalid-limits": "Invalid limit values.",
        "demo-term-changed": "The term changed meanwhile. Reload the list.", "recent-mfa-required": "Confirm MFA again for this operation."
    }
};

function el(tag, attributes = {}, children = []) {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(attributes)) {
        if (key === "text") node.textContent = String(value ?? "");
        else if (key === "on") for (const [event, handler] of Object.entries(value)) node.addEventListener(event, handler);
        else if (value !== null && value !== false && value !== undefined) node.setAttribute(key, value === true ? "" : String(value));
    }
    for (const child of children.flat()) node.append(child instanceof Node ? child : document.createTextNode(String(child ?? "")));
    return node;
}

export const bytesToGigabytes = bytes => Math.round(bytes / 1e7) / 100;
export const gigabytesToBytes = gigabytes => Math.round(Number(gigabytes) * 1e9);

export function mountInvites(root, { api, locale = "pt", session, onAuthenticationFailure = () => {}, requireMfa = () => {} }) {
    const words = labels[locale] ?? labels.pt, t = key => words[key] ?? key;
    const stamp = value => value ? new Date(value).toLocaleString(locale === "pt" ? "pt-PT" : "en-GB") : "—";
    const canRead = hasPermission(session, 8), canOperate = hasPermission(session, 16), canAudit = hasPermission(session, 32);
    let summary = null, invites = [], audit = [], notice = "", failure = false, busy = false, link = null, resending = null, offset = 0;

    const button = (text, onClick, disabled = false, primary = false) =>
        el("button", { type: "button", class: primary ? "admin-button admin-button-primary" : "admin-button", disabled: busy || disabled, on: { click: onClick } }, [text]);
    const freshMfa = () => { if (hasRecentMfa(session)) return true; notice = t("mfa"); failure = true; requireMfa(); render(); return false; };

    async function load() {
        [summary, invites] = await Promise.all([api.request("/beta/summary"), api.request(`/beta/invites?offset=${offset}&limit=25`)]);
        audit = canAudit ? await api.request("/beta/audit?limit=10") : [];
    }
    async function action(work) {
        if (busy) return;
        busy = true; notice = ""; failure = false; root.setAttribute("aria-busy", "true");
        try { await work(); } catch (error) {
            if (error.status === 401 && error.code !== "recent-mfa-required") { root.replaceChildren(); onAuthenticationFailure(error); return; }
            notice = words[error.code] ?? (error.status === 503 ? t("unavailable") : t("failed")); failure = true;
        } finally { busy = false; root.removeAttribute("aria-busy"); if (root.isConnected) render(); }
    }
    const statusText = status => t(`${status}S`);
    const metric = (label, value) => el("article", { class: "admin-metric" }, [el("p", { text: label }), el("strong", { text: value })]);

    function createForm() {
        const form = el("form", { class: "admin-form", on: { submit: event => {
            event.preventDefault();
            const data = new FormData(event.target), delivery = data.get("delivery") === "link" ? "link" : "email";
            const body = { delivery, label: String(data.get("label") ?? "").trim() || null, email: delivery === "email" ? String(data.get("email") ?? "").trim() : null };
            action(async () => {
                const result = await api.request("/beta/invites", "POST", body, true);
                link = result.link ?? null; notice = link ? "" : t("sent"); failure = false; await load();
            });
        } } }, [
            el("label", { class: "admin-field", for: "invite-email" }, [el("span", { text: t("email") }), el("input", { id: "invite-email", name: "email", type: "email", maxlength: 320, autocomplete: "off" })]),
            el("label", { class: "admin-field", for: "invite-label" }, [el("span", { text: t("label") }), el("input", { id: "invite-label", name: "label", maxlength: 64, autocomplete: "off" })]),
            el("label", { class: "admin-field", for: "invite-delivery" }, [el("span", { text: t("delivery") }), el("select", { id: "invite-delivery", name: "delivery" }, [
                el("option", { value: "email", text: t("byEmail") }), el("option", { value: "link", text: t("byLink") })])]),
            el("button", { type: "submit", class: "admin-button admin-button-primary", disabled: busy || !canOperate, text: t("create") })
        ]);
        return form;
    }

    function linkPanel() {
        if (!link) return [];
        const output = el("input", { class: "admin-link-once", readonly: true, value: link, "aria-label": t("copy"), size: 60 });
        return [el("section", { class: "admin-card", role: "alert" }, [el("p", { text: t("linkOnce") }), output,
            el("div", { class: "admin-editor-actions" }, [
                button(t("copy"), async () => { try { await navigator.clipboard.writeText(link); } catch { output.select(); } }),
                button(t("dismiss"), () => { link = null; render(); })])])];
    }

    function limitsForm() {
        if (!summary) return [];
        return [el("h2", { text: t("limits") }), el("form", { class: "admin-form", on: { submit: event => {
            event.preventDefault();
            if (!freshMfa()) return;
            const data = new FormData(event.target);
            action(async () => {
                await api.request("/beta/limits", "PUT", { maxActiveAccounts: Number(data.get("accounts")), maxStorageBytes: gigabytesToBytes(data.get("storage")) });
                await load(); notice = t("saved");
            });
        } } }, [
            el("label", { class: "admin-field", for: "limit-accounts" }, [el("span", { text: t("ceiling") }), el("input", { id: "limit-accounts", name: "accounts", type: "number", min: 1, max: 25, step: 1, required: true, value: summary.maxActiveAccounts })]),
            el("label", { class: "admin-field", for: "limit-storage" }, [el("span", { text: t("storageCeiling") }), el("input", { id: "limit-storage", name: "storage", type: "number", min: 0.001, max: 15, step: "any", required: true, value: bytesToGigabytes(summary.maxStorageBytes) })]),
            el("button", { type: "submit", class: "admin-button", disabled: busy || !canOperate, text: t("save") })
        ]),
        el("p", { role: "status", class: summary.emergencyStop ? "admin-notice admin-error" : "admin-muted", text: summary.emergencyStop ? t("stopOn") : t("stopOff") }),
        button(summary.emergencyStop ? t("stopClear") : t("stopSet"), () => {
            if (!freshMfa()) return;
            if (!summary.emergencyStop && !window.confirm(t("confirmStop"))) return;
            action(async () => { await api.request("/beta/emergency-stop", "POST", { active: !summary.emergencyStop }); await load(); notice = t("saved"); });
        }, !canOperate)];
    }

    function inviteRows() {
        if (invites.length === 0) return [el("p", { text: t("empty") })];
        const head = el("tr", {}, [t("label").split(" (")[0], t("status"), t("createdUtc"), t("expiresUtc"), t("account"), t("action")].map(text => el("th", { scope: "col", text })));
        const rows = invites.map(item => {
            const actions = [];
            if (item.status === "pending") {
                actions.push(button(t("revoke"), () => { if (window.confirm(t("confirmRevoke"))) action(async () => { await api.request(`/beta/invites/${item.inviteId}/revoke`, "POST", {}); await load(); notice = t("saved"); }); }, !canOperate));
                actions.push(button(t("resend"), () => { resending = resending === item.inviteId ? null : item.inviteId; render(); }, !canOperate));
            }
            const cells = [item.label ?? "—", statusText(item.status), stamp(item.createdUtc), stamp(item.expiresUtc), item.usedByAccountId ?? "—"].map(text => el("td", { text }));
            const row = [el("tr", {}, [...cells, el("td", {}, actions)])];
            if (resending === item.inviteId) row.push(el("tr", {}, [el("td", { colspan: 6 }, [el("form", { class: "admin-form", on: { submit: event => {
                event.preventDefault();
                const email = String(new FormData(event.target).get("email") ?? "").trim();
                action(async () => {
                    const result = await api.request(`/beta/invites/${item.inviteId}/resend`, "POST", { delivery: "email", email }, true);
                    resending = null; link = result.link ?? null; await load(); notice = t("sent");
                });
            } } }, [el("label", { class: "admin-field" }, [el("span", { text: t("resendEmail") }), el("input", { name: "email", type: "email", maxlength: 320, required: true, autocomplete: "off" })]),
                el("button", { type: "submit", class: "admin-button", disabled: busy, text: t("send") })])])]));
            return row;
        }).flat();
        return [el("div", { class: "admin-table-wrap" }, [el("table", { class: "admin-table" }, [el("thead", {}, [head]), el("tbody", {}, rows)])]),
            el("div", { class: "admin-editor-actions" }, [button(t("previous"), () => { offset = Math.max(0, offset - 25); action(load); }, offset === 0),
                button(t("next"), () => { offset += 25; action(load); }, invites.length < 25)])];
    }


    function render() {
        root.replaceChildren();
        if (!canRead) { root.append(el("p", { text: t("noRead") })); return; }
        if (notice) root.append(el("p", { class: failure ? "admin-notice admin-error" : "admin-notice", role: failure ? "alert" : "status", text: notice }));
        if (!canOperate) root.append(el("p", { class: "admin-muted", text: t("noOperate") }));
        if (summary) root.append(el("h2", { text: t("usage") }), el("div", { class: "admin-metrics" }, [
            metric(t("accounts"), `${summary.verifiedAccounts ?? summary.activeAccounts} / ${summary.maxActiveAccounts}`),
            metric(t("unverified"), `${summary.unverifiedAccounts ?? 0} / ${summary.maxUnverifiedAccounts ?? "-"}`), metric(t("pending"), summary.pendingInvites), metric(t("used"), summary.usedInvites),
            metric(t("expired"), summary.expiredInvites), metric(t("revoked"), summary.revokedInvites),
            metric(t("storage"), `${bytesToGigabytes(summary.storageBytes)} / ${bytesToGigabytes(summary.maxStorageBytes)} GB`)]));
        root.append(...limitsForm(), el("h2", { text: t("invitations") }), createForm(), ...linkPanel(), ...inviteRows());
        if (canAudit && audit.length) root.append(el("h2", { text: t("audit") }), el("ul", {}, audit.map(entry => el("li", { text: `${stamp(entry.atUtc)} · ${entry.action}` }))));
    }

    if (canRead) { root.append(el("p", { role: "status", text: t("loading") })); action(load); } else render();
}
