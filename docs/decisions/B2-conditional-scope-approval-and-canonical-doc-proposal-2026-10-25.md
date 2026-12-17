# PocketVault — B2: aprovação condicionada e propostas documentais canónicas

**Data:** 2026-10-25
**Estado:** decisões de direção registadas; contrato técnico ainda não validado por implementação. Texto de alteração canónica preparado para revisão, não aplicado.
**Worktree de análise:** `C:\Users\<user>\<pasta-local>`
**Branch / HEAD:** `ramo-interno` / `7870990c1ced5ae887b788e15629fadff6ad996a`

## 1. Sumário executivo

Registo as instruções do proprietário de 2026-10-25 como **aprovação condicionada da direção B2**, não como autorização para começar implementação nem como evidência de que o contrato técnico funciona. A direção é:

- **B2:** área de conta, apresentação de direitos decididos no servidor e quota individual Cloud.
- **Fase D:** Stripe, billing, subscrições e decisões comerciais de expiração/downgrade.
- **Fase E:** memberships, convites e quota agregada Família.
- **Capacidades:** Pro 5 GB decimais = 5 000 000 000 bytes; Família 10 GB decimais = 10 000 000 000 bytes; cinco contas no total com o titular; Free e Lifetime Local sem capacidade Cloud incluída.
- **Fora da B2:** extensão local, PVCE, recuperação de chaves/conteúdo e alterações criptográficas.

A base do contrato de quota é contabilização lógica e versionada de bytes persistidos, reservas transacionais por AccountId, idempotência, isolamento, reconciliação e recuperação explícita de falhas SQL/filesystem. Continua por provar em testes e em cima do store atual. `NoCloudEntitlementSource` permanece fail-closed; não há autorização para ativar Cloud real.

A especificação canónica de 2026-10-22 não foi modificada. Este relatório inclui propostas de texto para `docs/product.md`, para a especificação e para a decisão comercial/extensão, a aprovar antes de as aplicar. Nenhuma alteração de código, Git, base de dados, outra worktree ou ambiente operacional foi feita.

## 2. Decisões e proveniência

| Decisão | Estado nesta data | Origem / alcance |
|---|---|---|
| B2 = área de conta + direitos server-side + quota individual | **Aprovada condicionalmente como fronteira de fase** | Instrução explícita do proprietário nesta execução. A implementação depende dos gates deste relatório. |
| Fase D = Stripe, billing, subscrições e políticas comerciais de expiração/downgrade | **Aprovada como destino de fase** | Instrução do proprietário; compatível com a Fase D original, que começa por Pro individual em Sandbox. Não autoriza transações live. |
| Fase E = memberships, convites e quota agregada Família | **Aprovada como destino de fase** | Instrução do proprietário. Diverge da especificação original, que também inclui quota agregada na Fase B. |
| Pro = 5 GB decimais = 5 000 000 000 bytes | **Confirmada pelo proprietário para a direção B2** | Instrução desta execução; consistente com a emenda comercial de 2026-10-22 disponível noutra worktree. Ainda não está consolidada nos documentos canónicos desta branch nem no catálogo/runtime. |
| Família = 10 GB decimais = 10 000 000 000 bytes | **Confirmada pelo proprietário para a direção comercial** | Instrução desta execução; consumo agregado pertence à Fase E, não à B2. |
| Família = cinco contas totais, incluindo titular | **Confirmada pelo proprietário** | Instrução desta execução e emenda de 2026-10-22. |
| Free e Lifetime Local sem Cloud incluído | **Confirmada pelo proprietário** | Instrução desta execução; mantém separação local/Cloud. |
| Extensão local fora da B2 | **Confirmada para esta fase** | Instrução desta execução. Não cancela a direção futura previamente aprovada para integração local Free/Lifetime. |
| PVCE, recuperação de chaves/conteúdo e mudanças criptográficas fora da B2 | **Confirmada para esta fase** | Instrução desta execução; qualquer futura fase depende de ADR/especificação própria. Recuperação de conta por email continua na Fase C original. |
| Contrato lógico de bytes, reservas, idempotência, isolamento, reconciliação e falhas SQL/filesystem | **Aceite como proposta-base; não validado** | Instrução desta execução, com semântica detalhada ainda sujeita a testes e decisões residuais abaixo. |
| Janela provisória de 30 dias de leitura/exportação Web pós-termo | **Mantida como requisito pendente para decisão na D** | Instrução desta execução. Não eliminar nem interpretar como recuperação criptográfica. |
| Sem eliminação automática em downgrade; bloquear novas escritas acima da quota; manter retenção até decisão expressa | **Direção de segurança aprovada; detalhes de acesso/retenção pendentes** | Instrução desta execução. A janela pós-termo permanece sujeita à decisão comercial em D. |
| B1 tecnicamente aceite | **Aceite tecnicamente, não operacionalmente** | Revisão independente final: `ACCEPTED`. Não satisfaz o gate Production least-privilege/SQL descartável. |

