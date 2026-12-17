# Testing strategy

Use synthetic secrets generated for each test. Assertions and diagnostics must never print plaintext or key material.

## Unit tests

- Envelope round-trip, known vectors, malformed lengths, unknown versions, tampered ciphertext/AAD/tag, and distinct nonce invariant.
- KDF parameter bounds, wrong password, migration decision, rewrap after password change, and buffer-zeroing paths.
- Password generator character policies, required sets, rejection sampling, edge lengths, and no modulo-bias implementation.
- Session state machine, repeated lock, cancellation, timeout policy, and clipboard sequence ownership.
- Backup rotation and rejection of paths that traverse or fall outside `%LOCALAPPDATA%\PocketVault`.
- Manual fuzzing of envelope parsers, `.pvdoc` headers, and change-log responses through
  `tools/PocketVault.FuzzHarness`; it uses in-memory synthetic bytes/HTTP and fails on an unexpected exception.

### Perfil de dados isolado e limpeza de pastas temporárias (2026-11-18)

Os projetos `PocketVault.UnitTests` e `PocketVault.IntegrationTests` compilam `tests/Shared/` e têm um `[ModuleInitializer]` (`TestProfileIsolation`) que, quando `POCKETVAULT_TEST_PROFILE_ROOT` não vem definido, o aponta para `%TEMP%\PocketVault-TestProfiles\<guid>` **antes** de qualquer acesso a `AppDataVaultPaths` (o `Root` é `static readonly`). Assim nenhum teste escreve em `%LOCALAPPDATA%\PocketVault` (antes, `tmp\…` e `JsonDesktopServerEndpointStore()` por omissão iam parar ao perfil real). A pasta do perfil de teste é apagada no fim do processo; se o ambiente já trouxer o override (scripts em `scripts/testing`), é respeitado e não é limpo. `TestDirectory.Delete`/`DeleteAsync` apagam pastas temporárias com 5 tentativas (50, 100, 200 e 400 ms) e limpam o pool do SQLite, porque no Windows o antivírus e as ligações recém-fechadas deixam ficheiros bloqueados por instantes; é o que se usa nos `Dispose`/`DisposeAsync` em vez de `Directory.Delete(…, recursive: true)`. O `PocketVault.ClipboardGuard.Tests` corre também em `ci.yml` (loopback e limpador de histórico simulado).

## Integration tests


O projeto de integração Web usa `Testing` para cenários sem persistência e SQL Server para cenários persistidos. Há dois alvos descartáveis: em Windows, os testes podem usar `POCKETVAULT_TEST_SQLSERVER_MODE=launch-localdb`, que verifica `(localdb)\MSSQLLocalDB`, cria uma base sintética aleatória com compatibility level 170 e remove apenas essa base; o runner `scripts/testing/Invoke-PocketVaultTestSuite.ps1` inicia SQL Server Developer num container Docker com digest fixo e passa uma connection string, porta e RunId explícitos só aos processos de teste. Nesse modo, os testes .NET executam no host Windows e ligam-se ao SQL Server em Docker; não são uma execução de todos os binários dentro de containers. O fixture recusa alvos herdados e connection strings de produção. Para Docker, usar o runner oficial e o `Stop-PocketVaultTestEnvironment.ps1` com o mesmo RunId; não montar volumes preexistentes. A bridge Compose limita a publicação da porta ao loopback, mas permite egress e não constitui isolamento total de rede. O workflow Release fornece o modo LocalDB na imagem Windows; nenhum destes modos valida MonsterASP.NET. `PocketVault.DatabasePreflight` continua separado e não é provider do runtime Web. O workflow Security executa `npm test` do WebCryptoProof, testes da extensão e o respetivo build com origem/ID sintéticos; não depende de base de dados nem de credenciais.

`PocketVault.WebBackup.Tests.Recovery.SqlRestoreCycleTests` é uma exceção: fixa `(localdb)\MSSQLLocalDB` e exige `age`; não aceita o SQL Docker. Não executar esse teste contra uma LocalDB partilhada para contornar um skip. Sem uma fixture isolada compatível, registar o teste como não validado.

- Create/unlock/reopen vault; wrong password; CRUD and in-memory search.
- SQLite transaction interruption, malformed database, `integrity_check`, journal recovery, and simulated I/O failures.
- Backup creation, authenticated restore, corrupt/incomplete/old backup, and pre-migration recovery.
- KDF/schema/crypto migrations, unknown future versions, downgrade attempts, and bounded hostile headers.
- Windows clipboard timeout/replacement, session lock and minimize behavior. Portable-volume removal is not a current product scenario under ADR-0037 and is not claimed as tested.
- Release on a clean Windows VM without .NET, with no writes outside `%LOCALAPPDATA%\PocketVault`.

