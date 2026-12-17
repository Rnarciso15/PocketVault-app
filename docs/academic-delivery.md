# Entrega académica — matriz de evidência

| Cofre Web demonstrativo | criar, editar, pesquisar, categorizar, marcar favorito, gerar e copiar credenciais sintéticas, bloquear | Etapa 3S: adaptador em memória guarda envelopes cifrados; BrowserCore e testes CRUD/CAS | demonstração local efémera; não prova persistência, integração HTTP, deployment, revisão visual ou uso com dados reais |
| Cofre Web local | criar e reabrir entradas/notas sintéticas em `/vault-local`; somente header/envelopes cifrados em IndexedDB | Etapa 3T, ADR-0057 e testes Node fake-indexeddb; rota Web Integration | browser real/reload/fechar-reabrir não verificados; sem backup/recuperação, documentos, sync ou dados reais |

Este documento organiza a demonstração e o relatório a partir de factos verificáveis. Não substitui os gates
operacionais de `ADR-0044` nem autoriza dados reais.

| Tema | Demonstração com dados sintéticos | Evidência no repositório | Limite a declarar |
|---|---|---|---|
| Cofre local | criar, bloquear, reabrir; entradas, notas e documentos offline | testes Core/Integration e `docs/vault-format.md` | host comprometido não é protegido |
| Segurança | endpoint HTTPS portátil, bearer revogável sob VEK, lock cancela rede | ADR-0038, invariantes e testes de ciclo | header partilhado não muda com a password local |

| Auto-Update Desktop | validar a falha segura do handoff e preparar um ciclo HTTPS loopback isolado com feed e pacote sintéticos | ADR-0057, `docs/testing/DESKTOP_AUTO_UPDATE_REPORT.md`, `docs/testing/DESKTOP_AUTO_UPDATE_VM_PROCEDURE.md`, regressões Unit | validação local não exercita Inno nem substitui uma VM descartável; não apresentar o teste de processo/fixture como instalação E2E validada |

| Persistência — quota Cloud | helper SQL partilhado, SQL DATALENGTH, transação por conta, retry 1205 limitado, quota/upload benchmark LocalDB, SQLite async e tokens por camadas | [Auditoria de persistência](persistence-audit-2026-10-24.md), [Auditoria B1 de resiliência](B1_RESILIENCE_PERFORMANCE_AUDIT.md), ADR-0042, `CustomerAccountQuotaTests`, `SqlServerCloudPersistenceBenchmarkTests`, `SqlServerCommercialCatalogReadBenchmarkTests`, `AsyncRelayCommandTests`, `WindowsIntegrationViewModelTests`, `DocumentUploadCleanupHostedServiceTests` | uploads completos LocalDB c100 sem 1205, mas reserva distinta teve uma vítima após retries e P99 ~1,20 s; não extrapolar para host; testes por projeto passaram (354 Integration +4 ignorados, 1 283 Unit, 305 Web); Ctrl+C live, plano/IO e shutdown máximo não medidos |
| Persistência | SQL explícito, migrações e fronteiras por adaptador | ADR-0042 e testes SQLite/PostgreSQL | outro fornecedor/host não é suportado ainda |
| Recuperação | backup/restauro local e procedimento para recuperar a cópia Server `.age` num ambiente isolado | `docs/web-backup.md`, `docs/backup-recovery-evidence-template.md`, `scripts/web-backup-g4.ps1`, `scripts/web-backup-offsite.ps1`, `scripts/web-restore-drill.ps1` | ensaio da cópia off-host e recuperação operacional ainda não executados no ambiente real; `Vault:WritesEnabled` fica desligado |
| Contas e direitos Cloud | testes sintéticos de isolamento entre duas contas, direitos revogados e quotas concorrentes em records/documentos | [Fase B1](cloud-rights-quota-phase-b1-2026-10-24.md), `CustomerAccountIsolationHttpTests`, `CustomerAccountEntitlementHttpTests`, `CustomerAccountQuotaTests`, `CustomerAccountQuotaHttpTests` | fonte runtime de direitos ausente; registo/billing/Família runtime fechados; fixtures LocalDB não demonstram produção; sem revisão independente |

## Roteiro curto

1. Mostrar o estado Alpha e o aviso de dados sintéticos.
2. Criar uma entrada e um documento no Desktop offline; bloquear e reabrir.
3. Registar a instalação com código TOTP sintético e executar uma ronda explícita de sync.
4. Mostrar no Web o ciphertext já sincronizado e explicar que a password/VEK não saem do cliente.
5. Simular conflito de entrada/nota/documento e escolher uma resolução explícita. Nos documentos, mostrar que os casos
   que criam outra identidade recifram em streaming e confirmam o conteúdo antes de publicar os metadados.
