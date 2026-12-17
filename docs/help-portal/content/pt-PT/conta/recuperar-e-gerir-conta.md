---
id: PVH-GUIDE-0003
title: "Recuperar uma conta e gerir os fatores de autenticação"
slug: conta/recuperar-e-gerir-conta
description: "Palavra-passe da conta, passkeys, MFA, sessões e dispositivos."
category: conta
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: src/PocketVault.Web.Application/Auth/AccountEmailService.cs
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## Se esqueceste a palavra-passe da conta
1. Abre a opção de recuperação a partir do login oficial.
2. Pede a ligação para o endereço confirmado. A resposta no site é genérica para proteger a privacidade das contas.
3. Abre a ligação mais recente e define uma nova palavra-passe. Volta a iniciar sessão com o segundo fator. Este processo não altera as chaves do cofre.

## Aplicação de autenticação e passkeys
Se os códigos forem recusados, ativa a hora automática no dispositivo e usa um código novo antes de expirar. Se perdeste acesso à aplicação, tenta um código de recuperação guardado. Para adicionar uma passkey, usa as definições de segurança da conta num navegador compatível e confirma a ação com o fator existente. Uma passkey fica associada ao domínio em que foi registada. Uma falha de passkey no site público pode exigir o acesso alternativo enquanto a configuração do serviço é corrigida.

## Alterar dados e terminar acessos
Depois de entrares, procura as opções da conta para alterar a palavra-passe ou o endereço. Para mudar o email, mantém acesso às duas caixas até confirmares o novo endereço. Revoga sessões e dispositivos que não reconheças quando essas opções estiverem disponíveis na tua versão. Antes de eliminar a conta, confirma os efeitos e exporta o que pretendes conservar. A eliminação da conta não é uma forma de recuperar um cofre.
