# Esquema de artigo

Cada ficheiro começa com YAML Front Matter estrito; o renderer deve rejeitar chaves desconhecidas/duplicadas e não interpretar tags personalizadas.

```yaml
id: PVH-EXAMPLE-0000
title: O que é o PocketVault?
slug: comecar/o-que-e-pocketvault
description: Visão geral do Desktop local, do Web e dos limites atuais.
category: comecar
subcategory: primeiros-passos
tags: [desktop, cofre, introducao]
keywords: [password manager, cofre local]
synonyms: [gestor de passwords]
intent: perceber o produto e saber o que está disponível
type: concept
locale: pt-PT
platforms: [Windows Desktop]
plans: [Free]
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: build não confirmada; checkout auditado em 2026-11-04
status: draft
reviewed: 2026-11-04
sources:
  - path: docs/overview.md
    evidence: arquitetura e âmbito local
related: [PVH-ARTICLE-0002]
prerequisites: []
limitations: [não é uma versão distribuída nem valida serviço Cloud]
changes: []
```

Campos obrigatórios: `id`, `title`, `slug`, `description`, `category`, `subcategory`, `type`, `locale`, `status`, `reviewed`, `sources`. Categorias e subcategorias vêm de `site/metadata/categories.yml`. `status` ∈ `draft|review|published|retired`; `type` ∈ `tutorial|how-to|concept|reference|troubleshooting|faq|security|limitations|comparison`. `feature_status` usa as seis classificações do inventário. Campos de plataforma/plano podem ser listas vazias quando não aplicável. `product_version` nunca deve ser inferido do branch.

O corpo é Markdown CommonMark sem HTML cru. Componentes especiais só por allowlist de build, sem scripts, handlers, SVG inline de autor ou URL externa executável. Tutorial não é completo até incluir verificação e limitações ou explicar por que não se aplicam. Segurança e recuperação exigem fonte canónica e revisão técnica.

## Pares de tradução

`locale` aceita `pt-PT` e `en`. Quando existe uma tradução inglesa, mantém o mesmo `id`, idioma, título/descrição/slug/conteúdo próprios, e acrescenta `translation_source`:

```yaml
translation_source:
  id: PVH-ARTICLE-0001
  locale: pt-PT
  sha256: ade6929e054a0bb902f5077e8684c6a6fb0f43cd5a52896fb8d9b8715caa6cdc
  product_version: PocketVault Desktop 0.5.3-beta.1; pré-lançamento público de 2026-10-22; commit 7870990c1ced5ae887b788e15629fadff6ad996a
```

O validador rejeita origem ausente, ID/locale incorretos, digest inválido e versão de referência diferente. O digest é do ficheiro fonte PT-PT completo, incluindo front matter. Se mudar, a tradução fica stale até revisão e novo digest; conteúdo em falta mantém aviso «tradução indisponível» no seletor. Apenas `published` é gerado em produção; `draft` e `review` só aparecem em preview `noindex`.
