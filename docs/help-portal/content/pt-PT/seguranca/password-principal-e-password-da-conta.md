---
id: PVH-ARTICLE-0004
title: "Palavra-passe principal e palavra-passe da conta: qual é a diferença?"
slug: seguranca/password-principal-e-password-da-conta
description: Distingue a credencial local do cofre da autenticação de uma conta PocketVault.
category: seguranca
subcategory: modelo-de-seguranca
tags: [password principal, conta, autenticação]
keywords: [master password, palavra-passe principal]
synonyms: [credencial do cofre]
intent: saber que credencial abre o cofre e qual autentica uma conta
type: concept
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: docs/decisions/ADR-0053-autenticacao-da-conta-web-e-passkeys.md
    evidence: identidade de conta e alteração posterior da regra da palavra-passe
  - path: docs/decisions/ADR-0056-web-hosting-auth-and-recovery.md
    evidence: regra vigente de palavras-passe distintas e limites de recuperação
  - path: docs/decisions/ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md
    evidence: "decisão de 2026-12-02: o cofre local não exige conta, ativação nem licença"
related: [PVH-ARTICLE-0001]
prerequisites: []
limitations: []
changes: ["2026-11-24: ativação com conta também no plano Free (ADR-0092), regra das duas passwords e ligação ao kit de recuperação", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

A **palavra-passe principal** protege o cofre local e é usada para o abrir. A autenticação de uma **conta PocketVault** identifica uma conta Web ou associa um direito comercial, quando esse fluxo estiver disponível.

As duas credenciais têm finalidades diferentes. Iniciar sessão numa conta não substitui a palavra-passe principal nem decifra o cofre. O desenho aprovado mantém o unlock local independente da rede.

Desde a decisão de 2026-12-02, o cofre local do Desktop **não exige conta nem ativação**; a conta só é necessária para a Cloud (sincronização e Web) e nunca decifra o cofre. Na Web, a **palavra-passe da conta** é enviada ao servidor para te identificar, e a **palavra-passe principal** cifra o cofre no browser e nunca é enviada; por isso têm de ser diferentes.

Se esqueceres a palavra-passe principal, não há reposição pelo suporte: só o [kit de recuperação](kit-de-recuperacao.md), se o tiveres preparado antes. Antes de seguir instruções sobre conta, MFA ou recuperação, confirma que correspondem à versão realmente distribuída.

