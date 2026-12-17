---
id: PVH-ARTICLE-0018
title: Convites, contas e dispositivos
slug: comecar/convites-contas-e-dispositivos
description: Como entrar no beta por convite, quantos dispositivos podes ligar e que quotas técnicas se aplicam.
category: comecar
subcategory: primeiros-passos
tags: [convite, conta, dispositivos, quotas]
keywords: [código de convite, convite de 14 dias, limite de dispositivos, quotas técnicas]
synonyms: [registo por convite, limite de dispositivos]
intent: saber como se entra no beta e que limites de convite e dispositivos se aplicam
type: reference
locale: pt-PT
platforms: [Web, Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; código das tarefas T29 e T30 (ADR-0078) integrado, sem ensaio humano
status: retired
reviewed: 2026-12-12
sources:
  - path: docs/decisions/ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md
    evidence: registo por convite enviado por email, uso único por pessoa, validade de 14 dias, qualquer email; máximo de dispositivos por conta; teto global de armazenamento
  - path: docs/production-readiness-2026-11-11.md
    evidence: itens 17 e 18, convites (T29) e limite de dispositivos (T30), com código e testes locais; por verificar entrega SMTP real e ligação Desktop real
  - path: docs/decisions/ADR-0077-demonstracao-academica-sandbox-e-github-2026-11-11.md
    evidence: projeto académico de demonstração
related: [PVH-ARTICLE-0017, PVH-ARTICLE-0013, PVH-ARTICLE-0011]
prerequisites: []
limitations: ["convites, tetos do beta e limite de dispositivos existem no código, mas nenhum humano os ensaiou de ponta a ponta: entrega de email real, ligação Desktop real e o painel /admin num browser real estão por verificar", "os valores (14 dias, dispositivos, tetos) são os do código e do ADR-0078 e o proprietário pode alterá-los"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)", "2026-11-12: estado alinhado com o código integrado (convites, tetos, limite de dispositivos); continua em rascunho por falta de ensaio humano"]
---

## Objetivo

Explicar como se entra no beta e quantos dispositivos se podem ligar.

> **Rascunho: implementado, mas ainda não ensaiado por pessoas.** Convites, tetos do beta e limite de dispositivos **já estão no código** (ADR-0078, tarefas T29 e T30), com testes automáticos locais. Ainda **não foram ensaiados por humanos** nem numa instalação publicada: entrega de email real, ligação Desktop real e o painel `/admin` num browser real. Este artigo não deve ser publicado antes desse ensaio.

## O que não precisa de convite

O **cofre local** do Desktop é grátis, funciona **sem conta** e sem Internet, e não depende de convite nem de prazo. As limitações abaixo aplicam-se apenas ao que usa o servidor: conta Web e sincronização.

## Registo por convite

1. O proprietário cria o convite no painel de administração e o sistema envia-o **por email**, com uma ligação de registo. Se o email falhar, o painel pode mostrar a ligação **uma só vez** para o proprietário a enviar por outro canal.
2. O convite é de **uso único**, para uma pessoa, e **expira ao fim de 14 dias**.
3. Abre a ligação e cria a conta. O código do convite vai no fim do endereço (depois de `#invite=`) e o site retira-o do endereço assim que o lê. Podes usar o email que quiseres; o convite não fica preso ao endereço que o recebeu.
4. Se o convite expirou, foi usado ou foi revogado, a resposta é **a mesma** em todos os casos, por segurança. Pede outro.
5. O proprietário define um **teto de contas ativas** e um interruptor de emergência. Quando o teto está cheio ou o interruptor está ligado, o registo responde de forma neutra e não cria conta. Não há lista de espera.

**Cuidado:** quem tiver o email do convite pode usá-lo. Não o reencaminhes e confirma que é verdadeiro (ver [Como saber que é mesmo o PocketVault](../seguranca/como-saber-que-e-mesmo-o-pocketvault.md)). O PocketVault nunca te pede a palavra-passe principal no registo.

## Contas

A conta usa email, **palavra-passe da conta** e um segundo fator (Authenticator). Tem duas palavras-passe diferentes: a da conta e a principal do cofre (ver [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md)). O passo a passo da criação de conta está em [Cofre Web e sincronização](web-e-sincronizacao.md). O registo pede o código do convite; o convite só é gasto quando confirmas o código do Authenticator, por isso um erro nesse passo não o inutiliza.

## Dispositivos

- Podes ligar um número limitado de clientes Desktop ativos à tua conta (por omissão, **5** durante o beta): é uma quota técnica de proteção do serviço, igual para todas as contas.
- Acima do limite, a nova ligação é **recusada** e o Desktop avisa que a conta já tem o máximo de instalações ligadas. Para ligar mais uma, remove uma instalação antiga na secção «Instalações Desktop» da página da conta (Web).
- O limite não conta instalações locais sem conta, que são ilimitadas.

## Sem planos nem pagamentos

O PocketVault é gratuito: todas as contas têm as mesmas funcionalidades e as mesmas quotas técnicas. Não há demonstrações com prazo, subscrições nem cobranças. O cofre local mantém-se sempre utilizável e os dados nunca são apagados automaticamente.

## Teto global e interruptor de emergência

Se o armazenamento total do servidor chegar ao teto configurado, o início do registo, a criação de convites e os uploads de documentos (início e blocos) **param automaticamente** e respondem com uma mensagem de pausa; o proprietário vê o consumo no painel de administração. O interruptor de emergência fecha também a conclusão do registo. Entradas e notas pequenas, leituras e exportação continuam a funcionar. O teu cofre local não é afetado.

## Por confirmar na aplicação

- Quando os convites e o limite de dispositivos ficam disponíveis a pessoas reais (nada está publicado).
- Os textos de email e de ecrã tal como aparecem num browser e num cliente de email reais, incluindo convite inválido e teto cheio.
- Se o limite de 5 também conta a extensão do browser (no código, só conta clientes Desktop).

## Artigos relacionados

- [O que é um beta e o que esperar](o-que-e-um-beta.md)
- [Cofre Web e sincronização](web-e-sincronizacao.md)
