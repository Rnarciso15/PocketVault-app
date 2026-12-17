---
id: PVH-GUIDE-0001
title: "Instalar o PocketVault Desktop e criar o cofre"
slug: desktop/instalar-e-ativar
description: "Instalar o PocketVault Desktop pela Microsoft Store (Windows x64) e criar o primeiro cofre, sem conta, ativação nem licença."
category: desktop
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-16"
product_version: "Estado de 2026-12-16: Desktop distribuído pela Microsoft Store (MSIX x64), sem conta nem ativação; a versão na Store pode ser anterior à do código atual"
sources:
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: Comportamento e âmbito da funcionalidade
  - path: docs/decisions/ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md
    evidence: distribuição pela Microsoft Store em MSIX x64, com atualizações geridas pela Store
related: [PVH-GUIDE-0011, PVH-ARTICLE-0002, PVH-ARTICLE-0053, PVH-ARTICLE-0058]
limitations: ["a versão publicada na Store pode ainda não incluir as últimas alterações do código (por exemplo, o diálogo do kit em três passos): confirma o que vês no ecrã", "a instalação a partir da Store não foi ensaiada num Windows limpo para este artigo"]
changes: ["2026-12-16: a Microsoft Store passa a ser o canal oficial; retirada a secção «em preparação»"]
---

## Antes de instalar

O PocketVault Desktop é para **Windows x64** (Windows 10 ou 11 de 64 bits). O cofre local funciona **sem conta, sem ativação e sem Internet**.

## Instalar pela Microsoft Store

1. Abre a página do PocketVault na Microsoft Store a partir do selo «Microsoft Store» do [site oficial](https://www.pocketvault.pt/). Não procures por nome: confirma que o publicador é o PocketVault e o endereço da página.
2. Escolhe **Obter** (ou **Instalar**). A Store assina o pacote e trata das **atualizações**; o PocketVault não tem atualizador próprio nem pede avisos de instalador não assinado.
3. Abre o PocketVault no menu Iniciar.

O instalador antigo fora da Store (beta 0.5.3, de 2026-10-22) é histórico e já não é o canal oficial; a [lista de versões](/pt-PT/versoes/) guarda os detalhes. Para a extensão do Chrome e para levar o cofre para outro computador, ver [Instalar o PocketVault e levar o cofre para outro computador](../comecar/instalar-e-levar-o-cofre.md).

## Criar o cofre

1. Abre o PocketVault no Windows. Não precisas de conta, de ativação nem de licença.
2. Cria um cofre ou abre o que já existe. Num cofre novo, o PocketVault pede o [kit de recuperação](../seguranca/kit-de-recuperacao.md) em três passos antes de continuares; o [assistente de primeiros passos](../comecar/assistente-de-primeiros-passos.md) ajuda-te com a cópia de segurança.
3. Escolhe uma **palavra-passe principal** longa e exclusiva (por exemplo, várias palavras aleatórias que só tu conheças). Ver [Criar o primeiro cofre e guardar uma palavra-passe](../comecar/criar-cofre-de-teste.md).
4. A ligação a uma conta é **opcional** e só serve para a Cloud (sincronização e Web): [Ligar o Desktop à conta Cloud](../comecar/ligar-desktop-a-conta-cloud.md).

![Ecrã Abrir cofre do PocketVault Desktop, com o campo Palavra-passe principal e o botão Abrir cofre.](/media/desktop-abrir-cofre-pt-PT-1180.webp "O cofre abre-se com a palavra-passe principal. Dados de teste.")

## Atualizar ou voltar a tentar

Antes de instalar uma versão nova, confirma que tens uma cópia recuperável do cofre ([Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)). Os dados ficam em `%LOCALAPPDATA%\PocketVault` e não são apagados ao atualizar. A ligação à conta nunca substitui a palavra-passe principal.
