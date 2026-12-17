// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import assert from 'node:assert/strict';
import test from 'node:test';
import { readFileSync } from 'node:fs';
import {
    createOnboardingTour, onboardingStepsFor, readSiteLogosEnabled,
    ONBOARDING_GUIDE, ONBOARDING_STEP_IDS, ONBOARDING_STORAGE_KEY, SITE_LOGOS_STORAGE_KEY
} from '../../src/PocketVault.Web/Client/ui/onboarding-tour.js';

const WEB_MODES = ['demo', 'local', 'account'];
const DESKTOP_MODES = ['local'];
const source = path => readFileSync(new URL(`../../${path}`, import.meta.url), 'utf8');

function fixture(storage = memory(), mode = 'procloud', extra = {}) {
    const nodes = [];
    const doc = { activeElement: { isConnected: true, focus() { doc.restored = true; } } };
    doc.createElement = tag => {
        const node = new EventTarget();
        Object.assign(node, { tag, children: [], textContent: '', attributes: {}, className: '', hidden: false,
            setAttribute(name, value) { this.attributes[name] = String(value); },
            getAttribute(name) { return this.attributes[name] ?? null; },
            append(...items) { this.children.push(...items); },
            replaceChildren(...items) { this.children = [...items]; },
            showModal() { this.open = true; }, close() { this.open = false; },
            remove() { this.removed = true; }, focus() { doc.activeElement = this; } });
        nodes.push(node); return node;
    };
    doc.body = doc.createElement('body');
    const tour = createOnboardingTour(doc, { storage, mode, ...extra });
    const live = () => nodes.filter(n => !n.removed);
    return { doc, storage, tour, nodes,
        find: tag => live().filter(n => n.tag === tag).at(-1),
        button: name => live().filter(n => n.attributes && name in n.attributes).at(-1),
        title: () => live().find(n => n.tag === 'h2').textContent,
        counter: () => live().find(n => n.attributes['data-onboarding-progress'] !== undefined).textContent,
        actions: () => live().find(n => n.className.includes('pv-vault-dialog__actions')),
        primary() { return this.actions().children.find(n => n.attributes['data-onboarding-primary'] !== undefined); },
        notNow() { return this.actions().children.find(n => n.attributes['data-onboarding-not-now'] !== undefined); },
        submit: () => live().find(n => n.tag === 'form').dispatchEvent(event('submit')),
        clickPrimary() { const primary = this.primary(); if (primary.tag === 'a') primary.dispatchEvent(event('click')); else this.submit(); },
        pass() { const notNow = this.notNow(); if (notNow) notNow.dispatchEvent(event('click')); else this.clickPrimary(); } };
}
function memory(initial = {}) {
    const data = { ...initial };
    return { getItem: key => data[key] ?? null, setItem: (key, value) => { data[key] = value; }, data };
}
const throwing = () => ({ getItem() { throw new Error('bloqueado'); }, setItem() { throw new Error('bloqueado'); } });
const event = type => new Event(type, { cancelable: true });
const IDS = ['account', 'timings', 'backup', 'extension', 'logos', 'summary'];

test('o guia tem os seis passos do plano, por esta ordem, e o último é o resumo', () => {
    assert.deepEqual(ONBOARDING_STEP_IDS, IDS);
    assert.equal(ONBOARDING_GUIDE.version, 1);
    assert.ok(ONBOARDING_GUIDE.steps.length >= 4 && ONBOARDING_GUIDE.steps.length <= 6);
    assert.equal(ONBOARDING_GUIDE.steps.at(-1).id, 'summary');
});

