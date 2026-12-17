---
id: PVH-ARTICLE-0012
title: Porque o Windows avisa ao instalar o PocketVault e como confirmar o instalador
slug: seguranca/aviso-do-windows-ao-instalar
description: Explica de forma aberta porque o instalador ainda não está assinado, o que significam os avisos do Windows (SmartScreen e Smart App Control) e como verificar que o ficheiro é o oficial antes de o executar.
category: seguranca
subcategory: modelo-de-seguranca
tags: [instalação, smartscreen, smart app control, assinatura, verificação]
keywords: [Windows protegeu o seu PC, editor desconhecido, SmartScreen, Smart App Control, hash, SHA-256, Get-FileHash]
synonyms: [aviso do Windows, instalador não assinado, editor não verificado]
intent: perceber o aviso do Windows ao instalar e confirmar que o instalador é o oficial
type: security
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: PLANEADO
product_version: beta público em preparação; instalador MSI ainda sem assinatura de editor (decisão de 2026-11-11, ADR-0069)
status: retired
reviewed: 2026-12-12
sources:
  - path: docs/decisions/ADR-0069-decisoes-de-lancamento-2026-11-11.md
    evidence: decisão de assumir o arranque do beta sem certificado de editor, com explicação aberta no Centro de Ajuda
  - path: docs/authenticode-release.md
    evidence: o processo de assinatura Authenticode existe no repositório mas não há certificado configurado
  - path: tools/PocketVault.UpdateManifestSigner/UpdateManifestSigning.cs
    evidence: o manifesto de atualização tem uma assinatura própria, independente da assinatura do instalador
related: [PVH-ARTICLE-0007, PVH-ARTICLE-0001]
prerequisites: [um computador com Windows 10 ou 11; o instalador descarregado do site oficial]
limitations: [ainda não existe página de descarga pública nem hash publicado; o comportamento exato dos avisos depende da versão do Windows e não foi ensaiado numa instalação limpa; o texto sobre o Smart App Control precisa de confirmação numa máquina com essa proteção ativa]
changes: ["2026-11-11: artigo novo, em rascunho, para acompanhar o lançamento do beta sem assinatura de editor"]
---

## Objetivo

Perceber porque é que o Windows pode mostrar um aviso ao instalar o PocketVault, o que isso quer dizer e como confirmares, por ti, que o ficheiro que tens é o oficial.

> **Aviso.** Este artigo é um rascunho. Ainda não existe página de descarga pública nem hash publicado; os passos abaixo aplicam-se quando o instalador for disponibilizado.

## O que podes ver

Ao abrir o instalador, o Windows pode mostrar uma destas mensagens:

- **«O Windows protegeu o seu PC»** (SmartScreen), com o editor como «Desconhecido». Há um botão **Mais informações** e, a seguir, **Executar mesmo assim**.
- **«Editor desconhecido»** na janela de permissões do instalador.
- Em alguns computadores com o **Smart App Control** ligado, o Windows pode **bloquear** o instalador sem oferecer a opção de continuar (ver mais abaixo).

## Porque é que isto acontece

O instalador do PocketVault **ainda não está assinado com um certificado de editor**. Esses certificados custam dinheiro todos os anos e este é um projeto independente, de uma pessoa singular, que está a começar. O Windows só deixa de avisar quando um instalador está assinado e já foi descarregado por muita gente, e isso demora a construir.

Isto **não quer dizer que o ficheiro seja malicioso**, nem que o Windows tenha detetado alguma coisa. Quer dizer apenas que o Windows ainda não conhece este editor. Pela mesma razão, **o aviso não prova que o ficheiro é seguro**: por isso explicamos abaixo como o verificares.

Preferimos dizer isto de forma clara a pedir-te que confies sem verificar. Quando o instalador passar a estar assinado, este artigo será atualizado.

## Antes de executar: confirma que o ficheiro é o oficial

1. **Descarrega só do site oficial do PocketVault** (endereço a indicar na página de descarga, por confirmar). Não uses cópias de outros sítios nem ligações recebidas por mensagem.
2. **Compara a impressão digital (SHA-256) do ficheiro.** Na pasta onde o descarregaste, abre o PowerShell e escreve, com o nome real do ficheiro:

   ```powershell
   Get-FileHash .\NomeDoInstalador.msi -Algorithm SHA256
   ```

3. Compara o valor obtido com o que estará **na página de descarga** (por confirmar). Se não forem **exatamente iguais**, não instales o ficheiro e apaga-o.
4. Confirma que o **tamanho** do ficheiro corresponde ao indicado na página de descarga.

## Como continuar quando tudo coincide

1. No aviso **«O Windows protegeu o seu PC»**, escolhe **Mais informações**.
2. Escolhe **Executar mesmo assim**.
3. Segue o instalador normalmente.

## Se o Windows bloquear sem opção de continuar (Smart App Control)

O **Smart App Control** é uma proteção do Windows 11 que pode impedir a execução de aplicações sem assinatura reconhecida, e nesse caso pode não aparecer o botão **Executar mesmo assim**.

- **Não te pedimos para desligar essa proteção.** Em algumas versões do Windows, depois de desligada pode não ser possível voltar a ligá-la sem repor o sistema (por confirmar na tua versão).
- Se preferires não a desligar, espera pela versão com instalador assinado. Avisamos aqui quando existir.
- Se decidires desligá-la, fá-lo por tua conta e risco, depois de verificares o ficheiro como descrito acima.

## E as atualizações?

A assinatura do instalador é uma coisa; a das atualizações é outra. O manifesto de atualização do PocketVault tem **uma assinatura própria** que a aplicação verifica antes de aceitar uma versão nova (segundo o desenho atual, por confirmar numa instalação real). Isso protege as atualizações mesmo enquanto o instalador não tem certificado de editor.

## Se tiveres dúvidas

Se algo não coincidir ou o aviso for diferente do descrito, **não instales** e pede ajuda sem enviar segredos: ver [Pedir ajuda sem partilhar segredos](/seguranca/pedir-ajuda-sem-partilhar-segredos). Nunca nos envies a tua palavra-passe principal, códigos de recuperação nem o teu cofre.

## Por confirmar na aplicação

- Endereço da página oficial de descarga e hash publicado para cada versão.
- Texto exato dos avisos na versão do Windows usada e comportamento do Smart App Control numa instalação limpa.
- Se, e como, o Windows deixa voltar a ligar o Smart App Control depois de o desligares.
- Verificação da assinatura do manifesto de atualização numa instalação real.
