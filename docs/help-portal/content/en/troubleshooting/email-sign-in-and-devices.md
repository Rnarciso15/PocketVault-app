---
id: PVH-GUIDE-0010
title: "Fix email, sign-in and device problems"
slug: troubleshooting/email-sign-in-and-devices
description: "Checks to make before contacting support, without sharing secrets."
category: problemas
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web.Application/Email/EmailContracts.cs
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0011]
translation_source: {"id":"PVH-GUIDE-0010","locale":"pt-PT","sha256":"99a6531901b0f7f686c2335faf2e6a9cf7725937c0bc95880c8be6fb627141d1","product_version":"Estado público e candidato 0.5.4 em 2026-12-01"}
---

## A verification or recovery email does not arrive
Check the address and look in spam and promotions folders. Wait a few minutes before requesting another email and use the latest link. A generic response is normal: the form does not reveal whether the address exists. Check that you used the right option. Account password recovery does not automatically verify a new address.

## A code or link expired
Request a fresh link through the flow that issued it. For authenticator codes, enable automatic time and wait for the next code. Never send a code or full link to support.

## Desktop will not start, or you lost a device
Check the app version and Windows edition, keep your encrypted files safe and try again. If the window is waiting for the browser, finish consent or cancel and try again. If you lost a device, use another trusted device to revoke available access in account settings and follow Windows guidance to lock the missing device.

## Spot a suspicious email
Check the domain in your browser even when the sender name looks right. PocketVault never asks for your vault master password by email. If a link looks suspicious, open the official site yourself and use the [support channel](https://www.pocketvault.pt/en/support). Include the version, what you tried and the error without personal information, tokens or usernames.
