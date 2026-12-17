# Testes de carga do cofre Web

Objetivo: ver como o cofre Web se comporta com cerca de 100 utilizadores em simultâneo, incluindo o fluxo autenticado (leitura e sincronização, escritas pequenas e uploads de documentos). **Só contra um host local e descartável, com dados sintéticos; nunca contra produção, nunca contra bases reais, nunca em `Development` (carrega user-secrets).** Resultados e análise: `docs/performance/load-test-2026-11-12.md`.

## O que existe

| Peça | O que faz |
|---|---|
| `tools/PocketVault.LoadTestHost` | Arranca o `PocketVault.Web` em Kestrel **só em 127.0.0.1**, ambiente `Testing`, contra uma base criada dentro de uma LocalDB privada e descartável (a mesma fixture dos testes de integração, ligada por ficheiro). Recusa arrancar se o alvo SQL não for uma LocalDB `PocketVaultEmailProof_*` preparada por `scripts/testing/Prepare-DisposableLocalDb.ps1`, ou se o ambiente for `Development`/`Production`. Regista, só neste processo, `POST /__loadtest/seed`, `GET /__loadtest/verify` e `POST /__loadtest/shutdown` (respondem 403 a quem não vier de loopback). Fora do `.slnx`. |
| `scripts/loadtest/Run-LoadTest.ps1` | Orquestra tudo: compila o host, prepara a LocalDB, arranca o host, semeia, corre o verificador de fumo e/ou o k6, recolhe os resumos em `%TEMP%\PocketVaultLoadTest\results-<data>`, verifica quotas e leases, pára o host e apaga **só** a LocalDB e as pastas que criou. |
| `scripts/loadtest/smoke-check.mjs` | Verificador de fumo **sem k6** (Node): semeia, lê, escreve e faz upload de documentos com 1 e depois N clientes concorrentes, e verifica no fim quotas, reservas, leases e erros do servidor. |
| `scripts/loadtest/web-authenticated-load.js` | k6: 100 VUs (um por conta) a subir em 30 s e a manter 2 min 30 s; mistura 60% leitura/sincronização (réplica, alterações, lista, registo), 25% escritas pequenas (criar, atualizar, apagar) e 15% uploads (begin, blocos, commit, registo do documento, leitura e remoção). |
| `scripts/loadtest/replica-stress.mjs` | Sonda de memória da leitura da réplica: cofres grandes (registos de 512 KiB) lidos por 1 e N leitores; `Run-LoadTest.ps1 -Mode replica -ReplicaMB 100 -ReplicaReaders 3` mede o pico de memória do host (útil com `-Profile monsterasp-premium`). Fora de `-Mode all`. |
| `scripts/loadtest/web-public-load.js` | k6: páginas públicas, estáticos e API anónima, sem escrita. |

## Como correr

Pré-requisitos: .NET SDK 10, Node.js (verificador de fumo), SQL Server LocalDB, Docker Desktop com o motor ativo (o k6 corre por Docker; a imagem `grafana/k6` é descarregada na primeira vez) ou um binário local do k6 (`-K6Path`). **Não correr em simultâneo com a suite de testes.**

```powershell
# só o verificador de fumo (sem k6, ~2 min)
.\scripts\loadtest\Run-LoadTest.ps1 -Mode smoke

# k6 autenticado a 100 VUs por Docker (a semente cria 100 contas, 50 registos por cofre)
.\scripts\loadtest\Run-LoadTest.ps1 -Mode auth -SeedRecords 50

# tudo (fumo + autenticado + público)
.\scripts\loadtest\Run-LoadTest.ps1 -Mode all -SeedRecords 50

# perfil de recursos do plano Premium do MonsterASP.NET (hipótese, ver abaixo), 1 núcleo ou 2 para sensibilidade
.\scripts\loadtest\Run-LoadTest.ps1 -Mode all -Profile monsterasp-premium -Cores 1 -SeedRecords 50
.\scripts\loadtest\Run-LoadTest.ps1 -Mode auth -Profile monsterasp-premium -Cores 2 -SeedRecords 50

# com um k6 instalado localmente em vez de Docker
.\scripts\loadtest\Run-LoadTest.ps1 -Mode auth -K6Path C:\Tools\k6\k6.exe
```

