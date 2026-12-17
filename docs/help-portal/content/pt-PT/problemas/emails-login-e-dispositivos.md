---
id: PVH-GUIDE-0010
title: "Resolver problemas com emails, login e dispositivos"
slug: problemas/emails-login-e-dispositivos
description: "Verificações rápidas antes de pedir ajuda, sem partilhar segredos."
category: problemas
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web.Application/Email/EmailContracts.cs
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## O email de confirmação ou recuperação não chega
Confirma o endereço e procura nas pastas de spam e promoções. Espera alguns minutos antes de pedir outro email e usa a ligação mais recente. Uma resposta genérica é normal: o formulário não revela se o endereço existe. Confirma se usaste a opção certa. A recuperação da palavra-passe da conta não confirma automaticamente um novo endereço.

## O código ou a ligação expirou
Pede uma nova ligação no percurso que a emitiu. Para códigos da aplicação de autenticação, usa a hora automática e espera pelo próximo código. Nunca envies o código nem a ligação completa à equipa de suporte.

## O Desktop não arranca ou perdeste um dispositivo
Confirma a versão e o sistema operativo Windows, guarda os ficheiros cifrados e tenta novamente. Se a janela estiver a aguardar o navegador, conclui o consentimento ou cancela e reinicia a tentativa. Se perdeste o dispositivo, usa outro dispositivo de confiança para revogar acessos disponíveis nas definições da conta e segue os procedimentos do Windows para bloquear o equipamento.

## Reconhecer um email suspeito
Confirma o domínio no navegador, mesmo que o nome do remetente pareça correto. O PocketVault não pede a palavra-passe principal por email. Se suspeitares de uma ligação, abre o site oficial manualmente e usa o [canal de suporte](https://www.pocketvault.pt/support). Indica a versão, o que tentaste e a mensagem de erro sem dados pessoais, tokens nem nomes de utilizadores.
