---
id: PVH-ARTICLE-0027
title: Como instalar o PocketVault
slug: comecar/como-descarregar-e-instalar
description: Passo a passo para instalar o PocketVault no Windows pela Microsoft Store, com imagens de cada passo.
category: comecar
subcategory: primeiros-passos
tags: [instalação, windows, microsoft-store]
keywords: [instalar PocketVault, descarregar PocketVault, Microsoft Store, Windows]
synonyms: [instalar o PocketVault, onde descarregar, setup]
intent: instalar o PocketVault no Windows
type: how-to
locale: pt-PT
platforms: [Windows x64]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: marketing/index.html
    evidence: ligação oficial para o PocketVault na Microsoft Store e requisitos Windows 10 19041 ou superior
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: distribuição gratuita, sem comercialização
related: [PVH-ARTICLE-0002]
prerequisites: ["Windows 10 (versão 19041) ou superior, de 64 bits", "Ligação à Internet para descarregar a aplicação"]
limitations: []
changes: ["2026-12-12: reescrito para a instalação pela Microsoft Store, com imagens por passo"]
---
## Resumo

O PocketVault instala-se pela Microsoft Store. É gratuito, a Store trata das atualizações e não precisas de conta PocketVault para o usar.

![Selo oficial da Microsoft Store.](/media/logo-microsoft-store-pt-PT.webp)

## O que vais precisar

- Um computador com Windows 10 (versão 19041) ou superior, de 64 bits.
- Ligação à Internet para descarregar a aplicação. Depois de instalada, o cofre local funciona sem Internet.

## Passos

1. Abre a [página do PocketVault na Microsoft Store](https://apps.microsoft.com/detail/9P9BGVMS9VXL). Na página aparece o botão **Instalar**.

![Página do PocketVault na Microsoft Store, com o botão Instalar e a categoria Segurança.](/media/store-pagina-pt-PT-1600.webp "Passo 1: a página do PocketVault na Microsoft Store.")

2. Prime **Instalar**. O Windows abre a aplicação Microsoft Store na página do PocketVault; se for pedido, prime **Instalar** (ou **Obter**) também aí.
3. Espera que a Store termine a transferência. A aplicação fica no menu Iniciar com o nome **PocketVault**.
4. Abre o PocketVault. Num computador sem cofre, aparece o ecrã **Criar cofre**.

![Ecrã Criar cofre do Desktop, com os campos Password principal e Confirmar password e o botão Criar cofre.](/media/desktop-criar-cofre-pt-PT-1180.webp "Passo 4: o primeiro ecrã do PocketVault.")

5. Segue o guia [Criar o teu primeiro cofre](criar-cofre-de-teste.md) para escolheres a password principal e guardares a primeira password.

## Resultado e verificação

O PocketVault abre no ecrã **Criar cofre**. Se não abrir, confirma que a instalação terminou na Microsoft Store.

## Problemas e limitações

- O botão **Instalar** não aparece: confirma que o Windows é de 64 bits e versão 19041 ou superior.
- Instala o PocketVault só pela Microsoft Store. Não o descarregues de outros sítios.
- Não envies ao suporte o cofre, passwords ou capturas com dados reais.

## Artigos relacionados

- [Criar o teu primeiro cofre](criar-cofre-de-teste.md)
- [O que é o PocketVault?](o-que-e-pocketvault.md)
