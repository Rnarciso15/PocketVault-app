# Análise de memória — 2026-09-09

Medição sem qualquer alteração de comportamento. Nenhum `GC.Collect()` foi
acrescentado à aplicação: as coleções forçadas existem apenas no harness e servem
para separar memória *coletável* de memória *retida*.

Todos os dados são sintéticos, criados e apagados pelo harness dentro da sua
própria pasta de saída. Não foi lido, aberto nem escrito nada no cofre real nem em
`E:`.

## Método

`tools/PocketVault.MemoryHarness` constrói o mesmo grafo de objetos que
`App.OnStartup` constrói: os mesmos dicionários de recursos (WPF-UI, `VaultTheme`,
`BrandIcons`), a mesma `MainWindow`, os mesmos view models, o mesmo ícone de
tabuleiro. Medir um grafo mais pequeno responderia a outra pergunta.

Cada fase é amostrada com `Process.WorkingSet64`, `PrivateMemorySize64`,
`GC.GetTotalMemory` e `GC.GetGCMemoryInfo()` (heap, comprometido, LOH,
fragmentação). Onde a amostra é marcada *after-gc*, precede-a uma coleção
bloqueante e compactante, incluindo `LargeObjectHeapCompactionMode.CompactOnce`.

O cofre é criado numa execução e reutilizado na seguinte (`--reuse`). Isto importa:
criar o cofre custa duas derivações Argon2id, e um processo que já correu Argon2id
deixa de ter baseline limpa para reportar.

- Windows 11 Pro 10.0.26200, 16 processadores lógicos.
- GC workstation (confirmado em execução), sem `ServerGarbageCollection`.
- Argon2id: 256 MiB, 3 iterações, paralelismo 4 — inalterado desde o commit inicial.

## Medições — 300 entradas sintéticas

| Fase | Working set | Privada | Managed heap | LOH | GC comprometido |
|---|---:|---:|---:|---:|---:|
| Processo arrancado, sem WPF | 26 MB | 7 MB | 0 MB | 0 MB | 0 MB |
| **LockedView após startup** | **167 MB** | **112 MB** | 12 MB | 0 MB | 24 MB |
| LockedView + ícone de tabuleiro | 184 MB | 122 MB | 13 MB | 1 MB | 25 MB |
| **Imediatamente após desbloquear** | **473 MB** | **496 MB** | **275 MB** | **258 MB** | 282 MB |
| Após desbloquear, depois de GC forçado | 470 MB | 493 MB | 15 MB | 1 MB | 23 MB |
| 300 entradas carregadas e renderizadas | 410 MB | 431 MB | 15 MB | 1 MB | 217 MB |
| Depois de navegar por todas as páginas | 230 MB | 160 MB | 15 MB | 1 MB | 27 MB |
| **Depois de voltar a bloquear** | **228 MB** | **158 MB** | 13 MB | 1 MB | 25 MB |
| Janela escondida (background) | 235 MB | 163 MB | 13 MB | 1 MB | 25 MB |

A linha que explica tudo é a quarta: **o desbloqueio acrescenta 258 MB à Large
Object Heap**, e o GC forçado logo a seguir devolve o managed heap a 15 MB sem que
a memória privada do processo desça (493 MB). Ou seja: o objeto é libertado
depressa; o *espaço comprometido* não é devolvido ao sistema operativo no mesmo
momento.

## Dez ciclos unlock → navegar todas as páginas → lock

| Ciclo | Managed heap | GC comprometido | Working set | Privada | Visuais na árvore |
|---:|---:|---:|---:|---:|---:|
| 1 | 13 MB | 26 MB | 503 MB | 425 MB | 2172 |
| 2 | 13 MB | 26 MB | 502 MB | 424 MB | 2172 |
| 3 | 14 MB | 26 MB | 502 MB | 422 MB | 2172 |
| 4 | 14 MB | 26 MB | 500 MB | 420 MB | 2172 |
| 5 | 14 MB | 26 MB | 500 MB | 422 MB | 2172 |
| 6 | 14 MB | 26 MB | 507 MB | 426 MB | 2172 |
| 7 | 14 MB | 26 MB | 501 MB | 421 MB | 2172 |
| 8 | 14 MB | 26 MB | 503 MB | 422 MB | 2172 |
| 9 | 14 MB | 26 MB | 502 MB | 421 MB | 2172 |
| 10 | 14 MB | 26 MB | 499 MB | 418 MB | 2172 |

Managed heap constante a 13–14 MB. Contagem de visuais **idêntica ao objeto** em
todos os ciclos. Working set e memória privada oscilam ±4 MB sem tendência.

## Controlo: o volume de dados não é o consumidor

Repetindo tudo com **1 entrada** em vez de 300:

| | 300 entradas | 1 entrada |
|---|---:|---:|
| Privada, estado estável (ciclos) | 418–426 MB | 419–420 MB |
| Working set, estado estável | 499–507 MB | 493–495 MB |

As 300 passwords custam menos de 10 MB — dentro do ruído entre execuções. A lista
de entradas não é o problema, e nunca foi.

## Onde está a memória

| Componente | Ordem de grandeza |
|---|---:|
| Runtime .NET + WPF + WPF-UI + todas as views + tabuleiro | ~120 MB privada |
| Buffer Argon2id de 256 MiB, comprometido ao primeiro desbloqueio | ~260–290 MB |
| Objetos vivos (sessão, projeções, 300 entradas, view models) | 13–15 MB |

O que o Task Manager mostra como ~415 MB é a soma da primeira com a segunda linha.
A terceira — a única que cresce com o teu cofre — é residual.

## Retenções verificadas, uma a uma

