---
id: PVH-ARTICLE-0045
title: Guardar documentos no cofre
slug: cofre-local/documentos-cifrados
description: "Como adicionar, ver, exportar e apagar documentos cifrados no Desktop, o limite por ficheiro e o que acontece quando exportas ou abres um documento fora do cofre."
category: cofre-local
subcategory: passwords-e-notas
tags: [tutorial, documentos, ficheiros, cifragem, desktop]
keywords: [documentos, adicionar documento, exportar documento, PDF, imagem, 250 MB, anexos, cifrado]
synonyms: [guardar ficheiros, anexar PDF, guardar contrato, ficheiros cifrados, cofre de documentos, passaporte]
intent: guardar um ficheiro dentro do cofre e saber os cuidados ao exportá-lo
type: how-to
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/DocumentsView.xaml
    evidence: lista, pesquisa e ordenação (Recentes, Nome, Maiores), Adicionar documento, Exportar, Apagar, «Até 250 MB por documento» e o aviso de cópia sem cifragem
  - path: src/PocketVault.App/Views/OpenOutsideDialog.xaml
    evidence: diálogo ao abrir um documento fora do cofre
  - path: src/PocketVault.App/Views/MissingDocumentsDialog.xaml
    evidence: documentos em falta ao restaurar um backup
  - path: docs/help-portal/content/pt-PT/comecar/limites-tecnicos.md
    evidence: notas e documentos locais estão incluídos para todos; sem planos
related: [PVH-ARTICLE-0009, PVH-ARTICLE-0052, PVH-ARTICLE-0043]
prerequisites: [um cofre aberto no Desktop; um ficheiro de teste sem dados reais]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

Os **Documentos** guardam ficheiros (PDF, imagens…) **cifrados** dentro do cofre, neste computador. Aceitam até **250 MB por documento**. Podes associá-los a palavras-passe e exportá-los quando precisares.

## Pré-requisitos

- Um ficheiro de teste. Não uses documentos reais para treinar.

## Passos

1. No menu lateral, grupo **CONTEÚDO**, escolhe **Documentos**. Vês a lista com o nome, o tamanho e a data, uma caixa de pesquisa e a ordenação **Recentes**, **Nome** ou **Maiores**.
2. Prime **Adicionar documento** e escolhe o ficheiro. Guardar o primeiro documento atualiza o formato do cofre, uma vez (o PocketVault avisa).
3. Escolhe um documento na lista para ver o detalhe: nome, tipo, tamanho, data e a quantas palavras-passe está associado («Associado a N palavras-passe»). Podes alterar o nome e a descrição e prime **Guardar detalhes**.
4. Para tirar uma cópia, prime **Exportar…**. Para remover, prime **Apagar**.

![Página Documentos do Desktop com três documentos fictícios (um com ficheiro em falta), a pesquisa, a ordenação Recentes e o detalhe do ficheiro Passaporte.png com os botões Exportar e Apagar.](/media/desktop-documentos-pt-PT-1180.webp "Desktop: Documentos, com ficheiros fictícios.")

## Cuidado: exportar e abrir fora do cofre

**Exportar** e **abrir fora do cofre** criam uma **cópia sem cifragem fora do cofre**. Quem tiver acesso ao computador pode ler essa cópia. Apaga-a quando terminares e esvazia a reciclagem. A aplicação tenta limpar as cópias temporárias («Tentar limpar agora»).

## Resultado esperado

O documento aparece na lista, com o tamanho e a data. Está cifrado dentro do cofre e entra nos backups completos (ver [Criar e restaurar uma cópia de segurança](criar-e-restaurar-copia-de-seguranca.md)).

## Mais capturas

![Página Documentos do Desktop num cofre novo, com o botão para adicionar um documento e a pesquisa.](/media/app-documentos-pt-PT-1180.webp)

## Problemas comuns

- **«Ficheiro em falta».** O conteúdo do documento não está no cofre (por exemplo, um backup antigo só com a base de dados). A aplicação oferece ver a lista de documentos em falta ao restaurar.
- **O botão Adicionar não está disponível.** Confirma que o cofre está aberto e desbloqueado. Vê [Limites técnicos e quotas](../comecar/limites-tecnicos.md).
- **O ficheiro é grande demais.** O limite é 250 MB por documento.


## Ver também

- [Limites técnicos e quotas](../comecar/limites-tecnicos.md)
- [Criar e restaurar uma cópia de segurança](criar-e-restaurar-copia-de-seguranca.md)
