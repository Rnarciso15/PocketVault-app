# Otimização pré-redesign — 2026-09-15

Fase de otimização da implementação WPF atual, antes de integrar a nova UI. Referência:
[performance-baseline-20260915.md](performance-baseline-20260915.md). Regras desta fase:

- Uma otimização lógica de cada vez: baseline → alteração → testes → benchmark → comparação.
- Um commit por otimização. Se piorar ou regredir, reverte-se.
- Só cofres sintéticos; o cofre real, a pen de produção e `E:` não são tocados.
- Os parâmetros do Argon2id (256 MiB / 3 / 4, algoritmo) não mudam.

Harness: `C:\Users\<user>\PocketVault-Perf` (fora do repositório). As medições antes/depois
correm **intercaladas** na mesma sessão, com um harness compilado contra o código sem a alteração
(`host-base`) e outro com a alteração (`host`).

---

## Resultado final — baseline aprovada vs código final

Mesma sessão, intercalado: o mesmo harness compilado contra o commit `efed990` (baseline aprovada,
num git worktree) e contra o código final do ramo. Verificado que os dois binários são código
diferente (só o «antes» contém `ORDER BY entry_id`, só o «depois» contém `ORDER BY rowid`).

**Regra de leitura**: *melhoria comprovada* (ou regressão) quando os intervalos [mín–máx] das duas
colunas não se sobrepõem **e** |Δ| ≥ 10 %; *sem diferença significativa* quando |Δ| < 5 %;
*inconclusivo* nos restantes casos. Com n = 2 o valor mostrado é o menor dos dois.

| Métrica | Antes | Depois | Δ | Leitura |
|---|---:|---:|---:|---|
| RAM bloqueado — privada | 139 MB [134–140] | 135 MB [133–142] | −4 MB (−3 %) | sem diferença significativa |
| RAM bloqueado — working set | 214 MB [205–214] | 205 MB [205–214] | −9 MB (−4 %) | sem diferença significativa |
| **RAM desbloqueado — privada** | 421 MB [419–421] | **155 MB** [153–158] | −266 MB (−63 %) | **melhoria comprovada** |
| **RAM desbloqueado — working set** | 497 MB [494–499] | **233 MB** [233–238] | −264 MB (−53 %) | **melhoria comprovada** |
| Unlock total, Confirmar → lista (286) | 1 083 ms [1 056–1 172] | 1 118 ms [1 107–1 202] | +34 ms (+3 %) | sem diferença significativa |
| Argon2id isolado | 466 ms [466–471] | 484 ms [484–487] | +18 ms (+4 %) | sem diferença significativa |
| UI pós-unlock, revelar → utilizável (286) | 211 ms [209–213] | 197 ms [193–197] | −15 ms (−7 %) | inconclusivo |
| **Entradas — voltar sem mudanças** | 66 ms [66–75] | **1,3 ms** [1,3–1,8] | −65 ms (−98 %) | **melhoria comprovada** |
| **Favoritos — voltar sem mudanças** | 65 ms [65–70] | **1,5 ms** [1,5–2,0] | −64 ms (−98 %) | **melhoria comprovada** |
| Entradas — navegar com troca de âmbito | 80 ms [80–84] | 69 ms [69–75] | −11 ms (−14 %) | melhoria comprovada |
| **Documentos 100 — 1.ª abertura** | 294 ms [294–314] | **57 ms** [57–63] | −236 ms (−80 %) | **melhoria comprovada** |
| **Documentos 1k — 1.ª abertura** | 2 668 ms [2 668–2 849] | **137 ms** [137–142] | −2 531 ms (−95 %) | **melhoria comprovada** |
| Notas 1k — abrir até idle | 1 102 ms [1 102–1 228] | 1 060 ms [1 060–1 196] | −42 ms (−4 %) | sem diferença significativa |
| Notas 3k — abrir até idle | 3 352 ms [3 352–3 411] | 3 342 ms [3 342–3 381] | −10 ms (0 %) | sem diferença significativa |
| **SQLite 20k — leitura completa** | 194 ms [194–198] | **125 ms** [125–128] | −68 ms (−35 %) | **melhoria comprovada** |
| **SQLite 20k — leituras de disco por leitura** | 17 031 | **2 677** | −14 354 (−84 %) | **melhoria comprovada** |
| CPU em repouso, bloqueado (% de um core) | 2,4 [2,0–3,6] | 1,6 [1,3–3,2] | −0,9 (−36 %) | inconclusivo |
| CPU em repouso, desbloqueado (% de um core) | 3,3 [2,6–3,5] | 3,1 [3,0–4,5] | −0,2 (−5 %) | sem diferença significativa |

### Leitura

- **Comprovado**: memória com o cofre aberto (−266 MB), regresso a Acesso rápido/Favoritos
  (~65 ms → ~1,5 ms), Documentos (−80 % com 100, −95 % com 1 000; −96 % com 5 000 no A/B da P3),
  leitura SQLite com 20 000 entradas (−35 % no tempo, −84 % nas leituras de disco).
