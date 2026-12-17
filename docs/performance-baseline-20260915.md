# Baseline de performance — PocketVault 0.5.0 (antes do redesign) — 2026-09-15

Medição do WPF atual, congelado, antes de qualquer alteração de UI. Nada foi otimizado,
nenhum ficheiro da aplicação foi alterado e nada foi publicado ou comitado. Todos os
números vêm de cofres **sintéticos** descartáveis; o cofre real, a pen de produção e `E:`
não foram tocados.

## 1. Baseline medida

Máquina: Windows 11 Pro 10.0.26200, 16 processadores lógicos, render tier 2, SSD `C:`,
cache do Windows quente (exceto onde indicado). Mediana e p95 por ordem (nearest rank).

| Métrica | Atual | Objetivo inicial (nova UI) |
|---|---|---|
| Publish | 485 ficheiros, 183,2 MiB (192 134 712 B), self-contained, sem ReadyToRun | ≤ 185 MiB, sem dependências novas pesadas |
| Cold start USB | **não medido nesta ronda** (precisa da pen de teste — §9). Referência 06/09: 2,0 s mediana (proxy janela, Alpha 0.3, exFAT) | medir; ≤ 3,0 s até UI interativa |
| Cold-ish start SSD (1.º processo após publish) | 3 019 ms até `MainWindowHandle`; 3 942 ms até conteúdo desenhado | não regredir |
| Warm start (processo separado, `Process.Start` → `MainWindowHandle`) | med 1 369 ms · p95 1 439 ms (n = 11) | ≤ 1 400 ms |
| Janela visível (`ContentRendered`, desde o início do processo) | med 1 689 ms · p95 1 770 ms (n = 20) | ≤ 1 700 ms |
| UI interativa (`PasswordBox` com foco e fila Input atendida) | med 1 689 ms · p95 1 770 ms | ≤ 1 700 ms |
| Argon2id isolado (256 MiB / 3 / 4) | med 502–523 ms · p95 698–779 ms (7 reps × 5 datasets) | **intencional — fora de objetivo** |
| Unlock total, Confirmar → lista desenhada, 286 entradas | med 1 256 ms · p95 1 478 ms (n = 9) | ≤ Argon2id + 500 ms (≈ 1 000 ms) |
| — dos quais otimizáveis (total − Argon2id) | ≈ 750 ms | ≤ 500 ms |
| Unlock total, 10 / 5 000 / 20 000 entradas | 1 236 / 1 290 / 1 916 ms (med) | 20 000: ≤ 1 500 ms |
| Bloqueio máximo da UI thread durante o unlock (286) | med 200 ms; 12 amostras > 50 ms, 7 > 100 ms | nenhuma > 100 ms |
| RAM bloqueado | working set 191 MB · privada 123 MB · managed 16 MB · 24 threads · 1 068 handles | WS ≤ 200 MB · privada ≤ 130 MB |
| RAM desbloqueado (286) | working set 493 MB · privada 432 MB · managed 276 MB · 33 threads · 1 115 handles | privada ≤ 450 MB, sem regressão |
| CPU em repouso | bloqueado 2,5–3,7 % de um core · desbloqueado 2,9–5,2 % · 7–9 frames/s desenhados sem interação | ≤ 0,5 % de um core · 0 frames/s |
| Pesquisa 286 (10 resultados / 0 / limpar) | 57 / 1 / 63 ms | ≤ 50 ms |
| Pesquisa 5 000 | 57 / 2 / 61 ms | ≤ 50 ms |
| Pesquisa 20 000 | 66 / 4 / 75 ms | ≤ 80 ms |
| Abrir detalhe (286 / 5 000 / 20 000) | 32 / 32 / 17 ms (med); UI thread ≤ 27 ms | ≤ 50 ms |
| Abrir editor novo | 8–22 ms | ≤ 50 ms |
| Navegar para Entradas (Acesso rápido), 286 / 20 000 | 102 / 174 ms, bloqueio UI 99 / 169 ms | ≤ 50 ms |
| Documentos, 100 / 1 000 ficheiros | 384 / 2 858 ms na 1.ª abertura; bloqueio UI 345 / 2 723 ms | ≤ 150 / ≤ 300 ms |
| Nota grande, 1 000 / 3 000 linhas | 1 446 / 3 562 ms a abrir; bloqueio UI 1 392 / 3 451 ms | ≤ 300 ms |