test('mesmos passos e títulos em todos os modos; cada modo do Desktop e da Web tem nota própria em cada passo', () => {
    for (const mode of WEB_MODES) {
        const steps = onboardingStepsFor(mode);
        assert.deepEqual(steps.map(s => s.id), IDS, mode);
        assert.deepEqual(steps.map(s => s.title), ONBOARDING_GUIDE.steps.map(s => s.title), mode);
        assert.deepEqual(steps.map(s => s.body), ONBOARDING_GUIDE.steps.map(s => s.body), mode);
    }
    for (const step of ONBOARDING_GUIDE.steps) {
        for (const mode of DESKTOP_MODES) assert.equal(typeof step.notes.desktop[mode], 'string', `${step.id} desktop ${mode}`);
        for (const mode of WEB_MODES) assert.equal(typeof step.notes.web[mode], 'string', `${step.id} web ${mode}`);
    }
    assert.deepEqual(ONBOARDING_GUIDE.surfaces.web, WEB_MODES);
    assert.deepEqual(ONBOARDING_GUIDE.surfaces.desktop, DESKTOP_MODES);
});

test('as notas adaptam-se ao modo: cofre local, Free, Lifetime, Pro Cloud e Família', () => {
    const text = mode => onboardingStepsFor(mode).map(s => `${s.title} ${s.body} ${s.note}`).join(' ');
    assert.doesNotMatch(onboardingStepsFor('local')[0].note, /códigos de recuperação/, 'cofre local não manda configurar MFA');
    assert.match(onboardingStepsFor('local')[0].note, /não tem conta nem Authenticator/);
    for (const [a, b] of [['local', 'account'], ['demo', 'local']])
        assert.notEqual(text(a), text(b), `${a} e ${b} têm de diferir`);
    for (const mode of WEB_MODES) assert.doesNotMatch(text(mode), /ativa(ção|r) online|ativado online|online ativ/i, `${mode} não afirma ativação online`);
    assert.equal(onboardingStepsFor('desconhecido')[0].note, onboardingStepsFor('account')[0].note);
});

test('pt-PT informal por «tu»: nenhum texto do guia usa formas de cortesia nem termos arredados do glossário', () => {
    const all = JSON.stringify(ONBOARDING_GUIDE);
    assert.doesNotMatch(all, /\b(você|Confirme|Tente|Escreva|Inicie|Clique|Entradas?|sync\b|encript|credenciais)/i);
    assert.doesNotMatch(all, /\b(deve|pode)\s+\w+ar\b.*\bsi\b/);
    assert.match(all, /passwords?|palavra-passe/);
});

test('mostra o passo 1 de 6, com «Saltar o tutorial» sempre presente e como primeiro botão a seguir ao texto', () => {
    const f = fixture(); f.tour.open();
    assert.equal(f.counter(), 'Passo 1 de 6');
    assert.equal(f.title(), 'Proteger o acesso');
    const buttons = f.actions().children;
    assert.equal(buttons[0].attributes['data-onboarding-skip'], '', 'Saltar é o primeiro');
    for (let i = 0; i < IDS.length; i++) {
        assert.equal(f.button('data-onboarding-skip').textContent, 'Saltar o tutorial', `passo ${i + 1}`);
        if (i < IDS.length - 1) f.pass();
    }
    assert.equal(f.title(), 'Está feito');
});

test('o foco vai para o título a cada passo e o progresso é anunciado (aria-live)', () => {
    const f = fixture(); f.tour.open();
    const progress = f.nodes.find(n => n.attributes['data-onboarding-progress'] !== undefined);
    assert.equal(progress.attributes['aria-live'], 'polite');
    const h2 = f.nodes.find(n => n.tag === 'h2');
    assert.equal(h2.attributes.tabindex ?? String(h2.tabIndex), '-1');
    assert.equal(f.doc.activeElement, h2);
    f.doc.activeElement = f.doc.body;
    f.notNow().dispatchEvent(event('click'));
    assert.equal(f.doc.activeElement, h2);
    assert.equal(f.counter(), 'Passo 2 de 6');
});

test('percorrer tudo com «Agora não» não grava nenhuma escolha, só o estado de conclusão', () => {
    const f = fixture(); f.tour.open();
    for (let i = 0; i < IDS.length - 1; i++) f.pass();
    assert.equal(f.title(), 'Está feito');
    f.submit();
    assert.deepEqual(Object.keys(f.storage.data), [ONBOARDING_STORAGE_KEY]);
    assert.equal(f.storage.data[ONBOARDING_STORAGE_KEY], 'completed');
    assert.equal(readSiteLogosEnabled(f.storage), false);
});