- **Sem diferença, como esperado**: Notas (causa medida, correção proposta para o redesign),
  memória bloqueada, e o desbloqueio de ponta a ponta — o custo de 11–40 ms da libertação do
  Argon2id fica dentro do ruído e o Argon2id isolado ficou 18 ms mais lento (a pausa da coleção).
- **Inconclusivo**: tempo de UI depois de revelar (−7 %, intervalos sobrepostos) e CPU em repouso.
  A causa do CPU em repouso está comprovada (15 `ProgressRing` invisíveis a animar), mas não foi
  corrigida nesta fase — ver prioridade 8.
- Nenhuma regressão comprovada. Todos os desbloqueios medidos terminaram em «Unlocked».

---

## Prioridade 1 — memória do Argon2id

### Pergunta

Porque é que a aplicação passa de ~123 MB (bloqueada) para ~432 MB privados depois de desbloquear?

### Quem mantém os ~256 MiB

**A biblioteca Konscious.Security.Cryptography.Argon2 1.3.1**, em memória **gerida**:

- Leitura do IL (`ildump`, só reflexão, sem executar a biblioteca): cada `Argon2Lane` aloca no
  construtor o seu próprio `ulong[]` (`newarr UInt64`) guardado em `Memory<ulong> _memory`.
  Com paralelismo 4 são 4 × 64 MiB.
- Eventos de alocação do runtime durante uma derivação real com os parâmetros da aplicação:
  **257 MiB de `System.UInt64[]` na LOH**, e nada mais acima de 1 MB.
- Não é pool: não há `ArrayPool`, `GCHandle` nem memória nativa no caminho.

### Se permanece referenciada

Não. `Argon2Core.Hash` limpa o campo que guarda as lanes antes de `SetResult`. Um `GC.Collect()`
logo a seguir leva o heap gerido de 257 MB para 0 MB — os objetos são coletáveis.

### Se contém material sensível

**Sim.** O IL mostra que nenhum método limpa as lanes: `InitializeLanes` → passagens →
`Finalize(lanes)` devolve a tag e nunca apaga a memória. O único `Array.Clear` é sobre outra
estrutura. Em `Finalize`, `XorLanes` junta no bloco final da lane 0 o XOR dos blocos finais de
todas as lanes, e a tag — a master key — é `H'` desse bloco (RFC 9106 §3.2). A memória libertada
fica portanto **a um hash da master key** até ser reutilizada ou descomprometida.

### Memória reservada vs comprometida vs working set

Processo de consola isolado, uma derivação com os parâmetros da aplicação, 3 processos por
variante, medianas. *VA comprometida* = soma das regiões privadas `MEM_COMMIT` via `VirtualQuery`.

| Variante | WS | Privada | VA comprometida | Heap GC | Chamada |
|---|---:|---:|---:|---:|---:|
| Antes da derivação | 26 MB | 7 MB | 4 MB | 0 MB | — |
| Logo após derivar | 289 | 271 | 268 | 257 | — |
| Sem nada, +60 s | 290 | 271 | 268 | 258 | — |
| `GC.Collect()` | 289 | 271 | 267 | **0** | 1 ms |
| `GC.Collect()` com `LargeObjectHeapCompactionMode.CompactOnce` | 289 | 271 | 267 | 0 | 1 ms |
| `GC.Collect(2, Optimized, blocking: false)` | 289 | 272 | 268 | 257 | 0 ms |
| **`GC.Collect(2, Aggressive, blocking, compacting)`** | **32** | **10** | **7** | 0 | **12 ms** |

- A reserva de endereços (~68 GB, as regiões do GC) quase não muda: o custo é memória
  **comprometida**, não reservada.
- Sem intervenção, nenhuma coleção acontece em 60 s: uma aplicação parada aloca pouco demais.
- Uma coleção normal liberta os **objetos** mas mantém as **páginas** comprometidas — com o
  conteúdo lá dentro. O GC não apaga memória ao libertá-la; limpa-a quando a volta a entregar.
- Só o modo `Aggressive` descompromete: o sistema operativo recolhe as páginas e o conteúdo sai do
  processo.

### Porque é que `GC.Collect` é apropriado aqui

Não é para "baixar um número". É a única forma, dentro do runtime e sem trocar de biblioteca, de
tirar do processo um resíduo que equivale a material de chave, e de devolver ~260 MB que de outro
modo ficam presos a sessão inteira. É chamado uma vez por derivação, logo a seguir a ela, e não
num temporizador nem em reação a uso de memória. Pausa medida: ~12 ms num processo vazio.

Não se considera zeroizar as lanes por reflexão (acesso a campos privados de terceiros), trocar de
biblioteca (dependência nova, ADR, auditoria) nem implementar Argon2 (proibido: não se inventa
criptografia).

### Alteração

`Argon2idKeyDerivationService`:

1. A chave derivada é escrita num array **fixado** (`GC.AllocateArray(pinned: true)`), para que
   esta compactação — ou qualquer outra — não deixe uma cópia movida por apagar.
2. A saída da biblioteca e as cópias de password e salt continuam a ser zeroizadas.
3. A derivação corre num método `NoInlining`; quando volta, as lanes já não são alcançáveis.
4. Uma coleção `Aggressive` descompromete-as, também quando a derivação falha.

