---
id: PVH-ARTICLE-0043
title: Guardar, copiar e editar palavras-passe
slug: cofre-local/guardar-copiar-e-editar-passwords
description: "Tutorial para guardar uma palavra-passe nova, encontrá-la, copiá-la com segurança e editá-la ou eliminá-la, no Desktop e no cofre Web."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, palavras-passe, copiar, editar, desktop, web]
keywords: [nova palavra-passe, guardar palavra-passe, copiar palavra-passe, editar palavra-passe, eliminar palavra-passe, pesquisar, área de transferência]
synonyms: [entradas, registos, credenciais, palavras-passe, logins, contas guardadas, adicionar entrada, apagar entrada]
intent: guardar, encontrar, copiar e alterar palavras-passe no dia a dia
type: tutorial
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/EntryEditorView.xaml
    evidence: campos Nome, Utilizador ou e-mail, Palavra-passe, Website, Pasta, Etiquetas e Notas; botões Gerar, Guardar, Cancelar e Eliminar
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: atalhos Ctrl + N, Ctrl + K, Ctrl + Shift + C e Ctrl + L
  - path: tests/PocketVault.UnitTests/EntriesRenderTests.cs
    evidence: origem dos renders da lista, do detalhe, do detalhe «Copiado» e do editor (dados sintéticos)
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: copiar a palavra-passe e o utilizador, editar e apagar no cofre Web
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0044, PVH-ARTICLE-0046, PVH-ARTICLE-0047]
prerequisites: [um cofre aberto (Desktop) ou a demonstração do cofre Web; dados fictícios para treinar]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho, com capturas e vídeos", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

Uma «palavra-passe», no PocketVault, é um registo com nome, utilizador, palavra-passe e, se quiseres, website, pasta, etiquetas e notas. Aqui aprendes a guardá-la, a encontrá-la, a copiá-la sem a escreveres e a alterá-la.

## Pré-requisitos

- Um cofre aberto no Desktop ([Criar o primeiro cofre](../comecar/criar-cofre-de-teste.md)) ou a demonstração do cofre Web.
- Usa dados fictícios para treinar.

## Guardar uma palavra-passe nova

1. Em **Palavras-passe**, prime **Nova palavra-passe** (ou **Ctrl + N** no Desktop).
2. Preenche **Nome** (obrigatório), **Utilizador ou e-mail** e **Palavra-passe**. **Gerar** cria uma palavra-passe forte (ver [Gerador de palavras-passe](gerador-de-passwords.md)). **Website**, **Pasta**, **Etiquetas** e **Notas** são opcionais.
3. Prime **Guardar** (ou **Ctrl + Enter**). O estado confirma «✓ Palavra-passe guardada».

## Encontrar e copiar

1. Escreve parte do nome, do utilizador ou do site na pesquisa («Pesquisar por nome, utilizador ou site»; **Ctrl + K** no Desktop).
2. Escolhe o resultado. O detalhe mostra o utilizador, a palavra-passe escondida e o website.
3. Prime **Copiar palavra-passe**. O estado diz durante quantos segundos a palavra-passe fica copiada («Palavra-passe copiada · limpa em 30 s», no exemplo) e o PocketVault limpa a área de transferência passado esse tempo. No Desktop, **Ctrl + Shift + C** copia a palavra-passe selecionada.

![Lista de palavras-passe fictícias do Desktop com o detalhe da palavra-passe GitHub e a mensagem Palavra-passe copiada, limpa em 30 s.](/media/desktop-password-copiada-pt-PT-1180.webp "Desktop: depois de copiar, o estado indica quando a área de transferência é limpa.")

![Cofre Web de demonstração com o detalhe da palavra-passe Banco de exemplo e a mensagem Palavra-passe copiada.](/media/web-copiar-password-pt-PT-1280.webp "Cofre Web: o botão Copiar a password.")

## Editar

1. Seleciona a palavra-passe e prime **Editar**.
2. Altera o que precisares. Na **Palavra-passe**, o campo diz «Deixa em branco para manter a atual» (Desktop): só preenche se quiseres mudar.
3. Prime **Guardar**. A alteração aparece logo no detalhe.

![Editor Editar palavra-passe do Desktop, com o nome Conta de exemplo, o utilizador, o aviso para deixar a palavra-passe em branco para manter a atual, o website, a pasta e as etiquetas.](/media/desktop-editar-password-pt-PT-1180.webp "Desktop: Editar password. O botão Eliminar está no canto inferior esquerdo.")

## Eliminar

No editor, o botão **Eliminar** (Desktop) ou o ícone do caixote no detalhe (Web) remove a password. Pede confirmação. Ver [Cópias de segurança](criar-e-restaurar-copia-de-seguranca.md) antes de apagares algo de que possas precisar.

## Vê em vídeo

Desktop (sequência de capturas):

```video
desktop-primeiros-passos
```

Cofre Web: pesquisar e copiar, e depois editar.

```video
web-pesquisar-e-copiar
```

```video
web-editar-password
```

## Exemplo real: guardar e gerar

![Editor Nova palavra-passe do Desktop preenchido com a Biblioteca Municipal de exemplo, o utilizador, a palavra-passe escondida e o site.](/media/app-nova-password-preenchida-pt-PT-1180.webp "Nova password com dados fictícios.")


## Resultado esperado

A palavra-passe aparece na lista, é copiada sem a escreveres, e a área de transferência fica limpa passado algum tempo. Depois de editar, o detalhe mostra os novos valores.

## Mais capturas

![Lista de palavras-passe vazia num cofre novo, com os botões Nova palavra-passe e Importar.](/media/app-passwords-vazio-pt-PT-1180.webp)

![Editor Nova palavra-passe do Desktop por preencher.](/media/app-nova-password-vazia-pt-PT-1180.webp)

![Lista com a primeira palavra-passe guardada e a mensagem Palavra-passe guardada.](/media/app-passwords-lista-pt-PT-1180.webp)

## Problemas comuns

- **«Dá um nome a esta password.»** O nome é obrigatório.
- **«Introduz uma password.»** Numa palavra-passe nova, a palavra-passe é obrigatória.
- **Não consigo colar.** A área de transferência foi limpa; copia outra vez. Na Web, a tecla **C** só funciona com o foco na lista ou no detalhe.
- **Apaguei por engano.** Restaura um backup; ver [Criar e restaurar uma cópia de segurança](criar-e-restaurar-copia-de-seguranca.md).


## Ver também

- [Pastas e favoritos](pastas-e-favoritos.md)
- [Atalhos de teclado](atalhos-de-teclado.md)
- Primeiros passos no cofre Web
