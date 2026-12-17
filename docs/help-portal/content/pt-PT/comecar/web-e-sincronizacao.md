---
id: PVH-ARTICLE-0011
title: Usar o cofre Web e sincronizar com o Desktop
slug: comecar/web-e-sincronizacao
description: Tutorial sobre entrar no cofre Web, desbloqueá-lo e sincronizar com o Desktop, com os limites de disponibilidade.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, web, sincronização, authenticator]
keywords: [cofre Web, entrar, sincronizar agora]
synonyms: [sync, PocketVault Web]
intent: perceber os ecrãs do cofre Web e como sincronizar com o Desktop
type: tutorial
locale: pt-PT
platforms: [Web, Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; textos lidos no código da master (commit c767a896, 2026-11-10)
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: ecrãs de entrada, desbloqueio e biblioteca do cofre Web
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: página «Definições e conta», Authenticator e «Recuperação do MFA»
  - path: src/PocketVault.Web/Client/security/account-page.js
    evidence: mensagens da página de conta (Authenticator, códigos de recuperação)
  - path: src/PocketVault.App/Views/SettingsView.xaml
    evidence: botão «Sincronizar agora» e conflitos de sincronização
  - path: src/PocketVault.App/ShellViewModel.cs
    evidence: mensagens de sincronização («✓ Sincronização concluída», conflitos)
  - path: docs/commercial-and-extension-decisions-2026-10-22.md
    evidence: "direção de produto: Cloud opcional com quotas técnicas iguais para todas as contas"
related: [PVH-ARTICLE-0006, PVH-ARTICLE-0004, PVH-ARTICLE-0010]
prerequisites: [uma conta Web de teste; um cofre Desktop de teste; dados fictícios]
limitations: [o serviço alojado não está confirmado como disponível para todos; o código lido não foi ensaiado ponta a ponta neste trabalho]
changes: ["2026-11-10: novo tutorial com os nomes exatos dos ecrãs Web e Desktop lidos no código da master"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Perceber como se entra e desbloqueia o cofre Web e como sincronizá-lo com o Desktop.

## Disponibilidade

> **Estado.** A Web e a sincronização existem no código, mas **este artigo não afirma que haja um serviço alojado disponível** para todos: a validação ponta a ponta continua por fazer. Se o Desktop recusar sincronizar, o motivo pode ser uma quota técnica ou a ligação (ver «Problemas»). Usa dados fictícios.

## Pré-requisitos

- Uma conta Web criada e confirmada (ver [Criar conta e registar-te na Web](criar-conta-na-web.md)).
- Uma app de autenticação no telemóvel (o ecrã chama-lhe «Authenticator») ou uma passkey.
- Dois segredos distintos: a **palavra-passe da conta** e a **palavra-passe principal** do cofre (ver abaixo).

## Duas palavras-passe, duas funções

A palavra-passe da conta identifica-te no servidor e é enviada para iniciar sessão. A palavra-passe principal cifra o cofre no teu browser e nunca é enviada. Por isso têm de ser diferentes, para o servidor não poder ver a palavra-passe que cifra o cofre. Mais contexto em [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md).

## Parte 1: entrar e desbloquear

1. No ecrã **Entrar no PocketVault**, escreve o **Email** e prime **Continuar**. Se o browser suportar passkeys, aparece antes o botão **Entrar com passkey**.
2. Escreve a **Palavra-passe da conta** e prime **Continuar**.
3. No ecrã «Confirma com o Authenticator», escreve o **Código do Authenticator** (o ecrã pede o código de 6 dígitos que a aplicação mostra nesse momento). Sem acesso ao Authenticator, **Usar código de recuperação** pede um **Código de recuperação de uso único**.
4. Segue-se o ecrã «De volta ao teu espaço» («Está tudo aqui. Só falta abrir.»). Escreve a **Palavra-passe principal** e prime **Desbloquear**. A cifragem e a decifragem acontecem neste browser.
5. O cofre abre numa biblioteca com **Entradas**, **Favoritos**, **Pastas**, **Notas**, **Documentos**, **Conta e definições** e **Ajuda**. Em **Entradas**, **Nova entrada** abre o formulário com **Nome**, **Utilizador**, **Palavra-passe**, **Website**, **Pasta** e **Notas**; **Guardar** grava. **Bloquear** fecha o cofre.

### Authenticator e códigos de recuperação

Em **Conta e definições** (página «Definições e conta») podes **Configurar Authenticator** e, em «Recuperação do MFA», **Gerar códigos de recuperação**. O ecrã explica que são oito códigos de uso único, que gerar novos invalida os anteriores e que recuperam o acesso à conta, mas «não substituem a palavra-passe principal nem recuperam os dados do cofre». Guarda-os fora do dispositivo.

## Parte 2: ligar o Desktop e sincronizar

O cofre local do Desktop funciona sem conta. Para sincronizar, liga primeiro o Desktop à tua conta **pelo browser**, como explica [Ligar o Desktop à conta Cloud](ligar-desktop-a-conta-cloud.md). O Desktop nunca te pede o email, a palavra-passe da conta nem o código do Authenticator.

Depois de ligado:

1. Abre o cofre no Desktop e desbloqueia-o.
2. Prime **Sincronizar agora**. O estado mostra «✓ Sincronização concluída».

### Conflitos

Se o servidor recusar alterações locais, o estado diz «Sincronização concluída com conflitos. Resolve-os antes de alterar esses registos.» e aparece a secção **CONFLITOS DE SINCRONIZAÇÃO**. Para cada conflito há três botões: **Manter ambas**, **Manter local** e **Usar servidor**. **Usar servidor** descarta a alteração local escolhida e não pode ser anulado; **Manter local** e **Manter ambas** só publicam na sincronização seguinte.

## Resultado e verificação

1. Com o mesmo servidor, abre o cofre Web, desbloqueia-o e verifica se uma entrada fictícia criada no Desktop e sincronizada aparece em **Entradas**.
2. Depois altera a entrada num dos lados, sincroniza no Desktop com **Sincronizar agora** e confirma a alteração no outro.

O Web não tem botão próprio de sincronização no código lido: a sincronização é acionada no Desktop.

## Problemas e limitações

- «Desbloqueia o cofre antes de sincronizar.»: o cofre do Desktop está bloqueado.
- «Esta instalação ainda não está ligada à tua conta, ou a ligação expirou…»: usa **Renovar agora**, no aviso no topo da janela, e tenta outra vez (a ligação dura 30 dias).
- «Não foi possível sincronizar. Confirma o servidor e resolve conflitos pendentes.»: falha de ligação, de transporte ou conflitos pendentes.
- A sincronização não substitui uma cópia de segurança; ver [Cópia de segurança e sincronização: o que muda?](../cofre-local/copia-de-seguranca-e-sincronizacao.md).
- Sem a palavra-passe principal não se abre o cofre, e ninguém a recupera por ti.

## Por confirmar na aplicação

- Se o serviço Web alojado está disponível, e em que endereço. Nada disto é afirmado aqui.
- A ordem exata e o aspeto dos ecrãs numa instalação real (passkey, código de recuperação e atualização de conta antiga).
- Se o Desktop aplica as quotas técnicas: estão descritas em [Limites técnicos e quotas](limites-tecnicos.md), mas não foram verificadas no produto.
- Comportamento com várias instalações ligadas à mesma conta.

## Artigos relacionados

- [Usar a extensão do browser com o cofre Web](extensao-do-browser.md)
- [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md)
- [Cópia de segurança e sincronização: o que muda?](../cofre-local/copia-de-seguranca-e-sincronizacao.md)