Invariante de segurança 18 acrescentada. Limite declarado: não apaga páginas que o sistema já
tenha escrito no ficheiro de paginação, nem garante a limpeza de pequenos buffers internos do
Blake2 da biblioteca.

### Custo a medir

Hoje, um segundo desbloqueio no mesmo processo reutiliza as páginas que a derivação anterior
deixou comprometidas. Com a alteração, cada derivação volta a comprometer 257 MiB e paga os
page-faults. O benchmark mede por isso também três re-desbloqueios no mesmo processo.

### Resultado

A/B intercalado na mesma sessão (`host-base` = código sem a alteração, `p1` = com a alteração),
5 processos por lado com 286 entradas e 3 com 20 000; cada processo desbloqueia uma vez e depois
bloqueia e volta a desbloquear 3 vezes (2 com 20 000). Medianas.

| Métrica | Antes | Depois | Δ | Leitura |
|---|---:|---:|---:|---|
| Privada, bloqueado (arranque) | 135 MB | 135 MB | 0 | sem diferença |
| Privada, desbloqueado (286) | 422 MB | **163 MB** | −259 MB (−61 %) | **melhoria comprovada** |
| Working set, desbloqueado (286) | 495 MB | **233 MB** | −262 MB | **melhoria comprovada** |
| Heap gerido, desbloqueado | 276 MB | 20 MB | −256 MB | o buffer deixou de ficar vivo |
| Privada, desbloqueado (20 000) | 450 MB | 197 MB | −253 MB | **melhoria comprovada** |
| Privada, bloqueado entre re-desbloqueios (286) | 703 MB (p95 983) | 177 MB (p95 194) | −526 MB | **melhoria comprovada** |
| Privada, após re-desbloqueio (286) | 986 MB (p95 1 257) | 198 MB (p95 218) | −788 MB | **melhoria comprovada** |
| Desbloqueio até ao resultado (286) | 1 192 ms | 1 202 ms | +11 ms (+0,9 %) | custo pequeno |
| Desbloqueio até ao resultado (20 000) | 1 819 ms | 1 858 ms | +40 ms (+2,2 %) | custo pequeno |
| Re-desbloqueio no mesmo processo (286) | 591 ms | 626 ms | +35 ms (+5,9 %) | custo pequeno |
| Argon2id isolado, 7 derivações seguidas | 526 ms | 542 ms | +16 ms | a pausa da coleção |
| UI thread, bloqueio máximo no desbloqueio | 249 ms | 247 ms | −1 ms | sem diferença |
| CPU em repouso, desbloqueado | 3,8 % | 3,4 % de um core | — | n = 1, inconclusivo |
| Desbloqueios corretos | 40 + 18 | 40 + 18 | — | sem regressão funcional |

A medição com re-desbloqueios mostrou uma coisa que a baseline não tinha apanhado: **sem a
alteração a memória cresce** quando se bloqueia e desbloqueia sem atividade pelo meio — cada
derivação aloca 257 MiB novos antes de a anterior ter sido coletada, e chegou a 1,26 GB privados.
A análise de 09/09 não o via porque navegava por todas as páginas entre ciclos, e essas alocações
provocavam coleções.

Custo aceite: 11–40 ms por desbloqueio (a pausa da coleção agressiva e voltar a comprometer as
páginas), contra 260 MB e a remoção do resíduo de material de chave. Testes: suite completa verde
(669 unitários, 199 de integração, 101 + 55 do Creator), com 2 testes novos.

---

## Prioridade 2 — o tempo de UI no desbloqueio

### Instrumentação

`host --unlocktrace` liga-se aos ganchos do dispatcher (cada operação da UI thread, prioridade,
duração e o método assíncrono a que pertence) e a marcas de estado: chamadas ao repositório com a
thread, `IsUnlocked`, definições aplicadas, `Workspace.Entries`, `Favorites.Items`, restauro,
fim de `CompleteUnlockAsync`, primeiro layout e primeiro frame. *Utilizável* = fim da primeira
operação de render depois de a lista receber a projeção. Não altera a aplicação.

Variantes: cofre vazio, 10, 286, 5 000, 20 000 entradas; sem animação (`MotionPolicy` desligada);
sem navegação automática (a navegação injetada ignora o salto para "Acesso rápido"). 5 runs por
configuração (3 nas variantes de 20 000), cada run num processo novo.

### Decomposição (medianas, ms, desde "Confirmar")

| Configuração | Total | SQLite na UI (1.ª ligação) | Argon2id no processo | UI antes de revelar | Revelar → Favoritos | Render dos 1.os cartões | Revelar → utilizável |
|---|---:|---:|---:|---:|---:|---:|---:|
| vazio | 933 | 34 | 766 | 69 | 47 | 13 | 63 |
| 10 | 1 111 | 34 | 782 | 68 | 53 | 160 | 219 |
| 286 | 1 122 | 34 | 765 | 68 | 68 | 180 | 250 |
| 5 000 | 1 281 | 33 | 770 | 69 | 231 | 175 | 407 |
| 20 000 | 1 928 | 36 | 777 | 71 | 847 | 181 | 1 030 |
| 286 sem animação | 1 123 | 34 | 766 | 69 | 68 | 184 | 253 |
| 286 sem navegação automática | 1 001 | 34 | 768 | 69 | — | — | 14 |
| 20 000 sem animação | 1 885 | 35 | 768 | 70 | 827 | 188 | 1 010 |
| 20 000 sem navegação automática | 1 797 | 34 | 831 | 73 | — | — | 14 |
| vazio sem animação | 959 | 34 | 787 | 71 | 50 | 12 | 65 |

