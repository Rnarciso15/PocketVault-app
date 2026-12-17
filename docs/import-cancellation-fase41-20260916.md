# Fase 4.1 — semântica do cancelamento da importação

Estado: **aprovada e fechada (2026-09-16).** Branch local `redesign/wpf-fase-1-2`, depois da fase 4
(`976c323`). Sem push, sem tag, sem release. Só dados sintéticos.

## O fluxo antes da correção, e onde se perdia o cancelamento

```
Importar › «Cancelar importação»
  → ImportViewModel.CancelCommand → CancellationTokenSource.Cancel()
  → ImportViewModel.ImportAsync
      1. IBackupService.CreateAsync(token)                 backup antes da escrita
      2. CsvVaultImporter.ImportAsync(session, path, progress, 200, token)
           a. ReadSessionProjectionsAsync(token)           chaves já no cofre (repetidas)
           b. SessionVaultService.ImportEntriesAsync(rows, token)
                → coordenador (token) → VaultSession.RunWithAccessAsync (token + bloqueio)
                → VaultService.ImportEntriesAsync: await foreach rows.WithCancellation(...)
                     grava lotes de 200; no fim grava o lote pendente
           c. new ImportReport(..., Cancelled, ...)
  → ImportViewModel: Imported, SkippedDuplicates, TotalInFile, ResultSucceeded, ResultSummary
  → passo Resultado e aviso breve
```

A informação perdia-se em dois sítios:

1. **`CsvVaultImporter.Rows` (2 b).** O ciclo era
   `while (!cancellationToken.IsCancellationRequested && records.TryReadRecord())`. Com o token
   cancelado, a enumeração **terminava como um fim de ficheiro normal**: não havia exceção, a escrita
   gravava o lote pendente e devolvia o total. `Cancelled` só ficava verdadeiro dentro de um
   `catch (OperationCanceledException)` a que este caminho nunca chegava. Resultado: «N entradas
   importadas · de M linhas», como se tivesse terminado.
2. **`ImportViewModel.ImportAsync` (1).** Cancelar durante o backup antes da escrita lançava
   `OperationCanceledException`, que caía no `catch (Exception)` final: «A importação falhou por uma
   razão inesperada».

Havia ainda um terceiro problema, menor: o `catch (OperationCanceledException)` do importador apanhava
qualquer cancelamento, incluindo o do token da sessão quando o cofre bloqueia — um erro real podia
aparecer como «cancelada».

## A semântica que fica

- **Parar:** `Rows` verifica o token **antes de ler cada registo**. Assim que o observa, marca que parou
  por cancelamento e termina; nenhuma linha a mais é lida, mapeada ou contada. Não é uma exceção: as
  linhas já lidas são reais.
- **Sem rollback:** a escrita vê o fim da entrada, grava o que já tinha e devolve. O que entrou fica.
  As linhas lidas e aceites antes do cancelamento são gravadas (não se perde meio lote), por isso
  «importadas» é sempre o que está no cofre.
- **Resultado estruturado:** o `ImportReport` já existente, com `Cancelled = true` e os números reais
  (processadas, importadas, repetidas, rejeitadas). No view model, `ImportOutcome` distingue
  `Completed`, `Cancelled` e `Failed` (este último com `LoadError`, pelas exceções de sempre).
- **Exceções:** `OperationCanceledException` só conta como cancelamento quando é o token do chamador
  (antes da primeira linha, ou à espera do coordenador). Um token cancelado pelo bloqueio do cofre ou
  pelo encerramento continua a propagar como erro. No view model, cancelar durante o backup é um
  cancelamento com zero importadas.
- **UI:** «Importação cancelada» e «Foram importadas 237 entradas antes do cancelamento. Essas ficam no
  cofre.», seguido de linhas lidas, repetidas e não importadas. O ícone e o aviso breve são de aviso,
  nunca de sucesso.

O `ApplyChosenRowsAsync` (substituir repetidas) tem o mesmo padrão de paragem silenciosa, mas não tem
botão de cancelar na interface; ficou fora desta fase.

