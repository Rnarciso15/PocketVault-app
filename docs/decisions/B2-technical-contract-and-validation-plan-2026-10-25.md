# PocketVault — B2: contrato técnico e plano de validação

**Data:** 2026-10-25
**Estado:** proposta técnica para aprovação; não implementada nem validada por testes.
**Âmbito:** B2, quota Cloud individual Pro e ciclo de uploads documentais. A quota agregada Família permanece na Fase E e não integra este contrato individual.

## 1. Decisões aprovadas e estado

| Tema | Estado | Regra registada |
|---|---|---|
| Capacidade Pro individual | Confirmada pelo proprietário | 5 GB decimais = **5 000 000 000 bytes** por AccountId. Não está ativa no runtime. |
| Família | Fase E | 10 GB decimais para cinco contas totais é direção de produto; quota familiar, memberships e convites não pertencem à B2. |
| Identidade e autorização | Obrigatório, aceite na B1 | AccountId deriva da identidade autenticada no servidor; Owner/membership é verificado antes de reader/store; entitlement continua fail-closed. |
| Fonte de entitlement | Comportamento aprovado atual | `NoCloudEntitlementSource` permanece na composição normal; testes podem usar fonte sintética. |
| Desktop offline | Obrigatório | Uso local Free/Lifetime não depende de conta, rede, entitlement ou quota Cloud. |
| Downgrade | Decisão expressa | Não apagar automaticamente dados. Bloquear novas escritas que excedam a capacidade efetiva, após política de entitlement aprovada. |
| Janela pós-termo | Pendente para Fase D | Manter 30 dias de leitura/exportação Web como requisito provisório; não declarar implementado/final. Retenção continua sem alteração até decisão expressa. |
| Contrato de bytes, leases, reservas e recuperação | Proposta deste documento | Requer aprovação, implementação e ensaios antes de se tornar contrato efetivo. |
| 24 horas e vida máxima | Pendente | 24 h de inatividade é hipótese inicial. Qualquer prazo absoluto é candidato para validação, não regra comercial aprovada. |

Valores de 5/10 GB não devem ser confundidos com GiB binário. Preços, elegibilidade e direitos efetivos não são alterados por este documento. B1 tecnicamente aceite não equivale a validação operacional; Etapa 3A.1 de preservação continua pré-requisito separado, ainda sem evidência de conclusão nesta execução.

## 2. Contrato individual de contabilização — proposta

### 2.1 Unidade, versão e fonte de verdade

- Capacidade e consumo são inteiros não negativos em bytes (`bigint` SQL / `long` .NET), sem `float`, arredondamento ou conversão repetida.
- Definir `MeasurementVersion` como versão explícita do algoritmo de medição. Cada ledger e reserva identifica a versão usada; alteração de formato/regra exige nova versão, reconciliação e plano de compatibilidade, sem reescrever ciphertext.
- Medir bytes lógicos de dados Cloud persistidos, através de representação canónica definida pela aplicação. Não usar `Content-Length` ou tamanhos declarados pelo cliente como valor final contabilizado; usar conteúdo validado e tamanho canónico no servidor.
- Contar uma vez cada objeto lógico persistido, mesmo quando a implementação tem uma cópia SQL e outra no filesystem. Excluir overhead físico variável de SQL, índices, fragmentação, backups, logs e réplicas de infraestrutura; esses custos requerem limites operacionais próprios.
- A fonte materializada (records/metadata/chunks e versões retidas) permite recalcular o consumo. O ledger/reserva serializa decisões e acelera consultas; não substitui a reconciliação.

### 2.2 Categorias incluídas

Contar, segundo codificação canónica definida e testada:

1. Registos cifrados, incluindo bytes de envelope/cabeçalho persistidos como parte do payload lógico.
2. Metadata opaca de documento persistida, incluindo header cifrado e campos necessários à leitura/sync.
3. Bytes efetivamente persistidos de cada chunk cifrado. O contrato existente permite até 250 MiB em claro, 250 chunks e chunk cifrado até 1 MiB + 94 bytes; estes máximos não significam que a quota permita reservar o documento.
4. Todas as versões ainda persistidas e retidas, sem contar a versão nova em duplicado se a transição substitui atomicamente a mesma identidade lógica.
5. Tombstones e metadata de sincronização enquanto necessários a clientes/cursors offline e ainda persistidos.

