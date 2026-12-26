// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Interface da partilha direta entre contas (ADR-0100). Só DOM programático (sem injeção de HTML, estilos nem scripts em linha: CSP
// restritiva). Todo o texto de contas alheias entra por textContent. As credenciais recebidas só existem em memória enquanto o painel
// está aberto e são limpas ao bloquear o cofre. Funcionalidade desligada por omissão no servidor (PocketVault:Sharing:Enabled).
import { LOCK_EVENT } from "./password-visibility.js";
import { withBusyButton } from "./busy-button.js";

const TEXT = {
    pt: {
        share: "Partilhar", shareTitle: "Partilhar credencial", overview: "Partilhas", close: "Fechar", cancel: "Cancelar", working: "A processar…",
        tabReceived: "Recebidas", tabSent: "Enviadas",
        contactCode: "Código de contacto da pessoa", contactCodeHelp: "Pede à pessoa o código de contacto dela (em Partilhas) por um canal que já conheces: em pessoa, por chamada ou numa mensagem que reconheças.",
        find: "Procurar", safetyNumber: "Número de segurança", safetyHelp: "Compara estes 60 dígitos com a pessoa, por outro canal (em pessoa ou por chamada). Têm de ser exatamente iguais nos dois lados.",
        verifyCheck: "Comparei o número de segurança com a pessoa e é igual", confirmIdentity: "Confirmar identidade", stateUnverified: "Por verificar", stateVerified: "Verificada", stateChanged: "Identidade alterada",
        changedBlock: "A identidade criptográfica desta pessoa mudou desde a última verificação. Pode ser uma reinstalação ou rotação legítima, mas também uma tentativa de substituição. Novas partilhas estão bloqueadas até verificares de novo o número de segurança por outro canal.",
        unverifiedBlock: "Antes da primeira partilha tens de verificar a identidade desta pessoa. O servidor não prova quem ela é.",
        validity: "Validade", noExpiry: "Sem expiração", days7: "7 dias", days30: "30 dias",
        shareSummary: (name, who) => `Vais partilhar «${name}» (nome, utilizador, password e website) com a conta ${who}. A pessoa poderá ver e usar a credencial. Podes revogar a partilha, mas não podes apagar cópias que a pessoa já tenha feito.`,
        shareNow: "Partilhar agora", includeNotes: "Incluir também as notas desta credencial", shared: "Partilha enviada. Fica pendente até a pessoa a aceitar.",
        myCode: "O meu código de contacto", copy: "Copiar", copied: "Copiado", received: "Partilhados comigo", sent: "Partilhados por mim", pending: "Convites pendentes",
        none: "Nada por aqui.", from: "De", to: "Para", account: "Conta", status: "Estado", expires: "Expira", noExpiryShort: "sem expiração",
        statePending: "Pendente", stateAccepted: "Aceite", stateRevoked: "Revogada", stateExpired: "Expirada", accept: "Aceitar", decline: "Rejeitar", revoke: "Revogar", verifySender: "Verificar remetente",
        view: "Ver credencial", hide: "Ocultar", username: "Utilizador", password: "Password", website: "Website", notes: "Notas", reveal: "Mostrar", copyField: "Copiar",
        revokeHonesty: "A revogação impede novos acessos através do PocketVault. Não apaga o que a pessoa já tenha copiado.",
        pasteCode: "Código de contacto do remetente", verifyByCode: "Verificar pelo código", block: "Bloquear remetente", unblock: "Desbloquear", blocked: "Remetentes bloqueados",
        blockConfirm: "Bloquear este remetente apaga os convites dele que estão pendentes e impede novas partilhas. Continuar?",
        unrecoverable: "Não foi possível recuperar a identidade de partilha neste cofre. Podes criar uma nova identidade; as partilhas enviadas com a anterior serão revogadas e os contactos terão de a verificar de novo.",
        rotate: "Criar nova identidade", rotateConfirm: "Criar uma nova identidade revoga as partilhas que enviaste e obriga os contactos a verificar-te de novo. Continuar?",
        errors: {
            "invalid-code": "O código de contacto não é válido.", self: "Esse código é o teu. Escolhe outra pessoa.", "contact-unavailable": "Não foi possível encontrar essa pessoa.",
            "identity-mismatch": "A identidade devolvida não corresponde ao código. Não foi confiada.", "contact-unverified": "Verifica primeiro a identidade desta pessoa.",
            "identity-changed": "A identidade desta pessoa mudou: verifica-a de novo antes de continuar.", "keys-outdated": "As chaves mudaram desde o envio. Pede uma nova partilha.",
            "share-expired": "Esta partilha expirou.", "share-invalid": "Esta partilha não pôde ser aberta com segurança.", "storage-quota-exceeded": "Sem espaço na quota da tua conta.", "sent-limit-reached": "Atingiste o limite de partilhas ativas enviadas.",
            "recipient-unavailable": "Esta pessoa não pode receber partilhas neste momento.", "identity-unavailable": "A identidade de partilha não está disponível.", "request-failed": "Pedido falhado. Tenta de novo.", "share-failed": "Não foi possível partilhar."
        }
    },
    en: {
        share: "Share", shareTitle: "Share credential", overview: "Sharing", close: "Close", cancel: "Cancel", working: "Working…",
        tabReceived: "Received", tabSent: "Sent",
        contactCode: "The person's contact code", contactCodeHelp: "Ask the person for their contact code (under Sharing) through a channel you already know: in person, by phone or in a message you recognise.",
        find: "Find", safetyNumber: "Safety number", safetyHelp: "Compare these 60 digits with the person over another channel (in person or by phone). They must be exactly the same on both sides.",
        verifyCheck: "I compared the safety number with the person and it matches", confirmIdentity: "Confirm identity", stateUnverified: "Not verified", stateVerified: "Verified", stateChanged: "Identity changed",
        changedBlock: "This person's cryptographic identity has changed since you last verified it. It may be a legitimate reinstall or rotation, but also a substitution attempt. New shares are blocked until you verify the safety number again over another channel.",
        unverifiedBlock: "Before the first share you must verify this person's identity. The server does not prove who they are.",
        validity: "Validity", noExpiry: "No expiry", days7: "7 days", days30: "30 days",
        shareSummary: (name, who) => `You are about to share “${name}” (name, username, password and website) with account ${who}. They will be able to view and use the credential. You can revoke the share, but you cannot delete copies they already made.`,
        shareNow: "Share now", includeNotes: "Also include this credential's notes", shared: "Share sent. It stays pending until the person accepts it.",
        myCode: "My contact code", copy: "Copy", copied: "Copied", received: "Shared with me", sent: "Shared by me", pending: "Pending invitations",
        none: "Nothing here.", from: "From", to: "To", account: "Account", status: "Status", expires: "Expires", noExpiryShort: "no expiry",
        statePending: "Pending", stateAccepted: "Accepted", stateRevoked: "Revoked", stateExpired: "Expired", accept: "Accept", decline: "Decline", revoke: "Revoke", verifySender: "Verify sender",
        view: "View credential", hide: "Hide", username: "Username", password: "Password", website: "Website", notes: "Notes", reveal: "Show", copyField: "Copy",
        revokeHonesty: "Revoking stops new access through PocketVault. It does not delete anything the person already copied.",
        pasteCode: "Sender's contact code", verifyByCode: "Verify with code", block: "Block sender", unblock: "Unblock", blocked: "Blocked senders",
        blockConfirm: "Blocking this sender deletes their pending invitations and prevents new shares. Continue?",
        unrecoverable: "The sharing identity could not be recovered in this vault. You can create a new identity; shares sent with the old one will be revoked and contacts will have to verify you again.",
        rotate: "Create new identity", rotateConfirm: "Creating a new identity revokes the shares you sent and makes contacts verify you again. Continue?",
        errors: {
            "invalid-code": "The contact code is not valid.", self: "That code is yours. Choose someone else.", "contact-unavailable": "That person could not be found.",
            "identity-mismatch": "The returned identity does not match the code. It was not trusted.", "contact-unverified": "Verify this person's identity first.",
            "identity-changed": "This person's identity changed: verify it again before continuing.", "keys-outdated": "Keys changed since sending. Ask for a new share.",
            "share-expired": "This share has expired.", "share-invalid": "This share could not be opened safely.", "storage-quota-exceeded": "Your account's storage quota is full.", "sent-limit-reached": "You reached the limit of active sent shares.",
            "recipient-unavailable": "This person cannot receive shares right now.", "identity-unavailable": "The sharing identity is not available.", "request-failed": "Request failed. Try again.", "share-failed": "Could not share."
        }
    }
};