test('Anterior volta atrás; o primeiro passo não tem Anterior ativo', () => {
    const f = fixture(); f.tour.open();
    assert.equal(f.button('data-onboarding-previous').disabled, true);
    f.notNow().dispatchEvent(event('click'));
    assert.equal(f.button('data-onboarding-previous').disabled, false);
    f.button('data-onboarding-previous').dispatchEvent(event('click'));
    assert.equal(f.title(), 'Proteger o acesso');
});

test('Saltar e Esc gravam «saltado» em qualquer passo; o bloqueio fecha sem gravar resposta', () => {
    const f = fixture(); f.tour.open(); f.notNow().dispatchEvent(event('click'));
    f.button('data-onboarding-skip').dispatchEvent(event('click'));
    assert.equal(f.storage.data[ONBOARDING_STORAGE_KEY], 'skipped');
    const g = fixture(); g.tour.open();
    const cancel = event('cancel'); g.find('dialog').dispatchEvent(cancel);
    assert.equal(cancel.defaultPrevented, true); assert.equal(g.storage.data[ONBOARDING_STORAGE_KEY], 'skipped');
    const h = fixture(); h.tour.open(); h.tour.dismissForLock();
    assert.equal(h.storage.data[ONBOARDING_STORAGE_KEY], undefined); assert.equal(h.tour.isOpen, false);
});

test('mostra-se sozinho só uma vez por browser, pode ser reaberto e sem armazenamento não se mostra sozinho', () => {
    const f = fixture(); assert.equal(f.tour.maybeShow(), true);
    f.button('data-onboarding-skip').dispatchEvent(event('click'));
    assert.equal(f.tour.maybeShow(), false);
    assert.equal(fixture(memory({ [ONBOARDING_STORAGE_KEY]: 'completed' })).tour.maybeShow(), false);
    f.tour.open(); assert.equal(f.tour.isOpen, true);
    assert.equal(fixture(null).tour.maybeShow(), false);
    const g = fixture(throwing()); assert.equal(g.tour.maybeShow(), true);
    g.button('data-onboarding-skip').dispatchEvent(event('click'));
});

test('a escolha dos logos grava só a definição dos logos e avança; por omissão está desligada', () => {
    const f = fixture(); f.tour.open();
    for (let i = 0; i < 4; i++) f.pass();
    assert.equal(f.title(), 'Mostrar os logos dos sites?');
    assert.equal(f.primary().textContent, 'Mostrar logos');
    assert.equal(f.storage.data[SITE_LOGOS_STORAGE_KEY], undefined, 'nada gravado antes de escolher');
    f.clickPrimary();
    assert.equal(f.storage.data[SITE_LOGOS_STORAGE_KEY], 'on');
    assert.equal(readSiteLogosEnabled(f.storage), true);
    assert.equal(f.title(), 'Está feito');
    const summary = f.nodes.filter(n => n.tag === 'li' && !n.removed).map(n => n.textContent).join(' | ');
    assert.match(summary, /Logos dos sites: ligados/);
});

test('com os logos ligados a ação passa a «Desligar logos» e desliga', () => {
    const f = fixture(memory({ [SITE_LOGOS_STORAGE_KEY]: 'on' })); f.tour.open();
    for (let i = 0; i < 4; i++) f.pass();
    assert.equal(f.primary().textContent, 'Desligar logos');
    f.clickPrimary();
    assert.equal(f.storage.data[SITE_LOGOS_STORAGE_KEY], 'off');
    assert.equal(readSiteLogosEnabled(f.storage), false);
});

test('se o armazenamento recusar a escrita, o passo fica, explica-o e nada quebra', () => {
    const f = fixture(throwing()); f.tour.open();
    for (let i = 0; i < 4; i++) f.pass();
    f.clickPrimary();
    assert.equal(f.title(), 'Mostrar os logos dos sites?');
    const status = f.nodes.find(n => n.attributes['data-onboarding-status'] !== undefined);
    assert.match(status.textContent, /Não foi possível guardar/);
    assert.equal(status.attributes.role, 'status');
    assert.equal(readSiteLogosEnabled(throwing()), false);
});