Tempos de pesquisa excluem os 250 ms de debounce intencionais.

### 1.1 Decomposição do arranque (e286, n = 20, medianas acumuladas)

| Marco | Acumulado | Etapa |
|---|---:|---:|
| Processo → `Main` | 64 ms | 64 |
| Dicionários WPF-UI + `VaultTheme` + `BrandIcons` | 322 ms | 258 |
| Tema e acento aplicados | 424 ms | 102 |
| Serviços construídos | 439 ms | 15 |
| `ShellViewModel` (inclui `IsVaultMissing`, `WindowsIntegration.Inspect`) | 454 ms | 15 |
| `MainWindow` construída (todas as páginas declaradas em XAML) | 765 ms | 311 |
| Prewarm de emergência + ícone de tabuleiro | 849 ms | 84 |
| `Show()` devolve (HWND, primeiro measure/arrange) | 1 383 ms | 534 |
| `ContentRendered` / foco na password | 1 689 ms | 305 |

Com `--no-motion` (sem animação de abertura): conteúdo desenhado em 1 633 ms (−55 ms),
CPU da abertura 1 188 ms em vez de 1 328 ms, memória privada bloqueada 114 MB em vez de 123 MB.
Há um intervalo de ~440 ms entre frames na abertura **com e sem animação** — é o primeiro
desenho, não a animação.

### 1.2 Decomposição do desbloqueio sem UI (motor, 7 reps)

| Dataset | Argon2id | `OpenAsync` | SQL `ReadEntries` | Ler + decifrar | Projeção fria | TOTP | Definições | Restauro | Caminho total | I/O do caminho |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| e10 | 523 | 514 | 0,6 | 1,0 | 0,9 | 1,0 | 1,3 | 0,5 | 521 | 34 ops / 68 KB |
| e286 | 502 | 504 | 3,0 | 6,2 | 4,5 | 1,0 | 1,1 | 0,5 | 533 | 73 ops / 224 KB |
| e500 | 511 | 506 | 4,8 | 10,2 | 8,0 | 1,1 | 1,1 | 0,5 | 533 | 102 ops / 340 KB |
| e5k | 509 | 512 | 53 | 92 | 70 | 0,9 | 1,2 | 0,5 | 619 | 1 949 ops / 7,5 MB |
| e20k | 513 | 518 | 222 | 321 | 324 | 0,9 | 1,1 | 0,6 | 826 | 17 058 ops / 66,6 MB |

Chamadas ao repositório por desbloqueio, em todos os tamanhos: `ReadHeaderAsync` ×3,
`ReadSecurityMetadataAsync` ×3, `ReadEntriesAsync` ×1 (+ `ReadDocumentsAsync` ×1 com documentos).
A projeção de sessão em cache custa 0 ms e não repete leituras.

**Tempo de segurança intencional vs otimizável (286 entradas):** Argon2id ≈ 505 ms é intencional.
O resto do motor custa ≈ 28 ms. Os restantes ≈ 720 ms até a lista estar desenhada acontecem na
apresentação (UI thread), não na criptografia nem no SQLite.

### 1.3 Páginas (primeira abertura / quente, ms; bloqueio máximo da UI thread)

