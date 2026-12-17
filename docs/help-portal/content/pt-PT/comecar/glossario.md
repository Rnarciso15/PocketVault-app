---
id: PVH-ARTICLE-0026
title: Glossário
slug: comecar/glossario
description: "Definições curtas dos termos principais do PocketVault: cofre, palavra-passe principal, palavra-passe da conta, kit de recuperação, MFA, backup completo, Cloud, passkey e outros."
category: comecar
subcategory: primeiros-passos
tags: [glossário, termos, definições]
keywords: [o que é um cofre, kit de recuperação, MFA, backup completo, passkey, palavra-passe principal]
synonyms: [dicionário, termos, significado]
intent: perceber rapidamente o significado dos termos usados na aplicação e no Centro de Ajuda
type: reference
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: termos lidos no código e nos ADR a 2026-12-05
status: published
reviewed: 2026-12-05
sources:
  - path: src/PocketVault.App/Views/RecoveryKitView.xaml
    evidence: «Kit de recuperação do cofre» e o seu texto explicativo
  - path: src/PocketVault.Web/Components/Pages/Account.razor
    evidence: Authenticator, «Recuperação do MFA» e códigos de recuperação de uso único
  - path: src/PocketVault.App/Presentation/BackupsViewModel.Presentation.cs
    evidence: backup «Completo» e backup «Só a base de dados»
  - path: docs/security-invariants.md
    evidence: definições técnicas de password principal, kit de recuperação e password da conta
  - path: docs/decisions/ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md
    evidence: convite de uso único, validade de 14 dias
related: [PVH-ARTICLE-0004]
prerequisites: []
limitations: ["definições simplificadas para quem não é técnico", "os nomes seguem a interface lida no código e podem mudar"]
changes: ["2026-11-11: esqueleto novo, em rascunho (fase prioritária do beta)"]
---

Ordem alfabética. Cada termo remete para o artigo onde há mais detalhe.

## Authenticator
Aplicação no telemóvel que mostra um código de seis dígitos que muda com o tempo. É o segundo fator da **conta** Web. Não é o mesmo que a palavra-passe principal. Ver [Cofre Web e sincronização](web-e-sincronizacao.md).

## Backup completo
Cópia de segurança que leva entradas, notas, definições e os ficheiros dos documentos, tudo cifrado. Os backups mais antigos, marcados «Só a base de dados», não levam os documentos. Ver [Criar e restaurar uma cópia de segurança](../cofre-local/criar-e-restaurar-copia-de-seguranca.md).

## Beta
Versão que já se pode usar, mas que ainda não está acabada.

## Cifrar
Transformar a informação num formato ilegível sem a chave certa. O cofre é cifrado no teu dispositivo antes de ser guardado ou enviado. Ver [Como o cofre protege os teus dados](../seguranca/cifragem-e-recuperacao.md).

## Cofre
O conjunto cifrado das tuas entradas, pastas, notas e documentos. No Desktop fica no teu computador; na Web, uma cópia cifrada fica no servidor, se sincronizares. Ver [O que é o PocketVault?](o-que-e-pocketvault.md).

## Conta
A identidade no servidor (email, password da conta e segundo fator). Serve para a Web e a sincronização, não é precisa para o cofre local. Ver [Password principal e password da conta](../seguranca/password-principal-e-password-da-conta.md).

## Convite
Código de uso único, enviado por email, que permite criar conta no beta. Vale 14 dias (por implementar).

## Demonstração
Página do cofre Web com dados fictícios que desaparecem ao recarregar. Serve para treinar. Ver Primeiros passos no cofre Web.

## Candidata
Funcionalidade que existe no código mas ainda não está disponível no serviço, como a [partilha entre contas](../seguranca/partilha-segura-entre-contas.md). Nunca a tratamos como disponível.

## Cloud
O conjunto opcional de sincronização cifrada e acesso Web, ligado a uma conta individual. Ver [Ligar o Desktop à conta Cloud](ligar-desktop-a-conta-cloud.md).

## Passkey
Credencial do dispositivo que permite entrar na conta sem escrever a palavra-passe da conta. É opcional. Ver [Passkeys e verificação em dois passos](../seguranca/passkeys-e-verificacao-em-dois-passos.md).

## Kit de recuperação
Código completo, criado em **Segurança**, que permite definir uma nova palavra-passe para o cofre sem email. Quem o tiver pode recuperar o conteúdo do cofre, por isso guarda-o fora do PocketVault, em locais seguros. Não é o mesmo que os códigos de recuperação da conta.

## MFA (verificação em dois passos)
Segundo fator além da password. Na conta Web é um código do Authenticator. Os **códigos de recuperação** (oito, de uso único) recuperam o acesso à **conta** se perderes o Authenticator, mas **não** o cofre. Ver [Passkeys e verificação em dois passos](../seguranca/passkeys-e-verificacao-em-dois-passos.md).

## Metadados
Informação à volta dos dados, como a que conta pertence um cofre, tipos e tamanhos de registos e horários. O servidor vê-os mesmo sem ler o conteúdo. Ver [Como o cofre protege os teus dados](../seguranca/cifragem-e-recuperacao.md).

## Palavra-passe da conta
Identifica-te no servidor. É enviada ao servidor no início de sessão (que guarda um hash). Tem de ser diferente da palavra-passe principal.

## Palavra-passe principal
Abre o cofre. Não sai do teu dispositivo e ninguém a pode repor. Se a perderes e não tiveres um kit de recuperação, o cofre não se abre. Ver [Password principal e palavra-passe da conta](../seguranca/password-principal-e-password-da-conta.md).

## Sincronização
Manter a mesma cópia cifrada do cofre entre o Desktop e a Web. É opcional e depende de uma conta individual. Ver [Cofre Web e sincronização](web-e-sincronizacao.md).

## SHA-256
Impressão digital de um ficheiro. Se o valor que calculas for igual ao publicado, o ficheiro é o mesmo. Ver Porque o Windows avisa ao instalar.

## Quota técnica
Limite técnico da Cloud, igual para todas as contas, que protege o serviço. Ver [Limites técnicos e quotas](limites-tecnicos.md).

## Voltar às perguntas

Perguntas frequentes