## 3. Diferenças face à especificação de 2026-10-22

1. **Quota familiar muda de fase:** a Fase B original descreve quota Pro individual e quota agregada Família com reserva concorrente; a Fase E original volta a descrever a quota comum. A decisão atual fixa a agregada em E. A alteração proposta é retirar a quota familiar de B e deixar em E a única regra normativa de membership/reserva/consumo familiar.
2. **Billing:** a especificação já reserva faturação e Pro individual em Sandbox para D; a decisão atual torna explícito que billing, subscrições e políticas comerciais de termo/downgrade pertencem a D. Não há conflito de fase, mas deve ficar claro que B2 não cria fonte de entitlement persistente.
3. **Janela pós-termo:** a Fase B original regista 30 dias de leitura/exportação Web e retenção até pedido explícito de eliminação como política provisória. A instrução atual mantém a janela como pendente de decisão em D e manda preservar retenção. A alteração documental deve marcar estas regras como provisórias e adiadas, nunca apagá-las nem tratá-las como comportamento implementado.
4. **Capacidade/unidade:** `docs/product.md` nesta worktree ainda diz Pro 1 GB e Família 1 titular + 2 membros (3 contas); a decisão comercial/extensão de 2026-10-22 em `cloud-rights-quota` já diz Pro 5 GB, Família 10 GB e cinco contas. O proprietário confirmou agora a unidade decimal e bytes exatos, removendo a ambiguidade GB/GiB para esses dois valores. Os catálogos/contratos/runtime não foram atualizados.
5. **Extensão local:** a decisão comercial de 22-10 aprovou uma futura extensão local básica para Free/Lifetime, independente de rede/Cloud. O âmbito atual apenas adia esse trabalho; não revoga a direção nem autoriza implementação na B2.
6. **PVCE/ADR-0060:** a especificação/ADR-0061 contém referência a ADR-0060, ausente das árvores examinadas. A decisão atual mantém PVCE fora da B2. A ausência não bloqueia quota individual sintética; bloqueia qualquer fase futura que dependa do contrato PVCE sem localizar/validar a decisão correta.
7. **Recuperação:** o termo “recuperação Cloud” não deve englobar janela de leitura/exportação pós-termo nem recuperação da conta. Esta proposta exclui da B2 recuperar chaves ou conteúdo; recuperação de conta está em C e a janela de acesso pós-termo será decidida em D.

## 4. Contrato técnico-base e decisões ainda pendentes

### Base aceite como proposta, sujeita a validação

