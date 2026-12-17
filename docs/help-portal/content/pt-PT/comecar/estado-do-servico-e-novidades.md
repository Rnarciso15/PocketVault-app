---
id: PVH-ARTICLE-0016
title: Estado do serviço e novidades por versão
slug: comecar/estado-do-servico-e-novidades
description: Onde ver as versões publicadas, o que mudou em cada uma e como saber se o serviço tem algum problema.
category: comecar
subcategory: primeiros-passos
tags: [versões, changelog, estado, incidentes, novidades]
keywords: [notas de versão, o serviço está em baixo, manutenção, o que mudou]
synonyms: [changelog, histórico de versões, página de estado]
intent: saber onde ver as novidades por versão e o estado do serviço
type: reference
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: "histórico público conhecido: Desktop 0.5.3-beta.1 (pré-lançamento de 2026-10-22)"
status: retired
reviewed: 2026-11-11
sources:
  - path: docs/releases/catalog.yml
    evidence: fonte única das notas públicas; uma versão confirmada (Desktop 0.5.3-beta.1, pré-lançamento) com SHA-256 e ligações oficiais
  - path: docs/releases/process.md
    evidence: processo de notas de versão e de rollback do Centro de Ajuda
  - path: docs/help-portal/enrichment-plan-2026-11-11.md
    evidence: decisão de uma página curta de incidentes e changelog, com manutenção manual alimentada pelo CHANGELOG.md do GitHub
  - path: docs/production-readiness-2026-11-11.md
    evidence: item 14, monitorização, alertas e runbook de incidente ainda por fazer
related: [PVH-ARTICLE-0001]
prerequisites: []
limitations: ["não existe página de estado automática nem monitorização ativa", "o CHANGELOG.md do repositório ainda não existe", "a lista de versões só inclui o que está no catálogo de versões do Centro de Ajuda"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Saber onde encontrar as versões do PocketVault, o que mudou em cada uma e como saber se há um problema no serviço.

## Novidades por versão

O Centro de Ajuda tem uma secção de versões (em português, **Versões**) gerada a partir de um catálogo único. Cada versão mostra:

- o número da versão e a data de publicação;
- se é **pré-lançamento** ou estável;
- a plataforma e o canal de descarga;
- o **SHA-256** dos ficheiros, para confirmares o que descarregaste (ver Porque o Windows avisa ao instalar);
- as alterações em três grupos: novidades, mudanças e correções.

A única versão pública conhecida é o **Desktop 0.5.3-beta.1**, publicada em 2026-10-22 como pré-lançamento. O catálogo não infere alterações que não tenham sido registadas: se uma versão não tem notas, é porque ninguém as escreveu ainda.

Quando existir um `CHANGELOG.md` no repositório público, o catálogo será alimentado por ele, à mão. Antes disso, as notas valem o que o catálogo disser.

## Estado do serviço

Hoje **não existe uma página de estado automática**. O Centro de Ajuda não mede a disponibilidade da Web nem da sincronização. O que está previsto:

- uma página curta, mantida à mão, com **incidentes e manutenções** conhecidos, a data de início e fim e o que fazer entretanto;
- nenhum número de disponibilidade prometido: durante o beta não há acordo de nível de serviço.

Enquanto a página não existir, se a Web ou a sincronização não funcionarem, o teu **cofre local** continua utilizável: o Desktop abre sem rede e sem conta. Ver [Desktop e Web juntos](web-e-sincronizacao.md) para o que depende do servidor.

## O que fazer se o serviço parecer em baixo

1. Confirma que tens Internet e que o endereço do servidor guardado no Desktop está certo.
2. Tenta outra vez passados alguns minutos. A sincronização guarda a fila e retoma.
3. Se persistir, pede ajuda sem enviar segredos (ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)).

## Por confirmar na aplicação

- Endereço e formato da página de estado, se vier a existir, e quem a atualiza.
- Se o Desktop avisa de novas versões e como (existe um fluxo de atualização com manifesto assinado; o ensaio numa instalação real está por fazer).
- Prazo de resposta a incidentes (não há compromisso definido).

## Artigos relacionados

- [O que é o PocketVault?](o-que-e-pocketvault.md)
- Porque o Windows avisa ao instalar