### O que isto prova

Os ~720 ms que a baseline atribuía à UI eram *total − Argon2id isolado*. Decompostos:

1. **Argon2id a frio dentro do processo: ~765 ms, não ~505.** O benchmark isolado corria a quente;
   a primeira derivação de um processo paga o comprometimento e o page-fault de 257 MiB novos,
   mais JIT. São ~260 ms que não são UI.
2. **~100 ms de SQLite síncrono na UI thread antes de revelar**: a primeira ligação do processo
   (34 ms) e a verificação TOTP que lê metadados (68 ms).
3. **Revelar → lista pronta: 47–68 ms** até 286 entradas. Cresce com o cofre: 231 ms a 5 000 e
   847 ms a 20 000.
4. **Primeiro render dos cartões: 160–188 ms**, numa única operação de render. Não depende do tamanho
   do cofre (10 = 20 000) e é quase zero sem cartões (13 ms): é o custo de instanciar os templates
   dos ~12 cartões visíveis pela primeira vez.
5. **Animação e blur não contam para este tempo**: 1 122 ms com, 1 123 ms sem.
6. Sem navegação automática o conteúdo fica utilizável 14 ms depois de revelar. O carregamento das
   entradas continua depois, em segundo plano, sem bloquear o primeiro frame.

A causa dominante do que é realmente UI é **o primeiro render dos cartões**; em cofres grandes,
**o trabalho entre revelar e a lista**. A decomposição fina destes dois fica para a sua própria
alteração, com a mesma instrumentação.

Com 20 000 entradas, as operações mais longas entre revelar e a lista são: leitura SQL fora da UI
thread (441 ms a frio), decifra e projeção fora da UI thread (274 ms), e na UI thread
`ReloadEntriesAsync` a filtrar, ordenar com a cultura e acrescentar 20 000 itens a
`Workspace.Entries` (68 ms), `CompleteUnlockAsync` a construir 20 000 `FavoriteCardItem`, a
ordenar outra vez e a fazer `Reset` (54 ms) e o render dos cartões (188 ms). `Workspace.Entries`
não tem nenhum binding em XAML, mas é usado por cinco ficheiros de testes.

---

## Prioridade 3 — Documentos

### Causa

`DocumentsView` usava uma `ListBox` com `WrapPanel`. O `WrapPanel` não virtualiza: construía um
cartão por documento (borda, selo, quatro textos, estados, botão com menu), e a lista refaz-se a
cada visita à página. Baseline no código atual: 100 documentos 382–405 ms, 1 000 3,1–3,3 s,
5 000 11,4–12,4 s com a interface parada e 118 344 elementos visuais.

### Alteração

A `ListBox` passa a usar o `ResponsiveCardPanel` que já virtualiza o Acesso rápido, com duas
adições pequenas ao painel:

- `MinItemWidth` opcional: tantas colunas quantas couberem sem encolher o cartão (288 px + 12 de
  margem). É a regra do `WrapPanel`, e o Acesso rápido, que não o define, fica igual.
- `BringIndexIntoView`: quando o teclado ou o código pedem um item ainda não construído, o painel
  faz scroll até ele. Sem isto as setas paravam no último cartão visível.

O cartão mantém a largura de 288 px e passa a alinhar à esquerda na coluna. Compatível com o
redesign aprovado, que troca a grelha por uma lista virtualizada: o `DocumentsViewModel` e o
contrato de seleção não mudam.

### Resultado (A/B intercalado, 2 processos por lado)

| Métrica | Antes | Depois | Leitura |
|---|---:|---:|---|
| 100: primeira abertura | 649 ms (UI 605) | **110 ms (UI 67)** | **melhoria comprovada** |
| 100: abertura quente | 687 ms | 82 ms | **melhoria comprovada** |
| 1 000: primeira abertura | 4 582 ms (UI 4 422) | **216 ms (UI 71)** | **melhoria comprovada** |
| 1 000: abertura quente | 3 894 ms | 192 ms | **melhoria comprovada** |
| 5 000: primeira abertura | 14 297 ms (UI 13 822) | **566 ms (UI 95)** | **melhoria comprovada** |
| 5 000: abertura quente | 18 316 ms | 467 ms | **melhoria comprovada** |
| Visuais na janela, 5 000 | 118 344 | 3 572 | constante no número de documentos |
| Cartões construídos | todos | 10 (8 depois de ir ao fim) | só os visíveis |
| Scroll até ao fim | 1 ms (já estava tudo feito) | 39–45 ms | custo novo, esperado |
| Outras páginas, pesquisa, detalhe | — | — | sem diferença sistemática |