| Página | ui286 | ui286big | e5k | e20k | Chamadas repo |
|---|---|---|---|---|---:|
| Favoritos | 123 / 87 (bloq. 125) | 99 / 80 | 109 / 92 | 121 / 108 | 0 |
| Pastas (Categorias) | 43 / 34 | 40 / 36 | 61 / 43 | 86 / 70 | 0 |
| Gerador | 5 / 3 | 5 / 2 | 4 / 3 | 4 / 2 | 0 |
| Backups | 11 / 3 | 13 / 2 | 10 / 3 | 11 / 2 | 0 |
| Segurança | 11 / 4 | 9 / 3 | 9 / 4 | 10 / 3 | 2 |
| Notas (lista, 21 notas) | 43 / 18 | 41 / 19 | 9 / 2 | 10 / 2 | 1 |
| Documentos | **384 / 338** (bloq. 345) | **2 858 / 2 478** (bloq. 2 723) | 19 / 2 | 13 / 2 | 1 |
| Entradas (Acesso rápido) | 103 / 102 | 77 / 85 | 108 / 101 | 176 / 174 | 0 |

Visuais na árvore: bloqueado 2 388; desbloqueado 3 325; depois de abrir Documentos com
100 ficheiros 5 741, com 1 000 ficheiros 26 441 (e ficam depois de sair da página).
Nota de 1 000 linhas: 900 blocos, 17 760 visuais; 3 000 linhas: 2 700 blocos, 62 460 visuais.
Scroll na lista de 20 000: 1 ms até ao meio, 12 cartões realizados — a virtualização de
`ResponsiveCardPanel` funciona.

### 1.4 `VaultMotion` — transição de desbloqueio (8 reps × 2 runs)

| Variante | CPU do processo | UI thread máx. |
|---|---:|---:|
| Com blur (produção) | 109–125 ms | 1,6–1,8 ms |
| Mesmo storyboard, blur desligado | 16 ms | 1,2–1,5 ms |
| Sem animação | 16–31 ms (ruído de 15,6 ms) | 1,2–1,3 ms |

O blur custa ≈ 100 ms de CPU por desbloqueio, fora da UI thread (thread de render).
Contagem de frames não é fiável neste ambiente (ver §2).

## 2. Metodologia

**Harness.** `C:\Users\<user>\PocketVault-Perf` (fora do repositório). Referencia
`PocketVault.Core`, `.Infrastructure` e `.App` do commit `0cfd77f` — o mesmo código da RC 0.5.0 —
compilado em Release, win-x64, self-contained, sem ReadyToRun, como a aplicação.

**Porque não se correu o `.exe` da RC.** Esta máquina tem `%LOCALAPPDATA%\PocketVault\integration.json`
a apontar para a instalação da pen. Arrancar o executável noutra pasta faz
`WindowsIntegrationPlanner.Decide` devolver `NeedsRepair` e `RepairIfNeededAsync` reescreveria o
atalho do Menu Iniciar do utilizador. O comando `host` replica `App.OnStartup` pela mesma ordem
(guarda de instância única, identidade do processo, tema, serviços, `ShellViewModel`, `MainWindow`,
prewarm de emergência, monitor de armazenamento, tabuleiro, `Show`, timer de auto-lock,
`RepairIfNeededAsync`). A **única** diferença funcional é a integração Windows apontada para pastas
descartáveis do harness; o repositório passa por um contador (`DispatchProxy`, custo de µs).

**Datasets sintéticos** (password constante sintética; nomes `account-NNNNN`, utilizadores
`@synthetic.invalid`, URL em ⅓, notas em ⅕, 11 pastas, 5 % favoritos):

| Dataset | Conteúdo | `vault.db` | Pasta `data` |
|---|---|---:|---:|
| e10 | 10 entradas | 32 KB | 32 KB |
| e286 | 286 entradas | 188 KB | 188 KB |
| e500 | 500 entradas | 304 KB | 304 KB |
| e5k | 5 000 entradas | 2,8 MB | 2,8 MB |
| e20k | 20 000 entradas | 11,2 MB | 11,2 MB |
| ui286 | 286 + nota de 1 000 linhas + 20 notas + 100 documentos | 684 KB | 1,2 MB |
| ui286big | 286 + nota de 3 000 linhas + 20 notas + 1 000 documentos | 4,4 MB | 9,7 MB |

