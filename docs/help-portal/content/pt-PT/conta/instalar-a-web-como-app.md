---
id: PVH-GUIDE-0012
title: "Instalar o PocketVault Web como aplicação"
slug: conta/instalar-a-web-como-app
description: "Instala o cofre Web no ecrã principal do telemóvel ou no computador e sabe o que fica, e o que nunca fica, guardado no dispositivo."
category: conta
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-08"
product_version: "Estado público e candidato 0.5.4 em 2026-12-08"
sources:
  - path: src/PocketVault.Web/wwwroot/manifest.webmanifest
    evidence: Nome, ícones, modo standalone e cores da aplicação instalável
  - path: src/PocketVault.Web/wwwroot/sw.js
    evidence: A cache guarda apenas uma página estática e três folhas de estilo públicas
  - path: src/PocketVault.Web/Client/ui/pwa-install.js
    evidence: Botão de instalação e instruções para o Safari do iPhone e do iPad
related: [PVH-GUIDE-0002]
---

## O que obténs
A aplicação instalada abre o cofre Web numa janela própria, sem a barra do navegador, com o ícone do PocketVault no ecrã principal ou no menu Iniciar. É o mesmo cofre Web: precisas de ligação à Internet, de iniciar sessão e da palavra-passe principal, como no navegador.

## Instalar
**Chrome, Edge e Android.** Abre o cofre no navegador e escolhe **Instalar a app** na barra lateral ou no menu **Mais**. O botão só aparece quando o navegador oferece a instalação. Confirma na janela do navegador.

**iPhone e iPad (Safari).** Abre o cofre no Safari, toca em **Partilhar** e escolhe **Adicionar ao ecrã principal**. Outros navegadores no iOS não oferecem este passo. Também podes tocar em **Instalar a app** no cofre para ver esta instrução.

Se **Instalar a app** não aparecer, a app já está instalada ou o navegador não suporta a instalação.

## O que fica guardado no dispositivo
- Uma página «sem ligação» e três folhas de estilo públicas, iguais para toda a gente.
- Nunca ficam guardados: palavras-passe, dados do cofre, respostas da conta, documentos, tokens nem páginas autenticadas.
- Não há acesso offline ao cofre. Sem ligação, a app mostra apenas a página «sem ligação».

## Bloqueio e sessão
O bloqueio automático por inatividade e o terminar da sessão funcionam como no navegador. Ao voltar de segundo plano, a app avalia o tempo decorrido e confirma a sessão antes de mostrar o cofre. Se a sessão terminou ou o tempo expirou, o cofre fica bloqueado.

## Limitações
- O cofre Web só tem tema escuro.
- Em iOS, a instalação é manual, pelo Safari.
- Para remover a app, usa as opções do sistema, como em qualquer outra aplicação.