Os valores "antes" desta sessão ficaram acima da baseline da manhã (649 vs 382–405 ms com 100);
as duas colunas foram medidas intercaladas, portanto a comparação vale, os absolutos não.

Os ~470 ms que sobram com 5 000 documentos são a leitura e decifra dos metadados e a lista
refeita item a item (`Items.Clear` + `Add`), não a interface. Não se mexe nisso nesta alteração.

Testes: a asserção "9 contentores para 9 documentos" passou a "só os visíveis", e há um teste novo
com 600 documentos que exige menos de 40 cartões construídos. Suite completa verde.

---

## Prioridade 5 — Entradas e Favoritos

### Causa

`NavigateAsync` → `LoadCurrentSectionAsync` → `Favorites.ReloadSafeAsync` corria a cada visita:
pedia a projeção de sessão (em cache, 0 ms), criava um `FavoriteCardItem` por entrada, recalculava
as categorias, ordenava com a cultura e fazia `Items.Reset`. O `Reset` obriga o
`ResponsiveCardPanel` a deitar fora e a gerar outra vez todos os cartões visíveis — é daí que vêm
os 70–160 ms com a UI thread bloqueada, e não da leitura (a projeção já estava em memória).

Ao medir apareceu uma distinção que a baseline não fazia: o ciclo de páginas do harness alternava
entre Favoritos e Acesso rápido, o que **muda o âmbito** e reconstrói com razão (e, antes, duas
vezes: uma pelo âmbito, outra pelo recarregamento). Por isso mede-se à parte o **regresso à mesma
página sem nada ter mudado** (Gerador → página, 5 vezes).

### Alteração

O cache de sessão devolve a mesma instância da projeção enquanto nada muda e uma instância nova a
cada gravação. `FavoritesViewModel` guarda **só a identidade** da projeção de onde construiu os
cartões, numa `WeakReference`; se o recarregamento recebe essa mesma instância, não reconstrói. Os
filtros (âmbito, pasta, pesquisa) continuam a reconstruir por conta própria quando mudam. Bloquear
limpa a referência. Nenhum dado é copiado nem fica vivo mais tempo.

### Resultado (A/B intercalado, 2 processos por lado, 5 regressos cada)

| Métrica | Antes | Depois | Leitura |
|---|---:|---:|---|
| Voltar a Acesso rápido sem mudanças, 286 | 80 ms (UI 71) | **2,7 ms (UI 0)** | **melhoria comprovada** |
| Voltar a Favoritos sem mudanças, 286 | 77 ms (UI 72) | **2,9 ms (UI 0)** | **melhoria comprovada** |
| Voltar a Acesso rápido sem mudanças, 5 000 | 98 ms (UI 95) | **4,3 ms** | **melhoria comprovada** |
| Voltar a Favoritos sem mudanças, 5 000 | 137 ms (UI 130) | **4,7 ms** | **melhoria comprovada** |
| Voltar a Acesso rápido sem mudanças, 20 000 | 159 ms (UI 155) | **3,7 ms** | **melhoria comprovada** |
| `Reset` da coleção em 5 regressos | 5 | 0 | a lista deixou de ser refeita |
| Navegar com troca de âmbito, 286 / 20 000 | 76 / 193 ms | 78 / 164 ms | inconclusivo (continua a reconstruir, como deve) |
| Pesquisa, detalhe, desbloqueio, memória | — | — | sem evidência de diferença; n = 2 com dispersão alta |

Nas execuções `p5` com 5 000 entradas, páginas que a alteração não toca (Pastas, Documentos,
pesquisa) também saíram mais lentas, o que aponta para ruído da máquina nesse par de execuções e
não para a alteração.

Teste novo `ReturningToTheListWithoutChangesDoesNotRebuildIt`: voltar não reconstrói; uma gravação,
uma leitura fresca e bloquear/desbloquear reconstroem. Suite completa verde.

---

## Prioridade 6 — SQLite: `ORDER BY entry_id`

### Semântica, confirmada por testes

- A leitura completa das entradas só é consumida por listas que ordenam por conta própria
  (Acesso rápido, Favoritos, Pastas, categorias), pelo renomear de pasta (filtra, não ordena) e por
  testes que já usavam `.Order()`.
- A única dependência real era interna: o cache da projeção de sessão inseria entradas novas pela
  ordem do `entry_id` para continuar igual a uma leitura fresca. Passa a seguir a ordem de
  armazenamento (atualizar no sítio, criar no fim).
- `ListsIgnoreTheOrderTheVaultReturnsEntriesIn`: o mesmo cofre devolvido pela ordem inversa dá as
  mesmas listas, pastas e categorias.
- `StorageOrderIsInsertionOrderAndAnUpdateKeepsItsPlace`: com identificadores aleatórios, só passa
  com a ordem de armazenamento.
- Os cinco testes que exigem cache igual a uma leitura fresca, ordem incluída, continuam verdes.

### Alteração

`SELECT entry_id, revision, envelope FROM entries ORDER BY rowid;` — plano `SCAN entries` em vez de
`SCAN entries USING INDEX sqlite_autoindex_entries_1`. Um `UPDATE` mantém o rowid e um `INSERT`
vai para o fim; não há `VACUUM` no código e o restauro copia o ficheiro. Nada muda em ligações,
PRAGMAs, journal ou esquema.

