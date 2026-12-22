// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Nome e apelido da conta (ADR-0086 §11, P-12 e R-17). Contas anteriores ao nome obrigatório aparecem como «Sem nome» e completam-no aqui,
// sem migração de dados e sem bloquear mais nada; o convite de família é que exige o nome. O servidor valida de novo.
import { t } from '../i18n/i18n.js';
import { setButtonBusy } from '../ui/busy-button.js';
const unusable=/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}@]/u;
function namePart(value) {
    if(typeof value!=='string')throw new Error('invalid-name');
    const name=value.trim().normalize('NFC');
    if(name.length<1||name.length>64||unusable.test(name))throw new Error('invalid-name');
    return name;
}
/// O servidor guarda só o nome composto («Nome Apelido»): a primeira palavra volta ao campo Nome e o resto ao Apelido.
export function splitDisplayName(displayName) {
    const full=typeof displayName==='string'?displayName.trim().replace(/\s+/g,' '):'';
    if(!full)return {firstName:'',lastName:''};
    const at=full.indexOf(' ');
    return at<0?{firstName:full,lastName:''}:{firstName:full.slice(0,at),lastName:full.slice(at+1)};
}
export function createProfileNameApi({fetchImpl=globalThis.fetch.bind(globalThis)}={}) {
    async function body(response) {if(!response.ok)throw Object.assign(new Error('profile-request-failed'),{status:response.status});return response.status===204?null:response.json();}
    return {
        async read(){
            const data=await body(await fetchImpl('/api/account/profile',{credentials:'same-origin',cache:'no-store'}));
            if(!data||typeof data.nameRequired!=='boolean'||data.displayName!==null&&typeof data.displayName!=='string')throw new Error('invalid-profile');
            return {displayName:data.displayName,nameRequired:data.nameRequired};
        },
        async save(firstName,lastName){
            const payload={firstName:namePart(firstName),lastName:namePart(lastName)};
            const token=await body(await fetchImpl('/api/auth/antiforgery',{credentials:'same-origin',cache:'no-store'}));
            if(typeof token?.requestToken!=='string'||!token.requestToken)throw new Error('csrf-unavailable');
            await body(await fetchImpl('/api/account/profile',{method:'PUT',credentials:'same-origin',cache:'no-store',redirect:'error',
                headers:{'Content-Type':'application/json',RequestVerificationToken:token.requestToken},body:JSON.stringify(payload)}));
        }
    };
}
export function mountProfileName(root,{api=createProfileNameApi()}={}) {
    const doc=root.ownerDocument;let busy=false;
    const el=(tag,text)=>{const n=doc.createElement(tag);if(text!==undefined)n.textContent=text;return n;};
    const hint=el('p'),form=el('form'),status=el('p');hint.className='account-hint';
    status.setAttribute('role','status');status.setAttribute('aria-live','polite');
    const firstLabel=el('label',t('Nome')),first=el('input'),lastLabel=el('label',t('Apelido')),last=el('input'),submit=el('button',t('Guardar nome'));
    for(const [input,autocomplete] of [[first,'given-name'],[last,'family-name']]){input.type='text';input.autocomplete=autocomplete;input.required=true;input.maxLength=64;}
    submit.type='submit';submit.className='account-button';
    firstLabel.append(first);lastLabel.append(last);form.append(firstLabel,lastLabel,submit);
    root.append(hint,form,status);
    // O nome já guardado aparece preenchido nos próprios campos (sem texto repetido por cima); depois de guardar, os campos
    // refletem o que o servidor devolve. Sem nome guardado ficam vazios e o aviso pede para os completar.
    function render(profile) {
        const parts=splitDisplayName(profile.displayName);
        first.value=parts.firstName;last.value=parts.lastName;
        status.textContent='';
        hint.textContent=profile.nameRequired?t('Completa o nome e o apelido.'):'';
    }
    async function load() {try{render(await api.read());}catch{status.textContent=t('Não foi possível carregar o teu nome. Atualiza a página e tenta outra vez.');}}
    form.addEventListener('submit',async event=>{
        event.preventDefault();if(busy)return;busy=true;status.textContent='';
        setButtonBusy(submit,true,t('A guardar…'));
        try{await api.save(first.value,last.value);await load();status.textContent=t('Nome guardado.');}
        catch(e){status.textContent=e?.status===401?t('A sessão terminou. Entra outra vez.'):t('Escreve o nome e o apelido (até 64 caracteres cada, sem «@»).');}
        finally{busy=false;setButtonBusy(submit,false);}
    });
    void load();
    // A página da conta aberta pela ligação do email pede o nome antes de o email estar confirmado (o servidor recusa):
    // quem confirma chama reload().
    return {reload:load};
}
