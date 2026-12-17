---
id: PVH-ARTICLE-0033
title: Resolução de problemas
slug: comecar/resolucao-de-problemas
description: "Soluções para os problemas mais comuns: ligação à conta, palavra-passe principal esquecida, aviso do Windows, cópia de palavras-passe e importação."
category: comecar
subcategory: primeiros-passos
tags: [problemas, ligação, recuperação, windows, importação]
keywords: [não consigo entrar, esqueci a palavra-passe, ligação falhou, aviso do Windows, não copia]
synonyms: [erros comuns, o que fazer se, não funciona]
intent: encontrar rapidamente o que fazer perante um problema habitual sem partilhar segredos
type: troubleshooting
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: draft
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Presentation/OnboardingViewModel.cs
    evidence: sem o kit de recuperação, uma palavra-passe principal esquecida não se recupera
  - path: docs/decisions/ADR-0062-assistente-inicial-wpf-e-ativacao-da-conta.md
    evidence: ativação sem Internet fica à espera; só uma recusa explícita do servidor volta a pedir ativação
  - path: docs/current-status.md
    evidence: só o 401 revoga a ativação; falhas de rede, 400, 403, 429 e 5xx contam como servidor indisponível
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: atalhos C, U e N só atuam com o foco na lista ou no detalhe e nunca num campo de texto
related: [PVH-ARTICLE-0052, PVH-ARTICLE-0007]
prerequisites: []
limitations: []
changes: ["2026-11-18: artigo novo, em rascunho", "2026-11-24: secções sobre criar conta na Web, perda do Authenticator, kit de recuperação e demonstração do cofre Web", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Antes de começares

Nunca envies a ninguém a palavra-passe principal, o cofre, códigos de recuperação ou capturas com dados reais. Para pedires ajuda, lê [Como pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md).

## Não consigo criar a conta na Web

- **«O código não foi aceite.»** no passo do Authenticator: confirma a hora do telemóvel (automática e certa) e tenta o código seguinte. Se já usaste este email, entra; se recomeçaste há menos de 10 minutos, espera pelo prazo e volta a registar.
- **Não encontro «Criar conta» ou vejo «reservado ao proprietário».** O registo público está fechado por omissão e só abre quando quem aloja o serviço o configura. O cofre local do Desktop continua a funcionar sem conta.
- **Não chega o email de confirmação.** Vê o spam e usa **Reenviar email de confirmação** na página **Concluir a conta académica**.

Passo a passo com capturas em [Criar conta e registar-te na Web](criar-conta-na-web.md).

## A ligação à conta (Cloud) não termina

A ligação à conta é opcional e faz-se no browser (email, palavra-passe da conta e segundo fator): o Desktop nunca vê essas credenciais. Ver [Ligar o Desktop à conta Cloud](ligar-desktop-a-conta-cloud.md).

- **Sem Internet:** a ligação espera até haver rede. O cofre local continua utilizável.
- **O browser não abriu ou foi fechado:** volta a escolher **Ligar conta** no Desktop.
- **O código do Authenticator foi recusado:** confirma a hora do telemóvel e usa o código seguinte.
- **A ligação deixou de funcionar:** pode ter sido revogada ou ter expirado; liga de novo. Uma falha de rede, só por si, não desliga a conta.

O cofre local não precisa de conta nem de ativação.

## Esqueci a palavra-passe principal

Sem a palavra-passe principal não abres o cofre. Se geraste o **kit de recuperação** (em **Definições › Segurança**), usa-o para definir uma nova palavra-passe: no ecrã **Abrir cofre**, escolhe **Tenho um código de recuperação do cofre**. Sem o kit, o conteúdo do cofre não se recupera: é o preço de ninguém, nem nós, conseguir abri-lo por ti. Ver [Kit de recuperação do cofre](../seguranca/kit-de-recuperacao.md).

## Perdi o telemóvel ou a app Authenticator

Usa um dos **códigos de recuperação de uso único** da conta, se os guardaste. Na página **Definições e conta** existe a secção de recuperação do segundo fator. Sem eles, a conta pode não ser recuperável; não envies códigos a ninguém.

## O cofre Web não mostra os meus dados

Na **demonstração** (`/vault-demo`) os dados existem só no separador e desaparecem ao recarregar: é o esperado ([Primeiros passos no cofre Web](primeiros-passos-no-cofre-web.md)). No cofre real, não deve acontecer: regista o que viste, sem dados reais, e envia [feedback](enviar-feedback.md).

## O Windows avisou ao instalar

É esperado: o instalador ainda não tem assinatura de editor. Confirma a soma de verificação e lê Porque o Windows avisa ao instalar o PocketVault.

## A palavra-passe não se copia

- No Desktop, escolhe **Copiar palavra-passe** no detalhe da password.
- Na Web, o atalho **C** só funciona com a lista ou o detalhe em foco, e nunca com o cursor num campo de texto. Também podes usar o botão de copiar.

## A importação falhou

O importador do Desktop reconhece CSV do Google Password Manager (Chrome) e das Palavras-passe da Apple. Formatos desconhecidos são recusados sem importar nada. Ensaia primeiro com dados fictícios. Ver [Importar palavras-passe de um ficheiro CSV](importar-do-chrome-edge-firefox.md).

## O espaço Cloud acabou

Vê [Limites técnicos e quotas](limites-tecnicos.md). O que a aplicação mostra ao atingir a quota não foi verificado para este artigo.

## Resultado e verificação

Se o problema desapareceu, volta a fazer a ação que falhava. Se continuar, descreve-o sem dados reais (versão, o que esperavas, o que aconteceu) e segue o artigo sobre como pedir ajuda.
