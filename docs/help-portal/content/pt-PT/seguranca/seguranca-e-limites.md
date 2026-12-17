---
id: PVH-ARTICLE-0003
title: Segurança e limites conhecidos
slug: seguranca/seguranca-e-limites
description: Entende o que o Desktop protege localmente e os limites que não deves ignorar.
category: seguranca
subcategory: modelo-de-seguranca
tags: [seguranca, privacidade, limites]
keywords: [encriptação, segurança do cofre]
synonyms: [proteção de passwords]
intent: compreender as fronteiras e limitações de segurança
type: security
locale: pt-PT
platforms: [Windows Desktop, Web]
plans: []
feature_status: IMPLEMENTADO_NAO_VALIDADO
product_version: versão distribuída não confirmada; checkout auditado em 2026-11-04
status: draft
reviewed: 2026-11-04
sources:
  - path: docs/security-invariants.md
    evidence: invariantes de armazenamento e logging
  - path: docs/architecture.md
    evidence: separação cliente/servidor
  - path: docs/security/POCKETVAULT_SECURITY_AUDIT.md
    evidence: limitações e parecer datado
related: [PVH-ARTICLE-0001, PVH-ARTICLE-0004]
prerequisites: []
limitations: [revisão de segurança e versão pública obrigatórias antes de publicar]
changes: []
---

## O que o desenho local protege

O Desktop guarda o cofre sob `%LOCALAPPDATA%\PocketVault` e usa cifragem e derivação de chave definidas na arquitetura do projeto. A palavra-passe principal não é a palavra-passe da conta Web. O código cliente mantém as operações criptográficas do cofre; o servidor Web é desenhado para receber dados cifrados e metadados necessários, não a palavra-passe principal nem campos em texto legível.

Estas descrições resumem a arquitetura documentada. Não constituem uma auditoria independente nem provam que qualquer alojamento ou versão distribuída está corretamente configurado.

## Limites que deves conhecer

- Se esqueceres a palavra-passe principal, o suporte não a consegue repor nem decifrar o cofre.
- Não uses dados reais numa beta cuja preparação de segurança e distribuição não esteja concluída.
- Uma cópia de segurança deve ser protegida como o cofre e testada apenas com dados sintéticos.
- O servidor que entrega a aplicação Web pode afetar sessões futuras; encriptação do conteúdo não elimina todos os riscos do host.
- O código, testes locais e decisões de produto não demonstram disponibilidade Cloud, restauro operacional ou aprovação para dados reais.

## Diagrama: fronteira local e Web

```mermaid
flowchart LR
  U[Utilizador] --> D[Desktop Windows]
  D --> L[(Cofre local cifrado)]
  D -. sincronização opcional, ainda sem validação operacional .-> W[Serviço Web alojado]
  W --> C[(Dados cifrados e metadados)]
```

Descrição: o Desktop mantém um cofre local utilizável sem rede; uma eventual sincronização transporta dados cifrados para o serviço Web. A linha tracejada assinala que o serviço não deve ser tratado como disponível até validação ponta a ponta.

> **Rascunho interno.** A auditoria de segurança existente conclui que o checkout não está apto para dados reais; é necessária revisão atual e validação da versão pública antes da publicação deste artigo.
