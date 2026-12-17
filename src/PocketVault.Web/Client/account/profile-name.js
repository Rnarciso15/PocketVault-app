// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Nome e apelido da conta (ADR-0086 §11, P-12 e R-17). Contas anteriores ao nome obrigatório aparecem como «Sem nome» e completam-no aqui,
// sem migração de dados e sem bloquear mais nada; o convite de família é que exige o nome. O servidor valida de novo.
const unusable=/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}@]/u;
function namePart(value) {
    if(typeof value!=='string')throw new Error('invalid-name');
    const name=value.trim().normalize('NFC');
    if(name.length<1||name.length>64||unusable.test(name))throw new Error('invalid-name');
    return name;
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
    const current=el('p'),hint=el('p'),form=el('form'),status=el('p');current.className='account-current-name';hint.className='account-hint';
    status.setAttribute('role','status');status.setAttribute('aria-live','polite');
    const firstLabel=el('label','Nome'),first=el('input'),lastLabel=el('label','Apelido'),last=el('input'),submit=el('button','Guardar nome');
    for(const [input,autocomplete] of [[first,'given-name'],[last,'family-name']]){input.type='text';input.autocomplete=autocomplete;input.required=true;input.maxLength=64;}
    submit.type='submit';submit.className='account-button';
    firstLabel.append(first);lastLabel.append(last);form.append(firstLabel,lastLabel,submit);
    root.append(current,hint,form,status);
    function render(profile) {
        current.textContent=profile.displayName?profile.displayName:'Sem nome';
        hint.textContent=profile.nameRequired?'Completa o nome e o apelido: o titular de uma família vê-os e precisas deles para aceitar um convite.':'';
    }
    async function load() {try{render(await api.read());}catch{status.textContent='Não foi possível carregar o teu nome. Atualiza a página e tenta outra vez.';}}
    form.addEventListener('submit',async event=>{
        event.preventDefault();if(busy)return;busy=true;submit.disabled=true;status.textContent='';
        try{await api.save(first.value,last.value);first.value='';last.value='';await load();status.textContent='Nome guardado.';}
        catch(e){status.textContent=e?.status===401?'A sessão terminou. Entra outra vez.':'Escreve o nome e o apelido (até 64 caracteres cada, sem «@»).';}
        finally{busy=false;submit.disabled=false;}
    });
    void load();
}