## Testes (dados sintéticos)

| Pedido | Teste |
|---|---|
| Cancelar antes da primeira linha | `CsvImportCancellationTests.CancellingBeforeTheFirstRowImportsNothingAndSaysCancelled`; `ImportPageTests.CancellingBeforeTheFirstRowSaysNothingWasImported`; `CancellingDuringThePreImportBackupIsACancellationNotAFailure` |
| Cancelar durante uma importação | `CancellingDuringAnImportStopsAtTheTokenAndReportsTheRealCounts` |
| Cancelar depois de entradas gravadas | `EntriesPersistedBeforeTheCancellationStayInTheVault` (lotes de 10); `ImportPageTests.CancellingAfterSomeEntriesShowsACancelledPartialResult` (237) |
| Repetidas/rejeitadas já contadas | `DuplicatesAndRejectionsCountedBeforeTheCancellationAreKept` |
| Operação normal continua a ser sucesso | `AnImportThatIsNotCancelledStillCompletes`; `ACompletedImportAndARealErrorKeepTheirOwnOutcomes` |
| Erro real diferente de cancelamento | `AnUnrecognisedFileIsStillAnErrorWhenTheTokenIsCancelled`; `ALockDuringTheImportIsAFailureNotACancellation`; `ACompletedImportAndARealErrorKeepTheirOwnOutcomes` |
| Nenhuma linha depois do token | `CancellingDuringAnImportStopsAtTheTokenAndReportsTheRealCounts` (o total pára exatamente na linha em que se cancelou; zero relatórios de progresso depois) |
| Relatório/UI de importação parcial | `CancellingAfterSomeEntriesShowsACancelledPartialResult` e o render `Importar-cancelada` em todos os tamanhos |

Os quatro testes de cancelamento do importador falham contra o importador antigo (verificado).

## Também nesta fase (apresentação, commits separados)

- **Pastas:** «A mudar…» no cabeçalho enquanto a mudança de nome está mesmo a correr — depois do
  diálogo, só se demorar (175 ms, como os outros botões), e some no sucesso e no erro. A lista e a
  pesquisa continuam usáveis.
- **Importar:** sem diálogo de confirmação. O passo Confirmar é a confirmação explícita, e
  `ImportCommand` só pode correr a partir dele. A confirmação de substituir repetidas (outra decisão)
  fica.

## Commits

| Commit | O quê |
|---|---|
| `53e4c09` | fix(import): uma importação cancelada é reportada como cancelada |
| `3a1614e` | fix(ui): Importar mostra uma importação cancelada como cancelada |
| `106bdf1` | fix(ui): Pastas volta a dizer «A mudar…» enquanto muda o nome |
| `e8235d6` | refactor(ui): Importar confirma só no passo Confirmar |

## Validação

Release em `e8235d6` com a working tree limpa:

| Passo | Resultado |
|---|---|
| `dotnet build PocketVault.slnx -c Release` | 0 erros, 1 aviso já conhecido (xUnit1025) |
| PocketVault.UnitTests | 808 passaram (eram 804) |
| PocketVault.IntegrationTests | 207 passaram (eram 200; +7 de cancelamento) |
| PocketVault.Creator.UnitTests | 101 passaram |
| PocketVault.Creator.IntegrationTests | 55 passaram, 1 ignorado (volume exFAT) |

**Smoke de performance** (não é A/B): importar 1 000 linhas sintéticas pela página, 5 corridas no mesmo
host — 187, 188, 190, 192, 192 ms (mediana 190 ms), todas com 1 000 importadas e sem erro. Fica na mesma
ordem dos ~300 ms da fase 4 (abaixo, por variação da sessão; a verificação por linha é uma leitura de um
booleano). Brutos: `PocketVault-Perf\results\fase41-smoke.jsonl`, script `run-fase41-smoke.sh`. O harness
passou a avançar até ao passo Confirmar antes de importar, quando a página tem passos.