6. Mostrar o relatório de testes e os limites: restauro real, Production e distribuição pública permanecem bloqueados.

## Estrutura mínima do relatório

Problema e requisitos; arquitetura e Clean Architecture; modelo de ameaças; formato criptográfico; persistência Code
First; sync/offline e conflitos; testes/evidência; limitações e trabalho futuro. Referenciar ADRs por decisão e
`current-status.md` por estado, evitando apresentar objetivos como funcionalidades entregues.

> **Atualização Auto-Update — 2026-10-24:** resultados finais desta retoma: Unit 1322/1322, Integration 354 aprovados/4 skips opt-in, regressões P2/P3 22/22, update integrity 18/18 e build Release `-m:1` passaram. O cenário symlink terminou por skip interno devido a falta de privilégio no runner e não validou o percurso reparse. Revisão independente read-only confirmou as correções de dispatcher WPF, timeout, cleanup e preparação E2E. O ciclo real Inno/relançamento/reabertura em VM descartável permanece BLOCKED; não apresentar a preparação smoke como validação E2E.

## Evidência técnica — cancelamento de inscrição TOTP — 2026-10-24

**Tipo:** implementação e validação local sintética. **Contexto:** o lock limpava outras páginas, mas mantinha o estado de inscrição TOTP não confirmada no modelo de Segurança. **Alternativas:** manter o estado até nova entrada na página; ou limpar no ciclo de lock e cancelar operações pendentes. Foi adotada a segunda, em alinhamento com o limite de sessão existente. O segredo binário temporário é zeroizado e resultados tardios de sessões invalidadas não atualizam a interface. **Verificação real:** filtro `SecurityPageTests|ShellSecondFactorTests`, 19/19, e build Release da solução, 0 avisos/erros. **Limitações:** suite global não executada nesta etapa; as strings temporárias não podem ser zeroizadas pelo runtime .NET; revisão restante dos comandos de preferências e auditoria de cancelamento pendente. Regressão: `LockingTheVaultDiscardsPendingTotpEnrolment`.

Continuação da mesma auditoria: a UI de entradas encaminha cancelamento para leitura, criação, atualização, eliminação e rename, e cancela comandos ao limpar a página. Mutação confirmada ainda atualiza a projeção se a sessão permanece ativa. Build Release solução: 0 avisos/erros; Unit completa: 1 272/1 272. Esta suite não valida as quatro falhas de integração Web nem fecha o gate global.

## Evidência — SQL B1, leases, cleanup e operações WPF — 2026-10-24

**Tipo:** implementação e validação local sintética, com revisão independente de leitura. **Contexto:** o benchmark de quota encontrou deadlocks 1205; ensaio de perda de sessão durante PUT confirmou a ordenação Abort/filesystem; revisão adicional identificou cleanup de reserva órfã vulnerável a reutilização de identidade após lease perdida, atualizações concorrentes do atalho WPF e execução de manutenção capaz de parar o host por erro de descoberta.

**Alternativas e decisão:** diminuir isolamento ou serializar todas as contas teria alterado invariantes e foi rejeitado; foi adotado retry da transação inteira apenas para SQL 1205, com novas verificações e até três tentativas. Para órfãos, revalidar metadata sob filesystem lock sozinho ainda deixava `Begin` a inserir uma row enquanto esperava esse lock; a sequência final adquire app-lock e reservation row por conta, protege o key-range ausente em transação serializable e só então elimina a pasta e liberta a reserva expirada. WPF serializa alterações de preferência e desativa a checkbox/comandos concorrentes durante Remove/Repair. Hosted cleanup executa uma ronda inicial e contém erros transitórios sem conteúdo de exceção.

**Verificação observada:** regressões SQL/WPF foram vermelhas antes das correções; `Killing_the_sql_upload_lease_during_put_keeps_abort_serialized_with_filesystem_write` passou contra SQL LocalDB descartável. Regressão de reutilização observa um pedido `APPLICATION` em espera no DMV, completa cleanup e depois cria/commita novo upload sem apagar o chunk. O filtro combinado quota+cleanup hosted passou 12/12; a regressão separada da reserva ativa passou 1/1; WindowsIntegrationViewModel passou 11/11. Benchmark LocalDB final passou 1/1 a concorrência 100: um 1205 não resolvido em reserva distinta, zero em uploads completos/timeouts/resíduos; P99 de reserva/libertação ~1,20 s. Restore/build Release sequenciais passaram; suites por projeto: ClipboardGuard 12, Integration Desktop 354 +4 ignorados, Unit 1 283 e Web Integration 305. Revisão independente final não encontrou problema acionável na sequência transacional.

