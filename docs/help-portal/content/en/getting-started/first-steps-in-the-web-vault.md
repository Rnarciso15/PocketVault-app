---
id: PVH-ARTICLE-0042
title: First steps in the Web vault
slug: getting-started/first-steps-in-the-web-vault
description: "Sign in, unlock and use the Web vault for the first time: create a password, copy it and lock the vault, using the demo that stores nothing."
category: comecar
subcategory: conta-e-web
tags: [tutorial, web, vault, demo, unlock]
keywords: [Web vault, vault-demo, demo, sign in, unlock vault, new password, copy password, lock]
synonyms: [use the vault in the browser, try without an account, first use, entries, credentials]
intent: try the Web vault, see the unlock screen and do the first actions with made-up passwords
type: tutorial
locale: en
platforms: [Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: routes /entrar, /criar-conta and /vault-demo; the "Desbloquear cofre" screen, demo banner, New password form and detail
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: keys C, U and N with focus on the list or detail, never in a text field
  - path: src/PocketVault.Web/Client/security/vault-demo-memory.js
    evidence: the demo keeps data in memory only, in this tab
  - path: docs/help-portal/media/manifest.json
    evidence: origin of the screenshots and videos (local demo, made-up data)
related: [PVH-ARTICLE-0040, PVH-ARTICLE-0043, PVH-ARTICLE-0044]
prerequisites: [a current browser; for the real vault, an active Web account; for the demo, nothing]
limitations: ["the real vault needs an active account and was not recorded: screenshots and videos are of the demo page", "in the demo, data disappears when you reload or close the tab"]
changes: ["2026-11-24: English translation of the Portuguese tutorial"]
translation_source: {"id":"PVH-ARTICLE-0042","locale":"pt-PT","sha256":"f15589c67f86b78bd033d1d987ca83f6b1d54e4e3213878053c4d94d3880e5ca","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

The Web vault is the same encrypted vault, in the browser. Here you open the demo, create a password, copy it and lock the vault. The **demo stores nothing**: the content exists only in the tab and disappears when you reload or close it.

## Prerequisites

- A current browser.
- For the **real** vault (`/entrar`): an active Web account ([create the account](create-a-web-account.md) and confirm your email).
- For the **demo** (`/vault-demo`): nothing. Use made-up data only.

## Steps

1. Open `/vault-demo`. You see the banner "Demonstração temporária: usa apenas dados fictícios." (Temporary demo: use made-up data only) and the **Desbloquear cofre** (Unlock vault) screen.

![Unlock vault screen of the Web vault demo, with the demo banner, the Master password field and the Unlock button.](/media/web-desbloquear-pt-PT-1280.webp "The demo's unlock screen.")

2. Type a made-up master password in **Password principal** and press **Desbloquear**. If you decline the optional cookies in the banner, the vault works just the same.
3. The vault opens on **Passwords**, empty: "Sem passwords. Não há passwords nesta cópia." (No passwords.)

![Web vault demo open on Passwords, empty, with the sidebar (Passwords, Favourites, Folders) and the New password button.](/media/web-cofre-vazio-pt-PT-1280.webp "Empty vault.")

4. Press **Nova password** (New password). Fill in **Nome** (name), **Utilizador** (user) and **Website** with made-up values. The **Gerar uma password** (generate a password) button creates a strong password. Under **Pasta** (folder) you can pick "Nova pasta…" (new folder) and name it; **Favorito** ticks the star. Press **Guardar** (save).

![New password panel of the Web vault with the name GitHub, the user pessoa-dev, a generated password, a website and the folder Trabalho being created.](/media/web-nova-password-formulario-pt-PT-1280.webp "The New password form, filled in.")

5. Pick the password in the list. The detail shows **Utilizador**, **Password** (hidden), **Website** and buttons to copy the user, show the password, copy the password and open the website.

![List with four made-up passwords and the detail of the GitHub password, with user, hidden password and website.](/media/web-lista-e-detalhe-pt-PT-1280.webp "List and detail.")

6. Press **Copiar a password** (Copy the password). "Password copiada." (Password copied) appears and the clipboard is cleared after a while. With focus on the list or the detail, the keys **C** (copy password), **U** (copy user) and **N** (new password) do the same; they never act while you are typing in a text field.
7. When you are done, press **Bloquear** (Lock). To come back, type the master password and press **Desbloquear**.

Watch the whole path (create and copy):

```video
tutorial-criar-e-copiar-password
```

And locking and unlocking:

```video
web-bloquear-e-desbloquear
```

## Notes and documents in the Web vault

```video
web-notas
```

```video
web-documentos
```

## Expected result

You have a password in the list, you copied it without typing it, and you saw the vault close and open again. In the **real** vault the data stays encrypted and synchronised with your account; in the demo it disappears when you reload.

## What the real vault looks like

In the real vault, `/entrar` asks for your email, then the account password and the Authenticator code; only then does it ask for the **master password** to open the vault. The master password encrypts the vault in this browser and is never sent to the server.

![Sign in to PocketVault screen, with the Email field and the Continue and Create account buttons.](/media/web-entrar-email-pt-PT-1280.webp "Sign in: the first step asks for the email.")

## More screenshots

![Web vault First steps tutorial, step 1.](/media/web-primeiros-passos-1-pt-PT-1280.webp)

![First steps tutorial, step 2 (real screenshot, with fictional data).](/media/web-primeiros-passos-2-pt-PT-1280.webp)

![First steps tutorial, step 3 (real screenshot, with fictional data).](/media/web-primeiros-passos-3-pt-PT-1280.webp)

![First steps tutorial, step 4 (real screenshot, with fictional data).](/media/web-primeiros-passos-4-pt-PT-1280.webp)

![First steps tutorial, step 5 (real screenshot, with fictional data).](/media/web-primeiros-passos-5-pt-PT-1280.webp)

![First steps tutorial, step 6 (real screenshot, with fictional data).](/media/web-primeiros-passos-6-pt-PT-1280.webp)

![Screen to create the Web vault.](/media/web-criar-cofre-pt-PT-1280.webp)

![New Web vault, still with no passwords.](/media/web-cofre-novo-pt-PT-1280.webp)

![Web vault with fictional passwords.](/media/web-cofre-com-passwords-pt-PT-1280.webp)

![Search in the Web vault (real screenshot, with fictional data).](/media/web-pesquisa-pt-PT-1280.webp)

![Web vault Notes page with no notes.](/media/web-notas-vazio-pt-PT-1280.webp)

![Web vault notes editor (real screenshot, with fictional data).](/media/web-nota-editor-pt-PT-1280.webp)

![Saved note in the Web vault (real screenshot, with fictional data).](/media/web-nota-guardada-pt-PT-1280.webp)

![Web vault Documents page with no documents.](/media/web-documentos-vazio-pt-PT-1280.webp)

![Fictional document saved in the Web vault.](/media/web-documento-guardado-pt-PT-1280.webp)

![Locked Web vault on a phone screen.](/media/web-movel-bloqueado-pt-PT-390.webp)

![Open Web vault on a phone screen.](/media/web-movel-cofre-pt-PT-390.webp)

## Common problems

- **A key does not copy.** Focus must be on the list or the detail, not in a text field.
- **My data disappeared.** In the demo that is expected. In the real vault it should not happen: see [Troubleshooting](troubleshooting.md).
- **I forgot the master password.** Only the [recovery kit](../security/recovery-kit.md) restores it.

## To be confirmed in the app

- The real vault (with an active account) was not recorded; the texts come from the code and the demo.
- The exact order of sign-in screens with a passkey, on devices that support it.

## See also

- [Save, copy and edit passwords](../local-vault/save-copy-and-edit-passwords.md)
- [Folders and favourites](../local-vault/folders-and-favourites.md)