**Matriz (`run-matrix.sh`, `run-diag.sh`, repetição de UI).**
- `breakdown`: 7 repetições por dataset (e10, e286, e500, e5k, e20k).
- `launch`: processos separados — e286 ×12, e286 sem animação ×6, e20k ×5.
- `host --unlock`: e10, e286, e5k, e20k ×5 (1.ª run com 20 s de CPU em repouso bloqueado e desbloqueado).
- `host --ui`: ui286 ×3, ui286big ×2, e5k ×2, e20k ×2.
- `host --motion`: e286 ×2, 8 repetições por variante.
- `sqldiag`: e286, e5k, e20k ×7, sobre uma cópia do cofre sintético, apagada no fim.
- `--idle-frames`: e286 ×2, 15 s bloqueado e 15 s desbloqueado.

**Instrumentos.**
- Tempo: `Stopwatch`.
- Latência da UI thread: uma thread de fundo faz `BeginInvoke` com prioridade Input a cada 10 ms; o atraso até ser atendido é o tempo em que a UI thread esteve ocupada.
- I/O: `GetProcessIoCounters` do processo inteiro, que conta chamadas de leitura (incluindo as servidas pela cache do Windows) e **não** conta DLLs carregadas por mapeamento de memória.
- Memória: `WorkingSet64`, `PrivateMemorySize64`, `GC.GetTotalMemory`, `GC.GetGCMemoryInfo`.
- CPU: `TotalProcessorTime`, resolução de 15,6 ms.
- Árvore visual: `VisualTreeHelper`.
- Frames: `CompositionTarget.Rendering`.

**Limitações assumidas.**
- Tudo em SSD com cache quente, exceto a primeira execução depois de cada publish. Não mede o arranque a frio numa pen.
- Contagem de frames não fiável: mesmo sem nenhuma animação registaram-se 7–8 frames em 720 ms, com intervalos de ~113 ms, provavelmente porque a janela do harness não estava em primeiro plano. Só se usa CPU e UI thread para conclusões sobre animação.
- A UI é conduzida pelos comandos dos ViewModels, não por input real (UI Automation não foi usada). O custo do tratamento de teclado e rato não está incluído.
- p95 com n < 20 é praticamente o máximo observado.
- A primeira passagem de UI falhou por um bug do harness (segmento de latências vazio sem chave `max`). O bug foi corrigido e a fase repetida por inteiro; nenhum número dessa passagem é usado.
- A tentativa de desligar os `ProgressRing` escondidos para explicar o CPU em repouso **aumentou** os frames (7 → 50 fps). A intervenção é confundida e não prova nada; o resultado não é usado como evidência.

Dados brutos: `C:\Users\<user>\PocketVault-Perf\results\{matrix,diag,ui,seed}.jsonl` e
`summary.txt`. Nenhum registo contém nomes, utilizadores, passwords, notas, chaves, VEK, TOTP ou
Recovery Key.

## 3. Gargalos comprovados

Critério: **P0** bloqueia o uso ou toca em segurança; **P1** bloqueia a UI ≥ 300 ms num cenário
plausível; **P2** perceptível (≈ 100–300 ms) ou só em volumes grandes; **P3** menor ou de fundo.
**Nenhum P0 encontrado.**

