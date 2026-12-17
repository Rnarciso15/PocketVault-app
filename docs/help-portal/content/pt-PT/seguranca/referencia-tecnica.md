---
id: PVH-ARTICLE-0057
title: "Referência técnica: onde ficam os dados, o que é cifrado e que limites existem"
slug: seguranca/referencia-tecnica
description: Resumo técnico para quem quer saber como o PocketVault guarda e protege os dados no Desktop, na Web e na extensão, e que limites e estados se aplicam.
category: seguranca
subcategory: modelo-de-seguranca
tags: [técnico, cifragem, caminhos, limites, arquitetura]
keywords: [AES-256-GCM, Argon2id, LOCALAPPDATA, pvbak-full, quotas, PKCE, Manifest V3, documentação técnica]
synonyms: [documentação técnica, como funciona por dentro, detalhes técnicos]
intent: obter os factos técnicos principais de forma verificável
type: reference
locale: pt-PT
platforms: [Windows Desktop, Web]
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: referência de 2026-12-05; não é uma garantia de segurança
status: published
reviewed: 2026-12-05
sources:
  - path: docs/security-invariants.md
    evidence: nunca guardar a palavra-passe principal nem chaves; cifragem AES-256-GCM e Argon2id; sem escritas no Registry
  - path: docs/architecture.md
    evidence: camadas Core, Application, Infrastructure e App; Web separada
  - path: src/PocketVault.Web.Application/Quotas/CloudTechnicalQuotas.cs
    evidence: valores por omissão das quotas técnicas
  - path: docs/decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md
    evidence: partilha entre contas, desativada por omissão
related: [PVH-GUIDE-0009, PVH-ARTICLE-0032, PVH-ARTICLE-0052, PVH-ARTICLE-0055]
prerequisites: []
limitations: ["resume decisões de arquitetura; não substitui uma auditoria nem uma revisão criptográfica externa, que não existem", "os valores de quotas são hipóteses de trabalho"]
changes: ["2026-12-05: artigo novo"]
---

## Resumo

Esta página reúne factos técnicos já descritos noutros artigos, num só sítio. Nada aqui é uma promessa de segurança absoluta: o projeto é académico, feito por uma pessoa, e **ainda não teve revisão externa**.

## Desktop (Windows)

- **Onde ficam os dados:** em `%LOCALAPPDATA%\PocketVault`, sempre a partir da pasta do perfil do Windows. Os backups ficam em `backups`.
- **Registry:** a aplicação não escreve no Registry do Windows.
- **Cifragem:** o conteúdo do cofre usa **AES-256-GCM** (cifragem autenticada: deteta alterações). A chave deriva da palavra-passe principal com **Argon2id**.
- **Palavra-passe principal:** nunca é guardada, registada em logs nem enviada. Não há proteção ligada à máquina: um backup abre noutro computador com a palavra-passe principal (ou o kit de recuperação).
- **Funciona sem conta, sem ativação e sem Internet.**
- **Cópias de segurança:** o botão de backup cria um ficheiro completo (`.pvbak-full`) com a base de dados e os ficheiros dos documentos, tudo cifrado.

## Web e sincronização (opcionais)

- O conteúdo é cifrado **no teu dispositivo** antes de seguir; o servidor guarda dados cifrados e as chaves não ficam nele.
- O servidor vê **metadados** (a que conta pertence o cofre, tamanhos e horários), não o conteúdo.
- A ligação do Desktop à conta usa o browser e **PKCE**; a palavra-passe da conta nunca passa pela aplicação ([Ligar o Desktop à conta Cloud](../comecar/ligar-desktop-a-conta-cloud.md)).
- A conta Web usa palavra-passe e Authenticator, com passkey opcional ([Passkeys e verificação em dois passos](passkeys-e-verificacao-em-dois-passos.md)).

## Extensão do browser

Extensão em Manifest V3 que fala com o cofre Web. Não há canal público de instalação confirmado e o modo ligado ao Desktop não está implementado ([Usar a extensão do browser com o cofre Web](../comecar/extensao-do-browser.md)).

## Limites técnicos da Cloud

Iguais para todas as contas, sem relação com planos: por omissão 10 000 credenciais, 50 MB de armazenamento, 20 dispositivos, 10 sessões e 60 pedidos de sincronização por minuto. A exportação nunca é bloqueada. Ver [Limites técnicos e quotas](../comecar/limites-tecnicos.md).

## O que não existe (ou ainda não está disponível)

- Planos, subscrições, licenças, funcionalidades pagas e gestão familiar: **não existem**.
- Apoio voluntário: só uma ligação externa ao Buy Me a Coffee; não desbloqueia nada ([Apoiar o projeto](../comecar/apoiar-o-projeto.md)).
- Partilha segura entre contas: **candidata, desativada** ([Partilha segura entre contas](partilha-segura-entre-contas.md)).
- Revisão de segurança externa: **por fazer**.

## Código e licença

A licença prevista é a AGPL-3.0, ainda em avaliação; a publicação do repositório não está decidida. Esta página não liga a nenhum repositório porque nenhum foi anunciado.
