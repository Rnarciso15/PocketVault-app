# ADR-0050 — Dashboard administrativo MVP

Data: 2026-10-11. Estado: aceite no âmbito da aprovação da Fase 2E.

## Contexto

As fases 2A–2D já implementam direitos, catálogo/cálculo, persistência/publicação e identidade/API administrativa. Falta uma interface operacional; não há serviços de faturação ou métricas de clientes que possam alimentar um dashboard.

## Decisão

Usar `/admin` no host Razor existente, com layout, CSS e entry JavaScript próprios. O documento contém apenas o shell e os formulários; dados e sessão são obtidos exclusivamente em `/api/admin`. Não carregar scripts de cofre, PWA ou Blazor no shell administrativo. Aplicar CSP `script-src 'self'` sem exceções de avaliação e `Cache-Control: no-store`.

Reutilizar cookies administrativos HttpOnly/Secure/SameSite, password + TOTP, antiforgery, permissões e step-up da Fase 2D. Nenhum token é persistido em armazenamento do browser. A visibilidade de botões é uma conveniência; autorização, concorrência, MFA e validação continuam no backend.

O frontend manipula a configuração editável, apresenta comparação de campos e solicita pré-visualizações financeiras ao servidor. Não reproduz fórmulas de preços/desconto. Guardar, validar e publicar são operações separadas. Publicação/reversão exigem confirmação, motivo e idempotência; as revisões impedem sobrescrita concorrente.

Usar Vite, ES modules e CSS existentes, sem nova framework ou dependência. PT-PT/EN-GB e tema com preferências não sensíveis; valores comerciais nunca são hardcoded como autoridade no dashboard.

## Limites dos contratos

A API não fornece lista/eliminação de rascunhos: criar ou recuperar pelo identificador. O histórico apresenta o identificador administrativo persistido; a projeção HTTP é estendida aditivamente, sem inventar nomes. Comparar versões não permite editá-las. Inicialização e provisionamento permanecem operações explícitas do operador, não ações públicas do dashboard.


## Consequências

Não há faturação, gestão de clientes, migração de alojamento nem alteração das permissões dos clientes/cofres. A inspeção visual e os testes da implementação são registados no relatório da Fase 2E, sem inferir disponibilidade em produção.

Pré-visualizações projetam a revisão exata do rascunho (`DraftRevision`), além da versão comercial; rejeitar resultados de revisão diferente no frontend. Editor limita preços a 1 000 000 000 EUR e inteiros ao intervalo seguro de JavaScript, sem alterar limites/regras do domínio. A leitura/publicação de um rascunho existente não exige permissão de edição quando o administrador tem AdminRead e CommercialPublish.
