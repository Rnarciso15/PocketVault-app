---
id: PVH-ARTICLE-0046
title: Password generator
slug: local-vault/password-generator
description: "How to create strong passwords on the Desktop: length, character types, look-alike characters and how to use the generated password for an account."
category: cofre-local
subcategory: ferramentas
tags: [tutorial, generator, strong password, desktop]
keywords: [generator, generate password, random password, length, symbols, look-alike characters, Use for an account]
synonyms: [create a secure password, strong password, random password generator, credential generator]
intent: generate a strong password and use it without typing it
type: how-to
locale: en
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop on the Microsoft Store (status on 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/GeneratorView.xaml
    evidence: Comprimento, four character types, "Mais opções" (look-alike characters, exact length 4 to 256), Copiar, Gerar outra and "Usar numa conta"
  - path: tests/PocketVault.UnitTests/GeneratorPageTests.cs
    evidence: source of the generator renders (randomly generated data, no real secrets)
related: [PVH-ARTICLE-0043, PVH-ARTICLE-0044, PVH-ARTICLE-0047]
prerequisites: [the Desktop open with the vault unlocked]
limitations: []
changes: ["2026-11-24: English translation of the Portuguese how-to", "2026-12-12: reviewed against the interface texts in the code and published"]
translation_source: {"id":"PVH-ARTICLE-0046","locale":"pt-PT","sha256":"ef5ff0e6338106fae76ba823d15ff0c1ec2a3bb4f6ffff3e0b54bfe0e0c7deb0","product_version":"PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"}
---

## Summary

The generator creates random passwords **on this computer**: "Gerada neste computador. Nada é enviado para a internet." (Generated on this computer. Nothing is sent to the internet.) You pick the length and character types, copy, and use the password for an account.

## Steps

1. In the side menu, group **FERRAMENTAS** (tools), choose **Gerador** (Generator).
2. Drag **Comprimento** (length; the example uses 20 characters). Longer passwords are stronger.
3. Turn **Letras maiúsculas** (uppercase), **Letras minúsculas** (lowercase), **Números** (numbers) and **Símbolos** (symbols) on or off.
4. Press **Copiar** (Copy) to copy the password, or **Gerar outra** (Generate another) for a new one.

![Desktop Generator page with a 20-character password, the Copy and Generate another buttons, the Length slider and the four character-type switches on.](/media/desktop-gerador-pt-PT-1180.webp "Desktop: Generator.")

5. Under **Mais opções** (more options), turn on **Evitar caracteres parecidos** (avoid look-alike characters: 0, O, 1, l, I), or fix the **Comprimento exato** (exact length, 4 to 256).

![Generator with More options open: Avoid look-alike characters on and exact length 20 (4 to 256).](/media/desktop-gerador-opcoes-pt-PT-1180.webp "Desktop: More options.")

6. To use it right away, press **Usar numa conta** (Use for an account, top right): it takes the generated password to an account; the exact result is still to be confirmed on an installation. In a password's editor, the **Gerar** button creates a 20-character password in the field itself.

Screenshot sequence: generator, favourites and folders.

Recording of the Desktop app (synthetic data): open the Generator, generate another password, turn symbols off and copy it.

```video
app-gerador
```

In the Web vault, the **Generate** button on the “New password” form does the same in your browser:

```video
web-gerador
```



## Expected result

You have a random password, copied or already in a new password, that never left this computer.

## More screenshots

![Desktop Generator page with the length, the character types and the Copy and Generate another buttons.](/media/app-gerador-pt-PT-1180.webp)

## Common problems

- **The site rejects the password.** Some sites do not accept certain symbols or such a long length. Turn **Símbolos** off or shorten it and generate another.
- **I cannot type the password by hand.** Turn on **Evitar caracteres parecidos** and use **Copiar**.
- **I left the generator without copying.** Generate another and save it straight into a password in the vault.


## See also

- [Save, copy and edit passwords](save-copy-and-edit-passwords.md)
- [Folders and favourites](folders-and-favourites.md)
