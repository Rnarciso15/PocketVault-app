---
id: PVH-ARTICLE-0029
title: Assistente de primeiros passos (6 passos)
slug: comecar/assistente-de-primeiros-passos
description: "Os seis passos do tutorial «Primeiros passos» do Desktop: proteger o acesso (kit de recuperação), bloqueio e área de transferência, primeira cópia de segurança, extensão, logos dos sites e resumo."
category: comecar
subcategory: primeiros-passos
tags: [assistente, primeiros passos, kit de recuperação, backup, extensão]
keywords: [assistente inicial, primeiros passos, kit de recuperação, Saltar]
synonyms: [onboarding, tutorial inicial, guia inicial]
intent: saber o que o assistente pede, como saltá-lo e onde o reabrir
type: how-to
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "estado de 2026-12-16 (ramo integracao-ux-2026-12-05); textos de design-system/onboarding/guide.pt-PT.json"
status: published
reviewed: 2026-12-16
sources:
  - path: design-system/onboarding/guide.pt-PT.json
    evidence: os seis passos do tutorial, os botões Saltar o tutorial, Anterior, Agora não, Seguinte e Concluir e o resumo
  - path: src/PocketVault.App/Presentation/OnboardingViewModel.cs
    evidence: três passos (kit de recuperação, cópia de segurança, extensão), «Passo N de 3», Anterior, Seguinte e Saltar; mostra-se uma vez e pode reabrir-se em Definições
  - path: src/PocketVault.App/Views/OnboardingWindow.xaml
    evidence: janela «Primeiros passos» com os botões Saltar, Anterior e Seguinte
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [um cofre aberto no Desktop]
limitations: ["os textos foram lidos no código e não numa instalação; o assistente não bloqueia o uso do cofre"]
changes: ["2026-12-16: tutorial de seis passos (bloqueio e área de transferência, logos dos sites e resumo)", "2026-11-18: artigo novo, em rascunho"]
---

> **Estado da verificação.** Texto escrito a partir do código e dos renders da aplicação, com dados sintéticos. Ainda não foi ensaiado num Windows limpo: confirma sempre o que vês no ecrã.

## Objetivo

Percorrer o tutorial curto que o PocketVault mostra uma vez depois do primeiro desbloqueio, e saber onde o voltar a abrir.

## Como funciona

O tutorial tem **seis passos**. Cada um mostra «Passo N de 6» e os botões **Anterior** e **Seguinte** (no fim, **Concluir**). **Saltar o tutorial** está sempre disponível e **nunca bloqueia** o uso do cofre. A escolha (concluído ou saltado) fica guardada só neste computador.

![Passo 2 de 6 do tutorial do Desktop, Bloqueio e área de transferência, com dois menus de tempos e os botões Anterior e Seguinte.](/media/desktop-tutorial-passo2-pt-PT-560.webp "Passo 2 de 6: os dois tempos que protegem num computador partilhado. Dados de teste.")

## Os seis passos

1. **Proteger o acesso.** O kit de recuperação deixa-te voltar a entrar se esqueceres a palavra-passe principal; guarda-o fora deste computador. O botão **Abrir a Segurança** leva-te a **Definições › Segurança**. Ver [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md).
2. **Bloqueio e área de transferência.** Escolhe o **Bloqueio automático** e a **Limpeza da área de transferência** (tempos mais curtos protegem mais num computador partilhado) e prime **Guardar**.
3. **Fazer a primeira cópia de segurança.** Uma cópia cifrada protege-te de um disco avariado; guarda-a noutro sítio, por exemplo num disco externo. **Fazer cópia agora** abre **Backups**. Ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md).
4. **Preencher no browser.** A extensão do PocketVault preenche as palavras-passe nos sites quando lhe pedes; instalá-la é opcional (**Ver como instalar** ou **Agora não**). Usa o cofre Web da tua conta; ainda não há modo ligado ao cofre local. Ver [Instalar o PocketVault e levar o cofre para outro computador](instalar-e-levar-o-cofre.md).
5. **Mostrar os logos dos sites?** Opcional e desligado até escolheres: o PocketVault pode ir buscar o logo de cada site ao próprio site, que (e a tua rede) fica a saber que este dispositivo o contactou. O pedido não leva o utilizador nem a palavra-passe e não passa pelos servidores do PocketVault. Por agora esta escolha só fica guardada.
6. **Está feito.** O resumo mostra as tuas escolhas (bloqueio automático, limpeza da área de transferência e logos dos sites). Podes mudá-las quando quiseres.

## Reabrir o tutorial

Vai a **Definições › Geral** e, em **Primeiros passos**, prime **Abrir assistente**. O tutorial recomeça no passo 1.

## Resultado e verificação

Ao concluir ou saltar, a janela fecha e o cofre continua aberto.

## Problemas e limitações

- O tutorial só aparece depois de desbloqueares o cofre.
- Cada passo diz onde fazer a ação; só **Guardar**, **Abrir a Segurança**, **Fazer cópia agora** e **Ver como instalar** levam à ação por ti, sem a fazerem sozinhos.
- A escolha dos logos só fica guardada: o PocketVault ainda não vai buscar logos.

## O que ainda não foi ensaiado

- Os textos exatos da janela e dos botões na versão distribuída pela Store.