- Medir **bytes lógicos persistidos**, em inteiro sem arredondamento; derivar tamanho no servidor dos bytes/campos efetivamente aceites e persistidos, nunca confiar no tamanho indicado pelo cliente.
- Versionar a função/categorias da medição para que uma mudança futura possa ser reconciliada explicitamente.
- Incluir no ledger apenas uma vez cada representação persistida de registos cifrados, envelopes/cabeçalhos, metadata documental e chunks cifrados; não contar novamente o mesmo payload em SQL e disco.
- Reservar capacidade atomicamente em SQL por AccountId antes de tornar bytes duráveis/visíveis. A conta autenticada, Owner/membership e entitlement são verificados antes de qualquer reader, store de conteúdo ou ledger.
- Usar idempotência por conta/operação/fingerprint: replay igual não cobra de novo; chave igual com pedido diferente conflita.
- Serializar concorrência em SQL, não em memória de processo; testar com pedidos concorrentes e mais de uma conexão.
- Preservar a versão anterior durante substituição até commit durável; tombstones e versões retidas continuam contabilizados até a elegibilidade de limpeza estar provada.
- Tratar SQL e filesystem como fronteiras não transacionais: estado de operação durável, staging/rename seguro, cleanup repetível, reconciliação e fault injection; nenhuma resposta de sucesso antes da confirmação consistente.
- Downgrade nunca apaga dados automaticamente. Quando uso >= nova capacidade, bloquear novas escritas; leitura/exportação depende da política a decidir em D.
- Manter `NoCloudEntitlementSource`, schema SQL preparado por migração explícita e nenhum DDL no arranque.

### Políticas que continuam pendentes

1. Na Fase D, decidir se os 30 dias de read/export Web pós-termo são aprovados, que operações exatas permitem, como se relacionam com suspensão, cancelamento, chargeback e falha de pagamento, e a partir de que instante contam.
2. Definir prazos e condições de retenção final para documentos, versões, tombstones, snapshots, backups e contas; preservar até essa decisão e não executar eliminação automática por downgrade.
3. Fixar capacidade de leitura/exportação após downgrade/quota excedida, respostas HTTP/UX e qualquer período de tolerância. Bloquear novas escritas é a regra proposta/aprovada; demais acessos não podem ser inferidos.
4. Definir limites máximos de uploads agregados, reservas simultâneas e política de expiração/limpeza de reservas, com evidência de carga e compatibilidade.
5. Definir se a quota mede apenas objeto lógico atual ou inclui versões/tombstones retidos. Proposta de segurança: contar tudo o que permanece persistido, com liberação só após remoção durável; o prazo de retenção não está definido.
6. Definir se `409` é a resposta compatível para quota insuficiente e como distingui-la de conflito CAS/idempotência; 413 existente permanece para limite individual do request/operação.
7. Confirmar métrica de metadata: bytes da representação canónica de aplicação vs bytes exatos persistidos em colunas/ficheiro. Não incluir overhead físico variável de página SQL, índice, backup ou filesystem na quota lógica; gerir margem operacional separadamente.

## 5. Limites e limpeza: evidência existente e propostas

### Limites observados no código/documentação

- `DocumentPolicy.MaximumBytes` permite até **250 MiB = 262 144 000 bytes de conteúdo em claro por documento**; isso é limite atual do formato/UX, não uma decisão comercial de quota.
- `DocumentPolicy.ChunkSize` é 1 MiB; o contrato valida no máximo 250 chunks.
- Um chunk cifrado pode ter no máximo **1 048 670 bytes** (1 MiB + 94 bytes de envelope). No documento máximo, o total esperado de ciphertext é `262 144 000 + (250 × 94) = 262 167 500 bytes`, excluindo o cabeçalho cifrado e metadata do registo documental, que também devem ser contabilizados segundo a representação aprovada.
- Header de conteúdo documental: máximo atual 1 024 bytes; envelope de metadata de documento: máximo 65 664 bytes (64 KiB + 128). Registo de entrada: 1 MiB + 128; nota: 512 KiB + 128.
- `PUT /documents/{contentId}/chunks/{index}` valida `Content-Length` dentro dos limites de chunk antes de alocar/ler e passa por rate limit de escrita. Begin valida dimensão/chunk count, e commit verifica a totalidade dos chunks/bytes.
- Limitador Web atual: até 30 escritas por minuto por chave account+origem e limite global de serviço de 60/min; não limita o número de uploads simultaneamente abertos por AccountId, especialmente através de origens/endereço diferentes.
- Uploads em `Uploading` ficam stale quando `created_utc` tem mais de 24 horas; o código não mede atividade/último chunk. O serviço varre de hora a hora, busca até 100 candidatos e tenta novamente a limpeza de estado aborted após intervalo de uma hora. Primeiro muda SQL para `Aborted`, depois apaga o diretório; falha de disco deixa estado repetível. Isto é comportamento implementado do cleanup, não prova de política aprovada de lease nem de reserva de quota.
- O contrato de record usa `Idempotency-Key`; chunk é idempotente pelo próprio conteúdo (repetição igual confirma, diferente conflita). Tombstone é sem envelope; retenção final de tombstones e conteúdo continua aberta. Snapshot de sync expira em cinco minutos com cleanup oportunista, regra distinta de conteúdo documental.

