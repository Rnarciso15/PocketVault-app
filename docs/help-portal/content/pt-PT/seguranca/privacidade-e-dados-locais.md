---
id: PVH-ARTICLE-0032
title: Privacidade e dados locais
slug: seguranca/privacidade-e-dados-locais
description: Onde ficam os teus dados no computador, o que a conta e a Web guardam, o que nunca é enviado e como o PocketVault trata cookies e a área de transferência.
category: seguranca
subcategory: modelo-de-seguranca
tags: [privacidade, dados locais, cookies, clipboard, cifragem]
keywords: [onde ficam os dados, LOCALAPPDATA, dados enviados, cookies, área de transferência]
synonyms: [os meus dados, o que é enviado, privacidade do cofre]
intent: saber onde estão os dados e o que sai do computador
type: concept
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; regras do repositório de 2026-11-18
status: published
reviewed: 2026-12-05
sources:
  - path: AGENTS.md
    evidence: caminhos persistentes sob %LOCALAPPDATA%\PocketVault; a aplicação não escreve no Registry; nunca registar palavra-passe principal, campos decifrados, chaves ou clipboard
  - path: docs/security-invariants.md
    evidence: fronteiras de segurança e separação entre cofre e conta
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: o cofre local não envia dados do cofre nem a palavra-passe principal
related: [PVH-GUIDE-0009]
prerequisites: []
limitations: ["descrição conceptual; não substitui a política de privacidade nem prova uma versão distribuída; um computador comprometido continua fora do que o PocketVault consegue proteger"]
changes: ["2026-11-18: artigo novo, em rascunho"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Em resumo

- O teu cofre local está **cifrado** e fica **no teu computador**.
- A **palavra-passe principal** nunca é guardada nem enviada.
- A conta PocketVault é opcional: serve só para a Web e a sincronização.

## Onde ficam os dados no Desktop

Os dados do Desktop ficam na pasta do teu perfil do Windows, em `%LOCALAPPDATA%\PocketVault`: o cofre, as definições e, em `backups`, as cópias de segurança. O PocketVault não escreve no Registry do Windows (o instalador tem as suas próprias entradas, geridas pelo Windows).

## O que sai do computador

- **Cofre local:** não precisa de conta nem de ativação. Não envia dados do cofre nem a palavra-passe principal.
- **Web e sincronização** (opcionais, com conta): o conteúdo é cifrado **no teu dispositivo** antes de seguir. As chaves não ficam no servidor.
- **Importar e exportar:** os ficheiros CSV podem ter texto legível. Guarda-os com cuidado e apaga-os depois de importares.

## Área de transferência

Quando copias uma palavra-passe, ela fica na área de transferência do Windows, que outras aplicações podem ler. O PocketVault limpa-a passado algum tempo, conforme a definição **Limpar o que copias**, em **Segurança**.

## Cookies no site

O site e o Centro de Ajuda só usam o estritamente necessário. Se um dia houver opções facultativas, só as ativamos se aceitares. Podes mudar a escolha em **Preferências de cookies**, no rodapé.

## O que o PocketVault não consegue proteger

Se o teu computador estiver comprometido (por exemplo, com um programa malicioso a ver o ecrã ou o teclado), nenhum cofre local te protege a 100 %. Mantém o Windows atualizado e vê [Como o cofre protege os teus dados](cifragem-e-recuperacao.md).

## Pedir ajuda sem partilhar segredos

Nunca envies o cofre, as palavras-passe, os códigos de recuperação nem capturas com dados reais. Lê [Como pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md).

## Por confirmar

- O valor por omissão de **Limpar o que copias** na versão distribuída.