Não contar pedidos falhados/rejeitados, buffers, temporários não publicados após remoção confirmada, chaves idempotentes ou rows internas de contabilidade. Uma operação de GC só reduz consumo depois da elegibilidade de retenção/sync aprovada e confirmação durável de remoção.

O contrato precisa de fixar os bytes exatos de cada serialização (incluindo encoding/campos persistidos) antes de codificar a versão 1. Não somar colunas duplicadas do mesmo objeto, nem inferir tamanhos de disco por `FileInfo.Length` quando a fonte canónica for outra representação.

### 2.3 Reserva e concorrência

- Reservas são duráveis em SQL Server, atribuídas ao AccountId derivado no servidor. Nenhuma reserva/listagem é consultada antes de autenticação, Owner e entitlement válidos.
- Cada escrita executa atomicamente a verificação `committed + active_reserved + requested <= capacity` e cria/atualiza a reserva/ledger na mesma fronteira SQL que impede concorrência de ultrapassar a capacidade. Usar transações/locks ou atualização condicional account-scoped, não locks em memória.
- Record: conhecer o payload recebido e validado permite reservar exatamente o delta canónico antes de o tornar visível; a mutação, ledger e resultado idempotente devem confirmar-se numa única transação SQL.
- Documento: reservar, antes do primeiro chunk, um teto cifrado calculado de forma determinística a partir dos bytes/chunks máximos autorizados. O teto não vem apenas de valores declarados. Reserva fica associada a `(AccountId, vaultId, contentId, operationId)`; chunks reduzem o saldo disponível incrementalmente ou permanecem cobertos pela reserva total. No commit, converter o teto em bytes reais medidos e libertar sobra atomicamente. Abort/expiração só libertam a reserva lógica após transição durável para estado terminal.
- Substituição: manter a versão antiga contabilizada até nova versão e metadata estarem duráveis e a promoção lógica ser confirmada. Se versões antigas forem retidas, somam ao uso.
- Falha SQL antes do commit: a operação não é aceite e não pode publicar um sucesso. Falha/resposta perdida depois do commit: repetir deve resolver o estado já confirmado, nunca cobrar novamente.
- Sem capacidade: negar antes de efeitos duráveis; preservar o contrato HTTP existente ou aprovar explicitamente o novo código. Limite de tamanho de operação e capacidade restante são causas distintas; códigos propostos ficam sujeitos a compatibilidade e não devem revelar objetos de outra conta.

### 2.4 Idempotência e recuperação

Estados propostos: `InProgress` com `operationId`, fingerprint, owner da tentativa/fencing token e deadline recuperável; `Complete` com resultado pequeno sem conteúdo sensível; `Abandoned`/removido apenas quando se provou que nenhum efeito persistente foi confirmado. A chave é escopada por AccountId/vault/operação, e fingerprint diferente é conflito. Respostas/replays não guardam ciphertext.

Contrato de recuperação detalhado na matriz da secção 4. Regra central: não apagar uma chave `InProgress` por idade enquanto o efeito possa ter sido confirmado; reconciliar a operação durável primeiro. Uma operação cuja mutação e idempotência não partilham a mesma transação tem de ser resolvida por `operationId`/estado de negócio antes de retomar, concluir ou abandonar. `Complete` pode ser purgado após retenção aprovada; não tem o poder de alterar a mutação original.

O estado atual (`IdempotencyGate`/`SqlServerIdempotencyStore`) separa Begin, efeito e Complete; `PurgeAsync` apaga por idade e o gate trata exceções como Abandon. É uma limitação observada, não uma garantia de recuperação do contrato proposto. Não migrar essa semântica implicitamente: qualquer alteração do replay (incluindo 409 incompleto) precisa de testes e revisão de compatibilidade.

### 2.5 Downgrade e clientes offline

- Não apagar nem reduzir automaticamente conteúdo persistido no downgrade.
- Depois da decisão comercial de D e da atualização server-side de entitlement, negar novas escritas quando `committed + reserved` excede a nova capacidade. Libertar quota somente por eliminação explícita ou GC autorizada e segura.
- Sem decisão de D, não definir se leitura/exportação Web pós-termo é permitida; os 30 dias permanecem pendentes. A negação Cloud continua fail-closed.
- Cliente Desktop continua a guardar, abrir, exportar e sincronizar localmente segundo o estado local e a fila existente; falha/negação Cloud não elimina outbox, cursor, drafts nem conteúdo local. A sincronização Web pode ficar pendente sem afetar o cofre local.

