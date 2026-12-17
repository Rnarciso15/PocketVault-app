---
id: PVH-ARTICLE-0013
title: Como saber que é mesmo o PocketVault (anti-phishing)
slug: seguranca/como-saber-que-e-mesmo-o-pocketvault
description: Sinais para distinguir o PocketVault verdadeiro de mensagens, sites e instaladores falsos, e o que nunca pedimos.
category: seguranca
subcategory: modelo-de-seguranca
tags: [phishing, burla, instalador falso, convite, suporte]
keywords: [email falso, site falso, falso suporte, instalador falso, palavra-passe principal]
synonyms: [burla, fraude, mensagem suspeita]
intent: reconhecer tentativas de burla que usam o nome do PocketVault
type: security
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: PARCIAL
product_version: beta público em preparação; endereços oficiais por confirmar antes da abertura
status: retired
reviewed: 2026-11-11
sources:
  - path: docs/help-portal/content/pt-PT/seguranca/pedir-ajuda-sem-partilhar-segredos.md
    evidence: o suporte nunca precisa da palavra-passe principal, de códigos MFA, de códigos de recuperação nem do cofre
  - path: docs/help-portal/content/pt-PT/seguranca/aviso-do-windows-ao-instalar.md
    evidence: o instalador não está assinado; verifica-se pelo SHA-256 publicado no site oficial
  - path: docs/decisions/ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md
    evidence: desenho do convite enviado por email, com a ligação de registo e sem pedir segredos
  - path: docs/security-invariants.md
    evidence: a recuperação da conta nunca recupera o cofre; a password principal não sai do dispositivo
related: [PVH-ARTICLE-0007, PVH-ARTICLE-0014]
prerequisites: []
limitations: ["os endereços oficiais ainda não estão fixados", "as ligações de convite e o remetente dos emails dependem de funcionalidades por implementar", "o artigo não substitui a leitura atenta de cada mensagem"]
changes: ["2026-11-11: artigo novo, em rascunho (fase prioritária do beta)"]
---

## Objetivo

Reconhecer as burlas mais prováveis que usam o nome do PocketVault e saber o que fazer quando algo parece estranho.

> **Rascunho.** Os endereços oficiais ainda não estão fixados. Quando a página de descarga e o convite existirem, este artigo passa a indicá-los. Até lá, desconfia de qualquer ligação que alegue ser do PocketVault.

## O que nunca te pedimos

- A **palavra-passe principal** do cofre. Nunca. Nem por email, nem por mensagem, nem em chamada.
- A **palavra-passe da conta**, os **códigos do Authenticator**, os **códigos de recuperação** e o **kit de recuperação**.
- O **ficheiro do cofre**, uma **cópia de segurança** ou uma **exportação em CSV**.
- Que **desligues proteções do Windows** para instalar o programa.
- Pagamentos por transferência, vales ou criptomoedas. O PocketVault é gratuito e nunca te pede pagamentos (ver [Apoiar o projeto](../comecar/apoiar-o-projeto.md)).

Se alguém pedir qualquer destas coisas em nome do PocketVault, não é o PocketVault.

## Sinais de uma mensagem falsa

- Urgência: «a tua conta vai ser apagada hoje», «o cofre foi bloqueado».
- Uma ligação para escreveres a palavra-passe principal ou o código do Authenticator.
- Um anexo ou instalador «de atualização» recebido por email ou mensagem.
- Um endereço de remetente ou de site parecido com o oficial, mas com uma letra trocada ou outro final.
- Erros de língua ou um tom que não é o do produto.

## Como confirmar que é o verdadeiro

1. **Não uses a ligação da mensagem.** Escreve tu o endereço oficial no browser (por indicar quando a abertura do beta for anunciada) ou usa um marcador que tenhas criado.
2. **Instalador:** descarrega apenas do site oficial e confere o **SHA-256** como descrito em Porque o Windows avisa ao instalar. Um instalador sem hash conferido não deve ser executado.
3. **Convite de registo:** o convite do beta chega por email, com uma ligação de registo, e vale 14 dias (quando estiver implementado). A ligação leva-te a uma página de registo; esta nunca te pede a password principal. Se tiveres dúvidas, não cliques: escreve o endereço oficial e pede ajuda sem enviar o convite.
4. **Dentro da aplicação:** o Desktop só pede a password principal no ecrã **Abrir cofre** (ou ao confirmar um restauro). Um pedido num pop-up de outra origem, num site ou numa janela que não reconheces não é do PocketVault.
5. **Atualizações:** a aplicação verifica uma assinatura própria do manifesto de atualização. Não instales «atualizações» que cheguem por outro caminho.

## O que fazer se já clicaste ou escreveste algo

- Se escreveste a **palavra-passe principal** ou a **palavra-passe da conta** num sítio duvidoso, segue [Suspeito que fui comprometido](suspeito-que-fui-comprometido.md) de imediato.
- Se só abriste a mensagem ou a ligação sem escreveres nada, fecha a página e verifica a conta.
- Se executaste um instalador suspeito, desliga o computador da rede e faz uma verificação com o antivírus antes de abrires o cofre.

## Pedir ajuda

Descreve o que viste sem enviar segredos (ver [Pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md)). Podes enviar uma captura do aviso, depois de esconderes qualquer dado pessoal.

## Por confirmar na aplicação

- Endereços oficiais do site, da página de descarga, do Centro de Ajuda e da Web, e o endereço do remetente dos emails.
- Texto exato do email de convite e se a ligação leva o código no fragmento do endereço, como o desenho prevê.
- Canal de contacto para denunciar uma burla.

## Artigos relacionados

- [Suspeito que fui comprometido](suspeito-que-fui-comprometido.md)
- Porque o Windows avisa ao instalar
- [Pedir ajuda sem partilhar segredos](pedir-ajuda-sem-partilhar-segredos.md)
