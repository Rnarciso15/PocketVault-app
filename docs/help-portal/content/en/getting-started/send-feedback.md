---
id: PVH-ARTICLE-0050
title: Send feedback
slug: getting-started/send-feedback
description: "How to tell us what went well or badly in PocketVault using the feedback form, what you can fill in and what you must never send."
category: comecar
subcategory: conta-e-web
tags: [tutorial, feedback, suggestions, problems, rating]
keywords: [feedback, send feedback, suggestion, report a problem, rating, comment, form]
synonyms: [give an opinion, report a bug, contact, say what went wrong, testimonial, rate the app]
intent: send feedback without sharing vault data
type: how-to
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: placeholder
status: published
reviewed: 2026-12-05
sources:
  - path: marketing/feedback/index.html
    evidence: the feedback form (category, required comment, optional ratings, optional name and email, optional publication)
  - path: src/PocketVault.App/Views/SettingsView.xaml
    evidence: 'the "Enviar feedback" row in the Desktop Settings ("Abrir formulário"; sends no vault data and needs no account)'
  - path: docs/decisions/ADR-0096-kpis-agregados-e-feedback-no-cofre-2026-11-18.md
    evidence: feedback in the Web vault and the Desktop; submissions are not unique participants
related: [PVH-ARTICLE-0007]
prerequisites: [a browser; nothing else (you do not need an account)]
limitations: ["read from code and the page; not rehearsed on a hosted service", "voluntary feedback does not represent all users"]
changes: ["2026-11-24: English translation of the Portuguese how-to"]
translation_source: {"id":"PVH-ARTICLE-0050","locale":"pt-PT","sha256":"68d29d9cc8cb0167a7b5eb2cc6b80ca3f6429bafab133573ea6be718a90e5a7f","product_version":"build não confirmada; textos da master 19521cae (2026-11-24)"}
---

> **Verification status.** Written from the application code and local trials with synthetic data. Not yet rehearsed on a clean Windows install or on the hosted service: always check what you see on screen.

## Summary

The feedback form is **private** and **needs no account**. Use it to tell us about a problem, a suggestion or your experience. **Do not send passwords, recovery codes, security keys or confidential vault information.**

## Where to find it

- **Desktop:** in **Definições** (Settings), in the **AJUDA-NOS A MELHORAR** (help us improve) section, press **Abrir formulário** (Open form). It opens the browser; it sends no vault data.
- **Web vault:** in the sidebar, **Enviar feedback**.
- **Website:** the **Feedback** page of the PocketVault site.

## Steps

1. Pick **O que queres partilhar?** (what do you want to share?): **Um problema** (a problem), **Uma sugestão** (a suggestion) or **A minha experiência** (my experience).
2. Write the **Comentário** (comment; required, up to 4,000 characters). Do not include confidential data.
3. If you wish, give an **Avaliação global** (overall rating) and rate things like ease of use, speed, design and features (1 to 5 stars). Only answer what you have tried: you can leave the rest on "Não responder / não se aplica" (do not answer / not applicable).
4. Optionally, say the **Versão da aplicação** (app version) and **Plataforma** (platform). It is information you give and is not verified; no device identifiers are asked for.
5. Optionally, leave a **Nome ou pseudónimo** (name or alias) and an **Email** (only so we can reply).
6. Under **Publicação opcional** (optional publication), you only allow publishing the comment (and, separately, the name) if you want to. No option is needed to send. The email is never published.
7. Send the form.

Real Web recording (synthetic data): the six-question rating wizard, no account needed.

```video
web-avaliacao
```

Real Desktop recording (synthetic data): “Settings” → “About”: “Share my opinion”, “Open support” and voluntary support (optional external link).

```video
app-avaliacao-suporte
```

## Expected result

The feedback is received and read to improve PocketVault. If you left an email, we may reply. If you allowed publication, you get a code to withdraw your consent.

## Common problems

- **The form says to enable JavaScript.** Sending uses JavaScript for the form's security protection. Enable it on this site.
- **I want to report a problem with my data.** Describe what you saw without pasting passwords, codes or screenshots with real data. See [Asking for help safely](../security/asking-for-help-safely.md).
- **I sent sensitive data by mistake.** Change the affected password straight away; the form must not receive secrets.

## To be confirmed in the app

- The confirmation message after sending.
- The exact location of **Enviar feedback** in the Web vault (the sidebar shows the link in the demo).

## See also

- [Asking for help safely](../security/asking-for-help-safely.md)
