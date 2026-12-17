---
id: PVH-ARTICLE-0046
title: Gerador de palavras-passe
slug: cofre-local/gerador-de-passwords
description: "Como criar palavras-passe fortes no Desktop: comprimento, tipos de caracteres, caracteres parecidos e como usar a palavra-passe gerada numa conta."
category: cofre-local
subcategory: ferramentas
tags: [tutorial, gerador, palavra-passe forte, desktop]
keywords: [gerador, gerar palavra-passe, palavra-passe aleatória, comprimento, símbolos, caracteres parecidos, Usar numa conta]
synonyms: [criar palavra-passe segura, palavra-passe forte, gerar palavra-passe, random password, gerador de credenciais]
intent: gerar uma palavra-passe forte e usá-la sem a escreveres
type: how-to
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: "PocketVault Desktop na Microsoft Store (estado em 2026-12-12)"
status: published
reviewed: 2026-12-12
sources:
  - path: src/PocketVault.App/Views/GeneratorView.xaml
    evidence: Comprimento, quatro tipos de caracteres, «Mais opções» (caracteres parecidos, comprimento exato 4 a 256), Copiar, Gerar outra e «Usar numa conta»
  - path: tests/PocketVault.UnitTests/GeneratorPageTests.cs
    evidence: origem dos renders do gerador (dados gerados aleatoriamente, sem segredos reais)
related: [PVH-ARTICLE-0043, PVH-ARTICLE-0044, PVH-ARTICLE-0047]
prerequisites: [o Desktop aberto com o cofre desbloqueado]
limitations: []
changes: ["2026-11-24: artigo novo, em rascunho, com capturas e sequência", "2026-12-12: revisto contra os textos da interface no código e promovido a publicado"]
---

## Resumo

O gerador cria palavras-passe aleatórias **neste computador**: «Gerada neste computador. Nada é enviado para a internet.» Escolhes o comprimento e os tipos de caracteres, copias, e usas a palavra-passe numa conta.

## Passos

1. No menu lateral, grupo **FERRAMENTAS**, escolhe **Gerador**.
2. Arrasta **Comprimento** (o exemplo usa 20 caracteres). Palavras-passe mais compridas são mais fortes.
3. Liga ou desliga **Letras maiúsculas**, **Letras minúsculas**, **Números** e **Símbolos**.
4. Prime **Copiar** para copiar a palavra-passe, ou **Gerar outra** para obter uma nova.

![Página Gerador do Desktop com uma palavra-passe de 20 caracteres, os botões Copiar e Gerar outra, o seletor Comprimento e os quatro interruptores de tipos de caracteres ligados.](/media/desktop-gerador-pt-PT-1180.webp "Desktop: Gerador.")

5. Em **Mais opções**, liga **Evitar caracteres parecidos** (0, O, 1, l, I), ou fixa o **Comprimento exato** (de 4 a 256).

![Gerador com Mais opções aberto: Evitar caracteres parecidos ligado e Comprimento exato 20 (4 a 256).](/media/desktop-gerador-opcoes-pt-PT-1180.webp "Desktop: Mais opções.")

6. Para a usar já, prime **Usar numa conta** (canto superior direito): leva a password gerada para uma conta. No editor de uma password, o botão **Gerar** cria uma password de 20 caracteres no próprio campo.

Gravação real do Desktop (dados fictícios): abre o Gerador, gera outra palavra-passe, tira os símbolos e copia.

```video
app-gerador
```

No cofre Web, o botão **Gerar** do formulário «Nova palavra-passe» faz o mesmo no teu browser:

```video
web-gerador
```


## Resultado esperado

Tens uma palavra-passe aleatória, copiada ou já numa palavra-passe nova, que nunca saiu deste computador.

## Mais capturas

![Página Gerador do Desktop com o comprimento, os tipos de caracteres e os botões Copiar e Gerar outra.](/media/app-gerador-pt-PT-1180.webp)

## Problemas comuns

- **O site recusa a password.** Alguns sites não aceitam certos símbolos ou um comprimento tão grande. Desliga **Símbolos** ou reduz o comprimento e gera outra.
- **Não consigo escrever a palavra-passe à mão.** Liga **Evitar caracteres parecidos** e usa **Copiar**.
- **Saí do gerador sem copiar.** Gera outra e guarda-a logo numa palavra-passe do cofre.


## Ver também

- [Guardar, copiar e editar palavras-passe](guardar-copiar-e-editar-passwords.md)
- [Pastas e favoritos](pastas-e-favoritos.md)
