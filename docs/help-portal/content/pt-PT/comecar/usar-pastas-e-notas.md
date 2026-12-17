---
id: PVH-ARTICLE-0008
title: Organizar entradas em pastas e escrever notas
slug: comecar/usar-pastas-e-notas
description: Tutorial com dados fictícios para criar e renomear pastas de entradas e para escrever, guardar e exportar uma nota em Markdown no Desktop.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, pastas, notas, markdown]
keywords: [pastas, notas, Markdown, organizar entradas]
synonyms: [categorias, apontamentos]
intent: organizar entradas por pastas e guardar texto cifrado dentro do cofre
type: tutorial
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: PARCIAL
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: draft
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/CategoriesView.xaml
    evidence: página «Pastas», «Nova pasta», menu «Abrir» e «Mudar o nome», «Eliminar pasta» marcado como futuro
  - path: src/PocketVault.App/Views/RenameFolderDialog.xaml
    evidence: diálogo «Mudar o nome da pasta», campo «Nome», botões «Cancelar» e «Guardar»
  - path: src/PocketVault.App/Presentation/EntriesWorkspaceViewModel.cs
    evidence: mensagem «✓ Pasta mudada para …» (renomear pasta)
  - path: src/PocketVault.App/Views/NotesView.xaml
    evidence: lista de notas, barra de formatação, «Guardar», «Exportar em Markdown…», «Mais ações»
  - path: src/PocketVault.App/Presentation/NotesViewModel.cs
    evidence: mensagens de guardar, exportar e eliminar notas
  - path: src/PocketVault.Core/Notes/NoteContracts.cs
    evidence: o conteúdo de uma nota é Markdown, limite de 200 caracteres no título
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0009]
prerequisites: [PocketVault Desktop com um cofre de teste]
limitations: []
changes: ["2026-11-10: novo tutorial com os nomes exatos de ecrãs e botões do código da master", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Organizar entradas de teste em pastas e escrever uma nota em Markdown no cofre, usando apenas texto inventado.

## Disponibilidade

Descrição lida no código da `master`, sem instalação concreta. As **pastas** e as **notas** estão incluídas para todos: o PocketVault é gratuito e não tem licenças nem planos.

## Pré-requisitos

- Um cofre de teste aberto (ver [Criar o primeiro cofre e guardar uma entrada](criar-cofre-de-teste.md)).
- Pelo menos duas entradas fictícias.

## Parte 1: pastas

Uma pasta é o valor do campo **Pasta** de uma entrada. Não existem pastas vazias: o ecrã **Pastas** explica que «Uma pasta nasce quando guardas uma entrada com um nome novo no campo «Pasta».»

1. No menu lateral, grupo **COFRE**, escolhe **Entradas** e abre uma entrada fictícia com **Editar**.
2. No campo **Pasta**, escreve um nome novo, por exemplo «Teste». O campo também lista as pastas que já existem.
3. Prime **Guardar**. O estado mostra «✓ Palavra-passe guardada».
4. Escolhe **Pastas** no menu lateral. A nova pasta aparece com o número de entradas («1 entrada», «2 entradas»). Existe ainda a pasta **Sem pasta** para as entradas que não têm nenhuma.
5. Escolhe a pasta (ou prime **Enter** sobre ela). A lista mostra só as entradas dessa pasta, com a caixa «Pesquisar em Teste» e a ligação **Pastas** para voltar.
6. Para criar outra pasta a partir de **Pastas**, prime **Nova pasta**. Abre uma entrada nova; a pasta nasce com o nome que escreveres no campo **Pasta** (é o que diz a dica do botão).

### Mudar o nome de uma pasta

1. Em **Pastas**, passa o rato sobre a pasta (ou escolhe-a com o teclado) e prime **Mudar o nome** (atalho **F2**). O mesmo comando existe no menu **Mais ações**.
2. No diálogo **Mudar o nome da pasta**, altera o campo **Nome** e prime **Guardar** (ou **Cancelar**).
3. O estado confirma com «✓ Pasta mudada para “nome”» e o número de palavras-passe movidas. Se o nome novo for igual ao atual, aparece «O nome novo é igual ao atual.»

> **Nota.** No menu da pasta existe o item **Eliminar pasta**, mas o código marca-o como futuro e desativado («Futuro, não implementado»). Hoje uma pasta deixa de existir quando a última entrada sai dela.

## Parte 2: notas

### Escrever e guardar uma nota

1. No grupo **CONTEÚDO**, escolhe **Notas**. A coluna da esquerda lista as notas («Ainda não tens notas.» se não houver nenhuma) e tem a caixa **Pesquisar notas**.
2. Prime o botão **+** com a dica **Nova nota**. À direita aparece o editor; a linha de estado diz «Ainda não guardada».
3. Escreve o título no campo **Título da nota** (máximo de 200 caracteres) e o texto por baixo. Antes de escreveres, o editor mostra «Esta nota está vazia. Escreve, ou usa a barra acima.»
4. Para formatar, usa a barra de ferramentas: **Título**, **Negrito**, **Itálico**, **Lista**, **Lista de tarefas**, **Citação** e **Bloco de código**. O menu **Mais ações da nota** acrescenta **Subtítulo**, **Lista numerada** e **Código em linha**.
5. Prime **Guardar** (ou **Ctrl + S**). O estado mostra «✓ Nota guardada» e a linha do editor passa a «Guardada a» seguida da data e da hora. Se houver alterações por guardar, a linha diz «Alterações por guardar».

O conteúdo de cada nota é guardado como Markdown, cifrado dentro do cofre. O editor oferece apenas títulos, listas, tarefas, citações, código em linha e blocos de código.

### Exportar, duplicar e eliminar

- **Exportar em Markdown…** (botão com essa dica): o PocketVault pergunta «Exportar nota ou rascunho?» e avisa que a exportação grava o texto Markdown **em claro**, fora do cofre, sem a proteção do PocketVault. Só depois de **Escolher destino** é que grava, com o nome sugerido «nota.md». Não exportes notas com conteúdo real para pastas partilhadas.
- **Duplicar nota** e **Eliminar nota** estão no menu **Mais ações da nota**. Eliminar pede confirmação («Esta ação não pode ser anulada.») e depois mostra «Nota eliminada».

### Formatar e usar o editor

O editor aplica o Markdown enquanto escreves e tem atalhos de teclado, tabelas, procurar e substituir e colar com formatação. Tudo isso está explicado em [Editor de notas: Markdown e atalhos](editor-de-notas-e-atalhos.md).

## Exemplo real: uma nota no Desktop

![Editor de notas do Desktop com o título Lista de tarefas (exemplo), a barra de formatação e a nota guardada.](/media/app-nota-guardada-pt-PT-1180.webp "Uma nota guardada, com dados fictícios.")

## Resultado e verificação

1. Bloqueia o cofre e abre-o outra vez.
2. Em **Pastas**, a pasta «Teste» e as suas entradas devem continuar lá, e em **Notas** a nota guardada deve aparecer na lista.

## Mais capturas

![Página Notas do Desktop sem notas.](/media/app-notas-vazio-pt-PT-1180.webp)

![Editor de notas do Desktop com título e texto.](/media/app-nota-editor-pt-PT-1180.webp)

## Problemas e limitações

- O ecrã de **Notas** não tem controlo de pasta. O código das notas inclui um campo de categoria usado na pesquisa, mas esta interface não o expõe.
- Se a nota foi alterada noutro sítio, o ecrã diz «Esta nota foi alterada noutro sítio. Fecha e volta a abrir para ver a versão atual.»
- Notas muito longas são recusadas: o limite no código é de 256 KiB de texto por nota (documentos maiores pertencem à área **Documentos**).


## Artigos relacionados

- [Criar o primeiro cofre e guardar uma entrada](criar-cofre-de-teste.md)
- [Editor de notas: Markdown e atalhos](editor-de-notas-e-atalhos.md)
- [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)
