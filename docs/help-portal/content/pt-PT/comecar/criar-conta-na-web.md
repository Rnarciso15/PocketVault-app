---
id: PVH-ARTICLE-0040
title: Criar conta e registar-te na Web
slug: comecar/criar-conta-na-web
description: "Passo a passo para criares a tua conta no PocketVault Web: email, palavra-passe da conta e ligação da app Authenticator."
category: comecar
subcategory: conta-e-web
tags: [tutorial, web, conta, registo, authenticator, mfa]
keywords: [criar conta, registar, registo, inscrever, sign up, Authenticator, TOTP, código de 6 dígitos]
synonyms: [fazer uma conta, abrir conta, registar-me, segundo fator, verificação em dois passos, create account, register]
intent: criar a conta Web e ligar a app Authenticator
type: tutorial
locale: pt-PT
platforms: [Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; ecrãs e textos da master 19521cae (2026-11-24)
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Components/Pages/Vault.razor
    evidence: formulário «Cria a tua conta» em três passos (Conta, Authenticator, Palavra-passe principal) e textos de erro
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: registo público fechado por omissão; abre só por configuração explícita; sem planos nem pagamentos
  - path: docs/help-portal/media/manifest.json
    evidence: origem e data das capturas e da gravação (servidor local descartável, dados fictícios)
related: [PVH-ARTICLE-0004]
prerequisites: [um email teu; uma app Authenticator no telemóvel (qualquer app de códigos de 6 dígitos); um browser atual]
limitations: ["capturas e vídeo feitos num servidor local descartável com dados fictícios, não no serviço alojado", "o registo público está fechado por omissão e só abre por configuração explícita do proprietário"]
changes: ["2026-11-24: artigo novo, em rascunho, com capturas e vídeo reais do formulário"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Resumo

Vais criar a tua conta no PocketVault Web: email, palavra-passe da conta e segundo fator (Authenticator). Não há planos nem pagamentos: a conta é gratuita.

## Pré-requisitos

- Um email teu, a que tenhas acesso (vais ter de o confirmar noutro artigo).
- Uma app Authenticator no telemóvel.
- Uma **palavra-passe da conta** com pelo menos 12 caracteres, diferente da palavra-passe principal do cofre. A diferença é de propósito: a palavra-passe da conta identifica-te no servidor; a principal cifra o cofre no teu browser e nunca sai dele. Ver [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md).

## Passos

1. Abre a página **Criar conta** do PocketVault Web (`/criar-conta`). Se vires «Entrar no PocketVault», usa a ligação **Criar conta**.
2. Escreve o **Email** e a **Palavra-passe da conta**. O botão do olho mostra a palavra-passe para a conferires.
![Formulário Criar conta do PocketVault Web, passo 1 de 3, com o email, a palavra-passe da conta escondida e o campo do email preenchido.](/media/web-registo-conta-pt-PT-1280.webp "Passo 1 de 3: Conta. O email é fictício.")

3. Prime **Continuar**. Passa ao passo 2 de 3, **Liga o Authenticator**.
4. Na app Authenticator, lê o código QR (ou escolhe «Abrir no Authenticator», ou escreve a **Chave manual**). A app passa a mostrar um código de 6 dígitos que muda de 30 em 30 segundos.

![Passo 2 de 3 do registo, Liga o Authenticator, com o código QR, a chave manual e o campo Código de confirmação.](/media/web-registo-authenticator-pt-PT-1280.webp "Passo 2 de 3: Authenticator. O código QR desta captura pertence a uma conta de teste já apagada.")

5. Escreve o código no campo **Código de confirmação** e prime **Confirmar MFA**.
6. Segue-se a página **Concluir a conta académica**, onde confirmas o email com a ligação que recebes.

## Vê a gravação

```video
web-criar-conta
```

## Resultado esperado

Ficas com a conta criada e o segundo fator ligado, e passas à página **Concluir a conta académica**. Ainda não entras no cofre: primeiro tens de concluir a conta (confirmar o email). O formulário anuncia um terceiro passo, **Palavra-passe principal**, mas no ensaio ele não apareceu antes da conclusão da conta; fica por confirmar em que momento é pedido.

## Mais capturas

![Página para confirmar o email da conta.](/media/web-registo-confirmar-email-pt-PT-1280.webp)

![Estado da conta depois do registo.](/media/web-registo-depois-pt-PT-1280.webp)

## Problemas comuns

- **«O código não foi aceite.»** Confirma a hora do telemóvel (tem de estar certa e automática) e tenta o código seguinte. Se já tinhas usado este email, entra; se recomeçaste há menos de 10 minutos, espera pelo prazo e volta a registar.

![Passo do Authenticator com a mensagem «O código não foi aceite. Confirma a hora do telemóvel e tenta o código seguinte.» por baixo do botão Confirmar MFA.](/media/web-registo-codigo-recusado-pt-PT-1280.webp "A mensagem de erro de um código recusado.")

- **O formulário diz que o registo não está disponível.** O registo de novas contas pode estar temporariamente fechado. O formulário já não pede código de convite nem de configuração; tenta mais tarde ou contacta o suporte.
- **Perdi o telemóvel ou a app.** Usa um dos códigos de recuperação do segundo fator, se os guardaste. Ver Resolução de problemas.

## Por confirmar na aplicação

- O fluxo foi gravado contra um servidor local descartável; o serviço alojado e o envio real do email de confirmação não foram ensaiados.
- Os passos a seguir ao Authenticator (palavra-passe principal e passkey) dependem do estado da conta e não foram gravados.
- Não foi testado com uma app Authenticator de telemóvel (o código da gravação foi calculado a partir da chave manual).

## Ver também

- [Limites técnicos e quotas](limites-tecnicos.md)
