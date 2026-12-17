# Baseline de performance — 2026-09-06

Esta é uma auditoria sem alterações ao formato do cofre, criptografia, parâmetros
Argon2id, journaling, `synchronous=FULL` ou comportamento de backups. Todos os
valores de criptografia foram obtidos com bytes sintéticos.

## Ambiente e método

- Windows 11 Pro 10.0.26200, 64-bit, 16 processadores lógicos.
- Publish avaliado: `PocketVault-Alpha-0.2-PersonalUse-20260906`.
- Volume: `D:`, `DriveType.Removable`, exFAT, 58.6 GB; não é uma medição SSD.
- Startup é o tempo de `Start-Process` até `MainWindowHandle != 0`; é um proxy
  observável de janela criada, não uma medição de first-frame/interactive paint.
- Medições de 500 e 5.000 entradas, GC managed heap, scroll nativo e DPI físico
  exigem um harness isolado e profiler; não são inventadas nesta baseline.

## Medições obtidas

| Cenário | Resultado |
|---|---:|
| Startup USB/removível, primeira execução observada | 8.527 ms |
| Startup USB/removível, segunda execução observada | 3.628 ms |
| Working set locked, primeira execução | 186.2 MB |
| Working set locked, segunda execução | 175.4 MB |
| Memória privada locked, primeira/segunda | 136.9 / 129.6 MB |
| Argon2id recomendado, amostras | 930.1 / 695.6 / 684.8 ms |
| Argon2id recomendado, mediana | 695.6 ms |
| Argon2id recomendado | 256 MiB, 3 iterações, paralelismo 4 |
| Publish PocketVault | 483 ficheiros, 182.1 MB |

## Observações verificadas

- O startup cria o tema WPF UI, todos os serviços, ShellViewModel e todos os
  ViewModels antes de `MainWindow.Show()`. `MainWindow.xaml` também declara todas
  as views de conteúdo, mesmo as que começam invisíveis.
- Não há abertura SQLite do cofre no arranque locked; a leitura de configuração
  portátil é assíncrona. `IsVaultMissing()` faz `File.GetAttributes` síncrono.
- A derivação Argon2id é síncrona (`GetBytes`) e é chamada depois de awaits que
  retomam no contexto WPF. Pode bloquear o dispatcher por aproximadamente a
  duração da derivação medida. Não há alteração de parâmetros proposta.
- A lista principal usa `ListBox` com o painel padrão, pelo que pode beneficiar
  da virtualização WPF padrão. Favoritos usa `ScrollViewer + ItemsControl +
  ResponsiveCardPanel`; não é virtualizado e mede/organiza todos os cartões em
  cada layout/resize.
- Cada reload de Passwords lê e desencripta todas as entradas e recria listas e
  categorias. Pesquisa com `UpdateSourceTrigger=PropertyChanged` repete esse
  percurso por tecla. Favoritos faz uma segunda projeção completa ao navegar.
- O repositório abre uma conexão SQLite privada sem pooling por operação e volta
  a executar três PRAGMAs. `entry_id` é chave primária: leitura individual,
  update e delete usam essa chave. `ReadEntriesAsync` é intencionalmente full
  scan porque favoritos, pastas e pesquisa não têm índices plaintext.
- Não foram detetados índices plaintext ou N+1 SQL no caminho bulk. Indexar
  favorito/pasta/pesquisa em plaintext é rejeitado: violaria o desenho de dados.

## Publish

Os maiores componentes são runtime .NET/WPF: `System.Private.CoreLib` 15.29 MB,
`PresentationFramework` 15.08 MB, `System.Windows.Forms` 13.08 MB,
`PresentationCore` 7.94 MB e `Wpf.Ui` 6.26 MB. Existem 13 pastas de localização.
O SQLite nativo ocupa 1.89 MB; Argon2 managed ocupa 0.03 MB.

ReadyToRun pode reduzir alguma compilação JIT no cold start, mas aumenta tamanho,
precisa de benchmark no mesmo USB e não deve ser adotado sem evidência. Trimming e
single-file continuam rejeitados para esta Alpha: WPF UI, reflection, runtime
desktop, SQLite nativo, auditabilidade e comportamento de extração aumentam o
risco. Framework-dependent reduz tamanho mas viola o requisito de PC limpo.

