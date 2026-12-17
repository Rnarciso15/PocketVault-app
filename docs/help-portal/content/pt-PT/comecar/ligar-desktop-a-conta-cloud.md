---
id: PVH-ARTICLE-0053
title: Ligar o Desktop à conta Cloud (opcional)
slug: comecar/ligar-desktop-a-conta-cloud
description: Como ligar o Desktop à tua conta pelo browser, o que a ligação permite, como a renovar e como a desligar, sem nunca escreveres a palavra-passe da conta na aplicação.
category: comecar
subcategory: conta-e-web
tags: [tutorial, conta, cloud, sincronização, desktop]
keywords: [ligar conta, Ligar conta, Desligar conta, PKCE, browser, renovar ligação, sincronizar Desktop]
synonyms: [associar conta, iniciar sessão no Desktop, ligação da conta, conectar à cloud]
intent: ligar o Desktop à conta Cloud sem pôr a palavra-passe da conta na aplicação
type: how-to
locale: pt-PT
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; comportamento lido no código e nos ADR a 2026-12-05
status: published
reviewed: 2026-12-05
sources:
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: ligação da conta pelo browser (PKCE, token de dispositivo de 30 dias), banner de renovação 7 dias antes, adenda de 2026-12-04 (o cofre local abre sem conta nem ativação)
  - path: docs/current-status.md
    evidence: «Desktop sem ativação — 2026-12-04»; por validar num Windows limpo
  - path: src/PocketVault.App/Presentation/ConnectionRenewalViewModel.cs
    evidence: «Renovar agora» reutiliza «Ligar conta»; email, palavra-passe e MFA nunca passam pela aplicação
related: [PVH-ARTICLE-0011, PVH-ARTICLE-0004, PVH-ARTICLE-0052]
prerequisites: [uma conta Web já criada e confirmada; o Desktop aberto; um browser]
limitations: ["a ligação a um serviço alojado real não foi ensaiada: o fluxo foi lido no código e nos testes", "o cofre local nunca depende desta ligação"]
changes: ["2026-12-05: artigo novo, alinhado com a decisão de 2026-12-02 (cofre local sem conta nem ativação)"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Resumo

O **cofre local** do Desktop funciona **sem conta, sem ativação e sem Internet**. Ligar uma conta é opcional e só serve para a **Cloud**: sincronização cifrada e acesso ao cofre Web. Esta ligação faz-se **no browser**; o Desktop nunca recebe o teu email, a palavra-passe da conta nem o código do Authenticator.

## Antes de começares

- Uma conta Web criada e confirmada ([Criar conta e registar-te na Web](criar-conta-na-web.md)).
- A **palavra-passe principal** do cofre à mão. A conta não a substitui nem a recupera ([Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md)).

## Passos

1. No Desktop, com o cofre aberto, vai à página da **Conta** e escolhe **Ligar conta**.
2. O PocketVault abre o browser predefinido numa página de autorização do serviço. Confirma que o endereço é o do serviço oficial do PocketVault antes de escreveres seja o que for; em caso de dúvida, não continues.
3. Entra com o email, a palavra-passe da conta e o código do Authenticator (ou com uma passkey, se a configuraste), e aceita o consentimento.
4. O browser devolve o resultado ao Desktop por um endereço local (`127.0.0.1`), com verificação PKCE: só a aplicação que iniciou o pedido consegue concluí-lo.
5. Volta ao Desktop. A conta fica ligada **neste dispositivo**; a sincronização passa a poder ser usada ([Usar o cofre Web e sincronizar com o Desktop](web-e-sincronizacao.md)).

## Resultado esperado

A página da Conta mostra a ligação feita. O cofre local continua a abrir-se exatamente como antes, com a palavra-passe principal.

## Renovar e desligar

- A ligação dura **30 dias**. Sete dias antes de expirar, o Desktop mostra uma faixa com **Renovar agora**; o botão repete o fluxo no browser e só aceita **a mesma conta**.
- Se a ligação expirar, o uso offline **não é bloqueado**: só a sincronização espera que renoves.
- **Desligar conta neste dispositivo** remove a ligação deste computador. Não apaga o cofre local nem os dados já guardados na Cloud (para isso, ver [Eliminar a conta](../seguranca/eliminar-a-conta.md)).
- Também podes remover um dispositivo na página da conta na Web.

## Problemas comuns

- **O browser não abriu:** escolhe **Ligar conta** outra vez. Um bloqueador ou uma política da empresa pode impedir o browser de abrir ligações locais.
- **Sem Internet:** a ligação espera. O cofre local fica utilizável.
- **Código do Authenticator recusado:** confirma a hora automática do telemóvel e usa o código seguinte.

Mais respostas em Resolução de problemas.

## Por confirmar na aplicação

- Os textos exatos dos botões e da faixa de renovação numa instalação limpa.
- O comportamento com o serviço alojado real, incluindo expiração e revogação.