## 3. Lease de uploads: alternativas e recomendação

O estado atual grava `created_utc` no Begin e seleciona stale por esse instante, sem timestamp de atividade. A transição SQL `Uploading → Committed/Aborted` arbitra Commit/Abort/Cleanup, mas Chunk lê `Uploading`, escreve em disco sem serialização comum e não renova atividade. Ver [auditoria read-only](B2-upload-reservation-lifecycle-audit-2026-10-25.md).

| Critério | A. Serialização transacional por row SQL | B. Claim durável com fencing/expiração |
|---|---|---|
| Mecanismo | Todos os Chunk/Commit/Abort/Cleanup adquirem a mesma row/lock SQL e verificam estado dentro da serialização; Cleanup ainda revalida prazo no lock. | Claim SQL durável com token monotónico/geração e prazo. Operação trabalha fora da transação; finalização só é aceite com token atual e estado compatível. |
| Múltiplas instâncias | Correto se todas usam a mesma base SQL e lock/transação; nenhum lock local é autoridade. | Correto para coordenação SQL, se todo efeito final respeita fencing. Token não pode ser apenas verificado antes de escrever em disco. |
| Chunk vs Abort/Cleanup | Lineariza por row; o delete só começa depois do Abort commitado e o chunk não pode terminar sucesso após perder o lock/estado. | Rejeita finalização com token obsoleto; staging por geração é necessário para impedir worker antigo de publicar/alterar dados depois de perder claim. |
| Commit até 250 MiB | Opção simples pode manter transação/lock durante scan de até 250 MiB e filesystem; risco de lock longo, timeout e contenção. Alternativa: validar fora e revalidar uma geração/manifest hash sob lock curto, mas isso requer versionamento do conjunto de chunks. | Claim evita lock SQL durante scan, mas exige token, geração/staging isolado, validação de manifest e reconciliação dos resultados de workers stale. |
| Duração e deadlock | Lock longo eleva espera/deadlock e acopla transação SQL a I/O. Limitar lock scope, ordem consistente de locks, timeout e medir; erro explícito/retry idempotente apenas quando contrato permitir. | Transações curtas reduzem lock hold; há mais estados e corridas de claim/expiry/fencing a provar. |
| Crash recovery | SQL rollback liberta locks; row permanece no estado durável. Após reinício, cleanup retoma por estado/lease e reconciliação do diretório. | Claim expira e pode ser tomado; worker antigo precisa ser incapaz de publicar. Staging por token deixa órfãos recolhíveis; decisão de takeover e GC tornam-se parte do protocolo. |
| MonsterASP/SQL Server | Usa primitives padrão de SQL Server, sem serviço novo. Validar isolamento/locks e timeout no SQL Server descartável com perfil semelhante ao host. | Também pode usar SQL Server puro; depende mais do schema/queries e de garantias de filesystem persistente do host. Não requer Redis/queue. |
| Complexidade | Menor e mais fácil de rever; risco operacional depende da duração do lock na verificação integral. | Maior: fencing efetivo, tokens monotónicos, staging por geração, takeover e GC. |

**Preferência para primeira implementação:** A, como menor desenho que fornece serialização forte em SQL Server. Não aprovar a implementação de Commit que mantenha lock durante scan sem benchmark. Primeiro ensaiar a operação atual de tamanho máximo com filesystem descartável e SQL Server descartável. Para reduzir lock, preferir validação fora da transação + uma versão/generation monotónica dos chunks, seguida de validação condicional curta que confirme que o conjunto não mudou e promova Commit. Se a infraestrutura atual não permitir provar essa condição com alteração pequena, manter serialização A e impor timeout/falha fechada; não publicar sucesso parcial. Migrar para B apenas se medições reprovarem A e existir staging separado por fencing token comprovado.

### Prazos candidatos

- **Inatividade:** 24 horas a partir da última atividade válida confirmada em SQL; Begin define a primeira expiração. Somente chunk persistido com sucesso (incluindo replay byte-a-byte do mesmo bloco já persistido) pode renovar. Pedido inválido, conflitante, oversized, negado, erro de disco, GET, commit incompleto ou chamada sem progresso não renova. A janela permanece proposta até decisão explícita.
- **Vida absoluta:** recomendar um cap finito para upload/reserva, para impedir retenção indefinida por progresso lento. Candidato de benchmark: 7 dias desde Begin, não extensível por chunks; valor comercial/operacional pendente de aprovação. Ao atingir limite, transição terminal sob a mesma serialização, com reserva libertada só após confirmação SQL e diretório enfileirado para cleanup. Confirmar compatibilidade com upload interrompido, Desktop e operação real antes de fechar valor.
- Toda comparação usa UTC do SQL Server como autoridade. `created_utc` é imutável; `last_activity_utc`/`lease_expires_utc` são colunas distintas. Seleção do sweep é hint; transição verifica novamente lease, estado e generation atomicamente.