test('o aviso de privacidade dos logos está no ecrã e diz que está desligado e que só se guarda a escolha', () => {
    const f = fixture(); f.tour.open();
    for (let i = 0; i < 4; i++) f.pass();
    const text = f.nodes.filter(n => !n.removed).map(n => n.textContent).join(' ');
    assert.match(text, /Esse site, e a tua rede, ficam a saber/);
    assert.match(text, /não passa pelos servidores do PocketVault/);
    assert.match(text, /Está desligado até escolheres/);
    assert.match(text, /só fica guardada/);
});

test('na demonstração a escolha dos logos é informativa e nada se guarda', () => {
    const f = fixture(null, 'demo'); f.tour.open();
    for (let i = 0; i < 4; i++) f.pass();
    assert.equal(f.title(), 'Mostrar os logos dos sites?');
    assert.equal(f.primary().textContent, 'Seguinte');
    assert.equal(f.notNow(), undefined);
});

test('passos com ligação abrem num separador novo sem opener e avançam; sem conta a ligação não existe', () => {
    const f = fixture(memory(), 'procloud'); f.tour.open();
    const link = f.primary();
    assert.equal(link.tag, 'a');
    assert.equal(link.attributes.href, '/account#account-recovery-title');
    assert.equal(link.attributes.target, '_blank');
    assert.equal(link.attributes.rel, 'noopener noreferrer');
    link.dispatchEvent(event('click'));
    assert.equal(f.title(), 'Bloqueio e área de transferência');
    const local = fixture(memory(), 'local'); local.tour.open();
    assert.equal(local.primary().tag, 'button');
    assert.equal(local.primary().textContent, 'Seguinte');
    for (const mode of ['demo', 'local']) {
        const g = fixture(memory(), mode); g.tour.open();
        assert.ok(!g.actions().children.some(n => n.tag === 'a'), `${mode} sem ligações no primeiro passo`);
    }
});

test('o passo do tempo é informativo na Web e diz como funciona aqui', () => {
    const f = fixture(); f.tour.open(); f.notNow().dispatchEvent(event('click'));
    assert.equal(f.title(), 'Bloqueio e área de transferência');
    assert.equal(f.primary().textContent, 'Seguinte');
    const text = f.nodes.filter(n => !n.removed).map(n => n.textContent).join(' ');
    assert.match(text, /o bloqueio é automático/);
    assert.match(text, /não garante a limpeza/);
});

test('o resumo mostra as definições e «Concluir» guarda «concluído» e repõe o foco', () => {
    const f = fixture(); f.tour.open();
    for (let i = 0; i < 5; i++) f.pass();
    const items = f.nodes.filter(n => n.tag === 'li' && !n.removed).map(n => n.textContent);
    assert.equal(items.length, 3);
    assert.match(items[0], /^Bloqueio automático: /);
    assert.match(items[1], /^Limpeza da área de transferência: /);
    assert.match(items[2], /^Logos dos sites: desligados$/);
    assert.equal(f.primary().textContent, 'Concluir');
    const dialog = f.find('dialog');
    f.submit();
    assert.equal(f.storage.data[ONBOARDING_STORAGE_KEY], 'completed');
    assert.equal(dialog.removed, true); assert.equal(f.doc.restored, true); assert.equal(f.tour.isOpen, false);
});

test('o assistente lê o modo ao abrir, com função', () => {
    let mode = 'local';
    const base = fixture(memory(), () => mode);
    base.tour.open();
    assert.match(base.nodes.filter(n => !n.removed).map(n => n.textContent).join(' '), /não tem conta nem Authenticator/);
    base.tour.dismissForLock();
    mode = 'account';
    const other = fixture(memory(), () => mode); other.tour.open();
    assert.match(other.nodes.filter(n => !n.removed).map(n => n.textContent).join(' '), /Authenticator/);
});

