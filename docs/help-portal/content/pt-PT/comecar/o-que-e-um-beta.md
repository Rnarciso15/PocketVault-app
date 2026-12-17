---
id: PVH-ARTICLE-0017
title: O que é um beta e o que esperar
slug: comecar/o-que-e-um-beta
description: Explica o que significa usar o PocketVault em beta, o que pode correr mal, o que ainda não deves guardar e como dar feedback.
category: comecar
subcategory: primeiros-passos
tags: [beta, limitações, expectativas, feedback]
keywords: [versão de teste, beta público, pré-lançamento, limitações conhecidas]
synonyms: [versão beta, versão de teste, pré-lançamento]
intent: perceber o que é o beta e o que é razoável esperar
type: concept
locale: pt-PT
platforms: [Windows Desktop, Web]
feature_status: PARCIAL
product_version: beta público em preparação; Desktop 0.5.3-beta.1 é a única versão pública conhecida
status: retired
reviewed: 2026-12-12
sources:
  - path: docs/decisions/ADR-0069-decisoes-de-lancamento-2026-11-11.md
    evidence: primeiro lançamento é um beta público; instalador MSI sem certificado de editor, assumido de forma transparente
  - path: docs/decisions/ADR-0077-demonstracao-academica-sandbox-e-github-2026-11-11.md
    evidence: o projeto é uma demonstração académica
  - path: docs/decisions/ADR-0074-decisoes-legais-e-comerciais-2026-11-11.md
    evidence: decisão #6, revisão de segurança antes de abrir o beta
  - path: docs/decisions/ADR-0075-posicionamento-e-prioridades-de-produto-2026-11-11.md
    evidence: Android e iOS fora desta fase; Firefox e preenchimento fiável são prioridades posteriores
  - path: docs/market-analysis-2026-11-11.md
    evidence: lacunas conhecidas face à concorrência (aplicações móveis, Firefox, passkeys)
related: [PVH-ARTICLE-0015, PVH-ARTICLE-0018, PVH-ARTICLE-0020]
prerequisites: []
limitations: ["a abertura do beta depende da revisão externa de segurança", "as limitações listadas são as conhecidas à data e podem estar incompletas"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Perceber o que quer dizer usar o PocketVault em **beta** e decidir com informação o que guardar nele.

> **Rascunho.** O beta público ainda não abriu. O que se descreve aqui é a intenção atual e muda se a revisão de segurança ou a validação o exigirem.

## O que é um beta

Um beta é uma versão que **já se pode usar, mas que ainda não está acabada**. Serve para encontrar falhas com pessoas reais antes de uma versão estável. No PocketVault isso significa:

- pode haver **erros**, ecrãs que mudam e funcionalidades que ainda não existem;
- os **limites e a disponibilidade** do serviço podem mudar, sem acordo de nível de serviço;
- o **instalador não tem assinatura de editor**, por isso o Windows avisa (ver [Porque o Windows avisa ao instalar](../seguranca/aviso-do-windows-ao-instalar.md));
- o PocketVault é **gratuito**: não há pagamentos, planos nem licenças;
- é um **projeto académico** e independente (ver [Sobre o projeto académico](sobre-o-projeto-academico.md)).

## O que podes esperar

- O **cofre local** do Desktop funciona sem Internet e sem conta.
- A **Web e a sincronização** são opcionais e dependem de uma conta individual, sem custo.
- Respostas a feedback de forma **humana e por ordem**, não em tempo real.
- Atualizações frequentes. Cada versão tem notas (ver [Estado do serviço e novidades por versão](estado-do-servico-e-novidades.md)).

## O que ainda não existe

- **Aplicações para telemóvel** (Android e iOS). A Web é o paliativo.
- **Extensão para Firefox**; a extensão atual é para Chrome e Edge e ainda sem canal de instalação público.
- **Passkeys e códigos TOTP dos sites guardados no cofre**, saúde das palavras-passe, verificação de fugas e Windows Hello. São prioridades posteriores ao beta, não promessas.
- **Planos ou pagamentos.** O PocketVault é gratuito e não os terá.

## O que não deves guardar ainda

O parecer de segurança do projeto de 2026-10-28 foi «não apto para dados reais» e a revisão externa que o reveja é condição para abrir o beta. Mesmo depois disso, **começa por credenciais de baixo risco**. Não guardes, por agora, o que não podes perder ou ver exposto: banco, email principal, contas de trabalho. Mantém sempre uma **cópia de segurança** fora do computador. Detalhes em [Como protegemos os teus dados e os limites reais](../seguranca/como-protegemos-os-teus-dados.md).

## Como dar feedback

- Descreve o que esperavas, o que aconteceu e os passos, com **dados fictícios**.
- Indica a **versão** do PocketVault e o Windows ou browser.
- **Nunca envies** palavras-passe, códigos, o cofre, cópias de segurança nem CSV (ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md)).
- O feedback ajuda a decidir o que fazer a seguir. Não é uma sondagem representativa e uma mensagem não equivale a uma pessoa diferente.

## Por confirmar na aplicação

- Data de abertura do beta e forma de entrada (por convite, ver [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)).
- Canal de feedback público e prazo de resposta.
- Lista final de limitações conhecidas à data da abertura.

## Artigos relacionados

- [Convites, contas e dispositivos](convites-contas-e-dispositivos.md)
- [Sobre o projeto académico](sobre-o-projeto-academico.md)