## Otimizações rejeitadas

- Cache persistente de passwords ou `LoginEntry` desencriptados.
- Índices SQLite plaintext para nome, utilizador, favoritos ou pasta.
- Reduzir Argon2id, validação AEAD, `synchronous=FULL` ou rollback journal.
- Evitar limpeza no lock para reduzir GC/latência.

## Harness pendente para Alpha 0.3

Um projeto de benchmark sem referência ao runtime normal deve medir datasets
sintéticos 10/500/5000, heap managed após GC de diagnóstico, working set, CRUD,
backup/restore, SQLite query plans e reload/navegação. Deve correr em SSD local,
pasta USB simulada e pen física, produzindo apenas agregados temporais/tamanho e
nunca conteúdo de entrada, password ou cofre real.

## Alpha 0.3 — alterações aplicadas e decisões

| Alteração | Antes | Depois | Ganho / resultado | RAM | Risco | Decisão |
|---|---:|---:|---|---|---|---|
| Scheduling Argon2id | ~696 ms de CPU no caminho que retoma no dispatcher | Mesmo algoritmo/parâmetros; derivação agendada fora do dispatcher | Tempo criptográfico deliberadamente inalterado; loading pode continuar responsivo | pico Argon2id inalterado | Baixo: resultado tardio é zeroed/rejeitado após cancelamento | Aceite, pendente de medição WPF direta |
| Debounce de pesquisa | reload iniciado por tecla | 250 ms, cancelável, protegido por generation token | reduz pedidos lançados durante escrita contínua | sem cache adicional | Baixo | Aceite, pendente de benchmark 500/5000 |
| Projeção sensível de sessão | desencriptação global em cada reload/página | uma desencriptação por sessão, invalidada em write/lock/shutdown | teste: 2 leituras => 1 desencriptação; invalidar => nova leitura | nome/utilizador/pasta/favorito/host residentes; sem password/notas/tags e sem caminho ou query do URL | Médio controlado/documentado | Aceite, pendente de heap profiler |
| Lazy-load das Views | todas instanciadas ao criar janela | experimento revertido | não demonstrou ganho no USB: primeira amostra não criou janela em 12 s; segunda 7.134 ms | não aceite | risco de lifecycle/focus sem benefício | Rejeitado |
| ReadyToRun experimental | publish normal 182.2 MB, 486 ficheiros | R2R 183.6 MB, 486 ficheiros | sem melhoria USB observada; warm proxy 7.291 ms versus 7.134 ms normal | 193.9 MB versus 182.6 MB working set | aumento de tamanho/RAM | Rejeitado |

O publish experimental normal está em
`artifacts/PocketVault-Alpha-0.3-Performance-20260906`; o ReadyToRun rejeitado
está em `artifacts/PocketVault-Alpha-0.3-ReadyToRun-Experiment-20260906`.
Ambos são artefactos separados e não substituem a Alpha pessoal.

## Harness isolado e resultados adicionais — 2026-09-06

`tools/PocketVault.PerformanceHarness` não pertence a `PocketVault.slnx` nem ao
publish. Cria apenas cofres e credenciais sintéticos abaixo da sua própria pasta de
execução e elimina o diretório de cada run no `finally`. Nunca escreve valores de
entrada, passwords, chaves, caminhos de cofres ou blobs cifrados no output. A cópia
local do harness foi executada num caminho curto para respeitar a mesma regra de
persistência abaixo de `AppContext.BaseDirectory`; uma primeira cópia em caminho
temporário profundo excedeu a janela de nomes de ficheiro SQLite durante o restauro
de 500 itens. Isso é uma limitação do caminho artificial do harness, não uma
alteração ao produto ou uma falha ocultada pelo benchmark.

As seguintes amostras são uma execução por tamanho, no volume removível exFAT. Os
tempos variam com cache do SO, firmware USB e flush físico; não são medianas de uma
campanha controlada.

