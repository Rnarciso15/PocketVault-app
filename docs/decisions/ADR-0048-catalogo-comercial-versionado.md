# ADR-0048 — Catálogo comercial versionado

**Estado:** substituída na escolha do provider de 2026-10-19; decisões de domínio e auditoria mantêm-se. A implementação atual usa SQL Server, descrita em ADR-0052.

## Decisão de domínio

O catálogo tipado da Fase 2B é persistido como payload JSON com versão própria, em tabelas específicas separadas dos cofres. Versões publicadas, ponteiro ativo, rascunhos e auditoria são persistidos por operações explícitas do operador; o arranque não inicializa nem publica o catálogo.

Escritores bloqueiam o ponteiro único numa transação curta. A revisão esperada e a base do rascunho são verificadas antes de publicar; edição usa comparação e troca de revisão. Publicação cria versão imutável, atualiza ponteiro e rascunho e grava auditoria de sucesso na mesma transação. Reversão valida uma versão anterior e publica uma nova versão, sem alterar o histórico.

Versões e auditoria são imutáveis para a identidade de runtime. O processo de aplicação mantém em memória apenas a última versão imutável; cada leitura ativa consulta o ponteiro autoritativo e recarrega quando muda. Falhas na base não usam valores desatualizados.

A identidade administrativa tem de ser validada pela autenticação administrativa. IDs do cliente não concedem autoridade. Motivo e identificadores de operação/correlação são limitados e não podem conter cofres, tokens ou segredos. Falhas de persistência são sanitizadas; o sink operacional recebe apenas metadados permitidos.

## Compatibilidade e validação

Os modelos e cálculos da Fase 2B são preservados, assim como as regras da Fase 2A e os formatos dos cofres. O catálogo inicial não é uma configuração de emergência. A persistência comercial não concede direitos por si só e não implica faturação.

Os detalhes físicos e testes legados foram removidos. O contrato vigente de persistência e migração é SQL Server e não autoriza migração de dados legados ou operações de alojamento. Ver [ADR-0052](ADR-0052-monsterasp-sqlserver-target.md), [evidência da Fase 2C](../commercial-phase2c-2026-10-11.md) e [estado atual](../estado-atual.md).
