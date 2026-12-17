---
id: PVH-ARTICLE-0005
title: "Cópias de segurança locais: o que deves saber"
slug: cofre-local/backup-local-conceito
description: Compreende a finalidade das cópias de segurança e prepara um teste seguro.
category: cofre-local
subcategory: copias-de-seguranca
tags: [backup, recuperação, dados]
keywords: [cópia de segurança, restauro]
synonyms: [backup do cofre]
intent: proteger e testar um cofre local sem expor dados
type: how-to
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: docs/full-backup-design.md
    evidence: desenho de backup/restauro Desktop
  - path: src/PocketVault.App/Presentation/BackupsViewModel.cs
    evidence: operações e validação da interface presente
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [cofre de teste sem dados reais]
limitations: []
changes: ["2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Perceber como testar uma cópia de segurança do Desktop sem usar dados pessoais.

## O essencial

Uma cópia de segurança ajuda a recuperar o estado guardado do cofre, mas não substitui a palavra-passe principal. Protege o ficheiro de backup como protegerias o próprio cofre. Se o cofre incluir documentos externos, confirma que a estratégia de cópia contempla também o conteúdo associado.

## Teste seguro

1. Cria um cofre descartável com credenciais fictícias.
2. Abre a área de cópias de segurança e cria uma cópia de teste.
3. Num ambiente descartável, verifica que a cópia aparece e pode ser validada/restaurada com a palavra-passe principal desse cofre sintético.
4. Confirma que o cofre de origem não foi substituído por engano.

O passo a passo está em [Criar e restaurar uma cópia de segurança](criar-e-restaurar-copia-de-seguranca.md). Ensaia primeiro o restauro num cofre de teste, nunca sobre o teu cofre principal.
