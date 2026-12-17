// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Painel administrativo (2026-12-03): contas, acesso e limites, feedback e indicadores. Sem planos, preços nem faturação.
import { AdminApi, AdminApiError, permission, hasPermission, requiresLogin } from "./api.js";
import { lockControls, preventPendingCancel } from "./editor-state.js";
import { mountFeedback } from './feedback.js';
import { mountKpis } from './kpis.js';
import { mountInvites } from './invites.js';
import { mountCustomers } from './customers.js';

const words = {
    pt: {"admin": "Administração", "overview": "Visão Geral", "account": "Conta Administrativa", "kpis": "Indicadores", "feedback": "Feedback e Avaliações", "beta": "Acesso e limites", "customers": "Contas de utilizadores", "title": "Administração", "subtitle": "Contas, acesso, quotas técnicas e indicadores. Sem planos nem faturação.", "loading": "A carregar…", "login": "Entrar na administração", "loginHelp": "Usa a tua identidade administrativa e o código da aplicação autenticadora.", "username": "Identificador administrativo", "password": "Password", "code": "Código MFA", "signIn": "Entrar", "signOut": "Sair", "sessionExpired": "A sessão expirou. Entra novamente.", "forbidden": "Não tens permissão para esta operação.", "network": "Não foi possível confirmar o resultado. Verifica a ligação e repete o mesmo pedido para o tentar de forma segura.", "unavailable": "O serviço está temporariamente indisponível.", "invalid": "Verifica os valores e o código MFA. O pedido não foi aceite.", "conflict": "A configuração mudou noutro pedido. Recarrega antes de continuar.", "failed": "Não foi possível concluir a operação.", "rate": "Demasiados pedidos. Aguarda um minuto e tenta novamente.", "requiredMfa": "Confirma novamente a identidade com o código MFA.", "confirmed": "Identidade confirmada.", "stepup": "Confirmar identidade", "stepupHelp": "Esta operação exige uma confirmação recente com password e código MFA.", "cancel": "Cancelar", "close": "Fechar", "identity": "Identidade", "permissions": "Permissões", "expiry": "Sessão expira", "mfa": "Último MFA", "sessionHelp": "A sessão administrativa é independente das contas de utilizador.", "refresh": "Atualizar sessão", "audit": "Auditoria", "noAudit": "Sem permissão para ler a auditoria.", "empty": "Sem registos.", "language": "Idioma", "toastClose": "Fechar aviso", "skip": "Ir para o conteúdo", "lightMode": "Modo claro", "darkMode": "Modo escuro", "overviewHelp": "Estado do serviço e da capacidade. Os números são agregados, sem dados pessoais.", "noAccess": "Sem permissão de leitura."},
    en: {"admin": "Administration", "overview": "Overview", "account": "Administrative Account", "kpis": "Indicators", "feedback": "Feedback and Ratings", "beta": "Access and limits", "customers": "Customer accounts", "title": "Administration", "subtitle": "Accounts, access, technical quotas and indicators. No plans or billing.", "loading": "Loading…", "login": "Sign in to administration", "loginHelp": "Use your administrative identity and the code from your authenticator app.", "username": "Administrative identifier", "password": "Password", "code": "MFA code", "signIn": "Sign in", "signOut": "Sign out", "sessionExpired": "Your session expired. Sign in again.", "forbidden": "You do not have permission for this operation.", "network": "The result could not be confirmed. Check your connection and repeat the same request to retry safely.", "unavailable": "The service is temporarily unavailable.", "invalid": "Check the values and the MFA code. The request was rejected.", "conflict": "The configuration changed in another request. Reload before continuing.", "failed": "The operation could not be completed.", "rate": "Too many requests. Wait a minute and try again.", "requiredMfa": "Confirm your identity again with the MFA code.", "confirmed": "Identity confirmed.", "stepup": "Confirm identity", "stepupHelp": "This operation requires a recent confirmation with password and MFA code.", "cancel": "Cancel", "close": "Close", "identity": "Identity", "permissions": "Permissions", "expiry": "Session expires", "mfa": "Last MFA", "sessionHelp": "The administrative session is independent from user accounts.", "refresh": "Refresh session", "audit": "Audit", "noAudit": "No permission to read the audit.", "empty": "No records.", "language": "Language", "toastClose": "Dismiss notice", "skip": "Skip to content", "lightMode": "Light mode", "darkMode": "Dark mode", "overviewHelp": "Service and capacity status. Numbers are aggregated, with no personal data.", "noAccess": "No read permission."}
};

function element(tag, attributes = {}, children = []) {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(attributes)) {
        if (key === "on") for (const [event, handler] of Object.entries(value)) node.addEventListener(event, handler);
        else if (key === "class") node.className = value;
        else if (key === "text") node.textContent = String(value ?? "");
        else if (value !== false && value != null) node.setAttribute(key, value === true ? "" : String(value));
    }
    for (const child of children) if (child != null) node.append(child);
    return node;
}

