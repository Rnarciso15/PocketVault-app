---
id: PVH-GUIDE-0005
title: "Sincronizar dispositivos e resolver conflitos"
slug: sincronizacao/sincronizar-dispositivos
description: "Distingue o cofre local, a réplica cifrada, as alterações pendentes e os backups."
category: sincronizacao
subcategory: guias
type: how-to
locale: pt-PT
status: published
reviewed: "2026-12-01"
product_version: "Estado público e candidato 0.5.4 em 2026-12-01"
sources:
  - path: docs/decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md
    evidence: Comportamento e âmbito da funcionalidade
related: [PVH-GUIDE-0011]
---

## Antes de ligar um segundo dispositivo
A sincronização depende da edição, da versão e dos direitos da conta. Confirma que está disponível para os dois dispositivos. Abre primeiro o cofre que contém os dados certos e guarda uma cópia recuperável. Usa a mesma conta para a ligação e confirma a identidade do cofre. O serviço transporta dados cifrados. A autenticação da conta e a chave local do cofre são independentes.

## Enquanto a rede estiver indisponível
Se o cofre local estiver disponível offline, podes continuar a trabalhar dentro dos direitos da tua versão. As alterações só ficam disponíveis nos outros dispositivos quando o envio for concluído. Quando recuperares a ligação, abre o estado de sincronização e verifica se ainda existem operações pendentes. Não reinstales nem apagues o cofre para limpar um erro.

## Se houver um conflito
1. Abre a lista de conflitos e compara os dados das versões local e remota.
2. Mantém a versão certa. Quando existirem duas alterações úteis e a interface permitir guardar ambas, revê as cópias antes de eliminar duplicados.
3. Confirma o resultado no segundo dispositivo. Guarda um backup separado. Uma eliminação pode sincronizar-se e a sincronização não substitui uma cópia recuperável.
