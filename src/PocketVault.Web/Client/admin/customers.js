// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { hasPermission } from './api.js';

const words = {
    pt: { label:'Identificador da conta', search:'Consultar conta', invalid:'Indica um identificador de conta válido.', loading:'A consultar…', denied:'Sem permissão para consultar contas.', missing:'Conta não encontrada.', failed:'Não foi possível consultar a conta.', email:'Email', verified:'Email confirmado', mfa:'Authenticator configurado', activated:'Onboarding concluído', yes:'Sim', no:'Não', unknown:'Não disponível' },
    en: { label:'Account identifier', search:'Look up account', invalid:'Enter a valid account identifier.', loading:'Loading…', denied:'No permission to read customer accounts.', missing:'Account not found.', failed:'Could not read the account.', email:'Email', verified:'Email verified', mfa:'Authenticator configured', activated:'Onboarding completed', yes:'Yes', no:'No', unknown:'Unavailable' }
};
const validId = value => /^[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12}$/i.test(value) && !/^0{8}-0{4}-0{4}-0{4}-0{12}$/.test(value);

export function mountCustomers(root, { api, session, locale='pt', onAuthenticationFailure=()=>{} }) {
    const t=words[locale]??words.pt, doc=root.ownerDocument;
    function el(tag,text) { const n=doc.createElement(tag);if(text!==undefined)n.textContent=String(text);return n; }
    root.replaceChildren();
    if(!hasPermission(session,8)){root.append(el('p',t.denied));return;}
    const form=el('form'), label=el('label',t.label), input=el('input'), submit=el('button',t.search), status=el('p'), result=el('section');
    input.name='accountId'; input.type='text'; input.maxLength=36; input.required=true;
    label.append(input);submit.type='submit';status.setAttribute('role','status');status.setAttribute('aria-live','polite');
    form.append(label,submit);root.append(form,status,result);
    let busy=false, handedOff=false;
    form.addEventListener('submit',async event=>{
        event.preventDefault();if(busy||handedOff)return;
        result.replaceChildren();const id=input.value.trim();
        if(!validId(id)){status.textContent=t.invalid;return;}
        busy=true;submit.disabled=true;input.disabled=true;status.textContent=t.loading;
        try {
            const account=await api.request(`/customers/${encodeURIComponent(id)}`);
            if(root.isConnected===false)return;
            if(!account||account.accountId?.toLowerCase()!==id.toLowerCase())throw new Error('invalid-response');
            const yes=value=>value===true?t.yes:value===false?t.no:t.unknown;
            const rows=[[t.label,account.accountId],[t.email,account.email??'—'],[t.verified,yes(account.emailVerified)],[t.mfa,yes(account.hasTotp)],[t.activated,yes(account.onboardingActivated)]];
            const list=el('dl');for(const [name,value]of rows)list.append(el('dt',name),el('dd',value));result.append(list);status.textContent='';
        } catch(error) {
            if(root.isConnected===false)return;
            if(error.status===401){handedOff=true;root.replaceChildren();onAuthenticationFailure(error);return;}
            status.textContent=error.status===404?t.missing:t.failed;
        } finally {busy=false;if(!handedOff){submit.disabled=false;input.disabled=false;}}
    });
}
