---
id: PVH-ARTICLE-0049
title: Eliminar a conta
slug: seguranca/eliminar-a-conta
description: "O que acontece quando eliminas a conta Web, o que precisas de guardar antes e como confirmar a eliminação, que não tem recuperação."
category: seguranca
subcategory: conta-e-recuperacao
tags: [tutorial, conta, eliminar, privacidade, rgpd]
keywords: [eliminar conta, apagar conta, cancelar conta, ELIMINAR A MINHA CONTA, Eliminar definitivamente, remover os meus dados]
synonyms: [apagar os meus dados, fechar conta, sair do serviço, direito ao apagamento, delete account]
intent: eliminar a conta com segurança, depois de guardar uma cópia do que queres conservar
type: how-to
locale: pt-PT
platforms: [Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: painel «Eliminar a conta» com o aviso, a lista «O que acontece», os campos de confirmação e o botão «Eliminar definitivamente»
  - path: src/PocketVault.Web/Client/security/account-deletion.js
    evidence: lógica do formulário de eliminação e dos estados
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: "o que não muda: eliminação de conta e RGPD para testadores reais"
related: [PVH-ARTICLE-0009, PVH-ARTICLE-0048]
prerequisites: [conta Web com sessão iniciada; uma cópia (backup) do que queres guardar; a password da conta e o Authenticator ou um código de recuperação]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

Eliminar a conta apaga a tua **conta Web**, o **cofre cifrado** e os **documentos guardados no servidor**. **Não há recuperação.** O cofre local do Desktop é outra coisa: continua no teu computador (ver Privacidade e dados locais).

## Antes de começares

1. **Guarda uma cópia.** A página avisa: exporta ou guarda um backup do cofre no Desktop antes de continuares, porque a ação não pode ser desfeita. Ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md).
2. Tem à mão a **palavra-passe da conta** e o **Authenticator** (ou um código de recuperação de uso único).
3. Lê o que acontece: a conta, o cofre cifrado e os documentos no servidor são eliminados. O PocketVault é gratuito: não há subscrições nem faturação.

## Passos

1. Entra na conta e abre **Definições e conta** (`/account`).
2. Na secção **Eliminar a conta**, prime **Eliminar a minha conta…**.
3. Preenche o formulário: **Palavra-passe da conta**, **Código do Authenticator** (ou **código de recuperação de uso único**) e escreve a frase **ELIMINAR A MINHA CONTA**.
4. Prime **Eliminar definitivamente**.

## Resultado esperado

A conta, o cofre cifrado e os documentos no servidor são eliminados e a sessão termina. Já não consegues entrar com essa conta.

## Problemas comuns

- **O botão não faz nada.** Todos os campos têm de estar preenchidos e a frase tem de ser escrita exatamente (maiúsculas incluídas).
- **O código do Authenticator é recusado.** Confirma a hora do telemóvel e tenta o seguinte, ou usa um código de recuperação.
- **Quero apenas sair, não apagar.** Termina a sessão em vez de eliminar a conta; eliminar é definitivo.
- **Quero os meus dados antes de apagar.** Cria um backup no Desktop e exporta o que precisares. Ver [Guardar documentos no cofre](../cofre-local/documentos-cifrados.md).


## Ver também

- Privacidade e dados locais
- [Kit de recuperação do cofre](kit-de-recuperacao.md)
- Perguntas frequentes