### Recomendações para decisão

1. **Limite agregado por upload:** reutilizar o máximo atual de 250 MiB em claro/documento e 250 chunks, com envelope por chunk validado. Não aumentar em B2. Reserva inicial usa o limite superior calculável a partir do tamanho validado no Begin; commit reconcilia contra bytes realmente presentes. Um pedido não pode declarar um tamanho e persistir mais.
2. **Uploads/reservas simultâneas:** adicionar cap global por AccountId em SQL (não por IP/processo). Proposta inicial para teste de carga: **4 uploads não expirados por conta**, enquanto cada um continua limitado a 250 MiB e o total de reservas + consumo não supera quota. O número quatro é uma recomendação nova, não decisão existente; rever após teste com browser/desktop Cloud e host descartável antes de aprovar. Sem cap, pedidos pequenos podem acumular rows e staging apesar da quota por bytes; o rate limiter atual não resolve isso.
3. **Expiração:** associar reserva ao row de upload, e propor o atual limiar de 24 h desde a criação e sweep horário como ponto de partida compatível com `DocumentContentCleanupService`. Não criar outro relógio/lease. Antes de libertar reserva, transicionar atomicamente `Uploading → Aborted` por condição de estado/idade; commit concorrente vence ou perde por CAS. O valor 24 h é código atual e ainda precisa de aprovação como prazo contratual do upload; como não há heartbeat de chunks, o código atual pode expirar uma transferência ativa que exceda essa idade.
4. **Retry e falha de disco:** preservar a política atual de tentativas de cleanup por linha aborted (intervalo de uma hora, lote até 100); não libertar capacidade duas vezes. Falha de remoção mantém bytes contabilizados/reservados como cleanup pendente até confirmação de remoção e reconciliação.
5. **Versões/tombstones:** não remover versões committed por quota nem por downgrade. Contar bytes enquanto persistirem. A limpeza só pode ocorrer após política de retenção e confirmação de que tombstones/cursors/snapshots não são mais necessários para clientes offline; hoje não há prazo final aprovado, logo não há GC destrutiva na B2 sem nova decisão.
6. **Snapshots:** a expiração atual de cinco minutos é para snapshots temporários de sync, não deve ser reutilizada para retenção de dados nem para expiração de upload/reserva.

Testes mínimos: limites no valor exato e +1; upload completo máximo; quatro Begin concorrentes aceites e quinto negado (se o cap for aprovado); duas conexões da mesma conta e duas contas distintas; múltiplos IPs; reserva não excedida sob concorrência; Begin/PUT/commit/abort idempotentes; Commit vs cleanup; expiração 24 h; falha antes/depois de flush, rename e commit SQL; remoção de ficheiro com falha; restart/reconciliação; tombstone com cursor/snapshot pendente; nenhuma libertação antecipada; nenhuma escrita persistida após quota excedida.

## 6. Segurança, arquitetura e dependência da B1