## 4. Matriz de falhas e idempotência — proposta

| Fronteira de falha | Estado/risco observado | Comportamento contratual proposto e retry |
|---|---|---|
| Chave reservada; crash antes de Begin SQL | `InProgress` pode ficar sem efeito. | Recovery consulta operação por idempotency key/fingerprint. Se prova que não existe mutation/reservation associada, takeover com token atual ou Abandon; não esperar purge indefinido. Mesmo key pode prosseguir; fingerprint diferente conflito. |
| Begin SQL commitado; crash antes de mkdir | Row/reserva pode existir sem diretório. | Retry com mesma key descobre mesma operation row e cria/repara diretório staging determinístico antes de `Complete`; não cria segunda reserva. Reconciliação deteta row sem dir. Se diretório não puder ser criado, manter estado recuperável/cleanup pendente e não responder sucesso. |
| Crash após criar diretório | Estado SQL pode ser Uploading; dir vazio. | Mesmo retry reutiliza idempotentemente diretório contido/identificado por operationId. Cleanup segue lease; não apagar se operação ainda ativa. |
| Crash durante write antes rename | `.tmp` pode ficar; chunk final não existe. | `.tmp` identificável por upload/índice/tentativa, nunca lido como chunk. Retry escreve nova tentativa; sweeper remove temporário expirado depois de provar que não há writer ativo/claim. Não limpar pela simples idade sem coordenação. |
| Crash após rename de chunk antes de lease SQL | Bytes existem mas atividade/reserva pode não estar refletida. | Mesmo chunk retry compara bytes; match permite confirmar lease/estado sob lock, mismatch conflito. Se upload tornou-se Aborted, não devolver sucesso; cleanup remove staging. Reconciliador deteta bloco fora do manifesto/estado. |
| Commit SQL confirmado; crash antes de `Complete`/resposta | Mutation está aplicada, chave pode estar InProgress. | Operação/recurso guarda `operationId` e resultado suficiente; retry consulta estado e sintetiza o mesmo sucesso sem repetir consumo. Ledger e promoção Committed confirmados na mesma transação SQL. |
| Crash depois do efeito filesystem e antes da transação de Commit | Blocos estão staging; estado SQL continua Uploading. | Commit repetido revalida conjunto/hash. Se os bytes e header correspondem, termina a promoção; se expirou/Abort ganhou, nenhum sucesso e cleanup remove staging após state terminal. |
| Commit incompleto (`409`) | Atual gate guarda 409 como Complete; mesma key repete 409 mesmo após chunks faltantes. | Proposta: classificar “ainda incompleto” como resultado não-terminal, não consumir a chave; mesma key/fingerprint pode reavaliar após novos chunks. Conflito definitivo (manifest/hash/header incompatível) é terminal. Alteração de contrato exige compatibilidade explícita e testes. |
| Mesma chave após resposta perdida | Efeito pode ou não ter sido confirmado. | Resolver por operationId/estado SQL. Se Complete, replay idêntico; se mutation durável, reconstruir Complete; se comprovadamente sem efeito, retomar; se ambíguo, manter recuperação e negar novo efeito até reconciliar. |
| Chave diferente após falha | Cliente pode tentar duplicar a operação. | Resource identity + CAS + unique constraints impedem duas mutations; reservation/ledger referencia mesma operação. Chave nova não contorna estado em andamento/terminal. O cliente deve usar mesma chave para retry lógico; endpoint responde conflito estável quando operação já tem outra chave. |
| Abandon/exception | Atual gate apaga qualquer status=0 ao capturar exception, mesmo que efeito possa ter ocorrido antes da exception. | Abandon só após prova transacional de zero efeito. Após ponto ambíguo, marcar recovery-required/lease da operação; não apagar key/reserva. Erros de `Complete` depois do efeito não devem chamar Abandon cego. |