**Views e ViewModels.** Ficam vivos, e é por desenho: `MainWindow.xaml` declara as
oito páginas em linha e alterna-as por `Visibility`
([MainWindow.xaml:43](../src/PocketVault.App/MainWindow.xaml#L43)). Não há
criação nem destruição de páginas na navegação, logo também não há nada para
vazar aí. Depois de bloquear e coletar, 31 das 43 views registadas continuam
vivas; as 12 que desaparecem são contentores gerados pela lista de entradas. Isto
é custo fixo de baseline, não fuga.

**Listas de passwords.** Libertadas. A árvore visual passa de 3090 elementos com o
cofre aberto para 2172 bloqueado — as ~918 diferenças são os cartões das entradas.

**Storyboards e animações.** Sem acumulação. `MotionPolicy.Run` chama
`Begin(target, isControllable: true)`, o que retém um relógio no elemento alvo, mas
cada storyboard é parado e removido no fim
([MainWindow.xaml.cs:129](../src/PocketVault.App/MainWindow.xaml.cs#L129) e
[MainWindow.xaml.cs:83](../src/PocketVault.App/MainWindow.xaml.cs#L83)). Dez ciclos
de transição unlock/lock mais oito navegações cada não moveram o managed heap.

**Eventos e timers.** Sem crescimento observável. Os únicos temporizadores são o de
auto-lock (10 s), o de ocultação da password revelada (15 s), o watchdog de
emergência e o monitor de volume — todos únicos e de vida igual à da aplicação.

**Caches e imagens.** Não existe cache estático em `PocketVault.App`; a procura por
dicionários estáticos e `ConditionalWeakTable` não devolve nada. Os ícones são
`Resource` embebidos, carregados uma vez.

**Derivações de chave.** Exatamente **uma por desbloqueio** — 11 chamadas para 11
desbloqueios. Não há derivação redundante escondida no arranque nem na leitura de
definições.

## Há memory leak?

**Não há evidência de memory leak.** Um leak com esta mecânica somaria 256 MiB por
desbloqueio: ao décimo ciclo o processo estaria acima de 2,5 GB. Está em 418 MB,
igual ao primeiro ciclo.

O que existe é outra coisa, e tem nome próprio: **memória comprometida e não
devolvida**. O buffer de 256 MiB do Argon2id é alocado na LOH, é libertado pelo GC
quase de imediato, mas o espaço fica comprometido no processo. E como a aplicação
depois praticamente não aloca — está parada à espera do utilizador — nada provoca
a coleção de geração 2 que levaria o runtime a descomprometer. Daí os teus
~415 MB estáveis em background: não é memória a ser usada, é memória que ninguém
pediu de volta.

Aliás, isso vê-se na medição: nas fases 8 a 10, com tempo e coleções pelo meio, o
processo desce sozinho a 158–163 MB privada. Basta desbloquear outra vez para
subir a 420 MB.

## Comparação com o que tinhas

**Com a baseline de 2026-09-06** ([performance-baseline-20260906.md](performance-baseline-20260906.md)):

| | 2026-09-06 | Agora |
|---|---:|---:|
| Working set locked | 186,2 / 175,4 MB | 167 MB (184 MB com tabuleiro) |
| Memória privada locked | 136,9 / 129,6 MB | 112 MB (122 MB com tabuleiro) |

A baseline bloqueada **não piorou** — está igual ou ligeiramente melhor, apesar de
a versão atual declarar mais duas páginas sempre instanciadas (Notas e Atalhos).
Os 175–186 MB que tinhas registados eram working set *bloqueado*; os 415 MB que
observaste agora eram *desbloqueado*. Não são a mesma medição, e a diferença entre
elas é o Argon2id.

**Com a 4.14.4:** os dois ingredientes que produzem o número são idênticos nas duas
versões. `KdfParameters` não muda desde o commit inicial (256 MiB), e o padrão de
declarar todas as páginas na `MainWindow.xaml` já lá estava — 6 páginas então, 8
agora. Logo, **a versão atual não reduziu este consumo, nem o introduziu**: a
mecânica é a mesma. Esta parte é comparação por histórico de código e por medição
da versão atual, não uma execução instrumentada do binário 4.14.4; para isso seria
preciso automatizar o desbloqueio da UI antiga.

## Limites desta medição

- `nativeApprox = privada − comprometido` foi calculado durante a recolha mas não é
  apresentado: `GetGCMemoryInfo()` reporta o retrato da última coleção, portanto a
  subtração não é uma medida limpa de memória nativa.
- O harness tem consola; a aplicação publicada é `WinExe`. A diferença é pequena
  mas não é zero.
- Não há aqui um profiler de heap. As afirmações sobre retenção assentam em
  contagens de árvore visual, referências fracas e estabilidade do heap ao longo de
  dez ciclos — não numa enumeração de raízes.

## Direções possíveis (nenhuma implementada)

Por ordem de proveito sobre risco, para decidires depois:

1. Devolver o espaço ao sistema depois da derivação. Uma única chamada a
   `GC.Collect` na aplicação seria exatamente o que não queres — mas
   `GCSettings.LargeObjectHeapCompactionMode` aplicado uma vez a seguir ao
   desbloqueio, ou correr a derivação num processo/`AppContext` separado, ataca a
   causa em vez do sintoma.
2. Confirmar se o buffer Argon2id pode ser alocado fora da LOH gerida (a
   biblioteca Konscious aloca arrays geridos). Memória nativa fixada seria também
   melhor para o zeroing.
3. Reduzir a baseline de ~120 MB só é possível instanciando páginas a pedido, o
   que troca memória por latência de navegação e mexe na arquitetura da janela.

Nenhuma destas é necessária para segurança: o consumo é estável e não cresce.
