---
id: "PVH-ARTICLE-0006"
title: "Cópia de segurança e sincronização: o que muda?"
slug: "cofre-local/copia-de-seguranca-e-sincronizacao"
description: "Percebe por que motivo sincronizar dados não substitui uma cópia recuperável."
category: "cofre-local"
subcategory: "copias-de-seguranca"
type: "concept"
locale: "pt-PT"
platforms: []
plans: []
feature_status: "CONCEITO"
product_version: "Conceitos gerais; sem promessa de funcionalidade numa versão distribuída"
status: "published"
reviewed: "2026-11-08"
sources: [{"path": "docs/architecture.md", "evidence": "Limites de segurança e separação de responsabilidades; artigo conceptual sem instruções de UI não validadas"}]
related: ["PVH-ARTICLE-0001"]
limitations: ["Não substitui instruções de recuperação ou disponibilidade específicas da versão"]
changes: ["2026-11-08: conteúdo conceptual revisto para a candidata local do Help"]
---

## Uma cópia permite voltar atrás

Uma cópia de segurança conserva um estado anterior dos dados. Para ser útil, tens de conseguir abri-la com as credenciais ou material de recuperação exigidos pela versão que a criou. Guardar um ficheiro sem verificar a recuperação não confirma que tens uma cópia utilizável.

Mantém as cópias cifradas num local protegido e separado do original. Não partilhes a palavra-passe principal, chaves ou kit de recuperação para pedir ajuda.

## Sincronizar propaga alterações

A sincronização aproxima o estado de vários dispositivos. Uma eliminação ou alteração indesejada também pode propagar-se. Por isso, sincronização e histórico de cópias resolvem problemas diferentes.

Este artigo explica os conceitos. Não confirma que Cloud, sincronização ou um procedimento de restauro estejam disponíveis na beta instalada. Consulta as notas da tua versão antes de seguir instruções específicas.

## Antes de restaurar

Confirma o cofre de origem, a data e a versão da cópia. Preserva os dados atuais antes de os substituir. Experimenta primeiro com dados fictícios num ambiente separado e usa apenas o procedimento documentado para a tua versão. Nunca apagues a única cópia que consegues abrir.
