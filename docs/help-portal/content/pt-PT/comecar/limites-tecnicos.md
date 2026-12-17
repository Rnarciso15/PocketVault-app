---
id: PVH-ARTICLE-0052
title: Limites técnicos e quotas
slug: comecar/limites-tecnicos
description: Que limites técnicos protegem a Cloud, porque são iguais para todas as contas e o que nunca acontece (apagar dados, bloquear a exportação).
category: comecar
subcategory: primeiros-passos
tags: [quotas, limites, Cloud, capacidade]
keywords: [quota, limite, armazenamento, dispositivos, sessões, capacidade]
synonyms: [limites da conta, quotas técnicas]
intent: perceber que limites técnicos existem e o que acontece quando se aproximam
type: reference
locale: pt-PT
platforms: [Web, Windows Desktop]
feature_status: PARCIAL
product_version: estado público em 2026-12-03
status: published
reviewed: 2026-12-03
sources:
  - path: src/PocketVault.Web.Application/Quotas/CloudTechnicalQuotas.cs
    evidence: valores por omissão das quotas técnicas, iguais para todas as contas
related: [PVH-ARTICLE-0051]
prerequisites: []
limitations: ["os valores por omissão são hipóteses de trabalho a rever com a capacidade medida do alojamento", "nem todas as quotas estão ainda aplicadas pelo servidor"]
changes: ["2026-12-03: artigo novo, em rascunho"]
---

## Resumo

O cofre local não tem quotas de serviço: usa o espaço do teu computador. A **Cloud** (sincronização cifrada e acesso Web) tem limites técnicos, **iguais para todas as contas**, para proteger o serviço. Não dependem de planos nem concedem ou retiram funcionalidades.

## Valores de trabalho

| Limite | Valor por omissão |
| --- | --- |
| Credenciais por conta | 10 000 |
| Armazenamento por conta | 50 MB (1 MB = 1 000 000 bytes) |
| Dispositivos registados | 20 |
| Sessões simultâneas | 10 |
| Pedidos de sincronização | 60 por minuto |
| Falhas de autenticação | 5 em 15 minutos |
| Versões de cópia na Cloud | 5, com retenção de 30 dias |

Estes valores são **hipóteses de trabalho** e podem mudar quando a capacidade do alojamento for medida.

## O que nunca acontece

- Os teus dados **não são apagados automaticamente** por excederes um limite.
- A **exportação nunca é bloqueada**.
- O cofre local continua sempre utilizável.

## Quando te aproximas de um limite

Perto do limite (70 %, 85 % e 95 %) deves ver um aviso. Se chegares ao limite, a sincronização de novos itens pára até libertares espaço; podes exportar e fazer uma cópia de segurança.

## Artigos relacionados

- [Apoiar o projeto](apoiar-o-projeto.md)
