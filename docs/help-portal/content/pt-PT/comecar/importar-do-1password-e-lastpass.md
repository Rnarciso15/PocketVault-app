---
id: PVH-ARTICLE-0023
title: Importar do 1Password e do LastPass
slug: comecar/importar-do-1password-e-lastpass
description: "Estado da importação a partir do 1Password e do LastPass: não é suportada oficialmente, porque um ficheiro destes pode ser aceite só em parte, e o que fazer entretanto."
category: comecar
subcategory: primeiros-passos
tags: [importar, migração, 1password, lastpass, csv, não suportado]
keywords: [migrar do 1Password, migrar do LastPass, exportar CSV, perda de notas]
synonyms: [passar do LastPass para o PocketVault, passar do 1Password para o PocketVault]
intent: saber se e como se pode migrar do 1Password ou do LastPass e que riscos tem tentar
type: limitations
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: PLANEADO
product_version: build não confirmada; formatos lidos no código da integração final de 2026-11-10
status: retired
reviewed: 2026-11-11
sources:
  - path: src/PocketVault.Core/Import/ImportFormat.cs
    evidence: deteção por nomes de coluna; ignora colunas desconhecidas em vez de recusar; suporta apenas os formatos Google Password Manager e Palavras-passe da Apple
  - path: src/PocketVault.Core/Import/ImportRowMapper.cs
    evidence: só carrega nome, url, utilizador, palavra-passe, notas e uma coluna otpauth; o resto é ignorado
  - path: src/PocketVault.Application/Import/CsvVaultImporter.cs
    evidence: o importador não pede confirmação por coluna; o relatório não lista colunas ignoradas
  - path: src/PocketVault.App/Views/ImportView.xaml
    evidence: o ecrã Importar só oferece duas origens
related: [PVH-ARTICLE-0021, PVH-ARTICLE-0022, PVH-ARTICLE-0024]
prerequisites: []
limitations: ["os cabeçalhos exportados pelo 1Password e pelo LastPass vêm de conhecimento geral e não foram verificados com ficheiros sintéticos", "a aceitação parcial descrita decorre da leitura do código e não foi ensaiada", "não há data para suporte oficial"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Explicar o estado da migração a partir do **1Password** e do **LastPass**, e porque não a recomendamos hoje.

## Estado

O PocketVault **não suporta oficialmente** a importação destes dois gestores. O ecrã **Importar** só oferece duas origens: **Google Password Manager** e **Palavras-passe da Apple**.

O importador reconhece o ficheiro **pelo nome das colunas**, não pelo programa que o criou. Por isso um CSV de outro gestor pode, em teoria, ser **aceite por acaso**, se tiver colunas com os mesmos nomes, e as colunas que não conhece são **ignoradas sem aviso**. Pelo que a leitura do código indica (por confirmar com ficheiros sintéticos):

- Num CSV do **LastPass**, as **notas** (coluna de texto extra), o **código TOTP** e a **pasta** (agrupamento) **não passariam** para o cofre.
- Num CSV do **1Password**, **etiquetas**, **favoritos** e itens que não sejam inícios de sessão **não passariam**, ou entrariam como entradas incompletas.

Ou seja: o resultado pode parecer completo e **não ser**. Como o PocketVault não te mostra as colunas ignoradas, **não podes saber o que ficou de fora** a não ser comparando entrada a entrada.

Por isso **não recomendamos** usar estas exportações, e não damos instruções para as importar.

## O que podes fazer entretanto

1. **Mantém o teu gestor atual.** Nada te obriga a sair dele já.
2. **Passa à mão as entradas que mais usas**, com **Nova entrada** (ver [Criar o primeiro cofre e guardar uma entrada](criar-cofre-de-teste.md)), para avaliar o PocketVault com dados reais de baixo risco.
3. **Não deixes um CSV exportado no computador.** Contém todas as palavras-passe em claro. Se exportares só para veres o formato, apaga o ficheiro e esvazia a reciclagem logo a seguir.
4. Acompanha as novidades em [Estado do serviço e novidades por versão](estado-do-servico-e-novidades.md).

## Alternativa que já funciona (com cautela)

Se as palavras-passe do LastPass ou do 1Password estiverem também guardadas no **Chrome** ou no **Safari/iCloud**, podes importar a partir daí (ver [Importar palavras-passe do Chrome, do Edge ou do Firefox](importar-do-chrome-edge-firefox.md)). Só te serve se esses browsers tiverem de facto as mesmas credenciais.

## Se exportaste um CSV

- Não o envies ao suporte nem o coloques numa pasta sincronizada.
- Apaga-o e **esvazia a reciclagem**.
- Se já o importaste experimentalmente, **confere as notas e o TOTP** de cada entrada, porque podem ter ficado de fora.

## Por confirmar na aplicação

- Cabeçalhos reais dos CSV do 1Password e do LastPass, e se o importador atual os aceita, parcialmente ou não.
- Se o PocketVault vai passar a avisar quando ignora colunas.
- Se e quando haverá importação oficial destas origens. Não há data.

## Artigos relacionados

- [Importar palavras-passe do Chrome, do Edge ou do Firefox](importar-do-chrome-edge-firefox.md)
- [Importar do Bitwarden](importar-do-bitwarden.md)
- [Importar do KeePass e do KeePassXC](importar-do-keepass.md)