**Limitações:** LocalDB não representa o SQL Server alojado; CPU não inclui processo SQL, alocações são aproximação. O teste de cleanup cobre a concorrência de reserva que espera pela app-lock, não termina à força a sessão dentro dessa operação. Auditoria global de tokens, reparação durante encerramento do Desktop e limites máximos de compensação continuam pendentes. Sem dados reais, migração operacional, commit, push ou deployment.

Em Favoritos/detalhe, comandos enviam o token até leitura por ação, clipboard, mudança de favorito, edição e website; limpar a página cancela os comandos. Clipboard usa sinal ligado à sessão. **Validação real:** testes focados 25/25, build Release solução sem avisos/erros e Unit completa 1 272/1 272. Suite global não repetida após este incremento.

## Evidência — cancelamento TOTP, Dispatcher e uploads Cloud — 2026-10-24

**Tipo:** implementação local sintética e revisão independente de leitura. **Contexto:** foram encontrados riscos de confirmação TOTP não cancelada, updates WPF fora do Dispatcher, Abort/cleanup antes do lock de filesystem, compensação de Begin baseada em estado antigo, temporários órfãos e drift de schema ocultado pelo histórico.

**Alternativas consideradas:** manter confirmação após Cancelar; cancelá-la e reler o estado autoritativo ao terminar; marshal explícito de cada propriedade ou capturar contexto WPF removendo `ConfigureAwait(false)`; marcar SQL primeiro ou manter a transição condicional dentro da exclusão de filesystem partilhada; tolerar temporários ou limpá-los sob lock; validar apenas nomes ou um contrato B1 com constraints e índices exatos. Implementadas a cópia/zeroização do segredo, cancelamento/reconciliação, captura natural de Dispatcher, lock partilhado e validação contratual comum.

**Estado e limites:** as alterações não mudam criptografia, formato de dados ou migrations. O caminho de Abort/cleanup preserva ordenação sob perda da lease SQL se a operação de disco mantiver o lock do filesystem. A regressão testa a barreira filesystem e há um teste HTTP para falha de inicialização; não foi terminado à força um processo SQL real no meio de PUT. A revisão independente final não encontrou outro defeito acionável, mas a perda de lease permanece limitação de validação empírica.

**Testes executados:** Segurança/segundo fator e Server/conflict, 35/35 e 25/25; SQL migration/Begin, 13/13; filtro anterior de upload/quota/filesystem/schema, 40/40. Suite global anterior aos últimos patches passou ClipboardGuard 12/12, Integration Desktop 354 aprovados/4 ignorados, Unit 1 276/1 276 e Web Integration 294/294; é necessária repetição após os patches finais. SQL apenas LocalDB descartável. Regressões nomeadas: `CancellingTotpConfirmationCancelsTheInFlightPersistence`, `LoadingConflictsAfterAnAsyncReadMutatesTheCollectionOnTheWpfDispatcher`, `Conditional_abort_transition_waits_for_an_in_flight_chunk_publication`, `Failed_disk_initialization_does_not_abort_an_upload_whose_row_was_created`, `Applied_migration_history_rejects_a_semantically_weaker_quota_check` e `Invalid_activity_index_does_not_record_the_migration_as_applied`.

**Continuação e resultado final:** a revisão WPF encontrou ainda atualizações de erro tardias e uma race em que `ReloadFromVaultAsync` podia terminar antes de um segundo save enfileirado. O código foi corrigido para suprimir status fora da geração ativa, propagar cancelamento, manter uma Task estável através das gravações subsequentes e aguardar a conclusão no reload. Teste com duas gates independentes passou com a regressão de lock/falha. A revisão independente não encontrou novo achado. Restore, build Release e suite global final passaram: ClipboardGuard 12/12; Integration Desktop 354 aprovados/4 ignorados; Unit 1 280/1 280; Web Integration 299/299. `git diff --check` sem erros, apenas avisos do Git sobre LF/CRLF. O processo não simulou terminação real da sessão SQL durante PUT e não mediu carga/latência. Nenhuma escrita operacional/remote ou commit foi feita.
