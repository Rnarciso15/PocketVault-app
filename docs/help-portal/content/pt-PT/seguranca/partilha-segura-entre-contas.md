---
id: PVH-ARTICLE-0055
title: Partilha segura entre contas (candidata, desativada)
slug: seguranca/partilha-segura-entre-contas
description: O que é a partilha direta de uma credencial entre duas contas individuais, como foi desenhada e porque ainda não está disponível no serviço.
category: seguranca
subcategory: conta-e-recuperacao
tags: [partilha, candidata, criptografia, contas, não disponível]
keywords: [partilha segura, partilhar credencial, código de contacto, número de segurança, revogar partilha, ADR-0100]
synonyms: [partilhar palavra-passe, enviar credencial a outra pessoa, partilha entre contas]
intent: saber o que é a partilha entre contas, que está desativada e como se prevê que funcione
type: concept
locale: pt-PT
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: candidata; interruptor PocketVault:Sharing:Enabled desligado; não publicada
status: published
reviewed: 2026-12-05
sources:
  - path: docs/decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md
    evidence: partilha direta de credenciais entre contas individuais; chaves por elemento, AEAD, encapsulamento com chave pública do destinatário, verificação de identidade, revogação sem prometer apagar cópias; sem grupos, famílias nem equipas
  - path: docs/current-status.md
    evidence: «Interruptor PocketVault:Sharing:Enabled desligado; não publicado» (2026-12-04)
  - path: src/PocketVault.App/Views/SharingView.xaml
    evidence: textos da página «Partilha entre contas» do Desktop (código de contacto, número de segurança de 60 dígitos, aceitar, rejeitar, revogar, bloquear remetente)
related: [PVH-GUIDE-0009, PVH-ARTICLE-0054, PVH-ARTICLE-0052]
prerequisites: []
limitations: ["esta funcionalidade NÃO está disponível no serviço: o interruptor do servidor está desligado e nada foi publicado", "o desenho foi implementado e testado só com contas fictícias em ambientes descartáveis", "não houve revisão criptográfica externa"]
changes: ["2026-12-05: artigo novo; marca a funcionalidade como candidata"]
---

> **Funcionalidade candidata — não disponível.** A partilha entre contas existe no código, mas está **desligada por omissão** e **não foi publicada**. Hoje não podes partilhar credenciais através do PocketVault. Este artigo explica o que está previsto, para que saibas o que esperar e o que **nunca** prometemos.

## Resumo

A ideia é partilhar **uma credencial** de forma direta e cifrada com **outra conta individual**. Não há grupos, famílias, equipas, organizações nem edição colaborativa: o PocketVault não tem gestão familiar e não voltará a ter.

## Como foi desenhada (resumo)

- Cada elemento partilhado usa a sua **própria chave**; o conteúdo é cifrado com cifragem autenticada.
- Essa chave é encapsulada com a **chave pública da pessoa destinatária**. O servidor só transporta dados cifrados e não consegue ler a credencial.
- Antes de aceitares, a identidade da pessoa é **verificada fora da aplicação**: pedes o **código de contacto** dela por um canal que já conheces e comparas um **número de segurança de 60 dígitos**, que tem de ser exatamente igual nos dois lados.
- A pessoa que recebe pode **aceitar**, **rejeitar** ou **bloquear o remetente**. Quem partilhou pode **revogar**.

## O que a revogação não faz

A revogação impede novos acessos através do PocketVault. **Não apaga o que a pessoa já copiou.** Se partilhaste uma palavra-passe a alguém, trata-a como conhecida por essa pessoa e muda-a quando deixares de confiar.

## Estado e limites

- O servidor tem um interruptor (`PocketVault:Sharing:Enabled`) **desligado**. Sem ele, as rotas não existem.
- Existem limites técnicos para evitar abuso (por exemplo, um máximo de partilhas ativas e um tamanho máximo por partilha), iguais para todas as contas ([Limites técnicos e quotas](../comecar/limites-tecnicos.md)).
- Esta página não é um compromisso de data. Quando a funcionalidade for ativada, este artigo e a lista de versões serão atualizados.

## Entretanto

Para dar acesso a uma credencial a outra pessoa, não a envies por email nem por mensagem. Se tiveres mesmo de o fazer, usa um canal que ambos controlem, partilha só o necessário e muda a palavra-passe depois. Ver [Como pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md).
