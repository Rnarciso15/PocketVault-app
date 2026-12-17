# Checklist de implantação no MonsterASP — beta público (2026-11-11)

Âmbito: implantar a Web (ASP.NET Core 10 em IIS **in-process**, [ADR-0069](decisions/ADR-0069-decisoes-de-lancamento-2026-11-11.md) #1) com base SQL Server do host. **Documento de procedimento: nada aqui foi executado e nenhum passo autoriza tocar em produção.** Cada caixa precisa de evidência (captura ou registo sem segredos) e da confirmação do proprietário (P). O agente (A) prepara o pacote e os scripts, não executa no host. Complementa [monsterasp-free-preproduction.md](monsterasp-free-preproduction.md) (pacote e limites do plano), [email-rollout-runbook-2026-11-11.md](email-rollout-runbook-2026-11-11.md) e [production-readiness-2026-11-11.md](production-readiness-2026-11-11.md).

## 0. Pré-requisitos (bloqueiam o resto)

- [ ] Conta, domínio, TLS e SQL Server dedicado do plano pago confirmados; backups do host ativos (P).
- [ ] Privilégios SQL conhecidos: identidade de **runtime** sem `db_owner`/`ddladmin`/`ALTER`/`CONTROL`, e identidade de **migração** separada (P).
- [ ] Segredos configurados **por nome** no painel (lista em [email-rollout-runbook](email-rollout-runbook-2026-11-11.md#2-variáveis-de-ambiente-nomes)); nenhum no pacote nem no repositório (P).
- [ ] Pacote construído a partir de um commit identificado, com SHA-256 registado e testes verdes no commit (A).
- [ ] `ASPNETCORE_ENVIRONMENT=Production`; `PocketVault__ForwardedHeaders__*` **ausente** (IIS in-process entrega o IP real).

## 1. Backup antes de qualquer alteração

- [ ] Backup completo da base e cópia do key ring `private/keys` (cifrada, fora do host) — [template de evidência](backup-recovery-evidence-template.md) preenchido.
- [ ] **Restauro provado** numa base separada (não só o backup): migrações idempotentes depois do restauro e contagens de tabelas coerentes.
- [ ] Anotar a versão atual implantada (hash do pacote) e o conteúdo de `web_schema_migrations`.

## 2. Parar a versão antiga (gate de locks)

A versão antiga da quota (application lock) e a nova (lock de linha em `account_quota_locks`) **não se excluem**: nunca podem correr em simultâneo ([ADR-0066, adendas c e d](decisions/ADR-0066-persistencia-ef-core-e-linq.md)).

- [ ] Colocar `app_offline.htm` na raiz do site (IIS in-process para o processo e liberta ficheiros e locks).
- [ ] Confirmar que o processo `w3wp` do site terminou e que não há segunda instância (outro site, slot ou tarefa) a apontar para a mesma base.
- [ ] Só depois copiar o pacote novo e correr as migrações.

## 3. Migrações explícitas (nunca no arranque)

O arranque normal **não migra**. A migração é o comando `--migrate-schema` com a ligação `ConnectionStrings__PocketVaultAuthMigration`, que existe só durante a operação.

Ordem (ordem final do ensaio de integração em [email-integration-validation-2026-11-10.md](email-integration-validation-2026-11-10.md)): migrações EF/históricas já aplicadas; depois `20261102_account_email_tokens`, `20261102_transactional_email_outbox`, `20261103_desktop_account_auth`, `20261104_account_email_verification_contract`, `20261105_account_email_verification_proofs`, `20261105_authentication_revocation_epoch` (apaga `webauthn_challenges`, que são temporários), `20261102_document_content_lifecycle` e, por último, **`20261110_account_quota_locks`**. Faturação Stripe tem mecanismo próprio (`20261105_sqlserver_billing_lifecycle`). A migração de schema para migrations EF é outra faixa: confirmar com o proprietário qual o mecanismo vigente antes de executar.

- [ ] Executar a migração com a identidade de migração; guardar o resultado (sem strings de ligação).
- [ ] Remover `ConnectionStrings__PocketVaultAuthMigration` do painel.
- [ ] Verificar `web_schema_migrations` contra a lista esperada.
- [ ] **Preflight** (`tools/PocketVault.DatabasePreflight`, sem argumentos; variáveis `ConnectionStrings__PocketVaultAuth`, `POCKETVAULT_SQLSERVER_EXPECTED_DATA_SOURCE`, `…_SERVER_NAME`, `…_DATABASE`, `…_PRINCIPAL`): verde com a identidade de **runtime**, confirmando que a base e o principal são os esperados e sem privilégios excessivos.
- [ ] Contas existentes: decidir o backfill de provas de email **antes** de abrir ([runbook, secção 5](email-rollout-runbook-2026-11-11.md#5-backfill-das-provas-de-email)).

## 4. Arranque e verificação pós-deploy

- [ ] Remover `app_offline.htm`.
- [ ] `/health/live` → 204; `/health/ready` → 200 (só depois do lease de schema SQL e da prova do key ring); sem corpo com configuração.
- [ ] Páginas públicas `/`, `/en/`, `/entrar`, `/criar-conta` servidas com CSP e cabeçalhos de segurança (HSTS, `X-Content-Type-Options`, `Cache-Control: no-store` nas rotas de conta).
- [ ] Registo com código Owner de uso único e conta sintética de ensaio; sessão, TOTP, saída.
- [ ] Limites: 21 pedidos seguidos a `/api/auth/login/password` da mesma origem dão 429 com `Retry-After`; um segundo cliente com IP diferente continua a ser servido (confirma que o IP real chega ao `RemoteIpAddress`).
- [ ] Email: seguir o [runbook](email-rollout-runbook-2026-11-11.md) (entrega desligada até ao teste de entrega).
- [ ] Reiniciar/reciclar o pool e confirmar que um cookie de sessão anterior continua válido (key ring persistente).
- [ ] Monitorização: logs sem dados sensíveis, alerta de readiness e das métricas `email.outbox.*`.
- [ ] Escrita Production do cofre (`Vault:WritesEnabled`) **só** depois dos gates de backup/restauro; até lá a API responde 503 às escritas.

## 5. Rollback

Decidir **antes** de começar; critérios: readiness não verde em 5 min, falha de migração, erro 5xx sustentado, ou limite/edge a bloquear utilizadores legítimos.

1. `app_offline.htm` (parar tudo, de novo sem segunda instância).
2. Se **nenhuma** migração foi aplicada: repor o pacote anterior e remover `app_offline.htm`.
3. Se alguma migração foi aplicada: **não** apagar tabelas à mão. As migrações são aditivas; a versão anterior pode não conhecer o contrato novo (readiness falha). Restaurar o backup do passo 1 numa base nova, apontar a ligação para ela e repor o pacote anterior; correr o migrator da versão em uso depois do restauro.
4. Key ring: nunca substituir por vazio nem apagar; se for preciso restaurar, parar o site e repor o conjunto completo de XML de uma cópia conhecida.
5. Registar a causa, a hora e a evidência; só repetir com correção e novo ensaio.

## 6. O que fica por verificar neste ambiente

Nenhum destes passos foi ensaiado no MonsterASP: privilégios SQL reais, `READ_COMMITTED_SNAPSHOT`, deadlocks sob carga, comportamento de `app_offline.htm`, ACL do key ring e SMTP/DNS reais. O item 6 do checklist de produção (validação em SQL Server real) continua aberto.
