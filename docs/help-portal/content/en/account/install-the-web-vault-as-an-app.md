---
id: PVH-GUIDE-0012
title: "Install the PocketVault web vault as an app"
slug: account/install-the-web-vault-as-an-app
description: "Add the web vault to your phone's home screen or your computer, and see what is and is never stored on the device."
category: conta
subcategory: guias
type: how-to
locale: en
status: published
reviewed: "2026-12-08"
product_version: "Estado público e candidato 0.5.4 em 2026-12-08"
sources:
  - path: src/PocketVault.Web/wwwroot/manifest.webmanifest
    evidence: Name, icons, standalone mode and colours of the installable app
  - path: src/PocketVault.Web/wwwroot/sw.js
    evidence: The cache holds only one static page and three public stylesheets
  - path: src/PocketVault.Web/Client/ui/pwa-install.js
    evidence: Install button and instructions for Safari on iPhone and iPad
related: [PVH-GUIDE-0002]
translation_source: {"id":"PVH-GUIDE-0012","locale":"pt-PT","sha256":"c84922e6dd240c15e06873576b40a690abde1ba4acf9911a20045ad2aa143f73","product_version":"Estado público e candidato 0.5.4 em 2026-12-08"}
---

## What you get
The installed app opens the web vault in its own window, without the browser bar, with the PocketVault icon on your home screen or Start menu. It is the same web vault: you need an Internet connection, you sign in, and you enter your master password, as in the browser.

## Install
**Chrome, Edge and Android.** Open the vault in the browser and choose **Install the app** in the sidebar or the **More** menu. The button only appears when the browser offers installation. Confirm in the browser prompt.

**iPhone and iPad (Safari).** Open the vault in Safari, tap **Share** and choose **Add to Home Screen**. Other iOS browsers do not offer this step. You can also tap **Install the app** in the vault to see this instruction.

If **Install the app** does not appear, the app is already installed or the browser does not support installation.

## What is stored on the device
- One "no connection" page and three public stylesheets, the same for everyone.
- Never stored: passwords, vault data, account responses, documents, tokens or authenticated pages.
- There is no offline access to the vault. Without a connection the app only shows the "no connection" page.

## Lock and session
Automatic lock after inactivity and sign-out work as in the browser. When you return from the background, the app checks the elapsed time and confirms the session before showing the vault. If the session ended or the time ran out, the vault stays locked.

## Limitations
- The web vault only has a dark theme.
- On iOS, installation is manual, through Safari.
- To remove the app, use your system's options, as with any other app.
