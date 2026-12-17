---
id: PVH-ARTICLE-0014
title: Suspeito que fui comprometido
slug: seguranca/suspeito-que-fui-comprometido
description: Lista de passos por ordem de prioridade quando suspeitas que alguém viu a tua palavra-passe principal, a tua conta ou o teu computador.
category: seguranca
subcategory: modelo-de-seguranca
tags: [incidente, comprometido, sessões, mfa, recuperação]
keywords: [conta invadida, palavra-passe exposta, malware, terminar sessões, alterar password]
synonyms: [fui hackeado, conta roubada, acesso indevido]
intent: reagir depressa e pela ordem certa a uma suspeita de acesso indevido
type: troubleshooting
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: textos lidos no código da integração final de 2026-11-10; sem ensaio numa instalação
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: página «Definições e conta» com «Terminar outras sessões», «Terminar sessão», «Configurar Authenticator» e «Gerar códigos de recuperação»
  - path: src/PocketVault.App/Views/SecurityView.xaml
    evidence: linha «Palavra-passe principal» com o botão «Alterar…» e a lista do que a proteção não cobre (malware, ficheiros do cofre com a palavra-passe principal)
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: «Kit de recuperação do cofre» e botão «Criar kit…»
  - path: docs/security-invariants.md
    evidence: o malware no computador é um risco residual; a recuperação da conta nunca recupera o cofre
  - path: docs/help-portal/content/pt-PT/seguranca/pedir-ajuda-sem-partilhar-segredos.md
    evidence: o que nunca enviar ao suporte
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0007, PVH-ARTICLE-0009, PVH-ARTICLE-0054]
prerequisites: ["acesso a um computador e a um telemóvel em que confies"]
limitations: ["o servidor sabe revogar um dispositivo Desktop mas não encontrámos no código lido um ecrã que liste os dispositivos ligados à conta", "os textos exatos dos botões não foram ensaiados numa instalação", "a ordem proposta é uma orientação geral, não garante o resultado"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Reduzir os danos quando suspeitas que alguém viu a tua palavra-passe principal, entrou na tua conta ou controla o teu computador.

> **Estado da verificação.** Texto escrito a partir do código da aplicação. Este artigo não é um serviço de resposta a incidentes: o PocketVault é um projeto académico, feito por uma pessoa, sem revisão de segurança externa. Em caso de dúvida, trata a situação como grave.

## Primeiro: isola e pensa

1. Se achas que o **computador** tem malware, não escrevas mais palavras-passe nele. Usa outro computador ou o telemóvel, que estejam limpos.
2. **Não apagues o cofre** nem desinstales nada ainda. Podes precisar dele.
3. Não respondas a mensagens que pedem palavras-passe, códigos ou o ficheiro do cofre (ver [Como pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md)).

## Passo 1: protege o que importa mais, fora do PocketVault

Num dispositivo de confiança, muda as palavras-passe das contas mais críticas guardadas no cofre, por esta ordem: o **email principal** (porque recupera as outras contas), os **bancos e pagamentos**, as contas **de trabalho** e só depois o resto. Ativa a verificação em dois passos em cada uma, onde for possível.

Se não tens a certeza de que a palavra-passe principal foi exposta, faz isto na mesma para as contas críticas: é o passo com mais efeito.

## Passo 2: a conta PocketVault (Web)

Se tens conta Web, entra em **Definições e conta** (`/account`) num dispositivo limpo.

1. Prime **Terminar outras sessões**. Isto fecha as sessões da conta noutros dispositivos e browsers. Prime depois **Terminar sessão** no fim, se quiseres sair também desta.
2. Muda a **palavra-passe da conta**. O nome do botão e o caminho exato por confirmar; existe um fluxo de recuperação de palavra-passe por email («Alterar palavra-passe da conta»).
3. Em **Authenticator**, **Configurar Authenticator** permite substituir o segundo fator. Para o fazer o ecrã pede o código do Authenticator anterior ou um código de recuperação.
4. Em **Recuperação do MFA**, **Gerar códigos de recuperação** cria oito códigos novos e invalida os antigos. Guarda-os fora do computador suspeito.

A palavra-passe da conta e a palavra-passe principal são coisas diferentes (ver [Password principal e palavra-passe da conta](password-principal-e-password-da-conta.md)). Se usaste a mesma em ambas, muda as duas.

## Passo 3: o cofre

1. Num computador **limpo**, abre o PocketVault Desktop e vai a **Segurança**. Na linha **Palavra-passe principal**, prime **Alterar…**. O diálogo pede a palavra-passe atual e a nova, duas vezes.
2. Considera renovar o **Kit de recuperação do cofre** (**Definições › Segurança › Criar kit…**, que cria um kit novo). Quem tiver o kit antigo pode recuperar o conteúdo do cofre, por isso trata-o como uma password. As invariantes de segurança do projeto não prometem que renovar o kit revogue **cópias de segurança antigas**: uma cópia feita antes da mudança pode continuar a abrir com a palavra-passe que existia nessa altura.
3. Se tens **cópias de segurança** em locais partilhados, apaga as que estejam acessíveis a quem não deve e cria uma nova depois de mudares a palavra-passe (ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md)).

Se a causa for **malware no computador**, mudar a palavra-passe nesse computador não resolve: o malware pode ver a nova. Limpa ou reinstala primeiro o sistema, ou muda a palavra-passe num computador limpo.

## Passo 4: extensão do browser e dispositivos

- Se usaste a extensão com a conta Web, termina as sessões como no passo 2 e remove a extensão do browser suspeito. A ligação da extensão é revogável; o ecrã exato por confirmar.
- Os **dispositivos Desktop ligados** ao servidor para sincronizar: o servidor tem uma operação para revogar um dispositivo, mas não encontrámos no código lido um ecrã que liste os dispositivos ligados à conta. «Terminar outras sessões» e mudar a palavra-passe da conta são o caminho conhecido; confirma na versão que usares.

## O que não podemos fazer

- Não conseguimos repor a palavra-passe principal nem abrir o cofre por ti.
- Não conseguimos ver quem acedeu ao conteúdo, porque não o vemos decifrado.
- Não prometemos detetar um acesso indevido: o PocketVault não tem telemetria.

## Avisar

Se achas que o problema pode ser do produto (e não só teu), descreve o que observaste **sem segredos** (ver [Pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md)). O canal de segurança ainda não está fixado. Se a suspeita envolve dados pessoais de terceiros, considera os teus deveres legais.

## Por confirmar na aplicação

- Nome e localização exatos dos botões de mudar a palavra-passe da conta e de ver/terminar sessões, e o comportamento do Desktop depois de terminar sessões.
- Se existe ecrã de dispositivos ligados e de revogação de dispositivos ou da extensão (a revogação existe no servidor).
- Se o ecrã do kit avisa sobre cópias de segurança antigas.
- Canal de reporte de segurança.

## Artigos relacionados

- [Passkeys e verificação em dois passos](passkeys-e-verificacao-em-dois-passos.md)
- [Password principal e palavra-passe da conta](password-principal-e-password-da-conta.md)
- [Pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md)