export function mountDashboard(root, api = new AdminApi()) {
    let locale = "pt", session = null, view = "overview", audits = [], notice = null, busy = false, initial = true, theme = "dark";
    const t = key => words[locale][key] ?? key;
    const allowed = flag => hasPermission(session, flag);
    const date = value => value ? new Intl.DateTimeFormat(locale === "pt" ? "pt-PT" : "en-GB", { dateStyle: "medium", timeStyle: "short", timeZone: "UTC" }).format(new Date(value)) + " UTC" : "—";
    const button = (label, action, primary = false, disabled = false) => element("button", { type: "button", class: primary ? "admin-button admin-button-primary" : "admin-button", disabled: disabled || busy, on: { click: action } }, [label]);
    const text = (label, className = "admin-muted") => element("p", { class: className, text: label });
    const card = (title, children) => element("section", { class: "admin-card" }, [element("h2", { text: title }), ...children]);
    function errorMessage(error) {
        if (error.code === "invalid-admin-credentials") return t("invalid");
        if (error.code === "recent-mfa-required") return t("requiredMfa");
        return t(({ 0: "network", 400: "invalid", 401: "sessionExpired", 403: "forbidden", 404: "failed", 409: "conflict", 429: "rate", 503: "unavailable" })[error.status] ?? "failed");
    }
    async function run(action) {
        if (busy) return;
        busy = true; root.setAttribute("aria-busy", "true"); lockControls(root);
        try { await action(); }
        catch (error) {
            if (error instanceof AdminApiError && requiresLogin(error) && session) { session = null; audits = []; api.clear(); }
            notice = { error: true, message: error instanceof AdminApiError ? errorMessage(error) : t("invalid") };
        }
        finally { busy = false; initial = false; root.removeAttribute("aria-busy"); render(); }
    }
    function feedback(message) { notice = { error: false, message }; }
    function field(label, value, change, options = {}) {
        const id = `admin-${crypto.randomUUID()}`;
        const input = element("input", { id, type: options.type ?? "text", value: value ?? "", required: true, autocomplete: options.autocomplete ?? "off", maxlength: options.maxlength, inputmode: options.inputmode,
            on: { input: event => change(event.target.value) } });
        return element("label", { class: "admin-field", for: id }, [element("span", { text: label }), input]);
    }
    function dialog(title, children) {
        const previous = document.activeElement;
        const node = element("dialog", { class: "admin-dialog", "aria-label": title }, [element("h2", { text: title }), ...children]);
        node.addEventListener("close", () => { node.remove(); previous?.focus(); });
        node.addEventListener("cancel", event => preventPendingCancel(event, busy));
        root.append(node); node.showModal(); return node;
    }
    function mfaFields() {
        let password = "", code = "";
        const passwordField = field(t("password"), "", v => password = v, { type: "password", autocomplete: "current-password", maxlength: "128" });
        const codeField = field(t("code"), "", v => code = v, { type: "text", maxlength: "16", autocomplete: "one-time-code", inputmode: "numeric" });
        return { fields: [text(t("stepupHelp")), passwordField, codeField], verify: async () => {
            await api.request("/auth/step-up", "POST", { password, code }); password = ""; code = "";
            passwordField.querySelector("input").value = ""; codeField.querySelector("input").value = "";
            session = await api.request("/auth/session");
        } };
    }
    function mfaDialog() {
        const mfa = mfaFields(); const node = dialog(t("stepup"), [...mfa.fields, button(t("stepup"), () => { node.close(); run(async () => { await mfa.verify(); feedback(t("confirmed")); }); }, true), button(t("cancel"), () => node.close())]);
    }
    function overviewView() {
        const container = element("div", { class: "kpis-admin", "data-kpis-admin": "" });
        if (!allowed(8)) return [text(t("noAccess"))];
        queueMicrotask(() => { if (container.isConnected) mountKpis(container, { api, locale, session, requireMfa: mfaDialog, onAuthenticationFailure: error => run(async () => { throw error; }) }); });
        return [text(t("overviewHelp")), container];
    }
    function accountView() {
        const permissions = Object.entries({ AdminRead: 1, CustomerSupportRead: 8, CustomerSupportOperate: 16, AuditRead: 32 }).filter(([, flag]) => allowed(flag)).map(([name]) => name).join(", ");
        return [card(t("identity"), [text(session.administratorId, "admin-mono"), text(`${t("permissions")}: ${permissions}`), text(`${t("expiry")}: ${date(session.expiresUtc)}`), text(`${t("mfa")}: ${date(session.mfaUtc)}`), text(t("sessionHelp")),
            button(t("refresh"), () => run(async () => session = await api.request("/auth/session"))), button(t("stepup"), () => mfaDialog())]),
            card(t("audit"), [allowed(permission.audit) ? button(t("audit"), () => run(async () => audits = await api.request("/beta/audit?offset=0&limit=20"))) : text(t("noAudit")),
                ...audits.map(item => text(`${date(item.atUtc)} · ${item.action} · ${item.administratorId ?? "—"}`))])];
    }
    function loginView() {
        let login = "", password = "", code = "";
        const form = element("form", { class: "admin-login-form", on: { submit: e => { e.preventDefault(); run(async () => {
            await api.request("/auth/login", "POST", { login, password, code }); password = ""; code = "";
            session = await api.request("/auth/session"); await api.antiforgery(); notice = null;
        }); } } }, [field(t("username"), "", v => login = v, { type: "text", autocomplete: "username", maxlength: "128" }),
            field(t("password"), "", v => password = v, { type: "password", autocomplete: "current-password", maxlength: "128" }),
            field(t("code"), "", v => code = v, { type: "text", autocomplete: "one-time-code", maxlength: "16", inputmode: "numeric" }),
            element("button", { type: "submit", class: "admin-button admin-button-primary", text: t("signIn") })]);
        return element("main", { id: "admin-main", class: "admin-login", tabindex: "-1" }, [text("POCKETVAULT / ADMIN", "admin-eyebrow"), element("h1", { text: t("login") }), text(t("loginHelp")), form]);
    }
    function mounted(className, attribute, mount, extra = {}) {
        const container = element("div", { class: className, [attribute]: "" });
        queueMicrotask(() => { if (container.isConnected) mount(container, { api, locale, session, onAuthenticationFailure: error => run(async () => { throw error; }), ...extra }); });
        return [container];
    }
    function render() {
        root.replaceChildren(); root.lang = locale === "pt" ? "pt-PT" : "en-GB"; root.dataset.theme = theme;
        document.documentElement.lang = root.lang;
        root.append(element("a", { href: "#admin-main", class: "admin-skip", text: t("skip") }));
        const language = element("select", { "aria-label": t("language"), on: { change: e => { locale = e.target.value; render(); } } }, [element("option", { value: "pt", selected: locale === "pt", text: "Português" }), element("option", { value: "en", selected: locale === "en", text: "English" })]);
        root.append(element("header", { class: "admin-topbar" }, [element("a", { class: "admin-brand", href: "/admin", "data-enhance-nav": "false" }, [element("img", { src: "/images/pocketvault-primary-blue.png", width: "36", height: "36", alt: "" }), element("span", {}, ["PocketVault", element("small", { text: t("admin") })])]),
            element("div", { class: "admin-topbar-actions" }, [language, button(theme === "dark" ? t("lightMode") : t("darkMode"), () => { theme = theme === "dark" ? "light" : "dark"; render(); }),
                session ? button(t("signOut"), () => run(async () => { await api.request("/auth/logout", "POST", {}); api.clear(); session = null; audits = []; notice = null; })) : null].filter(Boolean))]));
        if (notice) root.append(element("div", { class: notice.error ? "admin-toast admin-error" : "admin-toast", role: notice.error ? "alert" : "status" }, [notice.message, element("button", { type: "button", "aria-label": t("toastClose"), text: "×", on: { click: () => { notice = null; render(); } } })]));
        if (initial) { root.append(element("main", { id: "admin-main", class: "admin-login", "aria-busy": "true" }, [element("h1", { text: t("title") }), text(t("loading"), "admin-skeleton")])); return; }
        if (!session) { root.append(loginView()); return; }
        const navigation = element("nav", { class: "admin-nav", "aria-label": t("admin") }, ["overview", ...(allowed(8) ? ["customers", "feedback", "beta"] : []), "account"].map(key => element("button", { type: "button", "aria-current": key === view ? "page" : null, on: { click: () => {
            view = key; render(); root.querySelector("h1")?.focus();
        } } }, [t(key)])));
        const views = {
            overview: overviewView,
            customers: () => mounted("customers-admin", "data-customers-admin", mountCustomers),
            feedback: () => mounted("feedback-admin", "data-feedback-admin", mountFeedback, { requireMfa: mfaDialog }),
            beta: () => mounted("beta-admin", "data-beta-admin", mountInvites, { requireMfa: mfaDialog }),
            account: accountView
        };
        const main = element("main", { id: "admin-main", class: "admin-main", tabindex: "-1" }, [element("div", { class: "admin-heading" }, [text("POCKETVAULT / ADMIN", "admin-eyebrow"), element("h1", { text: t(view), tabindex: "-1" }), text(t("subtitle"))]), ...views[view]()]);
        root.append(element("div", { class: "admin-shell" }, [navigation, main]));
    }
    render();
    run(async () => { try { session = await api.request("/auth/session"); } catch (error) { if (error.status !== 401) throw error; } });
}