| Cenário (pen exFAT) | 10 | 500 | 5.000 | Observações |
|---|---:|---:|---:|---|
| Criar todas as passwords (`FULL`) | 472 ms | 24.844 ms | 260.956 ms | custo previsível de 1 escrita durável por password; não é alvo de redução de durabilidade |
| Unlock completo | 479 ms | 506 ms | 477 ms | mesmos parâmetros Argon2id; variação normal de CPU/cache |
| Projeção inicial | 15,7 ms | 27,6 ms | 129,4 ms | uma desencriptação global por sessão |
| Projeção quente | 0,1 ms | 0,1 ms | 0,1 ms | zero desencriptações globais adicionais |
| Após invalidação | 1,1 ms | 9,1 ms | 117,4 ms | uma nova desencriptação global, como esperado |
| Pesquisa sem resultados | 0,1 ms | 0,1 ms | 0,4 ms | filtro local sobre projeção sensível, sem password/notas/tags |
| Update / delete individual | 53 / 45 ms | 52 / 46 ms | 53 / 49 ms | I/O e `synchronous=FULL` dominam |
| Backup / restore | 159 / 106 ms | 224 / 189 ms | 5.842 / 805 ms | cópia/flush e variação do suporte removível dominam |
| Abrir SQLite / PRAGMAs / 1ª query | 0,163 / 0,179 / 0,100 ms | 0,186 / 0,203 / 0,133 ms | 0,151 / 0,154 / 0,230 ms | não há evidência para pooling ou remoção de PRAGMAs |
| Layout Favoritos / resize | 5,0 / 1,9 ms | 6,7 / 3,3 ms | 23,5 / 63,3 ms | `ResponsiveCardPanel`, cartões sintéticos, STA; não mede scroll nativo |

Comparação em SSD local, executada pelo mesmo harness a partir de uma pasta local
curta, confirma a origem de I/O sem alterar as garantias SQLite:

| Cenário (SSD local) | 10 | 500 | 5.000 |
|---|---:|---:|---:|
| Criar todas as passwords | 112 ms | 2.085 ms | 20.750 ms |
| Update / delete individual | 8,5 / 6,6 ms | 4,5 / 4,3 ms | 3,6 / 4,0 ms |
| Backup / restore | 34 / 19 ms | 8 / 15 ms | 24 / 72 ms |
| Projeção inicial / quente / invalidada | 22 / 0,1 / 1,9 ms | 17 / 0,0 / 9,8 ms | 91 / 0,0 / 155,5 ms |

O contador decorador do serviço verificou, em todos os tamanhos, `primeira: 1`,
`quente: 0`, `após invalidação: 1` leituras/desencriptações globais. A projeção
residente contém exclusivamente Id, revisão, nome, utilizador, pasta, favorito e
existência de website. Password, URL, notas e etiquetas não entram nela. O lock
limpa a referência de projeção antes de desfazer a sessão; as amostras de heap após
GC de diagnóstico são de 0--5 MB, mas não são apresentadas como prova de limpeza
física de strings geridas.

`VaultAsyncSchedulingTests` verifica que a derivação é agendada fora da thread que
chama o serviço, a chamada devolve controlo enquanto o KDF está bloqueado e um
cancelamento tardio impede persistência. Isto demonstra o scheduling e a rejeição
do resultado; uma medição de first-frame/dispatcher WPF com automação nativa continua
fora do ambiente disponível.

### Decisões finais desta recolha

| Área | Antes | Depois | Ganho real | RAM | Risco | Decisão |
|---|---|---|---|---|---|---|
| Argon2id fora do dispatcher | podia ocupar o contexto WPF por ~696 ms | worker dedicado, parâmetros/resultados idênticos | UI pode processar loading; KDF mantém o mesmo custo | pico Argon2id inalterado | baixo | aceite |
| Pesquisa/projeção de sessão | reload/desencriptação por pesquisa | debounce 250 ms + uma projeção por sessão | 0,1 ms quente e zero desencriptações extra até invalidação | metadados sensíveis limitados à sessão | médio controlado | aceite |
| Favoritos virtualizados | painel não virtualizado | painel atual medido | 23,5/63,3 ms layout/resize em 5.000; sem regressão demonstrada | cartões de teste apenas | complexidade e risco de UX | **NO CHANGE RECOMMENDED** |
| SQLite/pooling/PRAGMAs | hipótese de custo por ligação | medição direta <0,4 ms combinados | nenhum ganho relevante esperado | nenhum | poderia alterar durabilidade/isolamento | **NO CHANGE RECOMMENDED** |
| ReadyToRun | experimento separado | rejeitado previamente | sem ganho USB, mais tamanho/RAM | pior | baixo benefício | rejeitado neste ciclo |

