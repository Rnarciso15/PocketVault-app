---
id: PVH-ARTICLE-0021
title: Importar palavras-passe de um ficheiro CSV
slug: comecar/importar-do-chrome-edge-firefox
description: Como importar palavras-passe do Chrome/Google Password Manager ou das Palavras-passe da Apple com um ficheiro CSV, ver as linhas antes de importar e apagar o ficheiro no fim.
category: comecar
subcategory: primeiros-passos
tags: [importar, csv, chrome, apple, migração]
keywords: [importar palavras-passe, CSV, Google Password Manager, Chrome, Palavras-passe da Apple, iCloud, migrar, duplicadas]
synonyms: [migrar palavras-passe, trazer palavras-passe, importar do browser, importar do Chrome]
intent: trazer palavras-passe de outro gestor para o cofre do Desktop com segurança
type: tutorial
locale: pt-PT
platforms: [Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; ecrã de importação lido no código a 2026-12-05
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Views/ImportView.xaml
    evidence: origens Google Password Manager (Chrome e Android) e Palavras-passe da Apple; pré-visualização; backup antes de escrever; repetidas saltadas; cancelar; apagar o CSV
related: [PVH-ARTICLE-0009, PVH-ARTICLE-0007]
prerequisites: [o Desktop com o cofre aberto; um ficheiro CSV exportado da origem]
limitations: ["só são reconhecidos dois formatos de origem: Google Password Manager (Chrome e Android) e Palavras-passe da Apple (iPhone, iPad e Mac)", "Edge, Firefox, Bitwarden, 1Password, LastPass e KeePass não têm suporte próprio: um CSV desses formatos pode ser recusado", "o fluxo foi lido no código e não ensaiado com ficheiros reais"]
changes: ["2026-12-05: reescrito a partir do ecrã de importação atual; substitui o guia anterior"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Resumo

O Desktop importa palavras-passe de um ficheiro **CSV**. Antes de escrever, faz um **backup do cofre**; as palavras-passe já existentes **nunca são apagadas nem substituídas** sem escolheres. O ficheiro é lido uma vez, não é copiado para o PocketVault e o caminho não fica guardado.

## Aviso importante

Um CSV exportado tem **todas as palavras-passe em texto simples**. Usa-o só o tempo necessário, e **apaga-o no fim e esvazia a reciclagem**. Para treinar, usa um ficheiro com dados fictícios.

## Passos

1. Na origem, exporta as palavras-passe para CSV:
   - **Chrome ou Android:** Google Password Manager › Definições › Exportar passwords.
   - **iPhone, iPad ou Mac:** Palavras-passe da Apple › exportar.
2. No PocketVault Desktop, abre **Importar palavras-passe** e responde a **De onde vêm as tuas palavras-passe?**: escolhe **Google Password Manager** ou **Palavras-passe da Apple**.
3. Arrasta o ficheiro para a janela ou prime **Escolher ficheiro**. Se escolheste o ficheiro errado, usa **Trocar**.
4. Revê a pré-visualização das linhas e prime **Continuar**. Estás em **Pronto para importar**.
5. Prime **Importar**. Podes **Cancelar importação**: o que já entrou fica e o backup feito antes continua disponível.
6. Se houver **palavras-passe repetidas** (mesmo site e utilizador), foram saltadas e ficou a que já estava no cofre. Marca as que queres trocar pela palavra-passe do ficheiro e usa **Substituir pelas palavras-passe do ficheiro**.
7. **Apaga agora o ficheiro CSV** e esvazia a reciclagem do Windows.

## Exemplo real no Desktop

![Passo 2 do Importar no Desktop com o ficheiro passwords-exemplo.csv escolhido e a nota de que o ficheiro é lido uma vez.](/media/app-importar-ficheiro-escolhido-pt-PT-1180.webp "O ficheiro CSV é lido uma vez e não é copiado.")


Depois de importar, apaga o CSV: contém as palavras-passe legíveis.

## Resultado esperado

As entradas aparecem na lista do cofre. As linhas que não puderam ser usadas ficam listadas em **Linhas não importadas**, com o motivo, sem pôr em causa as restantes.

## Mais capturas

![Passo 1 do Importar no Desktop: escolher de onde vêm as passwords.](/media/app-importar-origem-pt-PT-1180.webp)

![Passo 2 do Importar: arrastar ou escolher o ficheiro CSV.](/media/app-importar-ficheiro-pt-PT-1180.webp)

![Passo seguinte do Importar, com o ficheiro CSV escolhido.](/media/app-importar-confirmar-pt-PT-1180.webp)

## Problemas comuns

- **«Não foi possível usar este ficheiro»:** o formato não é o da origem escolhida. Confirma a origem ou exporta de novo. Formatos desconhecidos são recusados sem importar nada.
- **Importei o ficheiro errado:** restaura o backup feito antes da importação ([Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)).
- **Vieram campos a menos:** o CSV só leva o que a origem exporta (site, utilizador, palavra-passe e notas, consoante a origem).

## Por confirmar na aplicação

- Os cabeçalhos exatos aceites com ficheiros reais de cada origem.
- O comportamento com ficheiros muito grandes.
