---
id: PVH-GUIDE-0002
title: "Criar conta, confirmar o email e iniciar sessão"
slug: conta/criar-e-confirmar-conta
description: "Verifica o estado do registo, confirma o teu endereço e entra com o segundo fator."
category: conta
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-16"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web/Auth/AccountAuthEndpoints.cs
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## Criar conta
1. Abre [o login oficial](https://www.pocketvault.pt/login) e escolhe **Criar conta**. Já não é preciso código de convite nem de proprietário. Se o registo não estiver aberto no serviço, o cofre local do Desktop continua a funcionar sem conta.
2. Preenche os campos apresentados e escolhe uma palavra-passe exclusiva para a conta.
3. Configura a aplicação de autenticação quando o site o pedir. Guarda os códigos de recuperação num local protegido e separado do cofre.

![Página de autenticação no domínio oficial do PocketVault.](/media/help-login-054.webp)

## Confirmar o endereço
Abre o email de confirmação e usa a ligação HTTPS para o domínio oficial. Se não chegar, confirma o endereço, procura na pasta de spam e usa o reenvio no percurso de verificação. Se a ligação expirou, pede outra. A página de recuperação de palavra-passe serve um propósito diferente.

## Iniciar sessão
Escreve o email e a palavra-passe da conta. Introduz o código atual da aplicação de autenticação quando for pedido. Se já tiveres uma passkey para este domínio, podes tentar essa opção. Se falhar, usa o percurso com palavra-passe e segundo fator. Ao abrir o cofre, usa a palavra-passe principal do cofre.
