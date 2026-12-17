---
id: PVH-ARTICLE-0030
title: Editor de notas e atalhos de teclado
slug: comecar/editor-de-notas-e-atalhos
description: Como escrever notas cifradas com formatação ao vivo e os atalhos principais do editor, incluindo os títulos em Ctrl+Shift+1 a 6.
category: comecar
subcategory: primeiros-passos
tags: [notas, editor, atalhos, markdown, teclado]
keywords: [Ctrl+Shift+1, títulos, Markdown, negrito, lista de tarefas, mapa de atalhos]
synonyms: [atalhos das notas, formatar notas, escrever uma nota]
intent: escrever e formatar uma nota e conhecer os atalhos do editor sem ter de os adivinhar
type: how-to
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: docs/markdown-editor-shortcuts-2026-11-11.md
    evidence: contrato de atalhos da Web e atalhos comuns com o Desktop
  - path: docs/markdown-editor-shortcuts-wpf-2026-11-11.md
    evidence: contrato de atalhos do Desktop; nenhum atalho usa Ctrl+Alt por causa do AltGr
  - path: docs/markdown-editor-desktop-single-pane-2026-11-18.md
    evidence: editor de painel único com formatação ao vivo e barra
related: [PVH-ARTICLE-0002]
prerequisites: [um cofre aberto]
limitations: []
changes: ["2026-11-18: artigo novo, em rascunho", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Escrever uma nota, formatá-la com o rato ou com o teclado e saber onde ver todos os atalhos.

## Passos

1. Em **Notas**, prime o botão **+** (ou escolhe uma nota existente). O editor abre à direita.
2. Escreve o título no topo e o texto por baixo. A formatação aparece ao vivo: o texto fica a negrito, os títulos crescem, as tarefas ganham caixa.
3. Usa a barra por cima do texto (negrito, itálico, riscado, código, listas, ligação, tabela…) ou os atalhos da tabela abaixo.
4. Prime **Guardar** (ou **Ctrl + S**). O estado «Por guardar» passa a guardado.

![Editor de notas do Desktop com título, barra de formatação, lista de tarefas, bloco de código e citação, em dados fictícios.](/media/desktop-notas-editor-pt-PT-1180.webp)

Gravação real do Desktop (dados fictícios): nova nota, texto em Markdown, «Ver Markdown» e guardar.

```video
app-editor-markdown
```

Gravação real da Web (dados fictícios): o mesmo editor nas Notas do cofre Web, com a barra de ações e o botão de atalhos.

```video
web-editor-markdown
```

## Atalhos principais

| Atalho | Faz |
| --- | --- |
| Ctrl + B / Ctrl + I / Ctrl + E | Negrito / itálico / código em linha |
| Ctrl + Shift + X | Riscado |
| **Ctrl + Shift + 1 a 6** | **Título 1 a 6** («Texto» no estilo de parágrafo volta ao parágrafo) |
| Ctrl + Shift + 7 / 8 / 9 | Lista numerada / com pontos / de tarefas |
| Ctrl + Shift + . | Citação |
| Ctrl + Enter | Marcar ou desmarcar uma tarefa |
| Ctrl + K | Inserir ou editar uma ligação |
| Ctrl + F / Ctrl + H | Procurar / substituir (F3 e Shift + F3 saltam entre ocorrências) |
| Ctrl + Z / Ctrl + Y | Anular / refazer |
| Alt + Shift + M | Ver o Markdown (texto cru) |
| Ctrl + S | Guardar |
| Esc | Fechar o painel ou voltar à barra de formatação |

**Porque não Ctrl + Alt?** No teclado português, AltGr é o mesmo que Ctrl + Alt e escreve carateres como @, £ e €. Por isso nenhum atalho usa Ctrl + Alt: os títulos usam Ctrl + Shift + 1 a 6.

## Ver todos os atalhos

Prime **Ctrl + /** para abrir o mapa de atalhos. No teclado português, «/» é Shift + 7; por isso o editor reconhece a tecla física: usa a tecla **-** à esquerda do Shift direito (Ctrl + -).

## Resultado e verificação

Escreve «# Teste», prime Ctrl + Shift + 1 numa linha nova e vê o texto passar a título. Prime Ctrl + Z e a linha volta ao que era.

## Problemas e limitações

- As notas estão incluídas para todos: o PocketVault é gratuito e não tem planos.
- No Desktop e no cofre local da Web não é possível inserir imagens nas notas.
- Em **Ver Markdown**, o Ctrl + F pode ser tratado pelo browser (Web).