- AccountId vem exclusivamente da sessão autenticada ou bearer Desktop/extensão validado no servidor. Identificadores submetidos no pedido não escolhem a conta de débito.
- Owner/membership, vínculo de vault, finalidade/scope e entitlement antecedem acesso a dados, ficheiros, ledger ou reservas. Cross-account permanece indistinguível de ausência de recurso conforme contrato atual.
- `NoCloudEntitlementSource` continua na composição normal e devolve negação/Unknown; nenhuma UI, catálogo, preço ou estado de checkout concede Cloud. Testes de sucesso só usam fakes sintéticos.
- Preservar antiforgery, scopes Desktop/extensão, respostas `no-store`, `Vault:WritesEnabled` e ausência de efeitos nas negações.
- Desktop Free e Lifetime Local sem capacidade Cloud mantêm caminho local offline, sem sessão, rede ou SQL.
- SQL Server mantém readiness e migração apenas explícita por identidade de schema separada; nenhum DDL no arranque. Testes usam LocalDB/SQL e filesystem descartáveis.
- A B1 base técnica foi aceite independentemente; esta execução não a revalidou funcionalmente. A aceitação B1 não muda por decisões documentais B2.

Riscos principais: baseline B1 não está num commit; quota atravessa SQL e filesystem sem transação distribuída; o cleanup atual pode criar estados órfãos repetíveis; o limite de concorrência e a semântica de bytes de metadata não existem; políticas de retenção pós-termo continuam provisórias; autoridade de entitlement permanece fail-closed; a validação Production SQL least-privilege continua pendente.

## 7. Estado Git e preservação

- `identity-consolidation-phase-a` é a worktree oficial anexada a esta tarefa (confirmada na lista de artefactos), branch solicitada. HEAD `7870990c1ced5ae887b788e15629fadff6ad996a` coincide com `origin/master`; `git rev-list --left-right --count` = `0 0`.
- O status local desta worktree tem **62 entradas** ao início desta análise: alterações extensas de A/B1, código/testes locais e documentos ainda não commitados. Foram preservadas; não se tentou reset, clean, stash, commit, branch switch ou outra operação destrutiva.
- `git worktree list` confirma `cloud-rights-quota` na mesma base HEAD, branch `ramo-interno`, e `customer-accounts` na base `e89d137`, além de outras worktrees.
- Os estados lidos foram 125 entradas locais em `cloud-rights-quota` e 40 em `customer-accounts`. A evidência de anexos/ownership disponível neste chat identifica apenas a worktree `identity-consolidation-phase-a`; não confirma o proprietário/autoridade para modificar as outras. Permanecem intocadas.
- A cópia de `commercial-and-extension-decisions-2026-10-22.md` e da especificação 2026-10-22 consultada em outras worktrees foi apenas leitura para análise. **Nenhum código/documento foi incorporado daí.** Não integrar automaticamente `cloud-rights-quota`.
- Não foram executados comandos Git de escrita. Não houve SQL, migration, deploy ou contacto com serviço real.

## 8. Proposta de alterações canónicas — para revisão, ainda não aplicada

As alterações abaixo são sugestões de conteúdo, não patch aplicado. Revisar/adaptar aos documentos originais e obter aprovação antes de qualquer edição:

### `docs/product.md`

Na tabela Pro, substituir “1 GB por conta” por “5 GB decimais por conta (5 000 000 000 bytes)”. No pack Família, substituir “1 titular + 2 membros (3 contas)” por “1 titular + 4 membros (5 contas no total), 10 GB decimais agregados (10 000 000 000 bytes)”. Acrescentar que Free e Lifetime Local não incluem capacidade Cloud. Preservar preços e regras não alteradas por esta decisão.

### Especificação canónica `2026-10-22-customer-accounts-and-cloud-plans-design.md`

**Fase B proposta:** área `/account`, apresentação de direitos server-side e quota individual Pro com reserva transacional/idempotente; sem billing persistente; a composição continua fail-closed. Remover desta fase o requisito de quota agregada da Família e referenciar Fase E.

**Fase D proposta:** manter Stripe/billing/subscrições só em Sandbox, acrescentar decisão das políticas de expiração/downgrade, incluindo a janela provisória de 30 dias read/export Web e retenção. Não apagar os dados; regras continuam pendentes até aprovação específica.