const CLIPBOARD_CLEAR_MS = 30_000;

export function createSharingUi({ doc, client, root = doc.body, clipboard = globalThis.navigator?.clipboard, schedule = setTimeout, now = Date.now }) {
    const lang = String(doc.documentElement.lang || "pt").toLowerCase().startsWith("en") ? "en" : "pt";
    const t = TEXT[lang];
    let dialog = null;
    let opened = null; // credencial recebida aberta (em memória)
    const pendingClears = new Set();

    function h(tag, props = {}, ...children) {
        const el = doc.createElement(tag);
        for (const [key, value] of Object.entries(props)) {
            if (value === undefined || value === null || value === false) continue;
            if (key === "class") el.className = value;
            else if (key === "text") el.textContent = value;
            else if (key.startsWith("on")) el.addEventListener(key.slice(2), value);
            else if (value === true) el.setAttribute(key, "");
            else el.setAttribute(key, String(value));
        }
        for (const child of children.flat()) if (child !== null && child !== undefined && child !== false) el.append(child);
        return el;
    }

    const short = id => String(id).slice(0, 8);
    const message = error => t.errors[error?.code] ?? t.errors["request-failed"];
    const status = (text, kind = "") => h("p", { class: `pv-share__status ${kind}`.trim(), role: kind === "is-error" ? "alert" : "status", "aria-live": "polite", text });

    function close() {
        opened = null;
        if (dialog) { try { dialog.close(); } catch { /* já fechado */ } dialog.remove(); dialog = null; }
    }

    function open(title, build) {
        close();
        const titleId = "pv-share-title";
        const body = h("div", { class: "pv-share__body" });
        dialog = h("dialog", { class: "pv-vault-dialog pv-share", "aria-labelledby": titleId },
            h("div", { class: "pv-share__head" }, h("h2", { id: titleId, text: title }),
                h("button", { type: "button", class: "pv-iconbutton", "aria-label": t.close, title: t.close, text: "×", onclick: close })),
            body);
        dialog.addEventListener("cancel", event => { event.preventDefault(); close(); });
        doc.body.append(dialog);
        dialog.showModal();
        build(body);
        return body;
    }

    const safetyBlock = contact => h("div", { class: "pv-share__safety" },
        h("h3", { text: t.safetyNumber }), h("p", { class: "pv-share__help", text: t.safetyHelp }),
        h("p", { class: "pv-share__digits", "aria-label": t.safetyNumber, text: contact.safetyNumber }));

    const stateChip = state => h("span", { class: `pv-chip pv-share__chip is-${state}`, text: state === "verified" ? t.stateVerified : state === "changed" ? t.stateChanged : t.stateUnverified });

    /** Verificação explícita: só depois de marcar que comparou o número de segurança é que a identidade fica fixada. */
    function verification(contact, onVerified, byCodeFor = null) {
        const box = h("input", { type: "checkbox", id: "pv-share-verify" });
        const confirm = h("button", { type: "button", class: "pv-button pv-button--primary", disabled: true, text: t.confirmIdentity });
        box.addEventListener("change", () => { confirm.disabled = !box.checked; });
        confirm.addEventListener("click", () => void withBusyButton(confirm, t.working, async () => { await client.confirmContact(contact.identity); onVerified(); }));
        return h("div", { class: "pv-share__verify" },
            h("p", { class: contact.state === "changed" ? "pv-share__alert" : "pv-share__help", role: contact.state === "changed" ? "alert" : undefined, text: contact.state === "changed" ? t.changedBlock : t.unverifiedBlock }),
            safetyBlock(contact),
            h("label", { for: "pv-share-verify", class: "pv-share__check" }, box, h("span", { text: t.verifyCheck })), confirm,
            byCodeFor ? codeVerification(byCodeFor, onVerified) : null);
    }

    /** Alternativa à comparação do número: colar o código de contacto que o remetente comunicou por outro canal (tem de coincidir com a identidade devolvida). */
    function codeVerification(senderAccountId, onVerified) {
        const input = h("input", { type: "text", id: "pv-share-sender-code", autocomplete: "off", spellcheck: "false", "aria-label": t.pasteCode, placeholder: t.pasteCode });
        const out = h("div", { "aria-live": "polite" });
        const go = h("button", { type: "button", class: "pv-button", text: t.verifyByCode });
        go.addEventListener("click", () => void withBusyButton(go, t.working, async () => {
            try { await client.verifySenderByCode(senderAccountId, input.value); onVerified(); }
            catch (error) { out.replaceChildren(status(message(error), "is-error")); }
        }));
        return h("div", { class: "pv-share__verify" }, input, go, out);
    }

    async function ready(body) {
        const outcome = await client.ensureIdentity();
        if (outcome === "ready") return true;
        body.append(status(t.unrecoverable, "is-error"), h("button", { type: "button", class: "pv-button", text: t.rotate, onclick: async () => {
            if (!doc.defaultView?.confirm(t.rotateConfirm)) return;
            try { await client.rotateIdentity(); close(); } catch (error) { body.append(status(message(error), "is-error")); }
        } }));
        return false;
    }

    // ---- partilhar uma credencial --------------------------------------------------------------------------------------------
    function shareEntry(entry) {
        open(t.shareTitle, body => {
            const feedback = h("div", { "aria-live": "polite" });
            const input = h("input", { type: "text", id: "pv-share-code", class: "pv-share__input", autocomplete: "off", spellcheck: "false", "aria-describedby": "pv-share-code-help" });
            const find = h("button", { type: "button", class: "pv-button pv-button--primary", text: t.find });
            const area = h("div", { class: "pv-share__area" });
            body.append(h("label", { for: "pv-share-code", text: t.contactCode }), h("p", { id: "pv-share-code-help", class: "pv-share__help", text: t.contactCodeHelp }), input, find, feedback, area);
            ready(body).then(isReady => { if (!isReady) { input.disabled = find.disabled = true; } }).catch(error => feedback.replaceChildren(status(message(error), "is-error")));

            const render = contact => {
                area.replaceChildren(h("p", {}, stateChip(contact.state), " ", h("strong", { text: `${t.account} ${short(contact.identity.accountId)}…` })));
                if (contact.state !== "verified") {
                    area.append(verification(contact, async () => { try { render(await client.lookupContact(input.value)); } catch (error) { feedback.replaceChildren(status(message(error), "is-error")); } }));
                    return;
                }
                const validity = h("select", { id: "pv-share-validity" },
                    h("option", { value: "", text: t.noExpiry }), h("option", { value: "7", text: t.days7 }), h("option", { value: "30", text: t.days30 }));
                const go = h("button", { type: "button", class: "pv-button pv-button--primary", text: t.shareNow });
                const notes = h("input", { type: "checkbox", id: "pv-share-notes" });
                go.addEventListener("click", () => void withBusyButton(go, t.working, async () => {
                    feedback.replaceChildren(status(t.working));
                    try {
                        await client.shareCredential({ entry, contact, expiresInDays: validity.value ? Number(validity.value) : null, includeNotes: notes.checked });
                        area.replaceChildren(); feedback.replaceChildren(status(t.shared, "is-ok"));
                    } catch (error) { feedback.replaceChildren(status(message(error), "is-error")); }
                }));
                area.append(safetyBlock(contact), h("label", { for: "pv-share-validity", text: t.validity }), validity,
                    h("p", { class: "pv-share__help", text: t.shareSummary(entry.name ?? "", short(contact.identity.accountId) + "…") }));
                if (entry.notes) area.append(h("label", { for: "pv-share-notes", class: "pv-share__check" }, notes, h("span", { text: t.includeNotes })));
                area.append(go);
            };
            find.addEventListener("click", () => void withBusyButton(find, t.working, async () => {
                feedback.replaceChildren(status(t.working)); area.replaceChildren();
                try { const contact = await client.lookupContact(input.value); feedback.replaceChildren(); render(contact); }
                catch (error) { feedback.replaceChildren(status(message(error), "is-error")); }
            }));
            input.focus();
        });
    }

    // ---- painel de partilhas ---------------------------------------------------------------------------------------------------
    const stateOf = share => share.state === "revoked" ? "revoked" : share.expiresUtc && Date.parse(share.expiresUtc) <= now() ? "expired" : share.acceptedUtc || share.state === "accepted" ? "accepted" : "pending";
    const stateLabel = state => ({ pending: t.statePending, accepted: t.stateAccepted, revoked: t.stateRevoked, expired: t.stateExpired })[state];
    const expiry = share => share.expiresUtc ? new Date(share.expiresUtc).toLocaleDateString(lang === "en" ? "en-GB" : "pt-PT") : t.noExpiryShort;

    function copyText(text, button, sensitive) {
        clipboard?.writeText(text).then(() => {
            const label = button.textContent; button.textContent = t.copied;
            schedule(() => { button.textContent = label; }, 1500);
            if (sensitive) {
                // Só limpa se a área de transferência ainda tiver o valor copiado (revisão B6); também ao bloquear.
                const clear = async () => { try { if (await clipboard.readText() === text) await clipboard.writeText(""); } catch { /* sem permissão de leitura: não se apaga o que possa ser de outra origem */ } };
                pendingClears.add(clear);
                schedule(() => { pendingClears.delete(clear); void clear(); }, CLIPBOARD_CLEAR_MS);
            }
        }).catch(() => {});
    }

    function credentialView(fields) {
        const rows = [["username", t.username, false], ["password", t.password, true], ["url", t.website, false], ["notes", t.notes, false]].filter(([key]) => fields[key]);
        return h("dl", { class: "pv-share__fields" }, rows.map(([key, label, secret]) => {
            const value = h("span", { class: secret ? "pv-secret" : "pv-field__value", text: secret ? "••••••••" : fields[key] });
            const controls = [];
            if (secret) {
                const reveal = h("button", { type: "button", class: "pv-button", "aria-pressed": "false", text: t.reveal });
                reveal.addEventListener("click", () => { const shown = reveal.getAttribute("aria-pressed") === "true"; reveal.setAttribute("aria-pressed", String(!shown)); reveal.textContent = shown ? t.reveal : t.hide; value.textContent = shown ? "••••••••" : fields[key]; });
                controls.push(reveal);
            }
            if (key !== "notes") { const copy = h("button", { type: "button", class: "pv-button", text: t.copyField }); copy.addEventListener("click", () => copyText(fields[key], copy, secret)); controls.push(copy); }
            return h("div", { class: "pv-share__row" }, h("dt", { text: label }), h("dd", {}, value, controls));
        }));
    }

    function overview() {
        open(t.overview, body => {
            const feedback = h("div", { "aria-live": "polite" });
            const codeBox = h("p", { class: "pv-share__code", "aria-label": t.myCode });
            const list = h("div", { class: "pv-share__lists" });
            // Separadores «Recebidas» e «Enviadas»: a escolha mantém-se quando a lista se atualiza.
            let tab = "received";
            const tabs = h("div", { class: "pv-tabs", role: "group", "aria-label": t.overview });
            const showTab = () => {
                for (const button of tabs.children) button.setAttribute("aria-pressed", String(button.getAttribute("data-share-tab") === tab));
                for (const section of list.children) { const of = section.getAttribute("data-share-panel"); if (of) section.hidden = of !== tab; }
            };
            tabs.append(...[["received", t.tabReceived], ["sent", t.tabSent]].map(([name, label]) =>
                h("button", { type: "button", "data-share-tab": name, "aria-pressed": String(name === tab), text: label, onclick: () => { tab = name; showTab(); } })));
            body.append(h("h3", { text: t.myCode }), codeBox, feedback, tabs, list);

            const refresh = async () => {
                try {
                    const [received, sent, blocked] = await Promise.all([client.listReceived(), client.listSent(), client.listBlocked()]);
                    list.replaceChildren(receivedSection(received), sentSection(sent), blockedSection(blocked));
                    showTab();
                } catch (error) { feedback.replaceChildren(status(message(error), "is-error")); }
            };
            const act = (promise) => promise.then(refresh).catch(error => feedback.replaceChildren(status(message(error), "is-error")));

            const sentSection = sent => h("section", { "aria-labelledby": "pv-share-sent", "data-share-panel": "sent" }, h("h3", { id: "pv-share-sent", text: t.sent }),
                sent.length === 0 ? h("p", { class: "pv-share__help", text: t.none }) : h("ul", { class: "pv-share__list" }, sent.map(share => {
                    const state = stateOf(share);
                    return h("li", {}, h("span", { text: `${t.to} ${t.account} ${short(share.recipientAccountId)}…` }), h("span", { class: `pv-chip is-${state}`, text: stateLabel(state) }),
                        h("span", { class: "pv-share__meta", text: `${t.expires}: ${expiry(share)}` }),
                        state === "pending" || state === "accepted" ? h("button", { type: "button", class: "pv-button", text: t.revoke, onclick: () => act(client.revoke(share.shareId)) }) : null);
                })), h("p", { class: "pv-share__help", text: t.revokeHonesty }));

            const blockedSection = blocked => blocked.length === 0 ? h("span") : h("section", { "aria-labelledby": "pv-share-blocked", "data-share-panel": "received" }, h("h3", { id: "pv-share-blocked", text: t.blocked }),
                h("ul", { class: "pv-share__list" }, blocked.map(item => h("li", {}, h("span", { text: `${t.account} ${short(item.accountId)}…` }),
                    h("button", { type: "button", class: "pv-button", text: t.unblock, onclick: () => act(client.unblockSender(item.accountId)) })))));

            const receivedSection = received => {
                const live = received.filter(share => stateOf(share) !== "revoked");
                const pending = live.filter(share => stateOf(share) === "pending");
                const others = live.filter(share => stateOf(share) !== "pending");
                const row = share => {
                    const state = stateOf(share);
                    const detail = h("div", { class: "pv-share__detail" });
                    const buttons = [];
                    const verifyThen = async next => {
                        try {
                            const sender = await client.lookupSender(share.ownerAccountId);
                            if (sender.state === "verified") return next();
                            detail.replaceChildren(verification(sender, () => next(), share.ownerAccountId));
                        } catch (error) { detail.replaceChildren(status(message(error), "is-error")); }
                    };
                    if (state === "pending") {
                        buttons.push(h("button", { type: "button", class: "pv-button", text: t.verifySender, onclick: () => verifyThen(() => detail.replaceChildren(status(t.stateVerified, "is-ok"))) }),
                            h("button", { type: "button", class: "pv-button pv-button--primary", text: t.accept, onclick: () => verifyThen(() => act(client.accept(share.shareId))) }),
                            h("button", { type: "button", class: "pv-button", text: t.decline, onclick: () => act(client.decline(share.shareId)) }));
                    } else if (state === "accepted") {
                        buttons.push(h("button", { type: "button", class: "pv-button", text: t.view, onclick: () => verifyThen(async () => {
                            try { detail.replaceChildren(credentialView(await client.open(share))); } catch (error) { detail.replaceChildren(status(message(error), "is-error")); }
                        }) }), h("button", { type: "button", class: "pv-button", text: t.decline, onclick: () => act(client.decline(share.shareId)) }));
                    } else buttons.push(h("button", { type: "button", class: "pv-button", text: t.decline, onclick: () => act(client.decline(share.shareId)) }));
                    buttons.push(h("button", { type: "button", class: "pv-button", text: t.block, onclick: () => { if (doc.defaultView?.confirm(t.blockConfirm)) void act(client.blockSender(share.ownerAccountId)); } }));
                    return h("li", {}, h("span", { text: `${t.from} ${t.account} ${short(share.ownerAccountId)}…` }), h("span", { class: `pv-chip is-${state}`, text: stateLabel(state) }),
                        h("span", { class: "pv-share__meta", text: `${t.expires}: ${expiry(share)}` }), buttons, detail);
                };
                return h("section", { "aria-labelledby": "pv-share-recv", "data-share-panel": "received" }, h("h3", { id: "pv-share-recv", text: t.received }),
                    h("h4", { text: t.pending }), pending.length === 0 ? h("p", { class: "pv-share__help", text: t.none }) : h("ul", { class: "pv-share__list" }, pending.map(row)),
                    others.length === 0 ? null : h("ul", { class: "pv-share__list" }, others.map(row)));
            };

            ready(body).then(async isReady => {
                if (!isReady) return;
                const code = await client.ownContactCode();
                codeBox.replaceChildren(h("code", { text: code }), " ", h("button", { type: "button", class: "pv-button", text: t.copy, onclick: event => copyText(code, event.currentTarget, false) }));
                await refresh();
            }).catch(error => feedback.replaceChildren(status(message(error), "is-error")));
        });
    }

    // O bloqueio do cofre fecha qualquer painel aberto e apaga a identidade e as credenciais em memória.
    root.addEventListener(LOCK_EVENT, () => { close(); client.wipe(); for (const clear of pendingClears) void clear(); pendingClears.clear(); });

    return Object.freeze({ shareEntry, overview, close });
}
