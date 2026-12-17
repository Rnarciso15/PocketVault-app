---
id: PVH-ARTICLE-0044
title: Pastas e favoritos
slug: cofre-local/pastas-e-favoritos
description: "Como organizar as palavras-passe em pastas e marcar as mais usadas como favoritas, no Desktop e no cofre Web, com capturas e vídeo."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, pastas, favoritos, organizar, desktop, web]
keywords: [pasta, nova pasta, renomear pasta, favorito, estrela, organizar palavras-passe, agrupar]
synonyms: [categorias, etiquetas, marcar como favorito, palavras-passe mais usadas, entradas favoritas, colocar numa pasta]
intent: agrupar palavras-passe em pastas e encontrar depressa as favoritas
type: tutorial
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/FavoritesView.xaml
    evidence: página Favoritos («Marca a estrela numa palavra-passe para a encontrares aqui.»)
  - path: src/PocketVault.App/Views/CategoriesView.xaml
    evidence: página Pastas («Uma pasta nasce quando guardas uma palavra-passe com um nome novo no campo «Pasta».»)
  - path: src/PocketVault.App/Views/RenameFolderDialog.xaml
    evidence: diálogo para renomear uma pasta
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: campo Pasta com «Nova pasta…», caixa Favorito e navegação Favoritos e Pastas
related: [PVH-ARTICLE-0043, PVH-ARTICLE-0046]
prerequisites: [um cofre aberto com algumas passwords fictícias]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho, com capturas e vídeo", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

Uma **pasta** agrupa palavras-passe; um **favorito** é uma palavra-passe com estrela, que aparece também numa lista própria. Podes usar as duas coisas ao mesmo tempo.

## Passos: pastas

1. Ao guardar ou editar uma palavra-passe, abre o campo **Pasta**. Escolhe uma pasta existente ou, no Desktop, escreve um nome novo; no cofre Web, escolhe «Nova pasta…» e escreve o nome. **Uma pasta nasce quando guardas uma palavra-passe com um nome novo.**
2. Em **Pastas**, vês todas as pastas com o número de palavras-passe de cada uma e «Sem pasta» para as restantes. Escolhe uma pasta para ver as palavras-passe que tem.

![Página Pastas do Desktop com cinco pastas fictícias (uma com nome comprido, Casa, Compras, Pessoal e Trabalho), o número de palavras-passe de cada uma e a linha Sem pasta.](/media/desktop-pastas-pt-PT-1180.webp "Desktop: Pastas, com nomes e dados fictícios.")

3. Para mudar o nome de uma pasta, usa o lápis ao lado do nome da pasta aberta (Desktop). As palavras-passe passam todas para o nome novo.

![Página Pastas do cofre Web de demonstração com as pastas Casa, Pessoal e Trabalho.](/media/web-pastas-pt-PT-1280.webp "Cofre Web: Pastas.")

## Passos: favoritos

1. Na palavra-passe, marca **Favorito** (a estrela). No Desktop, o editor e o detalhe têm a estrela; na Web, a caixa **Favorito** está no formulário.
2. Abre **Favoritos** no menu lateral. A lista só mostra as palavras-passe com estrela. Quando não há nenhuma, diz «Marca a estrela numa palavra-passe para a encontrares aqui.»
3. Para deixar de ser favorita, tira a estrela.

![Página Favoritos do Desktop com três palavras-passe favoritas (GitHub, Gmail e Spotify) e a dica para marcar a estrela.](/media/desktop-favoritos-pt-PT-1180.webp "Desktop: Favoritos.")

![Página Favoritos do cofre Web com duas palavras-passe favoritas.](/media/web-favoritos-pt-PT-1280.webp "Cofre Web: Favoritos.")

## Vê em vídeo

Cofre Web: criar uma pasta, marcar um favorito e ver as duas listas.

```video
web-pastas-e-favoritos
```

## Resultado esperado

A palavra-passe aparece na pasta escolhida e, se tiver estrela, em Favoritos. A pesquisa continua a encontrá-la pelo nome, utilizador ou site.

## Problemas comuns

- **A pasta desapareceu.** Uma pasta sem palavras-passe deixa de aparecer: nasce e vive pelas palavras-passe que contém. Volta a dar o nome à pasta ao guardar uma password.
- **Escrevi o nome da pasta com outra grafia e ficaram duas.** Edita as palavras-passe para a pasta certa (ou renomeia uma delas no Desktop).
- **Não vejo Favoritos.** Marca pelo menos uma palavra-passe com estrela.


## Ver também

- Usar pastas e notas
- [Guardar, copiar e editar passwords](guardar-copiar-e-editar-passwords.md)
- [Gerador de passwords](gerador-de-passwords.md)
