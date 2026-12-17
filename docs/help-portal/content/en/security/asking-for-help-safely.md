---
id: "PVH-ARTICLE-0007"
title: "How to ask for help without sharing secrets"
slug: "security/asking-for-help-safely"
description: "Prepare a useful report with fictional data while protecting your vault information."
category: "seguranca"
subcategory: "modelo-de-seguranca"
type: "faq"
locale: "en"
platforms: []
plans: []
feature_status: "CONCEITO"
product_version: "General concepts; no promise of a feature in a distributed release"
status: "published"
reviewed: "2026-11-08"
sources: [{"path": "docs/security-invariants.md", "evidence": "Security boundaries and separation of responsibilities; conceptual guidance without unverified UI instructions"}]
related: ["PVH-ARTICLE-0001"]
limitations: ["Does not replace version-specific recovery instructions or availability information"]
changes: ["2026-11-08: conceptual content reviewed for the local Help candidate"]
translation_source: {"id":"PVH-ARTICLE-0007","locale":"pt-PT","sha256":"11f4b659017a4c844ba41770ebb87abb0156bcc22a2d409b8df8e93fdcbcd508","product_version":"Conceitos gerais; sem promessa de funcionalidade numa versão distribuída"}
---

## What to include

State your PocketVault version, operating system and browser, where relevant. Explain what you expected, what happened and the shortest steps that reproduce the problem with fictional data. Say whether it happened while signing in, unlocking the vault or saving an edit: these are different stages.

Use the help channel or official repository linked from the website. Before posting a screenshot, check that it reveals no personal information in the page, address bar or desktop.

Real Web recording (synthetic data): the support form, stopped before sending.

```video
web-suporte
```

## What to keep private

Do not send passwords, Authenticator codes, recovery codes, keys, cookies, session tokens, vault files or backups. A URL may contain a token; a log or error message may also contain sensitive information. Review the content before sharing it.

You do not need to show an internal vault identifier to explain a visual problem. Use labels such as “Personal vault” and fictional examples. Support does not need your master password to investigate the interface.

## If you suspect exposure

Stop sharing and use a private security channel identified by the project. Do not publish the secret to demonstrate the problem. Avoid further tests with real data and retain only the minimum description of what happened.
