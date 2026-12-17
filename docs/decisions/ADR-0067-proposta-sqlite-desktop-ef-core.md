# ADR-0067 — Proposta: acesso SQLite do Desktop em EF Core/LINQ

Data: 2026-11-10. **Estado: substituído pelo [ADR-0068](ADR-0068-decisoes-do-proprietario-g5-2026-11-11.md)** — o proprietário decidiu migrar por fases e aprovou a dependência `Microsoft.EntityFrameworkCore.Sqlite`. O texto abaixo mantém o contexto medido e o ruling provisório anterior (manter), agora ultrapassado.

## Contexto medido

- Código atual: `Microsoft.Data.Sqlite` 10.0.11 em `SqliteVaultRepository*` (8 ficheiros parciais), `SqliteBackupService`, `VaultRestoreService`/`VaultRestoreSession*`. Comandos por ficheiro (`CommandText`/`CreateCommand`): Sync 73, Recovery 27, Documents 18, Header 12, Entries 12, Notes 10, Security 8, base 6, restauro/validação 6, backup 4.
- Caracterização existente: Desktop Integration **412 passaram + 4 opt-in, 0 falhas** (migrações de sync e de kit de recuperação, guarda de schema, backup/restauro e cancelamento, documentos, privacidade de metadados, compatibilidade de licença) mais **3 testes multi-cliente** novos (quatro ligações independentes ao mesmo ficheiro: um vencedor por revisão; 12 criações concorrentes sem perdas; apagar × editar com resultado único). Unit 1508/1508.
- Dependência: `Microsoft.EntityFrameworkCore.Sqlite` 10.0.11 acrescenta ≈ **+5,4 MB** geridos (EF Core 2 829 112 B + Relational 2 194 784 B + Sqlite.Core 311 648 B + Abstractions 34 616 B); `e_sqlite3.dll` (1 978 880 B) não muda; instalador 0.5.3 = 57 627 834 B. **Por medir:** transitivas `Microsoft.Extensions.*`, publish self-contained, memória e tempo de arranque com modelo EF.

## Decisão proposta (se aceite)

1. Migrar **por ficheiro parcial e por ordem de risco**, com a caracterização existente como critério de equivalência: Header → Entries → Notes → Documents → Security → Recovery → Sync (o maior e o mais arriscado, com outbox e transações). Cada passo com testes que correm contra a versão antiga **e** a nova.
2. O contexto EF é por operação, sem tracking de campos desencriptados; cifra/derivação ficam fora do EF; `AppDataVaultPaths` e uso offline inalterados.
3. Mantêm-se fora do EF, por não terem equivalente LINQ, e como exceção justificada (como no ADR-0066, adenda de schema): `PRAGMA` de abertura/integridade, backup (`VACUUM INTO`/API de backup), schema guard e validação de restauro, e as migrações do formato local (que já exigem ADR + backup cifrado prévio + `docs/vault-format.md`).
4. Sem alteração de formato cifrado nem de schema na primeira fase; qualquer migração de schema segue as regras do projeto (ADR próprio, backup cifrado prévio verificado, compatibilidade, restauro).

## Gates antes de aceitar

- Medir tamanho do publish, memória e tempo de abertura do cofre com e sem EF, em máquina de referência, e aceitar o delta.
- Completar a caracterização em falta: bases antigas sintéticas com interrupção a meio e com bloqueio por outro processo; abertura offline medida.
- Rever com o proprietário o risco: o cofre local é a fonte de verdade do utilizador; uma regressão aqui pode causar perda de dados, ao contrário do Web.

## Alternativa que não exige decisão agora

Manter o SQLite em `Microsoft.Data.Sqlite` como exceção documentada (fronteira do formato local), concentrando o esforço nas partes do plano ainda por fazer. Custo: o objetivo «acesso a dados sem SQL manual» fica por cumprir no Desktop.

## Ruling de fecho (2026-11-10)

Para encerrar a fase de persistência sem arriscar o cofre local, aplica-se a alternativa conservadora: **manter o SQLite em `Microsoft.Data.Sqlite`**. Razões: (1) o formato local é a fonte de verdade do utilizador e uma regressão causa perda de dados, ao contrário do Web; (2) a caracterização atual (412 testes de integração Desktop + 3 multi-cliente) cobre o comportamento, mas falta a base antiga sintética com interrupção a meio, o bloqueio por outro processo e a medição de arranque, que são os gates acima; (3) o benefício (uniformidade de acesso a dados) não compensa o risco antes de existirem esses testes. **Custo se estiver errado:** o objetivo «acesso a dados sem SQL manual» fica por cumprir no Desktop; a proposta de migração por ficheiros parciais permanece válida e pode ser retomada quando o proprietário o decidir.
