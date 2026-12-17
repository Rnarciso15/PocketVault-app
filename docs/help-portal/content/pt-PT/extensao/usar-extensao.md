---
id: PVH-GUIDE-0006
title: "Usar a extensão com segurança"
slug: extensao/usar-extensao
description: "Onde obter a extensão, como associá-la e o que fazer se o preenchimento falhar."
category: extensao
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-16"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.BrowserExtension/manifest.json
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## Verifica a disponibilidade
A extensão do Chrome liga ao **cofre Web** da tua conta. O canal oficial previsto é a Chrome Web Store, ainda sem submissão; até lá há um ZIP de instalação manual. Não instales cópias encontradas por pesquisa: usa só o que o [site oficial](https://www.pocketvault.pt/) indicar. Passo a passo em [Instalar o PocketVault e levar o cofre para outro computador](../comecar/instalar-e-levar-o-cofre.md).

## Entrar, desbloquear e preencher
1. Abre a extensão, prime **Entrar** e conclui a autorização na janela do browser, no domínio oficial.
2. Desbloqueia o cofre com a palavra-passe principal (usada só neste dispositivo).
3. Numa página HTTPS, usa o **ícone do PocketVault** nos campos de login (se o ativaste em Definições) ou **Preencher** no popup. Confirma o domínio antes de escolher. O PocketVault nunca envia o formulário por ti.
4. Para outra página, **pesquisa em todo o cofre** no popup (nome, utilizador e site) e copia o utilizador ou a password.

O passo a passo completo, incluindo o cartão **Guardar password?**, está em [Usar a extensão do browser com o cofre Web](../comecar/extensao-do-browser.md).

## Se não preencher
Confirma que a página é HTTPS, que o cofre está desbloqueado e que deste a permissão de sites ao ativar o ícone nos campos. Um formulário num iframe ou em vários passos pode exigir preenchimento manual. Não aumentes permissões para resolver um único site: copia o utilizador e a password do popup depois de confirmares o endereço.