test('contrato partilhado: a Web importa o mesmo ficheiro que o Desktop incorpora', () => {
    const tour = source('src/PocketVault.Web/Client/ui/onboarding-tour.js');
    assert.match(tour, /design-system\/onboarding\/guide\.pt-PT\.json/);
    const project = source('src/PocketVault.App/PocketVault.App.csproj');
    assert.match(project, /design-system\\onboarding\\guide\.pt-PT\.json/);
});

test('altura estável e CSS do assistente com tokens, sem valores soltos de cor', () => {
    const css = source('src/PocketVault.Web/wwwroot/css/workspace.css');
    assert.match(css, /\.pv-onboarding \.pv-onboarding__content\s*\{[^}]*min-height/);
    assert.match(css, /\.pv-onboarding__summary/);
    const block = css.split('\n').filter(l => l.includes('.pv-onboarding')).join('\n');
    assert.doesNotMatch(block, /#[0-9a-fA-F]{3,8}\b|rgba?\(/, 'só tokens');
});

test('o cofre escolhe o modo local, demonstração ou conta e a página nunca toca no armazenamento', () => {
    const page = source('src/PocketVault.Web/Client/security/vault-page.js');
    assert.doesNotMatch(page, /onboardingModeForPlan|onboardingPlan/);
    assert.match(page, /localMode \? "local" : demoMode \? "demo"/);
    assert.doesNotMatch(page, /localStorage|sessionStorage/);
    assert.match(source('src/PocketVault.Web/Client/entries/vault.js'), /onboardingStorage/);
});

test('não há estilos nem scripts inline, logos ou imagens no assistente', () => {
    const code = source('src/PocketVault.Web/Client/ui/onboarding-tour.js');
    assert.doesNotMatch(code, /\.style\b|setAttribute\("style"|innerHTML|insertAdjacentHTML|<img|createElement\("(img|script)"|\beval\(|new Function|on(click|load)=/);
});

test('ao fechar com Esc o foco volta a quem abriu o tutorial; se esse não o aceita, vai para o botão «Primeiros passos»', () => {
    // 1) Abriu um botão que continua focável: volta para ele.
    const first = fixture();
    const opener = { isConnected: true, focus() { first.doc.activeElement = this; } };
    first.doc.activeElement = opener;
    first.tour.open();
    first.find('dialog').dispatchEvent(event('cancel'));
    assert.equal(first.doc.activeElement, opener, 'o foco regressa ao elemento que abriu o tutorial');

    // 2) Abriu sozinho depois do desbloqueio: o campo que tinha o foco já está escondido e recusa-o (cairia no corpo).
    const hiddenField = { isConnected: true, focus() { /* escondido: não aceita o foco */ } };
    const rail = { isConnected: true, focus() { second.doc.activeElement = this; } };
    const mobile = { isConnected: true, focus() { /* menu móvel fechado */ } };
    const second = fixture(memory(), 'procloud', { fallbackFocus: () => [mobile, rail] });
    second.doc.activeElement = hiddenField;
    second.tour.open();
    second.find('dialog').dispatchEvent(event('cancel'));
    assert.equal(second.doc.activeElement, rail, 'o foco vai para o primeiro botão «Primeiros passos» que o aceita');

    // 3) Sem nada focado (corpo): também usa o botão.
    const third = fixture(memory(), 'procloud', { fallbackFocus: () => [rail] });
    const body = third.doc.body; third.doc.activeElement = body;
    rail.focus = function () { third.doc.activeElement = this; };
    third.tour.open();
    third.find('dialog').dispatchEvent(event('cancel'));
    assert.equal(third.doc.activeElement, rail);
});

test('o cofre Web liga o foco alternativo do tutorial aos botões «Primeiros passos»', () => {
    const page = source('src/PocketVault.Web/Client/security/vault-page.js');
    assert.match(page, /fallbackFocus: onboardingFocusFallback/);
    assert.match(page, /onboardingFocusFallback = \(\) => onboardingTriggers/);
});