### Resultado (A/B intercalado, 2 rondas × 7 repetições por lado)

| Métrica | Antes | Depois | Leitura |
|---|---:|---:|---|
| Leitura SQL, 20 000 | 203–211 ms | 131–137 ms | **melhoria comprovada** (−35 %) |
| Leituras / bytes por leitura completa, 20 000 | 17 031 / 68 MB | 2 677 / 10,7 MB | **melhoria comprovada** (−84 %) |
| Ler + decifrar, 20 000 | 295–303 ms | 222–231 ms | melhoria comprovada |
| Caminho do motor no desbloqueio, 20 000 | 811–844 ms | 751–762 ms | melhoria comprovada |
| Leitura SQL, 5 000 | 45,5–46,2 ms | 40,5–41,0 ms | pequena |
| Leituras por leitura completa, 5 000 | 1 922 | 673 | **melhoria comprovada** (−65 %) |
| Leitura SQL, 286 | 3,05 ms (46 leituras) | 2,8 ms (43) | sem diferença significativa |
| Desbloqueio de ponta a ponta, 20 000 (3 runs) | 1 963 / 2 073 / 2 856 ms | 1 738 / 1 924 / 2 298 ms | **inconclusivo** (dispersão alta nos dois lados) |
| Resultado funcional | 3 × desbloqueado, 12 cartões | 3 × desbloqueado, 12 cartões | igual |

Numa cópia (`sqldiag`), `ORDER BY rowid` e "sem ORDER BY" leem exatamente o mesmo (2 677 leituras
com 20 000) — a ordem explícita não custa nada e deixa de depender de um detalhe de implementação.
Numa pen, com leituras aleatórias de 4 KB, o ganho em I/O deve pesar mais do que em SSD; não medido.

### As 7 ligações e as leituras repetidas do desbloqueio

`ReadHeaderAsync` ×3 e `ReadSecurityMetadataAsync` ×3 (abrir o cofre, verificação TOTP, definições,
restauro), cada uma com ligação própria e 3 PRAGMAs. Em SSD cada uma custa ~1 ms depois da
primeira; a primeira ligação do processo custa ~30 ms e a primeira leitura de metadados ~65 ms (ver
prioridade 7). Juntar as leituras exigiria passar o cabeçalho e os metadados por várias camadas
(`VaultService`, `SessionTotpService`, `VaultSecurityService`, `VaultPrivateMetadataStore`) ou
uma ligação partilhada. Não se cria uma ligação global permanente. Sem medição numa pen que mostre
custo, **não recomendado** nesta fase.

---

## Prioridade 7 — cabeçalho e verificação TOTP na UI thread

### Onde correm

- `VaultSessionManager.UnlockAsync` espera o seu semáforo sem `ConfigureAwait(false)`, portanto
  `VaultService.OpenAsync` começa na UI thread e lê o cabeçalho ali (Microsoft.Data.Sqlite é
  síncrono por baixo do `async`). A derivação Argon2id segue para o thread pool.
- Depois do Argon2id, `ShellViewModel` chama `SessionTotpService.IsVerificationRequiredAsync` na UI
  thread: cabeçalho outra vez e metadados de segurança (JSON).
- No rastreio da prioridade 2: 34 ms na UI thread antes do Argon2id e 68 ms depois.

### De onde vem o custo (microbench a frio, 3 processos novos por ordem)

| Primeira vez no processo | Custo |
|---|---:|
| Abrir a primeira ligação SQLite | 22–24 ms |
| Primeiros PRAGMAs | 12–14 ms |
| `SELECT` do cabeçalho / dos metadados | 3–4 / 4–5 ms |
| `CREATE TABLE IF NOT EXISTS vault_security` | 0,2 ms |
| **Primeira desserialização JSON de `VaultSecurityMetadata`** | **96–113 ms** |
| Repositório real a frio: cabeçalho / metadados | 44–50 / 100–118 ms |
| As mesmas chamadas depois de quentes | 0,7–1 ms |

O custo é **uma vez por processo**: inicialização do SQLite nativo e, sobretudo, o arranque do
`System.Text.Json` por reflexão para o tipo dos metadados. Não é I/O e não se repete.

### Decisão: não mover nesta fase

- Mover para o thread pool tiraria ~90 ms de bloqueio da UI thread enquanto o botão mostra
  «A desbloquear…» (o indicador pararia menos), mas **não encurta o desbloqueio**: o mesmo JIT
  corre noutra thread. O benefício visível é pequeno e não justifica mexer num caminho com
  cancelamento, geração de sessão e porta do segundo fator.
- O que removeria o custo de verdade é **geração de código do System.Text.Json** para
  `VaultSecurityMetadata` (sem reflexão). Mexe na serialização de metadados de segurança, por isso
  exige testes de compatibilidade byte a byte com cofres existentes antes de ser considerada.
  Fica registada como recomendação, não implementada.

---

## Prioridade 8 — o que desenha em repouso

### Primeira tentativa: bissecção com observador de frames — **método inválido**