| # | P | Categoria | Gargalo | Evidência |
|---|---|---|---|---|
| G1 | P1 | Rendering WPF · UI thread | **Documentos não virtualizados**: `ListBox` com `WrapPanel`, reconstruído a cada navegação | 100 ficheiros: 384 ms, UI bloqueada 345 ms; 1 000: 2,9 s / 2,7 s, 26 441 visuais que ficam após sair |
| G2 | P1 | Rendering WPF · UI thread | **Editor de notas não virtualizado**: `ItemsControl` `BlockList` num `ScrollViewer`, um elemento por bloco | 1 000 linhas: 1,45 s, UI bloqueada 1,39 s, 17 760 visuais; 3 000 linhas: 3,6 s / 3,5 s |
| G3 | P1 | UI thread · arquitetura | **Desbloqueio ≈ 720 ms além do motor**, independente do tamanho do cofre (10 → 5 000) | Total 1 236–1 290 ms vs motor 521–619 ms; UI thread máx. 200 ms, 12–14 amostras > 50 ms. A composição dos 720 ms não foi decomposta (§4) |
| G4 | P2 | Rendering WPF · UI thread | **Entradas/Favoritos refazem a lista a cada navegação e pesquisa**, e cada cartão realizado custa ≈ 5 ms | Navegar: 90–175 ms com bloqueio igual; pesquisa 53–66 ms de 286 a 20 000 com ~10–12 cartões, contra 1–4 ms sem resultados. O filtro em si custa ≤ 1,5 ms a 20 000 |
| G5 | P2 | SQLite · USB I/O | **`ORDER BY entry_id` percorre o índice automático e visita a tabela linha a linha** | Plano `SCAN entries USING INDEX sqlite_autoindex_entries_1`. e5k: 1 922 leituras vs 673 sem ordem (2,9×); e20k: 17 031 leituras / 68 MB vs 2 677 / 10,7 MB (6,4×), 138 vs 50 ms em SSD. Nada depende desta ordem: a UI ordena por nome e os testes usam `.Order()` |
| G6 | P2 | CPU · UI thread | **Cofres grandes**: 20 000 entradas desbloqueiam em 1,9 s | +660 ms vs 286; ler + decifrar + projetar 324 ms; UI thread máx. 270 ms, 18 amostras > 50 ms; Pastas 70–86 ms |
| G7 | P3 | CPU · rendering | **A UI desenha em repouso** | 7–9 frames/s sem interação; 2,5–5,2 % de um core (0,16–0,33 % da máquina). Causa não identificada (§4) |
| G8 | P3 | Rendering (GPU/CPU) | **Blur do `VaultMotion`** | ≈ 100 ms de CPU a mais por desbloqueio (109–125 vs 16 ms), fora da UI thread |
| G9 | P3 | Arquitetura · rendering | **Arranque constrói tudo antes de mostrar** | Dicionários WPF-UI 258 ms, `MainWindow` com todas as páginas 311 ms, `Show` 534 ms, primeiro desenho 305 ms; 2 388 visuais bloqueado. Aceitável hoje (1,7 s), mas é o orçamento que a nova UI não pode exceder |
| G10 | P3 | SQLite · USB I/O | **7 ligações SQLite por desbloqueio**, cada uma com 3 PRAGMAs; header e metadados lidos 3× | ≈ 1 ms cada em SSD (1.ª leitura 33 ms); 73 leituras / 224 KB em 286. Custo em pen por medir |
| G11 | P3 | RAM | **Buffer Argon2id de 256 MiB fica na LOH depois do desbloqueio** (conhecido, 09/09) | Managed 276 MB, privada 432 MB desbloqueado vs 123 MB bloqueado. Fora do âmbito da UI; a nova UI não deve somar a isto |

### 3.1 Auditoria async / UI thread

Caminho `Process start → janela → unlock → Argon2id → vault → SQLite → SessionProjection → Entries`:

