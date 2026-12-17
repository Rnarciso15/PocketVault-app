---
id: PVH-ARTICLE-0024
title: Importar do KeePass e do KeePassXC
slug: comecar/importar-do-keepass
description: "Estado da importação a partir do KeePass e do KeePassXC: o ficheiro .kdbx não é suportado e o CSV só passa em parte. Explica as alternativas."
category: comecar
subcategory: primeiros-passos
tags: [importar, migração, keepass, keepassxc, kdbx, csv, não suportado]
keywords: [migrar do KeePass, ficheiro .kdbx, exportar CSV do KeePassXC, base de dados KeePass]
synonyms: [passar do KeePassXC para o PocketVault, base de dados .kdbx]
intent: saber se e como se pode migrar do KeePass ou do KeePassXC
type: limitations
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: PLANEADO
product_version: build não confirmada; formatos lidos no código da integração final de 2026-11-10
status: retired
reviewed: 2026-11-11
sources:
  - path: src/PocketVault.Application/Import/CsvVaultImporter.cs
    evidence: o importador lê apenas CSV (UTF-8) e recusa cabeçalhos que não reconhece
  - path: src/PocketVault.Core/Import/ImportFormat.cs
    evidence: reconhece apenas os formatos Google Password Manager e Palavras-passe da Apple; colunas desconhecidas são ignoradas
  - path: src/PocketVault.App/Presentation/ImportViewModel.cs
    evidence: só são aceites ficheiros com extensão .csv
  - path: src/PocketVault.Core/Import/ImportRowMapper.cs
    evidence: grupos e pastas não são importados; o TOTP é lido só de uma coluna otpauth
related: [PVH-ARTICLE-0021, PVH-ARTICLE-0022, PVH-ARTICLE-0023]
prerequisites: []
limitations: ["o cabeçalho do CSV do KeePass e do KeePassXC vem de conhecimento geral e não foi verificado com um ficheiro sintético", "a aceitação parcial descrita decorre da leitura do código e não foi ensaiada", "não há data para suporte oficial"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Dizer o que podes e não podes trazer do **KeePass** ou do **KeePassXC** para o PocketVault hoje.

## O que não funciona

- **O ficheiro da base de dados (`.kdbx`) não é suportado.** O PocketVault não lê o formato do KeePass. Ao largar este ficheiro no ecrã **Importar** vês «Só são aceites ficheiros CSV exportados do Google Password Manager ou do iCloud.»
- **A importação de KeePass/KeePassXC não está implementada.** O ecrã **Importar** só oferece **Google Password Manager** e **Palavras-passe da Apple**.

## O caso do CSV

O KeePassXC (e o KeePass) podem exportar para CSV. O importador reconhece o ficheiro **pelo nome das colunas**, e se o CSV do KeePassXC tiver colunas com nomes iguais aos que o importador procura, pode ser **aceite por acaso**. Pelo que a leitura do código indica (por confirmar com um ficheiro sintético):

- os **grupos** (a árvore de pastas do KeePass) **não passariam**;
- os **códigos TOTP** guardados no formato do KeePassXC **não passariam**, porque só se lê uma coluna com um nome específico;
- campos personalizados, anexos e ícones **não passariam**;
- as colunas que o importador não conhece são **ignoradas sem aviso**.

O resultado pode parecer completo e não ser. Por isso **não o recomendamos** nem damos instruções para o fazer.

## O que podes fazer entretanto

1. **Continua com o KeePassXC.** O teu ficheiro `.kdbx` é teu e nada o apaga.
2. **Passa à mão as entradas que mais usas** com **Nova entrada** (ver [Criar o primeiro cofre e guardar uma entrada](criar-cofre-de-teste.md)), para avaliar o PocketVault.
3. **Não deixes um CSV exportado no computador.** Contém todas as palavras-passe em claro. Apaga-o e **esvazia a reciclagem** logo a seguir, e confirma que não ficou numa pasta sincronizada.
4. Acompanha as novidades em [Estado do serviço e novidades por versão](estado-do-servico-e-novidades.md).

## Se já exportaste um CSV

- Não o envies ao suporte (ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)).
- Apaga-o e esvazia a reciclagem.
- Se o importaste experimentalmente, confere o TOTP e as notas de cada entrada.

## Por confirmar na aplicação

- Cabeçalho real do CSV do KeePass e do KeePassXC e como o importador atual o trata.
- Se o PocketVault vai importar o formato do KeePassXC, os grupos e o TOTP. Não há data.
- Se o importador vai passar a avisar quando ignora colunas.

## Artigos relacionados

- [Importar palavras-passe do Chrome, do Edge ou do Firefox](importar-do-chrome-edge-firefox.md)
- [Importar do Bitwarden](importar-do-bitwarden.md)
- [Importar do 1Password e do LastPass](importar-do-1password-e-lastpass.md)
