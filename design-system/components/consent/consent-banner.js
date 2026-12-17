// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Banner de cookies e armazenamento local, partilhado pelas três superfícies (site, Centro de Ajuda, app Web).
// Sem rede, sem cookies, sem dependências: a escolha vive só em localStorage e nunca sai do browser.
export const CONSENT_KEY = "pocketvault.consent";
export const TEXT_VERSION = "2026-11-11";
export const OPTIONAL_CATEGORIES = [];

const ROOT_ID = "pv-consent-root";
const CHOICES = ["accepted", "declined"];

const TEXTS = {
    "pt-PT": {
        title: "Cookies e armazenamento local",
        intro: "Este sítio utiliza apenas armazenamento estritamente necessário ao seu funcionamento. Não recorre a publicidade nem a rastreio. Qualquer funcionalidade facultativa futura só será ativada mediante consentimento.",
        details: "Detalhes",
        necessaryTitle: "Necessários (sempre ativos)",
        optionalTitle: "Facultativos (desativados por omissão)",
        optionalNone: "Atualmente não existem. Caso venham a ser introduzidos, permanecem desativados até ao consentimento do utilizador.",
        currentLabel: "Escolha atual",
        none: "sem escolha registada (apenas o necessário está ativo)",
        accepted: "facultativos aceites",
        declined: "facultativos recusados",
        accept: "Aceitar",
        decline: "Recusar",
        close: "Fechar sem escolher",
        policy: "Política de cookies",
        savedAccepted: "Preferências guardadas: facultativos aceites.",
        savedDeclined: "Preferências guardadas: facultativos recusados.",
        notSaved: " O navegador não permitiu guardar a escolha, que é válida apenas nesta página."
    },
    en: {
        title: "Cookies and local storage",
        intro: "We only use what is strictly necessary for the site to work. No advertising, no tracking. If optional features ever exist, we will only switch them on if you accept.",
        details: "View details",
        necessaryTitle: "Necessary — always on",
        optionalTitle: "Optional — off by default",
        optionalNone: "None in use at the moment. If any are added (for example anonymous visit counts), they stay off until you accept.",
        currentLabel: "Current choice",
        none: "not chosen yet (only what is necessary is on)",
        accepted: "optional accepted",
        declined: "optional rejected",
        accept: "Accept",
        decline: "Reject",
        close: "Close without choosing",
        policy: "Cookie policy",
        savedAccepted: "Preferences saved: optional accepted.",
        savedDeclined: "Preferences saved: optional rejected.",
        notSaved: " This browser would not store the choice; it only applies to this page."
    }
};

export function createConsentStore({ storage = () => globalThis.localStorage, now = () => new Date(), optionalCategories = OPTIONAL_CATEGORIES, textVersion = TEXT_VERSION } = {}) {
    let memory = null;
    const open = () => { try { return storage() ?? null; } catch { return null; } };

    const parse = raw => {
        let value;
        try { value = JSON.parse(raw); } catch { return null; }
        if (!value || typeof value !== "object" || Array.isArray(value)) return null;
        if (value.schema !== 1 || value.textVersion !== textVersion || !CHOICES.includes(value.choice)) return null;
        if (typeof value.at !== "string" || !value.categories || typeof value.categories !== "object") return null;
        return value;
    };

    const read = () => {
        if (memory) return memory;
        try {
            const raw = open()?.getItem(CONSENT_KEY);
            return raw ? parse(raw) : null;
        } catch { return null; }
    };

    const save = choice => {
        if (!CHOICES.includes(choice)) throw new RangeError("escolha desconhecida");
        const accepted = choice === "accepted";
        const decision = {
            schema: 1,
            textVersion,
            choice,
            categories: Object.fromEntries(optionalCategories.map(id => [id, accepted])),
            at: now().toISOString()
        };
        let persisted = false;
        try {
            const target = open();
            if (target) { target.setItem(CONSENT_KEY, JSON.stringify(decision)); persisted = true; }
        } catch { /* a escolha dura até a página fechar */ }
        memory = persisted ? null : decision;
        return decision;
    };

    const isAllowed = id => {
        if (id === "necessary") return true;
        const decision = read();
        return decision?.choice === "accepted" && optionalCategories.includes(id) && decision.categories[id] === true;
    };

    const persisted = () => memory === null;

    return { read, save, isAllowed, persisted };
}

export const isAllowed = id => createConsentStore().isAllowed(id);

const pick = (value, locale) => (value && typeof value === "object" ? value[locale] ?? value["pt-PT"] : value);