| Etapa | Thread | Observação | Custo medido |
|---|---|---|---|
| `IsVaultMissing` (`File.GetAttributes`) | UI, síncrono | I/O no arranque | dentro dos 15 ms do shell (SSD) |
| `WindowsIntegrationViewModel.Inspect` (3× `File.Exists`, estado, volume) | UI, síncrono | I/O no construtor | idem |
| `TemporaryOpenStore.Sweep` | UI, síncrono | I/O no arranque | dentro dos 15 ms dos serviços |
| `MainWindow` com todas as páginas | UI | carregamento prematuro das 9 páginas | 311 ms |
| `UnlockOrCreateAsync` → `ApplicationOperationCoordinator.ExecuteAsync` | UI | o coordenador invoca a operação na thread que chama, sem `Task.Run` | — |
| `VaultService.OpenAsync` → `ReadHeaderAsync` | **UI, síncrono** | Microsoft.Data.Sqlite é síncrono por baixo do `async`; sem `ConfigureAwait(false)` antes | 0,5 ms; 1.ª 33 ms |
| `DeriveMasterKeyAsync` (Argon2id) | thread pool (`Task.Run`) ✔ | não bloqueia a UI (bloqueio máx. 200 ms ≪ 505 ms) | 505 ms |
| `SessionTotpService.IsVerificationRequiredAsync` | **UI, síncrono** | header + metadados SQLite | 1 ms; p95 38 ms |
| `Security.ReloadFromVaultAsync` | UI → sessão | header + metadados outra vez | 1 ms |
| `Workspace.ReloadEntriesAsync` | projeção em `Task.Run` ✔; filtro, `OrderBy(CurrentCulture)` e `Entries.Add` ×N **na UI** | coleção sem binding em XAML (auditoria estática); ordenação repetida | parte de G3/G6 |
| `Favorites.ReloadSafeAsync` | UI | projeção em cache (0 ms), `Select` N, categorias, 2.ª ordenação, `Reset` | parte de G3/G4 |
| `RestoreHealth.RefreshAsync` | sessão (`Task.Run`) ✔ | — | 0,5 ms |
| `Documents.SweepTemporaryOpenings` | **UI, síncrono** | I/O de ficheiros no desbloqueio | não isolado |
| `Documents.StartOrphanSweep` | fundo, não esperado ✔ | — | — |

- Não há `.Result`, `.Wait()`, `GetAwaiter().GetResult()` nem `Thread.Sleep` em `PocketVault.App`, `.Infrastructure` ou `.Core`.
- `VaultSession.RunWithAccessAsync` põe cada operação de sessão em `Task.Run`. É um salto de thread por chamada, e é necessário enquanto o SQLite for síncrono.
- Não é trabalho a eliminar.

## 4. Suspeitas ainda não comprovadas

1. **Composição dos ≈ 720 ms do desbloqueio (G3).** Candidatos, por ordem de probabilidade:
   - primeiro layout da camada de conteúdo (2 388 → 3 325 visuais) e JIT dos templates de cartão;
   - arranque do storyboard de desbloqueio com `BitmapCache` e blur;
   - reconstrução de `Workspace.Entries` e dupla ordenação;
   - 23 notificações `PropertyChanged` em `NotifyState`;
   - continuações `await` à espera da fila do dispatcher.

   Precisa de ETW (`wpr`, provider WPF) para separar.
2. **SQLite síncrono na UI thread numa pen lenta.** Os mesmos 7 abrir-ligação + PRAGMAs, e a leitura do detalhe, podem custar dezenas de ms cada numa pen. Medido só em SSD.
3. **G5 numa pen.** 17 000 leituras aleatórias de 4 KB para 20 000 entradas podem valer segundos numa pen a frio. Não medido.
4. **Origem dos 7–9 frames/s em repouso (G7).** Candidatos:
   - os 15 `ProgressRing` indeterminados com `Visibility=Hidden` dentro de `BusyButtonContent` (2 no ecrã de bloqueio);
   - o cursor a piscar;
   - um estilo WPF-UI com animação contínua.

   O teste por intervenção foi inválido (§2).
5. **Blur numa camada colapsada.** No desbloqueio real `LockedLayer` passa a `Collapsed` pelo binding a `IsLocked`, e o blur/escala dessa camada provavelmente nunca se vê. Inferência estática, não verificada visualmente.
6. **Retenção de visuais.** Depois de visitar Documentos ou uma nota grande, os visuais ficam na árvore (26 441). O impacto em memória não foi medido.
7. **ReadyToRun no arranque a frio a partir da pen.** Continua sem evidência nem contra nem a favor.
8. **Ritmo real das animações** (frames perdidos). O instrumento não foi fiável aqui.

## 5. Quick wins (candidatos — nada implementado)

