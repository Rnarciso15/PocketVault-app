// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { createAccountSession } from '../security/account-session.js';
import { t } from '../i18n/i18n.js';

/** Conclusão da conta: só MFA e prova do email atual. */
export function createAcademicOnboardingApi({fetchImpl=globalThis.fetch.bind(globalThis)}={}) {
    async function json(response) { if(!response.ok)throw Object.assign(new Error('request-failed'),{status:response.status});return response.json(); }
    return {
        async read() {
            const state=await json(await fetchImpl('/api/account/onboarding',{credentials:'same-origin',cache:'no-store'}));
            if(typeof state.active!=='boolean'||typeof state.required!=='boolean')throw new Error('invalid-response');
            return state;
        }
    };
}

export function mountAcademicOnboarding(root,{api=createAcademicOnboardingApi(),account=createAccountSession(),location=globalThis.location,history=globalThis.history}={}) {
    const q=selector=>root.querySelector(selector), status=q('[data-onboarding-status]'), refresh=q('[data-onboarding-refresh]'), resend=q('[data-onboarding-resend]'), confirm=q('[data-onboarding-confirm-email]'), next=q('[data-onboarding-continue]');
    let busy=false,token=null;
    const match=/^#verify=([A-Za-z0-9_-]{43})$/.exec(location?.hash??'');
    if(location?.hash?.startsWith('#verify=')){history.replaceState(null,'',`${location.pathname}${location.search}`);token=match?.[1]??null;}
    async function work(action,trigger) {
        if(busy)return;busy=true;root.setAttribute('aria-busy','true');
        for(const button of root.querySelectorAll('button'))button.disabled=true;
        if(trigger){trigger.dataset.busy='';trigger.setAttribute('aria-busy','true');}
        try {await action();} catch(error){if(root.isConnected!==false){next.hidden=true;status.textContent=error.status===401?t('Entra para concluir a conta.'):t('Não foi possível confirmar a operação. Tenta novamente.');}}
        finally{busy=false;root.removeAttribute('aria-busy');if(trigger){delete trigger.dataset.busy;trigger.removeAttribute('aria-busy');}for(const button of root.querySelectorAll('button'))button.disabled=false;}
    }
    async function read() {
        const result=await api.read();if(root.isConnected===false)return;
        next.hidden=!result.active;resend.hidden=result.active||result.emailConfirmed===true;confirm.hidden=!token||result.emailConfirmed===true;
        if(result.active){token=null;status.textContent=t('Conta confirmada. Podes continuar.');}
        else if(!result.emailConfirmed)status.textContent=t('Confirma o endereço através da ligação recebida por email e verifica novamente.');
        else status.textContent=t('A concluir a ativação da conta. Verifica novamente.');
    }
    refresh.addEventListener('click',()=>work(read,refresh));
    resend.addEventListener('click',()=>work(async()=>{await account.requestEmailVerification();status.textContent=t('Pedido de confirmação recebido. Consulta o teu email.');},resend));
    confirm.addEventListener('click',()=>work(async()=>{if(!token)return;const proof=token;token=null;confirm.hidden=true;await account.confirmEmail(proof,'verify');await read();},confirm));
    void work(read);
    return {refresh:()=>work(read)};
}
