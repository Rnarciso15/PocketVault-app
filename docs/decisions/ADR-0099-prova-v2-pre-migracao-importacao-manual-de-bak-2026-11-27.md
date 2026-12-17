# ADR-0099 — Prova v2 pré-migração: importação manual de `.bak` e baseline legado no `restore-check` (2026-11-27)

Estado: **implementado localmente** (sem push; nada executado contra o MonsterASP, produção ou dados reais; só LocalDB descartável e dados sintéticos).

## Contexto

O gate de migração Production ([ProductionMigrationBackupGate](../../src/PocketVault.Web.Infrastructure/Auth/ProductionMigrationBackupGate.cs)) exige a prova v2 (`<bundle>.pvb.age.restore-proof.json`), escrita só por `restore-check` depois de `acquire` + `package`. Lendo o código, dois factos impedem obtê-la para a base de produção `db74592`:

1. **Aquisição.** `acquire` só existe por SFTP com **chave privada** e host key fixada; descarrega recursivamente tudo o que estiver sob `remoteRoot` para `staging/acquired/` e o `package` empacota-o tal e qual. O `restore-check` exige **exatamente um** `database/*.bak` no manifesto. A conta de backups do MonsterASP (segundo o painel: só palavra-passe; 16 `.bak` diários com layout não observado) não cumpre nenhuma das duas condições, e o adaptador local (`LocalFixtureBackupSource`) só era usado em testes: não havia caminho suportado para um `.bak` descarregado do painel.
2. **Contrato de esquema.** `RecoveryValidator` exigia 35 tabelas e 9 passos legados, incluindo `feedback_submissions`, `feedback_admin_audit` e `20261023_feedback_support`. A produção tem 33 tabelas e 8 passos (sem estes). Provado (RED) com a fotografia congelada do esquema de produção: `restore-check` dava `SQL_SCHEMA_INCOMPATIBLE` e **nunca escreveria a prova**. O ensaio de 2026-11-25 contornou-o (não usou `restore-check`).

## Decisões

| # | Decisão | Consequência / ressalva |
|---|---|---|
| 1 | **Novo comando `import-bak`** (`--bak`, `--exported-utc`, opcionais `--sha256`, `--documents-dir`). Copia um `.bak` completo para `staging/acquired/database/pocketvault-web.bak` com SHA-256 (hash antes e durante a cópia; confronto opcional com o hash dado pelo operador) e fixa a hora declarada como data de origem. | A partir daqui `package`, cifra `age`, assinatura ECDSA, `restore-check`, prova v2 e gate são **exatamente** os do caminho SFTP: nada é enfraquecido nem contornado. Sem rede e sem escrita SQL. |
| 2 | **Hora de origem.** `--exported-utc` exige instante ISO 8601 com `Z` ou desvio explícito, não pode estar no futuro, e é confrontada com `RESTORE HEADERONLY` (tem de ser backup completo, um só conjunto; `BackupFinishDate` sem fuso, logo tolerância máxima real de ±14 h). | A hora é declaração do operador limitada pelo cabeçalho; o gate impõe depois as 24 h. Mitigação operacional: gerar o `.bak` imediatamente antes do `import-bak`. O erro residual (≤ 14 h só se o fuso do servidor for desconhecido) é aceite e documentado. |
| 3 | **Só LocalDB descartável** lê o cabeçalho (mesma regra do `restore-check`: `(localdb)\MSSQLLocalDB`, integrada, `master`). | Reaproveita a fronteira existente; exige a variável `POCKETVAULT_BACKUP_SQL_CONNECTION_STRING`. |
| 4 | **Nunca misturar aquisições.** `acquired/` tem de estar vazio, ou conter exatamente o mesmo `.bak` (mesmo SHA-256 e mesma hora; idempotente). Documentos: só `<vault 32 hex>/<conteúdo 32 hex>/NNNNNN.pvchunk`, validados antes de copiar seja o que for. | Evita bundles com dois `.bak`/lixo; produção tem 0 documentos, e se a base os tiver sem os blocos o `restore-check` falha (`DOCUMENT_CHUNK_MISSING`). |
| 5 | **Baseline legado no `RecoveryValidator`.** O contrato passa a ser: 33 tabelas e 8 passos legados **ou** esses mais `feedback_*` e `20261023_feedback_support`; presença de um sem o outro é recusada (`SQL_SCHEMA_INCOMPATIBLE`). Colunas, ownership e FK mantêm-se. | A produção pré-migração valida; o estado atual continua a validar; estados intermédios incoerentes continuam rejeitados. A prova liga-se ao histórico da base alvo pelo `databaseFingerprint`, por isso um backup de outra linhagem não serve. |
| 6 | **Erros do `import-bak` e de aquisição são mostrados com código** (`[HASH_MISMATCH]`, ...); mensagens constantes, sem caminhos nem hashes de terceiros. | `OPERATION_FAILED` continua a suprimir o resto. |

## Alternativas

- **SFTP com a conta de backups do MonsterASP:** exigiria suporte a palavra-passe no executor (menos seguro que chave, contra o desenho atual), um filtro/mapa de layout remoto (16 `.bak` diários, escolher 1 e renomear para `database/`) e a conta está desativada por omissão. Rejeitado por agora; reavaliar quando o layout for observado pelo proprietário.
- **Escrever a prova à mão ou relaxar o gate:** rejeitado (a prova tem de nascer do `restore-check`).
- **Aceitar qualquer esquema no `restore-check`:** rejeitado; só se acrescentou o baseline exato conhecido.

## Validação (2026-11-27, LocalDB sintética, Release, `-m:1`)

`PocketVault.WebBackup.Tests`: 85 passaram, 7 saltados (precisam de `age`, não instalado), 0 falhas; incluem 12 testes de `ManualBakImporter`/`SqlBakHeaderReader`, 3 de parser e 5 de baseline (RED provado antes da correção: `SQL_SCHEMA_INCOMPATIBLE` na fotografia congelada de produção). Fumo do CLI com um `.bak` sintético: hash errado e hora futura recusados, importação e repetição idempotente aceites. **Não validado:** cifra/assinatura/`restore-check` completos (sem `age`), `.bak` real do MonsterASP (SQL Server 2025 de build possivelmente superior ao LocalDB 17.0.4025.3), compressão/cifra nativa do `.bak` do painel.
