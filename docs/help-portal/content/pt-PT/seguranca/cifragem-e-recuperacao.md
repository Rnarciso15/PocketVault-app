---
id: PVH-GUIDE-0009
title: "Como o cofre protege os teus dados"
slug: seguranca/cifragem-e-recuperacao
description: "Cifragem, derivação de chaves, palavra-passe principal e recuperação."
category: seguranca
subcategory: modelo-de-seguranca
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: docs/security-invariants.md
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## O que a cifragem protege
O cofre cifra dados com AES-256-GCM. Este algoritmo protege a confidencialidade e permite detetar alterações ao conteúdo cifrado. O PocketVault usa Argon2id na derivação de uma chave a partir da palavra-passe principal. Argon2id torna as tentativas de adivinhação mais dispendiosas, mas uma palavra-passe previsível continua a ser um risco.

## As duas palavras-passe
A palavra-passe da conta permite iniciar sessão. A **palavra-passe principal** desbloqueia o cofre na aplicação ou no navegador. Redefinir a primeira não altera nem recupera a segunda. No desenho do cofre sincronizado, o servidor recebe informação cifrada do cofre. Serviços de conta e planos podem tratar metadados próprios, como o endereço da conta. O dispositivo e o navegador também fazem parte da segurança.

## Se perderes o acesso
1. Confirma qual das duas palavras-passe é pedida e verifica o teclado.
2. Se perdeste a palavra-passe principal, identifica se existe material de recuperação aplicável àquele cofre e à tua versão.
3. Se houver uma cópia de segurança, conserva o original e valida a abertura numa área separada. Uma cópia cifrada depende das credenciais ou do material de recuperação adequado.
4. Sem a palavra-passe principal ou um meio de recuperação válido, o suporte não pode abrir o cofre por ti.
