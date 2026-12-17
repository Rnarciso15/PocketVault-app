---
id: PVH-ARTICLE-0054
title: Passkeys e verificação em dois passos
slug: seguranca/passkeys-e-verificacao-em-dois-passos
description: Como funcionam a passkey opcional e o Authenticator na conta Web, e a verificação em dois passos do cofre local do Desktop, e o que cada uma protege.
category: seguranca
subcategory: conta-e-recuperacao
tags: [passkey, mfa, authenticator, segurança, conta]
keywords: [passkey, chave de acesso, Authenticator, TOTP, verificação em dois passos, códigos de recuperação, segundo fator]
synonyms: [2FA, MFA, autenticação de dois fatores, entrar sem password]
intent: perceber e configurar os fatores de autenticação da conta e do cofre
type: concept
locale: pt-PT
platforms: [Web, Windows Desktop]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: build não confirmada; textos lidos no código a 2026-12-05
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.Web/Client/security/vault-page.js
    evidence: «Passkey (opcional)», «Uma passkey permite entrar neste dispositivo sem escrever a palavra-passe da conta», mensagens quando o browser ou o servidor não têm passkeys
  - path: src/PocketVault.App/Views/TotpEnrolmentDialog.xaml
    evidence: «Ativar verificação em dois passos» do cofre local, com o aviso de que não protege se copiarem os ficheiros do cofre
  - path: src/PocketVault.App/Views/SecurityView.xaml
    evidence: linha «Verificação em dois passos» com Ativar… e Desativar…
related: [PVH-ARTICLE-0004, PVH-ARTICLE-0040, PVH-ARTICLE-0048, PVH-GUIDE-0003]
prerequisites: []
limitations: ["a configuração da passkey depende de o browser e do servidor a suportarem; não foi gravada nem ensaiada com uma chave física ou do sistema", "os códigos de recuperação do segundo fator estão descritos em Recuperar uma conta e gerir os fatores de autenticação"]
changes: ["2026-12-05: artigo novo"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Resumo

Há **três coisas diferentes** e convém não as misturar:

| O quê | Onde | Para quê |
| --- | --- | --- |
| **Authenticator** (código de 6 dígitos) | Conta Web | Segundo fator ao entrares na conta |
| **Passkey** (opcional) | Conta Web | Entrar neste dispositivo sem escrever a palavra-passe da conta |
| **Verificação em dois passos do cofre** (opcional) | Desktop, **Definições › Segurança** | Pedir um código ao desbloquear o cofre local |

Nenhuma delas substitui a **palavra-passe principal**, que é a que cifra o cofre ([Password principal e palavra-passe da conta](password-principal-e-password-da-conta.md)).

## Conta Web: palavra-passe e Authenticator

Ao criar a conta ligas uma app Authenticator ([Criar conta e registar-te na Web](../comecar/criar-conta-na-web.md)). Entrar pede o email, a palavra-passe da conta e o código que a app mostra. Guarda os **códigos de recuperação de uso único** do segundo fator num sítio seguro e fora do telemóvel: sem eles e sem a app, a conta pode não ser recuperável ([Recuperar uma conta e gerir os fatores de autenticação](../conta/recuperar-e-gerir-conta.md)).

## Conta Web: passkey (opcional)

Uma passkey permite entrar **neste dispositivo** sem escrever a palavra-passe da conta. É oferecida como **Passkey (opcional)** durante o registo e podes saltá-la.

- Se o browser não suportar passkeys, a página avisa e podes continuar sem uma.
- Se o servidor ainda não tiver passkeys configuradas para o seu endereço, a página também avisa, e continuas com email, palavra-passe e Authenticator.
- Se a entrada com passkey falhar, a alternativa é sempre email, palavra-passe e Authenticator.

A passkey identifica-te **na conta**. Não abre o cofre: a palavra-passe principal continua a ser pedida.

## Desktop: verificação em dois passos do cofre local

Em **Definições › Segurança**, a linha **Verificação em dois passos** tem **Ativar…**. O assistente pede que:

1. leias o código QR com uma app de autenticação (ou escrevas a chave manual);
2. escrevas o código que a app mostra e confirmes. Nada é guardado antes de o código ser confirmado.

Cuidados: uma captura de ecrã do código QR é o fator inteiro; não a guardes. E esta proteção **não vale se alguém copiar os ficheiros do cofre**: quem tiver os ficheiros e a palavra-passe principal abre o cofre sem nunca pedir o código. Por isso, uma palavra-passe principal longa continua a ser o que mais conta.

## Exemplo real: códigos de recuperação

![Página Segurança do Desktop com a verificação em dois passos desligada e o botão Ativar.](/media/app-seguranca-pt-PT-1180.webp "Definições > Segurança no Desktop.")

![Janela Ativar verificação em dois passos do Desktop com o aviso do que protege e do que não protege.](/media/app-autenticador-pt-PT-1180.webp "O aviso antes de ativar o segundo fator.")

```video
web-codigos-recuperacao
```

## O que fazer se perderes um fator

- **Telemóvel ou app perdidos (conta Web):** usa um código de recuperação do segundo fator.
- **Palavra-passe principal esquecida:** só o [kit de recuperação do cofre](kit-de-recuperacao.md) a substitui.

## Mais capturas

![Página Segurança da conta Web, com o Authenticator e os códigos de recuperação.](/media/web-conta-seguranca-pt-PT-1280.webp)

![Definições da conta Web (captura real do ecrã, com dados fictícios).](/media/web-conta-definicoes-pt-PT-1280.webp)

## Por confirmar na aplicação

- O texto exato do fluxo de passkey num browser e num sistema concretos.
- A recuperação do cofre local quando a verificação em dois passos está ativa e o telemóvel se perde.
