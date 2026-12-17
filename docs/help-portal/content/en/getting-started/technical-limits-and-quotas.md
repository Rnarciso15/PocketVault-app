---
id: PVH-ARTICLE-0052
title: Technical limits and quotas
slug: getting-started/technical-limits-and-quotas
description: Which technical limits protect the Cloud, why they are equal for every account and what never happens.
category: comecar
subcategory: primeiros-passos
tags: [quotas, limits, Cloud, capacity]
keywords: [quota, limit, storage, devices, sessions, capacity]
synonyms: [account limits, technical quotas]
intent: understand which technical limits exist and what happens when you approach them
type: reference
locale: en
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: "state as of 2026-12-03"
status: published
reviewed: 2026-12-03
translation_source: {"id":"PVH-ARTICLE-0052","locale":"pt-PT","sha256":"72aaea9bef2716da77b04a6c11228c57e21bc7b18fc47fb05ab1f36fb0dc9a00","product_version":"estado público em 2026-12-03"}
sources:
  - path: src/PocketVault.Web.Application/Quotas/CloudTechnicalQuotas.cs
    evidence: default values of the technical quotas, equal for every account
related: [PVH-ARTICLE-0051]
prerequisites: []
limitations: ["default values are working hypotheses to be reviewed against measured hosting capacity", "not every quota is enforced by the server yet"]
changes: ["2026-12-03: new article, draft"]
---

## Summary

The local vault has no service quotas: it uses your computer's space. The **Cloud** (encrypted sync and Web access) has technical limits, **equal for every account**, to protect the service. They do not depend on plans and neither grant nor remove features.

## Working values

| Limit | Default |
| --- | --- |
| Credentials per account | 10,000 |
| Storage per account | 50 MB (1 MB = 1,000,000 bytes) |
| Registered devices | 20 |
| Concurrent sessions | 10 |
| Sync requests | 60 per minute |
| Failed authentications | 5 in 15 minutes |
| Cloud backup versions | 5, kept for 30 days |

These values are **working hypotheses** and may change once hosting capacity has been measured.

## What never happens

- Your data is **not deleted automatically** for exceeding a limit.
- **Export is never blocked.**
- The local vault always stays usable.
