// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import test from 'node:test';
import assert from 'node:assert/strict';
import { createAccountSession } from '../src/auth/account-session.js';
import { createPkceClient } from '../src/auth/pkce-client.js';
import { ENTRY_WRITE_SCOPE } from '../src/auth/entry-upload.js';
const id='abcdefghijklmnopabcdefghijklmnop', redirect=`https://${id}.chromiumapp.org/`;
function storage() {const values={};return{session:{get:async keys=>Object.fromEntries(keys.filter(k=>k in values).map(k=>[k,values[k]])),set:async next=>Object.assign(values,next),remove:async keys=>{for(const k of keys)delete values[k];},setAccessLevel:async()=>{}}};}
test('write scope survives trusted session restart and is removed on downgrade/logout',async()=>{
    const store=storage(), session=createAccountSession({storage:store,now:()=>1000});
    await session.storeAccessToken('synthetic-token',300000,0,ENTRY_WRITE_SCOPE);
    const restored=createAccountSession({storage:store,now:()=>1000});await restored.initialize();
    assert.equal(await restored.getAccessScope(),ENTRY_WRITE_SCOPE);
    await restored.storeAccessToken('synthetic-read',300000);
    assert.equal(await restored.getAccessScope(),'vault.read');
    await restored.logout();assert.equal(await restored.getAccessScope(),null);
});
test('PKCE requests narrow scope only explicitly and refuses broader/long-lived or downgraded responses',async()=>{
    for(const [scope,expires,success] of [[ENTRY_WRITE_SCOPE,300,true],[ENTRY_WRITE_SCOPE,301,false],['vault.read',300,false],['vault.write',300,false]]){
        const store=storage(),account=createAccountSession({storage:store,now:()=>1000});
        const client=createPkceClient({identity:{getRedirectURL:()=>redirect},runtime:{id},permissions:{contains:async()=>true},storage:store,clientId:'synthetic-client',account,now:()=>1000,fetch:async()=>({ok:true,json:async()=>({access_token:'synthetic-token',token_type:'Bearer',scope,expires_in:expires})})});
        const prepared=await client.prepareAuthorization({serverOrigin:'https://vault.example.test',entryWrites:true});
        const url=new URL(prepared.authorizationUrl);assert.equal(url.searchParams.get('scope'),ENTRY_WRITE_SCOPE);
        const callback=`${redirect}?code=synthetic-code&state=${url.searchParams.get('state')}`;
        if(success){await client.completeAuthorization({operationId:prepared.operationId,redirectUrl:callback});assert.equal(await account.getAccessScope(),ENTRY_WRITE_SCOPE);}
        else {await assert.rejects(client.completeAuthorization({operationId:prepared.operationId,redirectUrl:callback}));assert.equal(await account.getAccessToken(),null);}
    }
});
