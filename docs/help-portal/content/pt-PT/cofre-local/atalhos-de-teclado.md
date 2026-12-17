---
id: PVH-ARTICLE-0047
title: Atalhos de teclado
slug: cofre-local/atalhos-de-teclado
description: "Lista dos atalhos do Desktop, do editor de notas e do cofre Web, incluindo Ctrl + Shift + 1 a 6 para títulos e porque nenhum usa Ctrl + Alt."
category: cofre-local
subcategory: ferramentas
tags: [referência, atalhos, teclado, desktop, web, notas]
keywords: [atalhos, Ctrl + K, Ctrl + N, Ctrl + L, Ctrl + Shift + C, Ctrl + Shift + 1, títulos, copiar palavra-passe, bloquear]
synonyms: [teclas de atalho, shortcuts, hotkeys, comandos de teclado, atalhos do editor, mapa de atalhos]
intent: saber rapidamente a tecla para uma ação frequente
type: reference
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: atalhos do Desktop (Ctrl + N, Ctrl + K, Ctrl + Shift + C, Ctrl + L, Ctrl + Enter)
  - path: docs/markdown-editor-shortcuts-wpf-2026-11-11.md
    evidence: contrato de atalhos do editor de notas do Desktop; nenhum usa Ctrl + Alt por causa do AltGr
  - path: docs/markdown-editor-shortcuts-2026-11-11.md
    evidence: contrato de atalhos da Web e atalhos comuns com o Desktop
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: teclas C, U e N no cofre Web, só com o foco na lista ou no detalhe
related: [PVH-ARTICLE-0030, PVH-ARTICLE-0043, PVH-ARTICLE-0046]
prerequisites: []
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

Quase tudo o que fazes no PocketVault tem uma tecla. Esta página junta as principais. **Nenhum atalho usa Ctrl + Alt**: no teclado português, AltGr é o mesmo que Ctrl + Alt e escreve carateres como @, £ e €.

Gravação real do Desktop (dados fictícios): «Definições» → «Geral» → lista de atalhos de teclado.

```video
app-atalhos
```

## Desktop: cofre

| Atalho | Faz |
| --- | --- |
| Ctrl + N | Nova palavra-passe |
| Ctrl + K | Pesquisar |
| Ctrl + Enter | Guardar a palavra-passe no editor |
| Ctrl + Shift + C | Copiar a palavra-passe selecionada |
| Ctrl + L | Bloquear o cofre |

## Desktop: editor de notas

| Atalho | Faz |
| --- | --- |
| Ctrl + B / Ctrl + I / Ctrl + E | Negrito / itálico / código em linha |
| Ctrl + Shift + X | Riscado |
| **Ctrl + Shift + 1 a 6** | **Título 1 a 6** |
| Ctrl + Shift + 7 / 8 / 9 | Lista numerada / com pontos / de tarefas |
| Ctrl + Shift + . | Citação |
| Ctrl + Enter | Marcar ou desmarcar uma tarefa |
| Ctrl + K | Inserir ou editar uma ligação |
| Ctrl + F / Ctrl + H | Procurar / substituir (F3 e Shift + F3 saltam entre ocorrências) |
| Ctrl + Z / Ctrl + Y | Anular / refazer |
| Alt + Shift + M | Ver o Markdown |
| Ctrl + S | Guardar |
| Ctrl + / | Abrir o mapa de atalhos (no teclado português, a tecla **-** à esquerda do Shift direito) |
| Esc | Fechar o painel ou voltar à barra de formatação |

Mais detalhes e um exercício em [Editor de notas e atalhos](../comecar/editor-de-notas-e-atalhos.md).

## Cofre Web

Com o foco na **lista** ou no **detalhe** (nunca num campo de texto):

| Tecla | Faz |
| --- | --- |
| C | Copiar a palavra-passe |
| U | Copiar o utilizador |
| N | Nova palavra-passe |
| Ctrl + K | Pesquisar |

## Resultado esperado

Consegues fazer as ações principais sem tirar as mãos do teclado.

## Problemas comuns

- **A tecla não faz nada na Web.** O foco tem de estar na lista ou no detalhe; dentro de um campo de texto as teclas escrevem.
- **Ctrl + / não abre o mapa.** No teclado português, usa a tecla **-** (à esquerda do Shift direito).
- **O atalho colide com o do browser ou o do Windows.** Em «Ver Markdown», o Ctrl + F pode ser tratado pelo browser (Web).


## Ver também

- [Editor de notas e atalhos](../comecar/editor-de-notas-e-atalhos.md)
- [Guardar, copiar e editar palavras-passe](guardar-copiar-e-editar-passwords.md)
