---
id: PVH-ARTICLE-0002
title: Create your first vault and save a password
slug: getting-started/create-your-first-vault
description: A tutorial with made-up data to create a vault on Windows, save a password and check that it opens again.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, windows, vault, passwords]
keywords: [first vault, get started, new password, master password]
synonyms: [create vault, save password, entries, credentials, open vault, lock]
intent: create a throwaway vault and save the first password without exposing real credentials
type: tutorial
locale: en
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.App/Views/LockedView.xaml
    evidence: 'the "Password principal" and "Confirmar password" fields and the create button (dynamic title)'
  - path: src/PocketVault.App/ShellViewModel.UnlockFeedback.cs
    evidence: texts "Criar cofre", "Abrir cofre", the forgotten-password warning and "A criar o cofre"
  - path: src/PocketVault.App/ShellViewModel.cs
    evidence: errors "Introduz a password principal." and "As passwords não coincidem."
  - path: src/PocketVault.App/Views/EntryEditorView.xaml
    evidence: editor fields and the Gerar and Guardar buttons
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: shortcuts Ctrl + N, Ctrl + Enter, Ctrl + K and Ctrl + L
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: 'the "Kit de recuperação do cofre" section on the Security page'
related: [PVH-ARTICLE-0001, PVH-ARTICLE-0043, PVH-ARTICLE-0044, PVH-ARTICLE-0048]
prerequisites: [Windows x64 with PocketVault Desktop installed through an authorised channel; a new vault with no real data]
limitations: ["the texts were read from the code, not from an installation; it does not prove the distributed version; points marked \"to be confirmed\" need a rehearsal on a throwaway VM"]
changes: ["2026-11-24: English translation of the Portuguese tutorial, with a screenshot sequence"]
translation_source: {"id":"PVH-ARTICLE-0002","locale":"pt-PT","sha256":"ce2e52deff4d5e8471a90a991177a2f99e1a2a380dfdeea6c58e01ff81c93b66","product_version":"build não confirmada; textos lidos no código da master (commit c767a896, 2026-11-10)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Goal

Create a throwaway vault, save a made-up password and check that it is still there after you lock the vault and open it again.

## Availability

This tutorial describes PocketVault Desktop for Windows. The names below were read from the code on `master`, not from a specific installation. The Desktop is installed from the Microsoft Store (see [Install PocketVault Desktop](../desktop/install-and-activate.md)); the Store version may be older than the code and is **not proven** to show exactly these texts. Confirm them on the version you install. The interface is shown in Portuguese, with the English meaning in brackets.

## Prerequisites

- Windows x64 and PocketVault installed through an authorised channel.
- A test vault. **Do not use your real password or real data.** Make up a master password just for this exercise.
- Remember that if you forget the master password you cannot open the vault (see step 2).

## Steps

![Desktop Create vault screen, with the Master password and Confirm password fields empty and the Create vault button.](/media/desktop-criar-cofre-pt-PT-1180.webp)

1. Open PocketVault. On a computer with no vault, the sign-in screen shows the title **Criar cofre** (Create vault).
2. Read the warning under the title: "Escolhe uma password principal. Se a esqueceres, não poderás abrir o cofre." (Choose a master password. If you forget it, you will not be able to open the vault.)
3. In **Password principal**, type the test password. In **Confirmar password** (placeholder "Repete a password"), type it again. If the two differ, the screen shows "As passwords não coincidem." (The passwords do not match.); if you leave the first field empty, it shows "Introduz a password principal." (Enter the master password.)
4. Press **Criar cofre**. While it works the button becomes "A criar o cofre" (Creating the vault) and "Pode demorar alguns segundos." (It may take a few seconds.) appears.
5. When the vault opens, the side menu shows the groups **COFRE**, **CONTEÚDO** and **FERRAMENTAS**. Choose **Passwords**.
6. Press **Nova password** (or **Ctrl + N**). The editor opens, titled "Nova password".

![Desktop New password editor with the fields Name, User or email, Password, Website, Folder, Tags and Notes empty.](/media/desktop-nova-password-pt-PT-1180.webp)

7. Fill in, with made-up values:
   - **Nome** (name; example in the field: "Ex.: GitHub"). It is required; without a name, "Dá um nome a esta password." appears;
   - **Utilizador ou e-mail** (user or email);
   - **Password**. It is required for a new password ("Introduz uma password."). The **Gerar** button creates a 20-character password on this device and the status says "Password criada. Guarda para confirmar." (Password created. Save to confirm.);
   - **Website** (placeholder "https://"), **Pasta** (folder) and **Etiquetas** (tags, separated by commas) are optional.
8. Press **Guardar** (or **Ctrl + Enter**). The status shows "✓ Password guardada".
9. To find the password, type its name in the search box ("Pesquisar por nome, utilizador ou site"; shortcut **Ctrl + K**) and pick it. The detail shows **Utilizador**, **Password** (hidden), **Website** and **Notas**.

![Desktop list of made-up passwords with the GitHub password detail, showing User, hidden Password, Website and the Copy password button.](/media/desktop-passwords-detalhe-pt-PT-1180.webp)

10. Try **Copiar password** (Copy password). The status says for how many seconds the password stays on the clipboard; after that PocketVault clears it.

## Real screenshots

![Desktop Create vault screen with both master passwords filled in and hidden.](/media/app-criar-cofre-pt-PT-1180.webp "Create vault: choose and repeat the master password.")

![Desktop Recovery key window, shown only once, with an OK button.](/media/app-kit-recuperacao-pt-PT-1180.webp "The recovery key is shown only once. Store it away from the computer. This key belongs to a disposable test vault.")

```video
app-kit-recuperacao
```

## Watch it as a screenshot sequence

The images below are real renderings of the Desktop interface (made by the UI tests, with made-up data); **it is not a recording of the installed app**. The captions explain each step.

```video
desktop-primeiros-passos
```

## Result and check

1. Press **Bloquear** (Lock), at the bottom of the side menu (or **Ctrl + L**).
2. The screen becomes **Abrir cofre** (Open vault). Type the same master password and press **Abrir cofre**.

![Desktop Open vault screen with the Master password field, the Open vault button and the link I have a vault recovery code.](/media/desktop-abrir-cofre-pt-PT-1180.webp "The Open vault screen, after you lock.")

3. Under **Passwords**, the made-up password should still be in the list.

If the password shows up and the right password opens the vault, the tutorial is done.

## Optional step: recovery kit

In a new vault, PocketVault asks for the **recovery kit** right after creation, in three steps (generate, keep outside the computer, confirm). If you skip it, the step comes back next time. In **Settings › Security**, the **Vault recovery kit** section has the **Create kit…** button for vaults with no kit. See [Vault recovery kit](../security/recovery-kit.md).

## More screenshots

![Desktop First steps tutorial, step 1 of 6.](/media/app-primeiros-passos-pt-PT-1180.webp)

## Problems and limits

- Without the master password you cannot open the vault; the create screen warns you.
- Do not use this tutorial to migrate real data. Do not send the vault, passwords, codes or copies to support; see [Asking for help safely](../security/asking-for-help-safely.md).

## What has not been rehearsed yet

- The **Criar cofre** screen in the distributed version, on first start, and the name of the button.
- For how many seconds a copied password stays on the clipboard: it depends on the **Limpar o que copias** (clear what you copy) setting under Security, whose default was not read.
- The path from the installer to the first start on a clean virtual machine, with no intermediate steps.

## Related articles

- [Save, copy and edit passwords](../local-vault/save-copy-and-edit-passwords.md)
- [Folders and favourites](../local-vault/folders-and-favourites.md)
- [Vault recovery kit](../security/recovery-kit.md)
- [What is PocketVault?](what-is-pocketvault.md)