`host --idlebisect` media frames por segundo com `CompositionTarget.Rendering` e depois recolhia
camadas e ramos da árvore visual para ver qual fazia os frames cair. Resultado: 160–177 frames/s e
um layout por frame bloqueado, 70–100 frames/s desbloqueado, 45–70 % de um core — e recolher a
camada inteira (`LockedLayer` ou `ContentLayer`) **não baixava nada**.

A causa é o próprio instrumento: com um subscritor de `CompositionTarget.Rendering`, o WPF passa a
desenhar continuamente e corre um layout por frame. A medição criava o trabalho que queria
encontrar. Os 7–9 frames/s da baseline vinham do mesmo tipo de observador, portanto também não
provam por si que a aplicação desenha em repouso. O CPU em repouso da baseline (2,5–5 % de um
core) foi medido **sem** observador — só `TotalProcessorTime` — e continua válido.

Nenhuma conclusão sobre a causa sai desta tentativa.

### Segunda prova: relógios de animação ativos — **causa comprovada**

Sem subscrever nada, o harness lê por reflexão a árvore de relógios do WPF
(`MediaContext._timeManager._timeManagerClock`) com o cofre bloqueado e desbloqueado, em repouso.
Dois processos, o mesmo resultado nos dois:

| | Bloqueado | Desbloqueado |
|---|---:|---:|
| `Storyboard` ativos | 15 | 15 |
| `DoubleAnimation` de rotação do `Arc` (2 s, `RepeatBehavior=Forever`) | 15 | 15 |
| `DoubleAnimation` de `EndAngle` do `Arc` (5 s, `Forever`) | 15 | 15 |
| `DoubleAnimationUsingKeyFrames` (1,06 s, `Forever`) — o cursor a piscar na password | 1 | 0 |
| Cadência de animação do WPF | 60 Hz | 60 Hz |

As 30 animações infinitas são dos 15 `ProgressRing` indeterminados do WPF-UI, **todos
invisíveis**: o indicador de cada `BusyButtonContent` (fica `Hidden` enquanto o botão não está
ocupado — «A desbloquear…», «A guardar…», «A exportar…», etc.) e o de carregamento do Acesso
rápido. Enquanto houver uma animação ativa, o WPF faz tick a 60 Hz e processa a árvore, mesmo que
nada chegue ao ecrã.

O CPU em repouso medido nesta sessão sem observador foi 14–21 % de um core, acima dos 2,5–5 % da
baseline da manhã; o valor absoluto varia entre sessões, por isso a comparação antes/depois é feita
intercalada na mesma sessão.

### Terceira prova: desligar os anéis invisíveis, no harness

Sem alterar a aplicação, o harness pôs `IsIndeterminate = false` só nos 15 `ProgressRing`
invisíveis, mediu o CPU em repouso **sem observador** (10 s), e depois repôs `true` e mediu outra
vez. Dois processos, bloqueado e desbloqueado:

| CPU em repouso (% de um core) | Como está | Anéis invisíveis desligados | Reposto |
|---|---:|---:|---:|
| Run 1, bloqueado | 27,8 | **8,0** | 8,9 |
| Run 1, desbloqueado | 8,7 | **2,7** | 6,9 |
| Run 2, bloqueado | 15,6 | **2,5** | 14,7 |
| Run 2, desbloqueado | 20,1 | **2,3** | 39,9 |

- **Causa comprovada**: desligar os anéis invisíveis baixa o CPU em repouso 70–90 % nas quatro
  medições, e repô-los fá-lo voltar a subir.
- **Efeito secundário que invalida a correção óbvia**: o WPF-UI não remove o storyboard quando
  `IsIndeterminate` passa a `false`, e ao voltar a `true` **cria outros 15** — 30 (29) storyboards
  ativos depois de repor, e 39,9 % de CPU num dos casos. Ligar `IsIndeterminate` ao estado ocupado
  do botão acrescentaria 15 animações infinitas a cada ciclo de ocupado/livre, piorando com o uso.

### Decisão: não corrigir nesta fase

A correção segura é outra: o indicador só **existe** e só anima enquanto está a indicar alguma
coisa, com início e paragem explícitos (`Begin`/`Stop`/`Remove`) e um teste que prove zero
relógios ativos depois de N ciclos de ocupado/livre. O redesign aprovado substitui os indicadores
de carregamento, por isso fica como requisito do redesign em vez de uma correção parcial agora:

- nenhum indicador indeterminado criado enquanto invisível;
- teste de relógios ativos em repouso (`ActiveClocks`) como porta: 0 animações `Forever` com o
  cofre bloqueado ou aberto e nada a acontecer;
- CPU em repouso ≤ 0,5 % de um core, medido sem observador de frames.

---

## Prioridade 4 — Notas

### Método

`host --notesprofile` abre a nota sintética de 1 000 linhas (900 blocos) e a de 3 000 linhas
(2 700 blocos), 3 aberturas por variante, 2 processos por nota. Variantes, todas dentro do
harness, sem mudar a aplicação:

- **atual** — os templates reais;
- **só `TextBlock`** — um `TextBlock` ligado a `Text` por bloco: mede o custo de ter N elementos;
- **só `TextBox`** — uma `TextBox` com o estilo real `BlockText` por bloco: isola a caixa de texto;
- **re-medir** — invalidar e voltar a medir os elementos que já existem: layout puro, sem criação;
- **candidata** — um `ItemsControl` com `VirtualizingStackPanel` (reciclagem) e os **templates reais**
  sobre os mesmos `Blocks`, numa janela à parte;
- **tecla** — 20 alterações de texto num bloco a meio (o `RebuildContent` volta a juntar a nota).

### Resultados (intervalo das duas execuções)

| | 1 000 linhas | 3 000 linhas |
|---|---:|---:|
| Blocos | 900 (400 parágrafos, 100 de cada: título, tarefa, lista, citação, código) | 2 700 |
| Dados: `Split` + view models | 0,3 + 1,1 ms | 1,0 + 3,7 ms |
| **Atual, abrir até idle** | **1 214–1 534 ms** | **3 696–3 990 ms** |
| Visuais / `TextBox` / `TextBlock` | 12 004 / 1 000 / 1 200 | 36 004 / 3 000 / 3 600 |
| Só `TextBlock` por bloco | 212–220 ms (1 804 visuais) | 632–649 ms |
| Só `TextBox` por bloco | 643–654 ms (10 904 visuais) | 1 929–2 244 ms |
| Re-medir os elementos existentes | 16–19 ms | 48–73 ms |
| Operações de render | 22–44 ms | 62–77 ms |
| Operações de binding (`DataBind`, `Normal`) | < 6 ms | < 160 ms |
| **Candidata virtualizada, abrir até idle** | **47–55 ms** (265 visuais, 19 `TextBox`) | **40–44 ms** |
| Candidata: scroll ao meio e ao fim | 87–88 ms | 120–151 ms |
| Uma tecla até idle | 1,9–2,1 ms | 5,6–6,0 ms |

### De onde vem o custo

- **Não vem dos dados** (≤ 5 ms), **nem dos bindings** (< 6 ms com 1 000 linhas), **nem do render**
  (≤ 77 ms), **nem do layout em si**: voltar a medir tudo o que já existe custa 16–73 ms.
- **Vem de criar elementos.** O custo cresce linearmente com o número de blocos e a nota inteira é
  construída de uma vez, porque o `ItemsControl` está dentro de um `StackPanel` num `ScrollViewer`
  e mede com altura infinita.
- **A `TextBox` é o elemento caro**: ~0,5 ms cada contra ~0,07 ms de um `TextBlock` (643 vs 212 ms
  para 900 blocos).
- **A estrutura dos blocos quase duplica o resto**: parágrafos e títulos criam **uma `TextBox` e
  um `TextBlock`** com os inlines formatados mesmo quando este está recolhido; cada bloco de
  código cria uma `ComboBox`, um botão e um ícone; tarefas criam uma `CheckBox`.
- Escrever não é o problema: 2–6 ms por tecla.

### Proposta (não implementada nesta fase)

**Virtualizar a lista de blocos**, com o menor risco possível para cursor, seleção, edição e
persistência:

1. `ItemsControl` a fazer o seu próprio scroll (`ScrollViewer` no template, `CanContentScroll`),
   com `VirtualizingStackPanel` em modo **Standard** (sem reciclagem: um contentor reutilizado noutro
   bloco é a forma mais fácil de arrastar seleção ou histórico de desfazer para o sítio errado) e
   `ScrollUnit="Pixel"`. O texto «nota vazia» sai de dentro do `StackPanel`.
2. O bloco com o cursor **nunca é virtualizado**: `VirtualizingPanel.IsContainerVirtualizable`
   ligado a `IsEditing`. Assim o cursor, a seleção e o desfazer da caixa em edição sobrevivem a
   um scroll para longe.
3. A persistência não muda: o texto já vive no view model (`UpdateSourceTrigger=PropertyChanged`)
   e `RebuildContent` junta a partir dos blocos, não das caixas.
4. Testes a acrescentar antes: abrir a nota de 3 000 linhas realiza só os blocos visíveis; editar,
   fazer scroll até ao fim e voltar mantém o texto e o `FocusedBlock`; a barra de formatação insere
   no bloco certo depois de um scroll; gravar depois de scroll produz o mesmo Markdown.

Ganho esperado, medido com os templates reais: **~1,3 s → ~50 ms** (1 000 linhas) e **~3,8 s →
~45 ms** (3 000 linhas), constante no tamanho da nota.

Risco que fica: o desfazer de uma caixa que **não** está em edição perde-se quando sai do ecrã
(hoje cada bloco tem o seu). E a navegação por teclado entre blocos até um não realizado tem de ser
testada à mão. Como o redesign aprovado já reescreve Notas («Notas mínima»), a recomendação é fazer
esta alteração **com** o redesign dessa página, usando estes números como orçamento, em vez de a
fazer duas vezes.

Alternativa de risco mais baixo, se for preciso antes: tirar a `TextBox`/`TextBlock` duplicada
(criar a vista desenhada só quando o bloco a mostra) e a `ComboBox` dos blocos de código (só em
edição). Não virtualiza, mas reduz para cerca de metade — estimativa entre as variantes «só
`TextBox`» e «atual», não medida.
