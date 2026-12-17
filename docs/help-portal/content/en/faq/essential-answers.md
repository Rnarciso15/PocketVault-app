---
id: PVH-GUIDE-0011
title: "Frequently asked questions about PocketVault"
slug: faq/essential-answers
description: "Short answers on accounts, vaults, releases and recovery."
category: faq
subcategory: guias
type: faq
locale: en
status: published
reviewed: "2026-12-16"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: docs/help-portal/feature-inventory.md
    evidence: Feature behaviour and scope
related: [PVH-GUIDE-0001]
translation_source: {"id":"PVH-GUIDE-0011","locale":"pt-PT","sha256":"4fc165b9872d49ecc9cf7cb111bbea4b4acfecfa980f3251e5822f9691b7fd46","product_version":"Estado de 2026-12-16: Desktop pela Microsoft Store, sem conta nem ativação; extensão ainda sem submissão à Chrome Web Store"}
---

## Account and access
**Do I need an account?** Not for the Desktop local vault: it works without an account, activation or licence. An individual account is only needed for the Cloud (sync and Web). See [Link the Desktop to your Cloud account](../getting-started/link-desktop-to-cloud-account.md).

**Can I sign in without typing the account password?** Yes, with an optional passkey on the Web. See [Passkeys and two-step verification](../security/passkeys-and-two-step-verification.md).

**Registration is missing or closed.** Public registration only opens when whoever hosts the service configures it. The local vault keeps working without an account.

## Vault and data
**Can I use the vault offline?** Yes. The local vault works offline. Sync and account operations need a network.

**Does recovering the account open the vault?** No. You still need the master password or the [recovery kit](../security/recovery-kit.md).

**Can I import passwords from another manager?** Yes, from a Google Password Manager (Chrome) or Apple Passwords CSV. See [Import passwords from a CSV file](../getting-started/import-passwords-from-a-csv-file.md).

**Can I keep notes and documents?** Yes: Markdown notes and encrypted documents, for everyone. See [Store documents in the vault](../local-vault/store-documents-in-the-vault.md).

**Can I share a password with someone?** Not yet: secure sharing between accounts is a disabled candidate ([Secure sharing between accounts](../security/secure-sharing-between-accounts.md)). There are no groups or family management.

**How do I delete my Cloud data?** See [Delete your account](../security/delete-your-account.md).

## Support and funding
**Does it cost anything?** No: PocketVault is free and open source, with no plans or subscriptions. You can support it voluntarily through [Buy Me a Coffee](https://buymeacoffee.com/pocketvault); support unlocks nothing and gives no priority.

**Do Cloud limits depend on paying?** No: the technical limits are the same for every account ([Technical limits and quotas](../getting-started/technical-limits-and-quotas.md)).

**Where do I install PocketVault?** The Desktop is installed from the Microsoft Store: see [Install PocketVault Desktop](../desktop/install-and-activate.md). The Chrome extension is not yet in the Chrome Web Store; see [Install PocketVault and take your vault to another computer](../getting-started/install-and-carry-your-vault.md).

**Can I run PocketVault from a USB stick?** No: there is no portable version and the vault always stays on the computer where the Desktop is installed. To take your vault to another computer, use an encrypted backup on a stick (same article).

**How do I report a bug or give feedback?** See [Send feedback](../getting-started/send-feedback.md) and [How to ask for help without sharing secrets](../security/asking-for-help-safely.md). Always use made-up examples.

**More help:** [Tutorial library](../getting-started/tutorial-library.md).
