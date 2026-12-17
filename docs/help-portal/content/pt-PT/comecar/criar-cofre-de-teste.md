---
id: PVH-ARTICLE-0002
title: Criar o primeiro cofre e guardar uma palavra-passe
slug: comecar/criar-cofre-de-teste
description: Tutorial com dados fictícios para criar um cofre no Windows, guardar uma palavra-passe e confirmar que ela volta a abrir.
category: comecar
subcategory: primeiros-passos
tags: [tutorial, windows, cofre, passwords]
keywords: [primeiro cofre, começar, nova palavra-passe, palavra-passe principal]
synonyms: [criar cofre, guardar palavra-passe, entradas, credenciais, palavras-passe, abrir cofre, bloquear]
intent: criar um cofre descartável e guardar a primeira palavra-passe sem expor credenciais reais
type: tutorial
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: build não confirmada; textos lidos no código da master (commit c767a896, 2026-11-10)
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.App/Views/LockedView.xaml
    evidence: campos «Palavra-passe principal» e «Confirmar palavra-passe» e botão de criação (título dinâmico)
  - path: src/PocketVault.App/ShellViewModel.UnlockFeedback.cs
    evidence: textos «Criar cofre», «Abrir cofre», aviso de palavra-passe esquecida e «A criar o cofre»
  - path: src/PocketVault.App/ShellViewModel.cs
    evidence: erros «Introduz a palavra-passe principal.» e «As palavras-passe não coincidem.»
  - path: src/PocketVault.App/MainWindow.xaml
    evidence: navegação lateral «Entradas», «Pastas», «Segurança» e botão «Bloquear»
  - path: src/PocketVault.App/Views/FavoritesView.xaml
    evidence: página «Entradas», «Nova entrada», pesquisa, detalhe e «Copiar palavra-passe»
  - path: src/PocketVault.App/Views/EntryEditorView.xaml
    evidence: campos do editor e botões «Gerar» e «Guardar»
  - path: src/PocketVault.App/Presentation/EntriesWorkspaceViewModel.cs
    evidence: mensagens «✓ Palavra-passe guardada», «Dá um nome a esta password.» e «Introduz uma password.»
  - path: src/PocketVault.App/Presentation/ShortcutCatalog.cs
    evidence: atalhos Ctrl + N, Ctrl + Enter, Ctrl + K e Ctrl + L
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: «Kit de recuperação do cofre» na página Segurança
related: [PVH-ARTICLE-0001, PVH-ARTICLE-0009]
prerequisites: [Windows x64 com o PocketVault Desktop instalado por um canal autorizado; um cofre novo, sem dados reais]
limitations: [os textos foram lidos no código e não numa instalação; não prova a versão distribuída; os pontos assinalados «por confirmar» precisam de ensaio numa VM descartável]
changes: ["2026-11-10: reescrito como tutorial com os nomes exatos de ecrãs e botões do código da master", "2026-11-24: sequência de capturas do Desktop, captura do ecrã Abrir cofre e ligações aos novos tutoriais"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Criar um cofre descartável, guardar uma palavra-passe fictícia e confirmar que ela continua lá depois de bloqueares e abrires o cofre outra vez.

## Disponibilidade

Este tutorial descreve o PocketVault Desktop para Windows. Os nomes abaixo foram lidos no código da `master` e não numa instalação concreta. O Desktop instala-se pela Microsoft Store (ver [Instalar o PocketVault Desktop](../desktop/instalar-e-ativar.md)); a versão da Store pode ser anterior ao código e **não está provado** que mostre exatamente estes textos. Confirma-os na versão que instalares.

## Pré-requisitos

- Windows x64 e o PocketVault instalado por um canal autorizado.
- Um cofre de teste. **Não uses a tua palavra-passe verdadeira nem dados reais.** Inventa uma palavra-passe principal só para este exercício.
- Tem presente que, se esqueceres a palavra-passe principal, não consegues abrir o cofre (ver o passo 2).

## Passos

![Ecrã Criar cofre do Desktop, com os campos Palavra-passe principal e Confirmar palavra-passe vazios e o botão Criar cofre.](/media/desktop-criar-cofre-pt-PT-1180.webp)

1. Abre o PocketVault. Num computador sem cofre, o ecrã de entrada mostra o título **Criar cofre**.
2. Lê o aviso por baixo do título: «Escolhe uma palavra-passe principal. Se a esqueceres, não poderás abrir o cofre.»
3. No campo **Palavra-passe principal**, escreve a palavra-passe de teste. No campo **Confirmar palavra-passe** (placeholder «Repete a palavra-passe»), escreve-a outra vez. Se as duas forem diferentes, o ecrã mostra «As palavras-passe não coincidem.»; se deixares o primeiro campo vazio, mostra «Introduz a palavra-passe principal.».
4. Prime o botão **Criar cofre**. Enquanto trabalha, o botão passa a «A criar o cofre» e aparece «Pode demorar alguns segundos.».
5. Quando o cofre abrir, o menu lateral mostra os grupos **COFRE**, **CONTEÚDO** e **FERRAMENTAS**. Escolhe **Palavras-passe**.
6. Prime **Nova palavra-passe** (ou **Ctrl + N**). Abre-se o editor, com o título «Nova palavra-passe».
![Editor Nova palavra-passe do Desktop com os campos Nome, Utilizador ou e-mail, Palavra-passe, Website, Pasta, Etiquetas e Notas por preencher.](/media/desktop-nova-password-pt-PT-1180.webp)

7. Preenche, com valores inventados:
   - **Nome** (exemplo no campo: «Ex.: GitHub»). É obrigatório; sem nome, aparece «Dá um nome a esta password.»;
   - **Utilizador ou e-mail**;
   - **Palavra-passe**. É obrigatória numa palavra-passe nova («Introduz uma password.»). O botão **Gerar** cria uma palavra-passe de 20 caracteres neste dispositivo e o estado diz «Palavra-passe criada. Guarda para confirmar.»;
   - **Website** (placeholder «https://»), **Pasta** e **Etiquetas** (separadas por vírgulas) são opcionais.
8. Prime **Guardar** (ou **Ctrl + Enter**). O estado mostra «✓ Palavra-passe guardada».
9. Para encontrar a palavra-passe, escreve o nome na caixa de pesquisa («Pesquisar por nome, utilizador ou site»; atalho **Ctrl + K**) e escolhe-a. O detalhe mostra **Utilizador**, **Palavra-passe** (escondida), **Website** e **Notas**.
![Lista de palavras-passe fictícias do Desktop com o detalhe da palavra-passe GitHub, mostrando Utilizador, Palavra-passe escondida, Website e o botão Copiar password.](/media/desktop-passwords-detalhe-pt-PT-1180.webp)

10. Experimenta **Copiar palavra-passe**. O estado informa durante quantos segundos a palavra-passe fica na área de transferência; passado esse tempo, o PocketVault limpa-a.

## Capturas reais do ecrã

![Ecrã Criar cofre do Desktop com as duas palavras-passe principais preenchidas, escondidas.](/media/app-criar-cofre-pt-PT-1180.webp "Criar cofre: escolhe e repete a password principal.")

![Janela Chave de recuperação do Desktop, mostrada uma única vez, com o botão OK.](/media/app-kit-recuperacao-pt-PT-1180.webp "A chave de recuperação aparece uma só vez. Guarda-a fora do computador. Esta chave é de um cofre de teste descartável.")

```video
app-kit-recuperacao
```

## Vê em sequência de capturas

As imagens abaixo são renderizações reais da interface do Desktop (feitas pelos testes de UI, com dados fictícios); **não é uma gravação da aplicação instalada**. As legendas explicam cada passo.

```video
desktop-primeiros-passos
```

## Resultado e verificação

1. Prime **Bloquear**, no fundo do menu lateral (ou **Ctrl + L**).
2. O ecrã passa a **Abrir cofre**. Introduz a mesma palavra-passe principal e prime **Abrir cofre**.

![Ecrã Abrir cofre do Desktop com o campo Palavra-passe principal, o botão Abrir cofre e a ligação Tenho um código de recuperação do cofre.](/media/desktop-abrir-cofre-pt-PT-1180.webp "O ecrã Abrir cofre, depois de bloqueares.")

3. Em **Palavras-passe**, a palavra-passe fictícia deve continuar na lista.

Se a palavra-passe aparece e a palavra-passe certa abre o cofre, o tutorial está concluído.

## Passo opcional: kit de recuperação

Num cofre novo, o PocketVault pede o **kit de recuperação** logo a seguir à criação, em três passos (gerar, guardar fora do computador, confirmar). Se o saltares, o passo volta a aparecer da próxima vez. Em **Definições › Segurança**, a secção **Kit de recuperação do cofre** tem o botão **Criar kit…** para os cofres sem kit. Ver [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md).

## Mais capturas

![Tutorial Primeiros passos do Desktop, passo 1 de 6.](/media/app-primeiros-passos-pt-PT-1180.webp)

## Problemas e limitações

- Sem a palavra-passe principal não abres o cofre; o ecrã de criação avisa disso.
- Não uses este tutorial para migrar dados reais. Não envies cofre, palavra-passe, códigos ou cópias ao suporte; ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md).

## O que ainda não foi ensaiado

- O ecrã **Criar cofre** na versão distribuída, no primeiro arranque, e o nome do botão.
- Durante quantos segundos a palavra-passe copiada fica na área de transferência: depende da definição **Limpar o que copias**, em Segurança, cujo valor por omissão não foi lido.
- O percurso do instalador ao primeiro arranque numa máquina virtual limpa, sem passos intermédios.

## Artigos relacionados

- [Guardar, copiar e editar palavras-passe](../cofre-local/guardar-copiar-e-editar-passwords.md)
- [Pastas e favoritos](../cofre-local/pastas-e-favoritos.md)
- [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md)
- [O que é o PocketVault?](o-que-e-pocketvault.md)
- [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)