**Fase E proposta:** concentrar memberships, convites, cinco lugares totais incluindo titular e 10 GB decimais partilhados. Reserva é agregada no âmbito familiar; não concede leitura de cofres pessoais. Partilha de conteúdo continua na Fase F.

**Decisão comercial proposta:** declarar explicitamente GB decimal e bytes exatos para Pro/Família. A proposta não altera preços.

### `docs/commercial-and-extension-decisions-2026-10-22.md`

Acrescentar à tabela Pro `5 GB decimais (5 000 000 000 bytes)` e Família `10 GB decimais (10 000 000 000 bytes); titular + quatro membros, cinco contas totais`. Manter o estado “direção de produto; não implementado/não disponível”; não mudar extras, elegibilidade, preços ou extensão.

### `docs/current-status.md`, `docs/roadmap.md` e `docs/handoff.md`

Registar aprovação condicionada da direção e suas pendências. Não afirmar quota transacional implementada, capacidades aplicadas, Cloud operacional, políticas pós-termo finais, produção validada ou implementação autorizada. Referenciar este relatório e manter B1 accepted técnico.

## 9. Critérios para autorizar implementação

1. Rever/aprovar a redação canónica acima; confirmar a hierarquia de documentos e atualizar a cópia oficial de especificação sem alterar arquivos históricos silenciosamente.
2. Confirmar worktree/base de implementação, baseline B1 aceite e ownership. A worktree desta tarefa é oficial, mas B1 ainda está em estado local não commitado; escolher procedimento explícito que preserve todos os 62 paths.
3. Não usar `cloud-rights-quota` como fonte de código sem autorização do owner e comparação/revisão path-by-path; nenhum cherry-pick/copy automático.
4. Aprovar o limite proposto de quatro uploads simultâneos por AccountId, ou substituí-lo por resultado fundamentado em teste/capacidade. Aprovar explicitamente se as atuais 24 h desde `created_utc` (sem heartbeat de atividade) serão prazo contratual, ou se é necessário definir lease renovável para uploads ativos.
5. Aprovar a métrica canónica por categoria, especialmente metadata SQL/documental, ciphertext, overhead de envelopes, versões e tombstones.
6. Definir escopo HTTP de apresentação de direitos/quota e respostas/códigos para quota excedida, sem conceder acesso Cloud enquanto a autoridade for fail-closed.
7. Para cada estado negado, critérios verificam zero chamadas a reader/store/ledger e zero efeitos em SQL, filesystem, metadados, quotas e estado local.
8. Provar com teste de fault injection as transições SQL/filesystem, Commit-vs-cleanup, replay após resposta perdida, concorrência multi-conexão e reconciliação antes de qualquer migração/handler de quota.
9. Migration/schema, se necessário, aditivo, explícito, sem DDL no arranque; schema provisionado separadamente em fixture SQL descartável.
10. Desktop offline, formatos criptográficos, API existente, extensão Cloud, sessão, ownership, antiforgery, scopes e `no-store` sem regressão; suites direcionadas e integral Release passam em dados sintéticos.
11. Revisão independente técnica depois da implementação; gate Production válido permanece separado e obrigatório antes de pré-produção/produção.
12. A autorização de implementação deve ser uma instrução explícita posterior; este documento, por si, não inicia B2.

## 10. Conclusão

**Direção B2: aprovada condicionalmente para consolidação documental. Implementação: aguarda autorização explícita e conclusão dos critérios 1–8.** As capacidades e a unidade agora estão inequívocas, mas ainda precisam de ser projetadas nos documentos canónicos e não existem no runtime. O contrato de quota é uma proposta técnica, não uma garantia validada.

O próximo passo permitido é rever o texto da secção 8 e resolver as políticas/limites da secção 4–5. Depois da aprovação, atualizar os documentos canónicos; só uma autorização posterior inicia código.