Os testes `WindowsClipboardBackendTests` substituem e limpam o clipboard real da sessão e não restauram o conteúdo anterior. Saltam por omissão. Só executam se o processo definir `POCKETVAULT_TEST_ALLOW_REAL_CLIPBOARD=1` e a sonda com o mesmo HWND tiver sucesso; usa essa opção apenas numa sessão descartável sem conteúdo pessoal. Os testes com API fake (`WindowsClipboardMemoryWipeTests`) são a cobertura normal da lógica do adaptador e não usam o clipboard do sistema.

## Validação do cliente Web

`npm test` em `experiments/PocketVault.WebCryptoProof` executa os 41 scripts Node dos módulos de browser,
interoperabilidade criptográfica, limpeza de sessão, transporte e estado da interface. `npm run build` em
`src/PocketVault.Web` valida o bundle Vite de Produção. Estes checks executam lógica de módulos sob Node e compilam os
assets do browser; não exercitam um browser real, renderização DOM, política de armazenamento do browser ou uma rede
adversa. Não os descrever como cobertura E2E de browser.

## Checks that need two real processes

Some behaviour is not the code's to prove. Whether the Windows window manager grants or
refuses the foreground depends on which process holds it, so it cannot be asserted from
inside one test host. `scripts/check-single-instance.ps1` runs the application twice and
asserts both halves of the contract: that the hidden window returns, **and** that it comes
to the front. Asserting only the first would pass with the defect it was written to catch,
because the broken version did restore the window — behind everything else. It hides the
window through the real path, `WM_CLOSE` and therefore `Window.Closing`, rather than
simulating it, and runs against the `bin` publish, whose vault path is its own and so cannot
collide with a connected pen.

Run it after a change to startup, the tray, or window lifetime. It is not part of
`dotnet test` and will not run in CI.

Security-sensitive components require deterministic failure-injection tests plus a manual review against `security-invariants.md` before phase completion.

## Stripe Checkout e webhooks

Os testes de billing usam valores `sk_test_`/`whsec_` sintéticos, fakes de gateway e payloads assinados apenas em memória; não chamam a API Stripe. Os casos focados em `StripeBillingOptionsTests`, `StripeWebhookSignatureTests`, `StripeWebhookHttpTests`, `CheckoutHttpTests` e `SqlServerBillingStoreTests` podem exigir `POCKETVAULT_TEST_SQLSERVER_MODE=launch-localdb` e usam a fixture SQL Server descartável. Cobrem configuração incompleta, isolamento test/live, `PublicOrigin` textual server-only (sem path/trailing slash, backslash, percent-encoding, query/fragment, userinfo ou wildcard), portas omitidas ou canónicas explícitas (decimal 1–65535, sem zeros iniciais e diferente de 443), IPv6 bracketed e correspondência exata dos redirects, assinatura/limites, antifalsificação, retry idempotente e rollback da inbox/projeção. Casos RED reproduzem formas de dot-segment que `System.Uri` normaliza para `/` e portas normalizadas pela biblioteca. Não cobrem formatos de payload emitidos por Stripe em todas as versões, configuração do alojamento, tráfego adverso real ou reconciliação administrativa; a aplicação ainda não tem endpoint autenticado de replay/consulta.

## Respostas do transporte de sync

O cliente Desktop usa `ResponseHeadersRead` e aplica limites agregados antes de analisar JSON ou aceitar bytes de documento. Alterações e páginas de snapshot têm no máximo 16 elementos e 32 MiB por resposta JSON; metadata de documentos e chunks têm limites próprios derivados do envelope e da política de chunks. A leitura é limitada mesmo quando o servidor omite `Content-Length`. O change reader exige versões contíguas e recusa páginas vazias que aleguem um cursor posterior. Estes limites protegem o consumo de memória; não alteram o formato cifrado. Testes sintéticos cobrem `Content-Length` excessivo, respostas chunked sem comprimento declarado, página excessiva, lacunas e cursor contraditório.

O fuzz harness de parsers foi executado por 60 segundos com bytes/campos sintéticos; não deve ser apresentado como fuzz exaustivo. O `PerformanceHarness` executa fora da solução e cria vaults sintéticos: `--target local` usa uma pasta GUID sob `%TEMP%`; `--target removable` usa a pasta do executável para medir o volume removível. As métricas são diagnósticas, sem limiares de aceitação definidos; não provam memória zero nem desempenho em hardware diferente.

Build and test sequentially with `-m:1`. The rule came from silent failures of parallel project evaluation on an exFAT volume; it is kept so one command works on every machine.

CSV import is covered at three levels, with synthetic exports generated inside each test
and never committed as fixtures: reader tests for quoting, embedded newlines, byte order
marks, hostile field and record bounds and buffer disposal; mapping tests for header
detection, per-row coercion, name synthesis, the TOTP note and field-bound rejections that
name the field and the limit but never the value; and integration tests that import into a
real vault, prove duplicates are skipped within and across files, prove a cancelled import
keeps every committed batch, and assert the source file is left byte-identical with
nothing written beside it.

UI: real-theme renders, modal/lock cleanup, favorite state and Dispatcher heartbeat during slow synchronous storage.