Cada um exige medição antes/depois com este harness e a suite de testes verde. Nenhum toca em
criptografia, formato do cofre, `synchronous=FULL`, `journal_mode=DELETE`, Emergency Lock ou zeroização.

| Candidato | Gargalo | Ganho esperado | Risco |
|---|---|---|---|
| Documentos com painel virtualizado (reutilizar `ResponsiveCardPanel`, que já é `VirtualizingPanel`) | G1 | 100 ficheiros 350 → < 50 ms; 1 000 ficheiros 2,7 s → < 100 ms | baixo–médio (seleção, teclado) |
| Não refazer `Items.Reset` ao navegar para Entradas/Favoritos quando projeção, filtro e âmbito não mudaram | G4 | −90 a −170 ms por navegação | baixo (há `generation` e invalidação de projeção) |
| Tirar `ORDER BY entry_id` de `ReadEntriesAsync` (a ordem não é usada) | G5 | 2,9× (5 000) a 6,4× (20 000) menos leituras; 138 → 50 ms a 20 000 | baixo; confirmar em pen |
| Não aplicar blur/escala à camada que já está colapsada | G8 | ≈ −100 ms CPU por desbloqueio | baixo (decorativo) |
| Encontrar e parar a animação que corre em repouso, depois de identificada por ETW | G7 | ≈ −2–5 % de um core, bateria | baixo, se for um ring escondido |

Ganho grande mas **não** quick win: virtualizar o editor de notas (G2). Com `TextBox` por bloco,
a reciclagem de contentores arrisca perder foco, cursor e seleção durante a edição. Pede desenho
próprio no redesign de Notas.

## 6. Otimizações que não recomendo

- Alterar parâmetros do Argon2id, derivar menos vezes, guardar a master key ou a VEK entre bloqueios, ou atrasar a revogação para dar tempo à animação.
- Mudar `synchronous=FULL` / `journal_mode=DELETE`, ativar pooling ou retirar PRAGMAs: < 1 ms por ligação em SSD, e a durabilidade na pen é o requisito.
- Índices em claro para pesquisa, favoritos ou pastas, ou qualquer cache persistente de entradas decifradas ou da projeção.
- `GC.Collect` / compactação da LOH para baixar a memória privada depois do desbloqueio: GC forçado só como diagnóstico.
- Trimming, single-file ou framework-dependent. ReadyToRun sem medição em pen.
- Retirar o debounce de 250 ms da pesquisa: mais trabalho por tecla, não menos.
- Trocar WPF-UI, acrescentar bibliotecas grandes, WebView/Electron/Flutter.
- Carregar dados em fundo antes do desbloqueio, ou pré-aquecer páginas com segredos: não há nada para ler sem chave, e não se deve criar estado sensível antecipado.

## 7. Performance budget proposto para a nova UI

Medido com este harness, na mesma máquina, dataset e286 salvo indicação. Uma página do redesign
que falhe o orçamento não entra.

