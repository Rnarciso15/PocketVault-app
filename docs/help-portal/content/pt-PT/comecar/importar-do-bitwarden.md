---
id: PVH-ARTICLE-0022
title: Importar do Bitwarden
slug: comecar/importar-do-bitwarden
description: "Estado da importação a partir do Bitwarden: ainda não é suportada. Explica o porquê, o que fazer entretanto e como lidar com um ficheiro exportado."
category: comecar
subcategory: primeiros-passos
tags: [importar, migração, bitwarden, csv, não suportado]
keywords: [migrar do Bitwarden, exportar Bitwarden, importação CSV]
synonyms: [passar do Bitwarden para o PocketVault]
intent: saber se e como se pode migrar do Bitwarden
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
    evidence: só dois formatos são reconhecidos (Google Password Manager e Palavras-passe da Apple); os nomes de coluna esperados incluem url, username e palavra-passe; qualquer outro cabeçalho é recusado
  - path: src/PocketVault.Application/Import/CsvVaultImporter.cs
    evidence: mensagem de recusa «Não reconheço o formato deste ficheiro…»
  - path: docs/market-analysis-2026-11-11.md
    evidence: o guia de importação por origem é uma prioridade do plano para o beta; falta suporte além do CSV existente
  - path: src/PocketVault.App/Views/ImportView.xaml
    evidence: «Apaga agora o ficheiro CSV» e as duas origens oferecidas
related: [PVH-ARTICLE-0021, PVH-ARTICLE-0023, PVH-ARTICLE-0024]
prerequisites: []
limitations: ["a descrição do formato de exportação do Bitwarden vem de conhecimento geral e não foi verificada com um ficheiro sintético", "o suporte do Bitwarden não está implementado nem tem data prevista"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Dizer com franqueza se podes passar do Bitwarden para o PocketVault hoje: **ainda não.**

## Estado

O PocketVault Desktop importa apenas ficheiros CSV de **duas origens**: o **Google Password Manager** (Chrome e Android) e as **Palavras-passe da Apple**. O Bitwarden **ainda não é suportado**.

O Bitwarden permite exportar para CSV, mas, tal como o conhecemos (por confirmar com um ficheiro sintético), esse ficheiro usa nomes de coluna diferentes dos que o importador reconhece (por exemplo, não tem colunas chamadas `url`, `username` e `password`). O importador é **fechado de propósito**: perante um cabeçalho que não conhece, **recusa o ficheiro** em vez de adivinhar, porque uma suposição errada colocaria uma palavra-passe num campo de texto visível sem aviso. Verás:

> Não reconheço o formato deste ficheiro. O PocketVault importa exportações do Google Password Manager e das Palavras-passe da Apple (iCloud). Exporta de novo a partir de uma dessas aplicações.

Não editamos cabeçalhos à mão: o risco de colocar palavras-passe no sítio errado é maior do que a poupança de tempo.

## O que podes fazer entretanto

1. **Continua a usar o Bitwarden.** Não apagues o teu cofre do Bitwarden por causa deste artigo. O PocketVault não o substitui automaticamente.
2. **Passa à mão as entradas mais importantes**, uma a uma, com **Nova entrada** (ver [Criar o primeiro cofre e guardar uma entrada](criar-cofre-de-teste.md)). Faz-o em pequeno número para avaliar o produto.
3. **Não guardes um ficheiro CSV do Bitwarden «para mais tarde».** É um ficheiro com todas as palavras-passe em claro. Se exportares, apaga-o e esvazia a reciclagem logo a seguir.
4. Para acompanhar o suporte, vê [Estado do serviço e novidades por versão](estado-do-servico-e-novidades.md).

## Se exportaste um CSV do Bitwarden

- Não o abras em programas de folha de cálculo que o guardem noutro local.
- Não o envies ao suporte nem o coloques numa pasta sincronizada (ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)).
- Apaga-o e **esvazia a reciclagem**.

## Por confirmar na aplicação

- Cabeçalho real da exportação CSV do Bitwarden (e do formato JSON, que o importador também não lê).
- Se e quando o suporte do Bitwarden será implementado. Não há data.
- Que dados do Bitwarden (pastas, favoritos, notas, TOTP) o PocketVault conseguiria receber.

## Artigos relacionados

- [Importar palavras-passe do Chrome, do Edge ou do Firefox](importar-do-chrome-edge-firefox.md)
- [Importar do 1Password e do LastPass](importar-do-1password-e-lastpass.md)
- [Importar do KeePass e do KeePassXC](importar-do-keepass.md)
