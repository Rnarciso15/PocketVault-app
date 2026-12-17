---
id: PVH-ARTICLE-0014
title: I think I have been compromised
slug: security/if-you-think-you-are-compromised
description: A list of steps in priority order for when you suspect someone saw your master password, your account or your computer.
category: seguranca
subcategory: modelo-de-seguranca
tags: [incident, compromised, sessions, mfa, recovery]
keywords: [hacked account, exposed password, malware, end sessions, change password]
synonyms: [I was hacked, stolen account, unauthorised access]
intent: react quickly and in the right order to a suspicion of unauthorised access
type: troubleshooting
locale: en
platforms: [Windows Desktop, Web]
feature_status: PARCIAL
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: '"Definições e conta" page with "Terminar outras sessões", "Terminar sessão", "Configurar Authenticator" and "Gerar códigos de recuperação"'
  - path: src/PocketVault.App/Views/SecurityView.xaml
    evidence: '"Password principal" row with the "Alterar…" button and the list of what protection does not cover (malware, vault files with the master password)'
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: '"Kit de recuperação do cofre" and the "Preparar ou renovar kit" button'
  - path: docs/security-invariants.md
    evidence: malware on the computer is a residual risk; account recovery never recovers the vault
  - path: docs/help-portal/content/pt-PT/seguranca/pedir-ajuda-sem-partilhar-segredos.md
    evidence: what never to send to support
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0007, PVH-ARTICLE-0009, PVH-ARTICLE-0054]
prerequisites: ["access to a computer and a phone you trust"]
limitations: ["the server can revoke a Desktop device but we found no screen in the code that lists the devices linked to the account", "the exact button texts were not rehearsed on an installation", "the proposed order is general guidance and guarantees no result"]
changes: ["2026-12-05: English translation of the Portuguese article"]
translation_source: {"id":"PVH-ARTICLE-0014","locale":"pt-PT","sha256":"a78490160ace124207521e676e8d5a6f67b6e30ad18f1ce2c29cba039803ba2b","product_version":"textos lidos no código da integração final de 2026-11-10; sem ensaio numa instalação"}
---

## Goal

Reduce the damage when you suspect someone saw your master password, got into your account or controls your computer.

> **Verification status.** Written from the application code. This article is not an incident-response service: PocketVault is an academic project, made by one person, with no external security review. When in doubt, treat the situation as serious.

## First: isolate and think

1. If you think the **computer** has malware, do not type more passwords on it. Use another computer or your phone, as long as they are clean.
2. **Do not delete the vault** or uninstall anything yet. You may need it.
3. Do not answer messages that ask for passwords, codes or the vault file (see [Asking for help without sharing secrets](asking-for-help-safely.md)).

## Step 1: protect what matters most, outside PocketVault

On a trusted device, change the passwords of the most critical accounts kept in the vault, in this order: your **main email** (because it recovers the other accounts), **banks and payments**, **work** accounts and only then the rest. Turn on two-step verification on each one, where possible.

If you are not sure the master password was exposed, do this anyway for the critical accounts: it is the step with the most effect.

## Step 2: the PocketVault account (Web)

If you have a Web account, open **Definições e conta** (`/account`) on a clean device.

1. Press **Terminar outras sessões** (end other sessions). This closes the account's sessions on other devices and browsers. Then press **Terminar sessão** at the end if you also want to leave this one.
2. Change the **account password**. The exact button name and path are still to be confirmed; there is a password-recovery flow by email ("Alterar password da conta").
3. Under **Authenticator**, **Configurar Authenticator** lets you replace the second factor. To do so, the screen asks for the code from the previous Authenticator or a recovery code.
4. Under **Recuperação do MFA**, **Gerar códigos de recuperação** creates eight new codes and invalidates the old ones. Keep them away from the suspect computer.

The account password and the master password are different things (see [Master password and account password](master-password-and-account-password.md)). If you used the same one for both, change both.

## Step 3: the vault

1. On a **clean** computer, open PocketVault Desktop and go to **Segurança**. On the **Password principal** row, press **Alterar…**. The dialog asks for the current and the new password, twice.
2. Consider renewing the **Kit de recuperação do cofre** (**Settings › Security › Create kit…**, which creates a new kit). Whoever has the old kit can recover the vault content, so treat it like a password. The project's security invariants do not promise that renewing the kit revokes **old backups**: a copy made before the change may still open with the password it had at the time.
3. If you have **backups** in shared places, delete those that are reachable by people who should not have them, and create a new one after changing the password (see [Create and restore a backup](../local-vault/create-and-restore-a-backup.md)).

If the cause is **malware on the computer**, changing the password on that computer does not fix it: the malware can see the new one. Clean or reinstall the system first, or change the password on a clean computer.

## Step 4: browser extension and devices

- If you used the extension with the Web account, end the sessions as in step 2 and remove the extension from the suspect browser. The extension link can be revoked; the exact screen is still to be confirmed.
- The **linked Desktop devices** that sync with the server: the server has an operation to revoke a device, but we found no screen in the code that lists the devices linked to the account. "Terminar outras sessões" and changing the account password are the known path; confirm in the version you use.

## What we cannot do

- We cannot reset the master password or open the vault for you.
- We cannot see who accessed the content, because we never see it decrypted.
- We do not promise to detect unauthorised access: PocketVault has no telemetry.

## Reporting

If you think the problem may be the product's (and not only yours), describe what you observed **without secrets** (see [Asking for help without sharing secrets](asking-for-help-safely.md)). The security channel is not fixed yet. If the suspicion involves third parties' personal data, consider your legal duties.

## To be confirmed in the app

- The exact name and location of the buttons to change the account password and to view/end sessions, and what the Desktop does after sessions are ended.
- Whether a screen for linked devices and for revoking devices or the extension exists (revocation exists on the server).
- Whether the kit screen warns about old backups.
- The security reporting channel.

## Related articles

- [Passkeys and two-step verification](passkeys-and-two-step-verification.md)
- [Master password and account password](master-password-and-account-password.md)
- [Asking for help without sharing secrets](asking-for-help-safely.md)