| Área | Orçamento | Atual |
|---|---|---|
| Arranque até UI interativa (SSD quente) | ≤ 1 700 ms med | 1 689 |
| Construção da `MainWindow` | ≤ 350 ms | 311 |
| Visuais no ecrã bloqueado | ≤ 2 400 | 2 388 |
| Animação de abertura | ≤ +150 ms CPU, sem blur de ecrã inteiro | +140 ms |
| Desbloqueio 286 (Confirmar → lista) | ≤ Argon2id + 500 ms; nenhum bloqueio da UI > 100 ms | +750 ms; 7 bloqueios > 100 ms |
| Desbloqueio 20 000 | ≤ 1 500 ms | 1 916 |
| Navegação entre páginas (quente) | ≤ 50 ms, bloqueio ≤ 50 ms | Entradas 102 |
| Primeira abertura de página | ≤ 100 ms | Favoritos 123 |
| Pesquisa (sem debounce) | ≤ 50 ms p95 a 286; ≤ 80 ms a 20 000 | 57 / 66 |
| Custo por cartão/linha realizado | ≤ 2 ms | ≈ 5 ms |
| Visuais com Entradas visível | ≤ 3 500 | 3 325 |
| Detalhe / editor | ≤ 50 ms | 32 / 22 |
| Listas (Entradas, Pastas, Documentos) | sempre virtualizadas; 1 000 documentos ≤ 150 ms | 2 858 ms |
| Nota de 1 000 linhas | ≤ 300 ms, bloqueio ≤ 100 ms | 1 446 / 1 392 |
| Transições | 120–200 ms (brief do redesign); ≤ 30 ms CPU; `BlurEffect` só em elementos pequenos, nunca em camadas de ecrã inteiro | desbloqueio 520 ms, 110–125 ms CPU |
| CPU em repouso | ≤ 0,5 % de um core; 0 frames/s; nenhuma animação infinita escondida | 2,5–5,2 %; 7–9 fps |
| Memória bloqueado | WS ≤ 200 MB; privada ≤ 130 MB | 191 / 123 |
| Memória desbloqueado | privada ≤ 450 MB (+≤ 20 MB vs atual) | 432 |
| Publish | ≤ 185 MiB; fontes novas contam | 183,2 MiB |
| Efeitos | sem `DropShadowEffect` em itens de lista; bordas em vez de sombras (já decidido no design) | — |

## 8. Plano para comparar WPF atual vs redesign

1. **Congelar a referência.**
   - Este relatório, os `results/*.jsonl`, `run-matrix.sh`, `run-diag.sh`, `summarize.mjs` e a versão do `Program.cs` do harness.
   - Os datasets ficam como estão (os documentos usam semente fixa; as entradas mudam de GUID mas não de tamanho).
2. **Mesmo harness nas duas versões.** O harness só depende dos ViewModels e de três nomes de XAML: `FavoritesPage`, `ContentLayer` e `LockedLayer`. Se o redesign os mudar, acrescenta-se um mapeamento no harness sem mudar nenhuma métrica.
3. **Execução A/B intercalada.**
   - Duas pastas publicadas (`atual`, `redesign`), corridas alternadamente A, B, A, B, três rondas completas.
   - Mesma máquina, ligada à corrente, mesmo plano de energia, apps fechadas pelo utilizador antes de começar.
   - Reporta-se mediana, p95 e delta %.
   - Uma diferença só conta se for > 10 % **e** maior que o dobro da dispersão entre rondas.
4. **Porta por página.** Cada página migrada corre `--ui` e compara com a tabela do §7 antes de avançar para a seguinte. Unlock e arranque correm em todas as rondas.
5. **Animação separada.** Cada ronda corre também com `--no-motion`, para isolar o custo do movimento do custo do layout.
6. **Decomposição do desbloqueio.** Uma captura ETW (`wpr`, perfil geral + WPF) do desbloqueio na versão atual e no redesign, antes de discutir G3.
7. **Pen de teste.** `medir-arranque-usb.ps1` com as duas versões: arranque a frio (voltar a ligar a pen) ×3 cada, alternado, mais desbloqueio e286/e5k.
8. **DPI.** Uma ronda a 150 % de escala em 1366×768 (o caso crítico 910×480 do design), só com arranque, unlock e Entradas.

## 9. Pendente: arranque a frio a partir de USB

Não medido nesta ronda. A pen de produção e `E:` estão fora de limites. Precisa de uma pen de
teste; o script recusa `E:`, recusa o volume `NARCISO_WORK` e exige uma unidade removível:

```
powershell -File C:\Users\<user>\PocketVault-Perf\usb\medir-arranque-usb.ps1 -Drive <letra> -Preparar
# retirar a pen, esperar 5 s, voltar a ligar
powershell -File C:\Users\<user>\PocketVault-Perf\usb\medir-arranque-usb.ps1 -Drive <letra> -Medir
```

Mede um arranque a frio, cinco a quente e três desbloqueios com 286 e com 5 000 entradas, para
`results\usb.jsonl`. Copia só o harness e cofres sintéticos para `<pen>:\PocketVault-Perf-Teste`.