**ALPHA 0.3 PERFORMANCE: PARTIAL.** Não há bottleneck grave conhecido que justifique
outra alteração de baixo risco: os custos altos são Argon2id deliberado e escrita
durável em USB. A classificação continua parcial porque ainda faltam campanhas
repetidas cold-ish/warm com mediana/mínimo/máximo, instrumentação fiável de
`process start -> MainWindow -> first frame -> dispatcher utilizável` e validação
manual de scroll/teclado/acessibilidade com 5.000 Favoritos. Por isso não foi criada
a publicação `PerformanceReady` e a Alpha 0.2 pessoal permanece inalterada.

## Final validation — startup na pen exFAT — 2026-09-06

Foram executadas cinco campanhas consecutivas do executável self-contained
`PocketVault.App.exe` em `artifacts/PocketVault-Alpha-0.3-Performance-20260906`,
na unidade `D:` (`exFAT`, `Removable`). Cada valor é o proxy observável
`Start-Process -> MainWindowHandle != 0`. Não havia uma instância anterior em
execução. Cada instância foi terminada de forma controlada pelo harness de medição
após obter a janela, pelo que esta campanha **não** valida o fluxo normal `Sair`.

| Execução | Tempo observado | Working Set ao obter a janela |
|---:|---:|---:|
| 1 (cold-ish, não é pós-boot) | 2.144,3 ms | 168,5 MB |
| 2 (warm) | 2.046,8 ms | 151,2 MB |
| 3 (warm) | 2.015,8 ms | 153,8 MB |
| 4 (warm) | 1.997,9 ms | 151,6 MB |
| 5 (warm) | 1.909,3 ms | 165,4 MB |
| **Mínimo / máximo** | **1.909,3 / 2.144,3 ms** | — |
| **Média / mediana** | **2.022,8 / 2.015,8 ms** | — |

O arranque proxy é consistente para o ambiente alvo. Não é possível inferir deste
valor a primeira frame, a ordem de foco ou a UI utilizável. Também não foi possível
validar automaticamente unlock/revelação/scroll/teclado/DPI: a política do ambiente
proíbe automatizar gestores de passwords. O teste de scheduling e cancelamento do
KDF continua a demonstrar que o trabalho Argon2id já não ocupa a thread chamadora,
mas não substitui a observação manual do spinner durante unlock.

**Decisão final: ALPHA 0.3 PERFORMANCE: PARTIAL.** Os únicos bloqueios são a
validação manual pendente de first frame, unlock visual, scroll de 500/5.000,
Favoritos, resize, teclado/foco, DPI e 10 ciclos lock/unlock, além de uma campanha
real pós-boot e após `Sair` normal. Não existe um bloqueio de performance conhecido
que justifique nova otimização. Não foi criada publicação `PerformanceReady`.

## Scope of the SQLite finding, and bulk writes

The measurements above are of interactive CRUD, where one write per user action makes a
connection per write irrelevant, and on that workload they found no evidence to justify
changing SQLite connection or PRAGMA behaviour. Bulk import is a different class of load.
Nothing about the connection or PRAGMA behaviour changed for it either — `journal_mode`
stays `DELETE` and `synchronous` stays `FULL` — but a bulk operation now amortises one
connection and one commit across a batch of two hundred entries instead of paying both per
row (ADR-0008).

The batch size of two hundred is an engineering estimate, not a measurement. Measure 50,
200 and 1000 against a real removable drive and record the numbers here before treating it
as tuned.