Idempotency `Complete` não é usada para conteúdo cifrado: resultado pequeno (status/id/revisão); hash/fingerprint não inclui segredo em claro. Retenção de keys completas proposta em 24 h só após confirmar que clientes não repetem por mais tempo e que recurso de negócio impede duplicação após purge. InProgress tem deadline de recuperação, mas não pode ser purgada sem resolução do efeito.

## 5. Cleanup e reconciliação — proposta

1. Separar lifecycle state do upload (`Uploading`, `Committed`, `Aborted`) do estado de limpeza (`NotRequired`, `Pending`, `InProgress` com claim durável, `Complete`, `RetryableFailure`). Só transição SQL durável a `Aborted` torna diretório elegível a delete; committed e versões/tombstones retidas nunca entram no cleanup de upload.
2. Abort/Cleanup primeiro claimam e transicionam estado sob a serialização da row; liberam a reserva lógica na mesma transação terminal. Delete físico ocorre fora da transação. Marcar `Complete` somente após confirmar diretório ausente; falha grava tentativa/erro genérico e `next_retry_utc`, sem conteúdo sensível.
3. Sweep usa keyset/ordenação e `TOP(100)` como batch, mas executa ciclos até backlog ou budget/tempo da instância, com claim que permite múltiplos hosts. Nunca assumir que uma única ronda cobre backlog >100. Expor métricas de idade/contagem do backlog; não fazer work ilimitado no request.
4. `.tmp` usa nome/manifest que identifica upload, índice e geração. Recolher apenas se parent associado a estado Aborted/cleanup ou se lease/claim expirou com prova SQL de ausência de writer atual. Não remover `.tmp` só por idade se um processo legítimo ainda o puder escrever.
5. Diretórios sem row SQL e rows sem diretório são órfãos distintos. Reconciliador com dry-run identifica-os por IDs/contagens/tamanhos, sem ler/logar ciphertext. Diretório órfão só é removido depois de idade de segurança aprovada e confirmação em SQL que não existe operação ativa/claim; row órfã segue cleanup/Abort e reserva reconciliada. Nenhuma correção automática inicial: relatório/dry-run primeiro, reparação explícita e auditável depois.
6. Falhas de disco mantêm estado de limpeza pendente e tentativa recuperável. SQL não declara limpeza concluída nem quota física recuperada até ausência confirmada; a reserva lógica pode libertar-se depois do Abort durável para permitir nova escrita, enquanto bytes físicos órfãos permanecem contabilizados numa métrica operacional separada e alertável. Não confundir quota do cliente com disco ainda ocupado.
7. Limpeza de versões/tombstones exige decisão de retenção e prova de que clients/cursors elegíveis já receberam a alteração; preservar até lá. Não automatizar eliminação por downgrade.
8. Reconciliação calcula consumo canónico por AccountId/MeasurementVersion e compara ledger, reservas e recursos SQL/filesystem. Dry-run é default, não inclui conteúdo em relatório, quantifica drift e fornece IDs opacos. Reparo só após procedimento aprovado e deve ser idempotente; jamais aumentar capacidade ou conceder entitlement.

## 6. Plano de benchmarks sintéticos (não executado)

### Matriz

| Dimensão | Cenários |
|---|---|
| Concorrência por conta | 1, 2, 4 e 8 uploads por AccountId; repetir com quotas quase vazias e quase cheias. |
| Isolamento | uploads concorrentes em contas iguais e distintas; confirmar contenção apenas intra-account e zero overcommit. |
| SQL | conexões independentes; uma e várias instâncias Web apontando para SQL Server descartável comum, se disponível. LocalDB não substitui teste multi-host no SQL Server. |
| Tamanho | documentos pequenos, tamanhos medianos e próximo de 250 MiB/250 chunks; chunks sequenciais e paralelos apenas conforme clientes suportados. |
| Corridas | barreiras determinísticas para Chunk vs Commit, Chunk vs Abort, Chunk vs Cleanup, Commit vs Cleanup e dois cleanups. |
| Fault injection | matar processo após Begin SQL/mkdir/temp write/flush/rename/lease update/Commit SQL/Complete; falhas de disco e SQL antes/depois dos commits. Dados sintéticos apenas. |
| Recuperação | restart e sweeps repetidos; backlog de 1, 100, 101 e >1000; temporários, rows sem diretório e diretórios sem row. |
| Clientes | uploader Web e caller Desktop existente com retry, cancelamento, offline/reconexão; verificar outbox/cursor local inalterados. |

### Métricas e critérios objetivos

