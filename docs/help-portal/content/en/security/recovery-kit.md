---
id: PVH-ARTICLE-0048
title: Vault recovery kit
slug: security/recovery-kit
description: "How to create the Desktop recovery kit in three steps, where to keep it and how to use it if you forget the master password; without it, a forgotten master password cannot be recovered."
category: seguranca
subcategory: conta-e-recuperacao
tags: [tutorial, recovery, kit, master password, security]
keywords: [recovery kit, recovery code, forgot master password, recover vault, Create kit, Save to a file, Print, Verify code]
synonyms: [recovery kit, I lost my password, reset master password, emergency code, regain access, new master password]
intent: create the kit before you need it and know how to use it if you lose the master password
type: how-to
locale: en
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "state as of 2026-12-16 (branch integracao-ux-2026-12-05); three-step kit dialog from the 2026-12-12 UX phase"
status: published
reviewed: 2026-12-16
sources:
  - path: docs/ux-fase2-funcional-2026-12-05.md
    evidence: kit mandatory in new Desktop vaults, generate and save-and-confirm steps, optional .txt file, user declaration, local return marker and verification of the kit in existing vaults
  - path: src/PocketVault.App/Views/RecoveryKitDialog.xaml
    evidence: '"Recovery kit" dialog with Save to a file…, Print…, the declaration, Back and "Lock the vault and do this later"'
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: "Settings › Security: Create kit…, Kit active, Verify code"
  - path: src/PocketVault.App/Views/LockedView.xaml
    evidence: the "I have a vault recovery code" link on the Open vault screen
  - path: docs/decisions/ADR-0057-offline-vault-recovery-kit.md
    evidence: kit format, restricted recovery and that the kit is not a backup
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0029, PVH-ARTICLE-0049, PVH-ARTICLE-0009]
prerequisites: [the Desktop with the vault unlocked; the master password; a safe place outside the computer to keep the code (paper or a USB stick)]
limitations: ["read from the code and the renders; the full rehearsal (create the kit, lose the password and recover) was not done on a clean install", "never send the kit code to anyone, or photograph it or store it in cloud accounts", "the Web has no vault kit: the sign-in recovery codes belong to the account's second factor", "PocketVault cannot know where you kept the code or whether that place is safe"]
changes: ["2026-12-16: rewritten for the three-step kit (mandatory in new vaults), with file, printing and verification of the saved kit", "2026-11-24: new article, draft"]
translation_source: {"id":"PVH-ARTICLE-0048","locale":"pt-PT","sha256":"a8166ef4e72c4b260dbbc328e0758a1a1278d9e0475f5a26d284a025cce4365b","product_version":"estado de 2026-12-16 (ramo integracao-ux-2026-12-05); diálogo do kit em três passos da fase UX de 2026-12-12"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install: always check what you see on screen. The app screens are in Portuguese.

## Summary

The **recovery kit** is a code that lets you **set a new master password without email**. If you forget the master password and do not have the kit, the vault's content **cannot be recovered**: nobody, not even PocketVault, can open it for you. **Whoever has the code can read your vault** (if they also have a copy of it); treat the code like the password itself.

The kit is **not a backup**: it does not store your passwords. For that, see [Create and restore a backup](../local-vault/create-and-restore-a-backup.md).

## When the kit is asked for

- **In a new vault, the kit is mandatory.** After you set the master password (and the second-factor recovery key, if you turn it on), the **Recovery kit** dialog appears over the vault. You cannot skip it: the only way out is **Lock the vault and do this later**, and the step returns the next time you open the vault. Nothing is deleted and the vault never becomes inaccessible.
- **In an existing vault**, access does not change. You can create the kit whenever you like in **Settings › Security**, in the **Vault recovery kit** section, with the **Create kit…** button.

![Desktop Settings, Security tab: Master password, Two-step verification and the Vault recovery kit section with the Create kit button.](/media/desktop-seguranca-pt-PT-1180.webp "Settings › Security: with no kit, the screen warns that a forgotten password cannot be recovered. Test data.")

## Create the kit in three steps

1. **Generate.** Type the **master password**. PocketVault creates a code on your computer and shows it to you **only once**.
2. **Keep.** Keep the code **outside this computer**: printed on paper (**Print…**, which opens Windows printing) or in a text file (**Save to a file…**) on a USB stick. The file is optional and is a plain-text secret: keep it on a stick stored somewhere safe and never in PocketVault's data folder (the app refuses that folder). **Do not take a screenshot** and do not send it by email or chat.
3. **Confirm.** Type the whole code again, tick **I saved the code in a place of my choosing.** and type the master password once more. Press the finish button. The state becomes **Kit active** and PocketVault makes a protective backup before changing the vault.

PocketVault checks that you **typed the code correctly** (and, if you saved a file, that it was written and read back without differences). It cannot check **where** you kept it: the declaration is yours.

If you cancel, if saving the file fails (missing folder, no permission, full disk) or if you pick PocketVault's data folder, the step does not close: read the message, try again or copy the code out by hand. If activation fails, the vault keeps its previous state and the next code is new.

To **renew** the kit (for example, if you think the code was seen), repeat the process in **Settings › Security**. Old copies of the vault still open with the old code: there is no retroactive revocation.

## Check that the saved kit works

In **Settings › Security**, with the kit active, use **Verify the saved kit (changes nothing)**: type the code you kept and press **Verify code**. It confirms that code opens the active kit, without renewing the kit or changing the password.

## Use the kit if you forget the master password

1. On the **Open vault** screen, press **I have a vault recovery code**.

![Desktop Open vault screen with the master password field, the Open vault button and the link I have a vault recovery code.](/media/desktop-abrir-cofre-pt-PT-1180.webp "Open vault: the kit link sits below the button. Test data.")

2. Type the whole code and set a **new master password**. Tick the declaration that you saved the new kit's code.
3. The app confirms "Password and kit updated." Open the vault with the new password. Recovery **replaces the password and the kit** (the old code stops working) and removes local security factors, such as two-step verification, which you have to enrol again.

## Expected result

With the kit active and the code kept safe, you can get back into your vault without the master password and without asking anyone. Without the kit, that route does not exist.

## Common problems

- **"Could not prepare the kit. Check the password and that the vault is local."** The kit only exists in local vaults (without sync turned on). Check the master password.
- **"Could not activate the kit. The vault kept its previous state."** Try again; the vault was not changed.
- **I lost the kit code and the master password.** Recovery is impossible. A [backup](../local-vault/create-and-restore-a-backup.md) also needs the master password from that time.
- **Who has the code?** Whoever has it, with a copy of the vault, can read it. Do not put it in emails, chats, photos or the cloud.
- **On the Web.** The Web has **no vault kit**: the sign-in recovery codes recover the account's second factor, not the vault.

## What has not been rehearsed yet

- The full rehearsal (create, forget the password, recover) on a clean install.
- The exact text of the errors for an invalid code.

## See also

- [Master password and account password: what is the difference?](master-password-and-account-password.md)
- [First-steps wizard](../getting-started/first-steps-wizard.md)
- [Delete your account](delete-your-account.md)