Parâmetros úteis: `-Vus`, `-Ramp`, `-Duration`, `-Port` (0 = porta livre), `-SmokeClients`, `-SeedRecords`, `-Label`, `-K6HttpDebug headers`, `-NoBuild`. Por Docker o k6 chega ao host por `host.docker.internal`; os scripts k6 aceitam esse nome além de `127.0.0.1`/`localhost` e continuam a recusar qualquer outro host.

Sem o orquestrador, o k6 pode correr à mão contra um host já arrancado: `k6 run -e BASE_URL=http://127.0.0.1:<porta> -e SEED_FILE=<seed.json> scripts/loadtest/web-authenticated-load.js` (opções: `VUS`, `RAMP`, `DURATION`, `THINK_MIN`/`THINK_MAX`, `READ_WEIGHT`/`WRITE_WEIGHT`, `BIG_PCT`/`MEDIUM_PCT`).

## Perfil `monsterasp-premium`

Põe o processo do host Web num Windows Job Object com limite de memória comprometida de 512 MB (valor publicado em monsterasp.net/pricing, lido a 2026-11-12: 512 MB de RAM dedicados por website) e `DOTNET_PROCESSOR_COUNT` + afinidade limitados a `-Cores` núcleos lógicos. **O CPU do plano não é publicado**: 1 núcleo é uma suposição de trabalho, e o doc de resultados diz o mesmo. A base SQL (LocalDB) corre fora do limite. Um estouro do limite faz falhar alocações ou matar o processo; o script regista se o host morreu e se o log tem `OutOfMemory`. Diferenças face ao IIS in-process: ver o doc de resultados.

## O que se espera ver

- Nenhum 5xx (`server_errors` a 0), `http_req_failed` abaixo de 1% e `unexpected_status` abaixo de 1% (2xx e 429 são esperados).
- `p95` abaixo de 800 ms nas leituras e 1500 ms nas escritas e uploads.
- Respostas 429 são esperadas: as rotas de cofre têm 30 pedidos por minuto por conta e origem (constante de segurança) e as de autenticação 20 por minuto por origem. O ritmo por omissão do k6 (5 a 10 s entre ações por VU) fica abaixo disso; `THINK_MIN=0.5 THINK_MAX=1` mede o travão.
- No fim, `leasesActive`, `reservationsStuck` e `contentsUploading` a 0 e `serverErrorLogs` vazio.
- Grafos de deadlock: o runner liga na LocalDB descartável uma sessão Extended Events (`pv_deadlock`, `xml_deadlock_report`, ring buffer) e grava `deadlock-graphs.xml` (XML bruto, dados sintéticos) e `deadlock-summary.json` (objeto, índice, modos de lock, vítima, isolamento e primeira linha do SQL parametrizado) em `results-*`; `host-resources.json` traz `xeDeadlockGraphs`. O número de linhas `deadlock victim=` do error log não é o número de eventos; contar grafos. Meta: 0 grafos no smoke com `-SmokeClients 40` (as vítimas repetidas pelo `RetryOnDeadlockAsync` não aparecem ao utilizador, mas são deadlocks reais).

## Limites do teste

- Um só gerador de carga, na mesma máquina que o servidor e a LocalDB (partilham CPU e disco), sem rede real nem distribuição de IPs: os limites por origem tratam o gerador como um só cliente.
- O fluxo autenticado usa sessões semeadas diretamente na base. A cerimónia de entrada (password, TOTP, email) **não** é medida: o limite de 20 pedidos por minuto por origem só mediria o travão.
- Os envelopes e blocos são bytes aleatórios opacos; o servidor nunca decifra, por isso a criptografia do cliente não é exercida.
- O tamanho da base muda os planos SQL: os resultados dependem de `-SeedRecords`.
- Os números servem para comparar versões entre si na mesma máquina, **não** como capacidade de produção.

## Teste de regressão do harness de smoke

`node --test scripts/loadtest/tests/smoke-check.test.mjs` verifica que uma falha HTTP em `doc.begin` interrompe esse upload e não gera pedidos inválidos de chunk, commit ou criação do registo. O servidor do teste é loopback sintético; para executar o smoke real use `Run-LoadTest.ps1` e preserve as falhas do produto.
