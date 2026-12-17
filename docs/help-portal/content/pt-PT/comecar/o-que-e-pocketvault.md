---
id: PVH-ARTICLE-0001
title: O que é o PocketVault e onde o instalar?
slug: comecar/o-que-e-pocketvault
description: O PocketVault é um gestor de passwords gratuito e de código aberto para Windows, disponível na Microsoft Store.
category: comecar
subcategory: primeiros-passos
tags: [desktop, cofre, introducao, microsoft-store]
keywords: [gestor de passwords, cofre local, instalar PocketVault, Microsoft Store]
synonyms: [cofre de passwords, PocketVault Desktop]
intent: perceber o que é o PocketVault e onde o instalar
type: concept
locale: pt-PT
platforms: [Windows x64]
plans: []
feature_status: PARCIAL
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-16
sources:
  - path: docs/decisions/ADR-0091-lancamento-academico-publico.md
    evidence: a designação beta deixa de ser a direção da nova versão académica; as releases beta históricas conservam os factos originais
  - path: docs/releases/catalog.yml
    evidence: registo histórico da versão 0.5.3-beta.1, do instalador e do SHA-256 publicados
  - path: docs/desktop-installation.md
    evidence: estado de assinatura do instalador na publicação original
related: [PVH-ARTICLE-0056, PVH-ARTICLE-0058, PVH-GUIDE-0001]
prerequisites: []
limitations: []
changes: ["2026-12-12: disponível na Microsoft Store; removidas as referências a versão académica em preparação e à beta histórica"]
---
O PocketVault é um gestor de passwords gratuito e de código aberto para Windows. Guarda passwords, notas e documentos num cofre cifrado no teu computador.

## O que podes fazer

- Usar o cofre local sem conta e sem Internet.
- Gerar passwords, importar ficheiros CSV e criar cópias de segurança cifradas.
- Ligar uma conta individual, se quiseres, para aceder ao cofre Web e sincronizar entre dispositivos.
- Usar a extensão do browser, se quiseres, para preencher passwords.

## Onde instalar

Instala o PocketVault pela [Microsoft Store](https://apps.microsoft.com/detail/9P9BGVMS9VXL). Precisas de Windows 10 (versão 19041) ou superior, de 64 bits. A extensão do Chrome ainda não foi submetida à Chrome Web Store: até lá, há um ZIP de instalação manual. Ver [Instalar o PocketVault e levar o cofre para outro computador](instalar-e-levar-o-cofre.md).

## Preço e licença

O PocketVault é gratuito e está licenciado ao abrigo da AGPL-3.0-only. Se quiseres ajudar, podes fazer um donativo voluntário no [Buy Me a Coffee](https://buymeacoffee.com/pocketvault); não desbloqueia nada.

## Antes de guardares passwords importantes

Se perderes a password principal e o kit de recuperação, ninguém consegue recuperar o cofre. Guarda o kit de recuperação e mantém uma cópia de segurança num local separado.