export function mountConsent({ document: doc = globalThis.document, storage, now, optionalCategories, necessary, policyHref } = {}) {
    if (!doc?.body) return null;
    const existing = doc.getElementById(ROOT_ID);
    if (existing?.dataset.pvConsentMounted) return null;

    const locale = (doc.documentElement.lang || "").toLowerCase().startsWith("en") ? "en" : "pt-PT";
    const t = TEXTS[locale];
    const store = createConsentStore({ storage, now, optionalCategories });

    const make = (tag, className, text) => {
        const node = doc.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined) node.textContent = text;
        return node;
    };

    const root = existing ?? make("div");
    root.id = ROOT_ID;
    root.setAttribute("data-permanent", "");
    root.dataset.pvConsentMounted = "true";
    root.replaceChildren();

    const banner = make("section", "pv-consent");
    banner.hidden = true;
    banner.tabIndex = -1;
    banner.setAttribute("role", "dialog");
    banner.setAttribute("aria-modal", "false");
    banner.setAttribute("aria-labelledby", "pv-consent-title");
    banner.setAttribute("aria-describedby", "pv-consent-intro");

    const copy = make("div", "pv-consent__copy");
    const title = make("h2", "pv-consent__title", t.title);
    title.id = "pv-consent-title";
    const intro = make("p", "pv-consent__intro", t.intro);
    intro.id = "pv-consent-intro";
    const details = make("details", "pv-consent__details");
    const panel = make("div", "pv-consent__panel");
    const current = make("p", "pv-consent__current");
    panel.append(
        make("h3", "pv-consent__heading", t.necessaryTitle), make("p", "", pick(necessary, locale) ?? ""),
        make("h3", "pv-consent__heading", t.optionalTitle), make("p", "", t.optionalNone),
        current
    );
    const href = pick(policyHref, locale);
    if (href) {
        const link = make("a", "pv-consent__link", t.policy);
        link.href = href;
        // Com o diálogo legal montado abre na própria página; sem ele, o href continua a funcionar.
        link.setAttribute("data-legal-document", "cookies");
        panel.append(link);
    }
    details.append(make("summary", "pv-consent__summary", t.details), panel);
    copy.append(title, intro, details);

    const actions = make("div", "pv-consent__actions");
    const choiceButton = (choice, label) => {
        const button = make("button", "pv-consent__button", label);
        button.type = "button";
        button.setAttribute("data-consent-choice", choice);
        return button;
    };
    actions.append(choiceButton("accepted", t.accept), choiceButton("declined", t.decline));

    const close = make("button", "pv-consent__close");
    close.type = "button";
    close.setAttribute("aria-label", t.close);
    const glyph = make("span", "", "×");
    glyph.setAttribute("aria-hidden", "true");
    close.append(glyph);

    banner.append(copy, actions, close);
    const status = make("div", "pv-consent__status");
    status.setAttribute("role", "status");
    status.setAttribute("aria-live", "polite");
    root.append(banner, status);
    if (!existing) doc.body.prepend(root);

    const html = doc.documentElement;
    let opener = null;
    let observer = null;

    const describe = () => {
        const decision = store.read();
        let text = t.none;
        if (decision) {
            text = t[decision.choice];
            try { text += ` · ${new Date(decision.at).toLocaleDateString(locale)}`; } catch { /* data ilegível: fica só a escolha */ }
        }
        current.textContent = `${t.currentLabel}: ${text}`;
    };

    const reserve = () => {
        html.style.setProperty("--pv-consent-height", `${banner.offsetHeight}px`);
    };

    const show = ({ focus, expand }) => {
        describe();
        if (expand) details.open = true;
        banner.hidden = false;
        html.classList.add("pv-consent-open");
        reserve();
        if (!observer && typeof globalThis.ResizeObserver === "function") {
            observer = new globalThis.ResizeObserver(reserve);
            observer.observe(banner);
        }
        if (focus) banner.focus({ preventScroll: true });
    };

    const restoreFocus = hadFocus => {
        if (!hadFocus) return;
        const target = opener?.isConnected ? opener : doc.querySelector("main, [role='main']");
        if (!target) return;
        if (!target.matches("a[href], button, input, select, textarea, [tabindex]")) target.tabIndex = -1;
        target.focus({ preventScroll: true });
    };

    const hide = () => {
        const hadFocus = banner.contains(doc.activeElement);
        banner.hidden = true;
        html.classList.remove("pv-consent-open");
        html.style.removeProperty("--pv-consent-height");
        observer?.disconnect();
        observer = null;
        restoreFocus(hadFocus);
        opener = null;
    };

    const choose = choice => {
        const decision = store.save(choice);
        status.textContent = (choice === "accepted" ? t.savedAccepted : t.savedDeclined) + (store.persisted() ? "" : t.notSaved);
        hide();
        doc.dispatchEvent(new globalThis.CustomEvent("pocketvault:consent", { detail: decision }));
    };

    for (const button of actions.querySelectorAll("button")) button.addEventListener("click", () => choose(button.getAttribute("data-consent-choice")));
    close.addEventListener("click", hide);
    banner.addEventListener("keydown", event => {
        if (event.key === "Escape") { event.preventDefault(); hide(); }
    });
    doc.addEventListener("click", event => {
        const trigger = event.target?.closest?.("[data-consent-open]");
        if (!trigger) return;
        event.preventDefault();
        opener = trigger;
        show({ focus: true, expand: true });
    });

    if (!store.read()) show({ focus: false, expand: false });
    return { open: () => show({ focus: true, expand: true }), store };
}