Registar por cenário: throughput (uploads e MiB/s), p50/p95/p99 de Begin/chunk/Commit/Abort, tempo de hold/wait de locks SQL, deadlocks/timeouts, CPU, working set e pico de memória, bytes de body simultâneos, disco livre/temporário e I/O, quantidade/idade de reservas, backlog/idade de cleanup, tempo de convergência após crash e contagem de divergências do reconciliador.

Critérios de segurança obrigatórios: zero overcommit; zero resposta de sucesso após estado terminal; zero eliminação de conteúdo committed/retido; zero reserva libertada duas vezes; zero operação ambígua abandonada sem recuperação; todos os cenários convergem após restart/cleanup; Desktop local permanece funcional. Critérios de desempenho: definir limites numéricos de latência, memória, espaço temporário e duração máxima de locks **antes de executar**, a partir dos limites reais do host/runtime e timeout HTTP/IIS; comparar 1/2/4/8 e escolher cap que passe carga e preserve margem. Sem orçamento do host/timeout confirmado, não inventar SLO numérico nem declarar quatro como aprovado.

## 7. Aprovações e gates para implementação

### Decisões já confirmadas

- Pro individual 5 000 000 000 bytes decimal; B2 não inclui quota Família.
- B2/D/E conforme `docs/product.md`; 30 dias pós-termo pendente de D; sem eliminação automática no downgrade.
- AccountId server-side, Owner, entitlement fail-closed, `NoCloudEntitlementSource`, SQL Server com migrações explícitas e nenhum DDL automático no arranque.
- Desktop offline preservado e criptografia/formato fora do âmbito.

### Aprovação/decisão ainda necessária

1. Aprovar versão e categorias canónicas do algoritmo de bytes, nomeadamente campos exatos de metadata, versões históricas e tombstones.
2. Aprovar o desenho A condicionado a benchmark ou selecionar B caso A falhe thresholds; aprovar lock timeout/thresholds derivados do host.
3. Aprovar 24 h de inatividade como regra e escolher/rejeitar candidato de 7 dias de vida absoluta; ambos são pendentes.
4. Aprovar semântica de `409` incompleto não-terminal e prazo de retenção/recovery das chaves idempotentes.
5. Aprovar critério de GC para `.tmp`, órfãos, versões e tombstones e processo manual de reparação após dry-run.
6. Aprovar cap de uploads simultâneos após benchmarks (1/2/4/8); não presumir 4.
7. Confirmar orçamento de memória/disco, HTTP/IIS timeout e alvo SQL Server descartável semelhante ao host.
8. Completar Etapa 3A.1 de preservação e confirmar baseline/ownership; não misturar WIP de outras worktrees.
9. Autorizar explicitamente implementação; esta proposta não é essa autorização.

## 8. Decisão de prontidão

**Contrato proposto:** suficientemente detalhado para revisão do proprietário, não fechado como contrato final enquanto as aprovações acima faltarem. A recomendação de lease é A como primeira opção por simplicidade e fencing nativo pela transação SQL; o benchmark de Commit de 250 MiB é gate obrigatório. B é fallback condicionado a medição e exige staging por geração, não apenas um token armazenado.

**GO/NO-GO para implementação futura:** **NO-GO neste momento.** A ausência de lease/quota funcional e as janelas de falha/idempotência são materiais; além disso, Etapa 3A.1, decisão de prazos, algoritmo versionado, compatibilidade de 409, budgets de performance e cap concorrente permanecem por resolver. Quando aprovados, a implementação pode começar numa autorização separada, apenas com SQL/filesystem descartáveis; não é necessário esperar uma infraestrutura Production real para desenvolver/testar, mas os gates de pré-produção/produção permanecem separados.

## 9. Estado Git e limites desta revisão

Antes: branch `ramo-interno`, HEAD `7870990c1ced5ae887b788e15629fadff6ad996a`, 66 entradas locais. Depois: mesma branch e HEAD, 67 entradas locais; a nova entrada é este relatório, enquanto outros documentos locais já estavam modificados/untracked no baseline. Alterações preexistentes preservadas. `git diff --check` passou sem erros; ficaram apenas avisos de conversão LF/CRLF em `docs/estado-atual.md`, `docs/handoff.md` e `docs/roadmap.md`. Nenhuma operação Git de integração/destrutiva, alteração de código, build, teste, SQL, migração, benchmark ou deploy foi realizada. Worktrees `cloud-rights-quota` e `customer-accounts` não foram modificadas; documentos ausentes não foram copiados.
