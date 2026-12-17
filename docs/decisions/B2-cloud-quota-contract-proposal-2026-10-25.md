# PocketVault — Proposta de âmbito B2 e contrato de quota Cloud

**Data:** 2026-10-25
**Estado:** proposta documental para aprovação do proprietário; não é especificação canónica nem autorização de implementação.
**Base:** especificação de contas/planos de 2026-10-22, decisões comerciais/extensão de 2026-10-22, aceitação técnica B1 e arquitetura/invariantes atuais.

> **Adenda de 2026-10-25 (estado atual):** o proprietário aprovou condicionalmente a direção B2/D/E e confirmou Pro 5 GB decimais (5 000 000 000 bytes), Família 10 GB decimais (10 000 000 000 bytes)/cinco contas, Free/Lifetime sem Cloud e as exclusões indicadas no [relatório atualizado](B2-conditional-scope-approval-and-canonical-doc-proposal-2026-10-25.md). `docs/product.md` foi atualizado nesta worktree; a especificação de 2026-10-22 e a decisão comercial/extensão existem apenas noutras worktrees e não foram alteradas. A proposta de contrato de bytes continua sem validação de implementação; políticas de retenção/pós-termo e limites de reservas permanecem pendentes. Usar o relatório mais recente para estado, evidência técnica e gates.

> **Adenda técnica — 2026-10-25:** a proposta detalhada de bytes, lease, idempotência, cleanup e benchmarks está em [B2-technical-contract-and-validation-plan](B2-technical-contract-and-validation-plan-2026-10-25.md). Esse documento distingue explicitamente a quota Pro individual da quota familiar futura em E. Nenhuma regra técnica ali descrita foi implementada/aprovada como comportamento operacional; 24 h e 7 dias são candidatos, e quatro uploads simultâneos continua hipótese a medir.

## 1. Sumário executivo

Propõe-se delimitar a **B2** à área de conta já existente, apresentação de direitos calculados pelo servidor e quota individual Cloud para Pro. A B2 não ativa direitos comerciais: `NoCloudEntitlementSource` permanece a composição por omissão e continua a negar Cloud. Estados ativos/expirados só podem ser simulados em fixtures sintéticas até existir uma autoridade persistente aprovada.

Propõe-se reservar **Stripe, billing e subscrições para a Fase D** e **memberships, convites e quota familiar agregada para a Fase E**. Esta divisão reduz acoplamento: quota individual pode ser implementada e testada sem introduzir convites, lugares, ciclos de subscrição ou coordenação de consumo entre contas.

Para a quota, recomenda-se uma métrica lógica determinística em bytes, baseada nos bytes canónicos persistidos e não em valores declarados pelo cliente. A decisão de unidade comercial (GB decimal ou GiB binário), política pós-expiração/recuperação, retenção e alguns limites não está fechada; as propostas abaixo ficam condicionadas à aprovação do proprietário. Não se deve codificar capacidade ou política comercial antes dessa aprovação.

## 2. Estado das decisões

| Tema | Estado | Registo |
|---|---|---|
| Aceitação técnica B1 | **Aprovado** | `ACCEPTED — B1 tecnicamente aceite`; não equivale a validação operacional. |
| AccountId da sessão autenticada e ownership/membership no servidor | **Aprovado / obrigatório** | Invariantes de segurança e B1. |
| Entitlement Cloud fail-closed | **Aprovado / obrigatório** | Manter `NoCloudEntitlementSource` até autoridade persistente aprovada. |
| Pro 5 GB decimal/5 000 000 000 bytes, Família 10 GB decimal/10 000 000 000 bytes e cinco contas totais | **Confirmado pelo proprietário como direção comercial; não aplicado ao runtime** | Instrução explícita de 2026-10-25 e emenda comercial de 2026-10-22; emenda está noutra worktree. `docs/product.md` foi atualizado aqui. |
| Fase D para Stripe/billing/subscrições | **Proposta deste documento; alinhada com a especificação** | A Fase D original prevê Pro individual em Sandbox. |
| Fase E para memberships/convites/quota Família | **Aprovado pelo proprietário como destino de fase; especificação original ainda diverge** | A especificação original inclui quota familiar na Fase B e volta a descrevê-la na Fase E. |
| Métrica e semântica detalhada da quota | **Propostas técnicas; ainda não aprovadas nem validadas** | A especificação não define todas as transições e categorias de bytes; este documento propõe uma base a rever e testar. |
| 30 dias de leitura/exportação Web após termo e retenção até pedido de eliminação | **Requisito provisório preservado; decisão pendente na Fase D** | A especificação original coloca a regra na Fase B; o proprietário adiou a decisão para D. Não está implementada nem definitivamente aprovada. |
| PVCE, recuperação Cloud e alterações criptográficas | **Fora da B2 proposta** | PVCE/autoridade dependem de decisão e gates próprios; recuperação de conta por email pertence à Fase C. “Recuperação Cloud” pós-expiração precisa de definição precisa, abaixo. |

## 3. Âmbito proposto

### B2 — conta, direitos apresentados e quota individual Cloud

1. Completar a página `/account` existente sem duplicar MFA, recuperação MFA, logout, revogação de sessões nem APIs de dispositivos já implementadas.
2. Apresentar perfil mínimo, estado e direitos Cloud devolvidos pelo servidor e, quando autorizado por uma fonte sintética nos testes, consumo/quota individual. A UI é informativa; não concede direitos nem define capacidades.
3. Aplicar a quota individual Pro às operações Cloud suportadas com reserva concorrente, idempotência e persistência explícita.
4. Preservar os guards B1 em todas as fronteiras e o entitlement fail-closed em composição normal.
5. Não ligar Stripe, subscrições persistentes, autoridade comercial real, cadastro público, Família, PVCE, recuperação de chaves/conteúdo ou mudanças de criptografia.

### Fase D — faturação e subscrições

Reservar Stripe, billing, ciclo de vida e persistência de subscrição para a Fase D, primeiro em Sandbox como estabelece a especificação original. Requer aprovação própria de regras de cancelamento, eventos fora de ordem, pagamentos pendentes/falhados, reembolsos, impostos, período de tolerância e reconciliação. Nenhum evento do fornecedor é autoridade sem validação server-side; nenhum segredo ou conteúdo do cofre é enviado ao fornecedor.

### Fase E — Família

Reservar memberships, convites, aceitação/saída/remoção, lugares e quota agregada para a Fase E. A quota familiar exige reserva atómica no âmbito familiar e não concede acesso aos cofres pessoais dos membros. O cofre partilhado continua na Fase F e requer especificação/ADR criptográfico separados.

### Fora da B2

- **PVCE:** prova/credencial comercial e qualquer autoridade persistente associada, até existir decisão arquitetural canónica e gates próprios. A referência à ADR-0060 não foi encontrada na worktree desta fase nem nas árvores consultadas; não inferir o seu conteúdo.
- **Recuperação Cloud:** não recuperar passwords mestras, chaves, plaintext ou conteúdo. A recuperação de conta por email está na Fase C. A política provisória de 30 dias de leitura/exportação Web após termo não é recuperação de credenciais; fica preservada como requisito pendente de decisão na Fase D. Não implementar nem remover silenciosamente nesta B2.
- **Criptografia e formatos:** sem alterações a PVLT/PVHC, envelopes, KDF, passwords, desbloqueio local ou partilha familiar.
- **Registo público, Google Sign-In, publicação, deploy e operações de produção.**

## 4. Divergências face à especificação original

1. **Quota familiar:** a especificação original inclui quota agregada familiar na Fase B, com reservas ao nível familiar, e também descreve Família na Fase E. O proprietário decidiu que quota agregada e memberships/convites pertencem a E. É uma alteração de fase aprovada como direção, a refletir na próxima revisão da especificação canónica.
2. **Área de conta:** permanece em B2, em linha com a Fase B original. A página já implementa MFA, recuperação MFA, logout e revogação de sessões; a B2 deverá completar apenas os dados de plano/estado/uso/dispositivos que forem aprovados, sem reconstruir o que existe.
3. **Stripe/billing:** a Fase D original já prevê subscrição individual em Sandbox; esta proposta confirma esse destino e deixa a B2 sem integração de pagamento.
4. **Leitura/exportação após termo:** a especificação B original prevê 30 dias de leitura/exportação Web após o termo e retenção até pedido explícito de eliminação, provisoriamente. A decisão atual mantém a janela como requisito pendente para D e a retenção até decisão expressa; não se implementam estas políticas na B2 nem se removem da especificação.
5. **Capacidades e lugares:** `docs/product.md` foi atualizado nesta worktree com Pro 5 GB decimal, Família 10 GB decimal e cinco contas totais, conforme confirmação explícita do proprietário. A decisão comercial/extensão de 2026-10-22 em `cloud-rights-quota` já contém os mesmos números, mas o catálogo/runtime e as cópias noutras worktrees não foram alterados.
6. **Unidade:** o proprietário confirmou GB decimal para Pro e Família: 1 GB = 10⁹ bytes. Os valores binários abaixo são apenas comparação e não limites aprovados.
7. **Extensão local:** a decisão de 22-10 aprova a direção de extensão local para Free/Lifetime, distinta do modo Cloud. A implementação/ponte local está expressamente fora desta B2; não alterar o scaffold nem inferir elegibilidade Cloud.
8. **PVCE/ADR-0060:** a proposta exclui PVCE; a referência ADR-0060 não está disponível nas árvores observadas. Não é dependência necessária para quota sintética, mas é bloqueio para qualquer desenho que se apoie nessa referência.

## 5. Matriz comercial proposta

| Plano | Capacidade Cloud proposta | Lugares | Estado para B2 |
|---|---:|---:|---|
| Free | Sem quota Cloud | 1 conta | Mantém Desktop local; sem acesso Cloud. |
| Lifetime Local | Sem quota Cloud incluída | 1 conta | Direitos locais; sem Cloud por inferência. |
| Pro Cloud individual | 5 GB decimais (5 000 000 000 bytes) por conta | 1 conta | B2: direção de capacidade confirmada; quota ainda não implementada. |
| Família Pro Cloud | 10 GB decimais (10 000 000 000 bytes) agregados | 5 contas no total (titular + 4 membros) | Fase E; capacidade confirmada como direção, quota ainda não implementada. |

### Conversão para aprovação

O proprietário confirmou **GB decimal** para estas capacidades. A tabela acima dá os valores autoritativos em bytes:

- 1 GB = 1 000 000 000 bytes.
- 5 GB = 5 000 000 000 bytes = aproximadamente 4,6566 GiB.
- 10 GB = 10 000 000 000 bytes = aproximadamente 9,3132 GiB.
- Se a intenção for GiB binário: 5 GiB = 5 368 709 120 bytes; 10 GiB = 10 737 418 240 bytes.

Os valores binários abaixo são apenas comparação e não são limites aprovados. Catálogo, API e enforcement ainda não foram atualizados; nenhum destes valores foi introduzido no código.

## 6. Contrato técnico de quota individual — proposta

As regras seguintes são **propostas técnicas**, ainda não implementadas nem validadas. Capacidade/unidade e fronteiras de fase foram confirmadas pelo proprietário; retenção, expiração/downgrade e limites de operação permanecem pendentes. A implementação deve derivar limites de entitlement/configuração server-side, nunca constantes duplicadas no cliente.

| Área | Decisão técnica proposta | Fundamentação | Testes obrigatórios |
|---|---|---|---|
| Unidade | Guardar e calcular inteiros `bigint`/`long` em bytes; nunca floats. Usar os valores confirmados: Pro 5 000 000 000 bytes e Família 10 000 000 000 bytes; capacidade convertida uma vez no servidor. | Comparações exatas nos limites e sem arredondamento cumulativo. | 0, limite exato, limite +1 byte e valores maiores que `Int32`. |
| Base de contabilização | “Bytes lógicos armazenados”: tamanho dos bytes canónicos serializados que a aplicação persiste para cada objeto remoto vivo, incluindo payload cifrado, envelope/cabeçalho e metadados persistidos do objeto. Tamanho validado pelo servidor a partir do corpo recebido e formato persistido, nunca pelo `Content-Length`/tamanho declarado como autoridade. | Quota tem de corresponder ao que a aplicação controla e pode reconciliar. | Payload vazio/mínimo/máximo; divergência entre tamanho declarado e bytes recebidos; persistência/serialização determinística. |
| Custos físicos | Não contabilizar overhead variável de páginas SQL, índices, fragmentação, filesystem, backups ou réplicas na quota lógica. Medir e limitar esses custos operacionalmente com margem separada. | Tamanho físico varia por engine, compaction e backup; não é reprodutível como contrato ao cliente. | Provar bytes lógicos iguais após reabertura; métricas de armazenamento físico não alteram quota. |
| Categorias | Contar registos cifrados, conteúdo cifrado de notas, metadata/cabeçalhos de documentos, cada chunk cifrado armazenado e metadata opaca necessária para o objeto. Não contar logs, tentativas falhadas, pedidos rejeitados nem estruturas transitórias após libertação confirmada. | Cobertura de todos os dados Cloud persistentes controlados pelo produto. | Matriz por endpoint/objeto; criar, consultar e remover cada tipo; negar sem incremento. |
| Representação | Definir função/versionada de medição a partir do modelo de persistência canónico; não somar novamente campos duplicados entre SQL e filesystem. Versão do cálculo fica guardada na conta/período ou no ledger para permitir reconciliação. | Evita diferenças entre caminhos de escrita e migrações semânticas silenciosas. | Vetores dourados do cálculo e migração de versão sem alterar ciphertext. |
| Reservas | Antes de aceitar uma escrita maior, criar reserva SQL na mesma conta e transação que verifica `consumed + reserved + requested <= capacity`. Para documentos, reserva máxima/declaração validada por operação antes do primeiro chunk; consumir incrementalmente conforme bytes confirmados, libertando sobra no commit/abort. Se não for possível determinar previamente o tamanho final, reserva incremental tem de ser atómica antes de cada chunk. | Impede overcommit sob concorrência e evita aceitar chunks sem espaço reservado. | 2+ pedidos concorrentes perto do limite; chunk paralelo; falha antes/depois de gravar; abort e cleanup. |
| Concorrência | Serializar a decisão por AccountId no SQL, com transação/lock adequado ou atualização condicional atómica; não depender de lock em memória. Operações entre contas não se bloqueiam entre si. Resolver deadlock/falha como erro explícito, sem retries cegos. | Funciona em múltiplas instâncias do host e preserva isolamento. | Stress concorrente na mesma conta e contas distintas; assert de nunca exceder; deadlock controlado sem dupla reserva. |
| Idempotência | Reutilizar `Idempotency-Key` existente por operação; guardar chave, fingerprint do pedido, resultado e estado da reserva na mesma fronteira transacional. Replay idêntico devolve o resultado estável sem cobrar novamente; mesma chave com fingerprint diferente é conflito. Escopo inclui AccountId e tipo de operação. | Respostas repetidas/rede intermitente não duplicam consumo nem atravessam contas. | Replay idêntico, payload diferente, chave cruzada entre contas, concorrência do mesmo replay, replay após conclusão/abort. |
| Substituições | Reservar o crescimento líquido, mas manter a versão antiga contabilizada até a nova versão e metadata estarem duráveis e o commit lógico concluído. Se a versão anterior continuar retida para sync/recuperação, contabilizá-la também. | Não libertar capacidade antes de poder recuperar a versão corrente e não subcontar histórico retido. | Substituição menor/igual/maior; falha antes/depois do commit; CAS perdido; sem cobrança/libertação dupla. |
| Eliminações | A eliminação lógica não liberta consumo enquanto ciphertext, versões ou tombstones necessários continuarem persistidos. Libertar apenas após a política de retenção/GC aprovada e remoção durável. | Quota reflete armazenamento ainda recuperável e sync precisa de tombstones. | Eliminar com cliente offline; tombstone propagado; GC repetida; falha a meio; nenhuma libertação prematura. |
| Tombstones | Contar os bytes canónicos do tombstone/metadata enquanto persistirem. Tombstone não inclui payload apagado; não eliminar tombstones antes dos clientes/cursors elegíveis segundo política aprovada. | Tombstones ocupam espaço e são necessários para convergência. | Vários cursores/snapshot; GC só após elegibilidade; contagem diminui uma única vez. |
| Versões | Contar todas as versões cifradas/metadata que a política vigente mantém acessíveis ou necessárias à recuperação. Não introduzir retenção de histórico nova nesta fase. | Só bytes que permanecem persistidos podem ser reconciliados; retenção é decisão de produto. | Atualizações múltiplas e remoção após retenção; soma coincide com objetos retidos. |
| Retenção | Não definir prazo novo. Manter até decisão expressa. A janela provisória de 30 dias pós-termo (read/export Web) continua requisito pendente para decisão na Fase D. Enquanto os bytes estiverem retidos, contá-los. | Evita apagar dados ou promover a regra provisória a compromisso final. | Estados ativo/expirado/suspenso; retenção inalterada até decisão; nenhuma expiração concede escrita. |
| Recuperação | Separar recuperação de conta (Fase C) de leitura/exportação pós-termo, cuja decisão pertence a D. Nunca recuperar chave, password mestra ou conteúdo. | Evita confundir recuperação de acesso com recuperação criptográfica. | Recuperação de conta não altera vault keys; pós-termo segue apenas matriz aprovada em D. |
| Downgrade | Não apagar automaticamente nem rebaixar capacidade por quota nesta B2. Bloquear novas escritas quando consumo/reservas atingirem capacidade; regras de expiração, tolerância e leitura/exportação ficam para D. | Evita perda irreversível e direitos inferidos pela UI. | Uso excedido: nenhuma eliminação; novas escritas sem efeitos; leitura/exportação só após política D aprovada. |
| Quota excedida | Semântica proposta: falha antes de mutação durável; distinguir limite da operação (`413`) de capacidade restante insuficiente (`409` ou contrato de erro existente a aprovar). A resposta não revela dados de outra conta; não confirmar existência de objetos alheios. | Respostas claras sem efeitos parciais e compatíveis com validação existente. | Respostas HTTP e códigos; snapshot SQL/filesystem antes/depois; concorrência de último byte. |
| Falhas SQL | SQL é autoridade para reserva/ledger. Se a transação falhar antes do commit, nenhuma escrita é considerada aceite; se o cliente perder a resposta após commit, replay idempotente recupera resultado. Não mascarar indisponibilidade com quota zero ou sucesso. | SQL e filesystem não formam transação distribuída; estado precisa de transições explícitas recuperáveis. | Falha antes/durante/depois do commit; resposta perdida; retry idempotente; ausência de duplo débito. |
| Falhas filesystem | Não assumir atomicidade SQL+filesystem. Usar estados duráveis de operação/reserva e nomes temporários determinísticos/contidos; gravar e validar chunk antes de confirmar metadata, publicar somente após transição SQL, remover órfãos por reconciliador. Ordem exata depende do ciclo atual e deve ser provada por fault injection; sem confirmação de sucesso antes de estado recuperável. | Torna crash recovery explícito sem transação distribuída nem perda silenciosa. | Falha em cada fronteira write/flush/rename/SQL; reinício e reconciliação; idempotência; sem orphan nem perda da versão anterior. |
| Reconciliação | Recalcular bytes a partir da fonte canónica (records/metadata/chunks existentes) e comparar com ledger/reservas. Job explícito/operacional, dry-run por omissão, por account, auditável sem conteúdo sensível; não corrigir automaticamente até definir procedimento e autorização. | Ledger é otimização de concorrência; a fonte materializada permite detetar drift. | Dados sintéticos conhecidos, ledger correto/corrompido, reservas expiradas, dry-run sem escrita e reparação explícita testada. |
| Limites por operação | Preservar limites atuais: documento até 250 MiB em claro/250 chunks, chunk cifrado até 1 MiB+94 bytes; header 1 024 bytes; metadata documental 64 KiB+128. Limite simultâneo e lease propostos no relatório read-only estão pendentes de validação/aprovação. | Reutiliza contratos atuais; não aumenta superfície nem inventa limites aplicados. | Máximos atuais e +1; concorrência, múltiplas instâncias, reserva expirada e compatibilidade conforme relatório. |
| Isolamento | Chavear consumo/reserva por AccountId server-side; vault ID/AccountId do cliente não é autoridade. Revalidar membership Owner em cada operação, conforme B1; não reservar nem listar consumo antes da autorização. | Quota não pode ser mecanismo de enumeração nem canal entre contas. | A/B cruzado, vault inválido, account sem Owner, token expirado/finalidade errada; nenhum reader/store/ledger chamado. |

### Sequência de escrita recomendada

1. Validar credencial/sessão, account server-side, membership/Owner, entitlement e forma/limites do pedido antes de qualquer acesso a conteúdo.
2. Calcular o tamanho a partir dos bytes aceites e reservar capacidade atomicamente no SQL.
3. Persistir ciphertext/blocos em staging seguro e validar integridade/limites.
4. Confirmar, numa transição idempotente, o objeto e o consumo; tornar a nova versão visível apenas após estado durável coerente.
5. Libertar reserva sobrante e agendar cleanup de staging/órfãos através do estado de operação persistido.
6. Em qualquer falha ambígua, preservar a versão anterior e permitir resolução por replay/reconciliação; nunca declarar sucesso sem confirmação durável.

Este fluxo é uma hipótese a provar contra o store atual antes de implementação. Se a ordem atual SQL/filesystem não suportar estas garantias sem refatoração extensa, parar e propor um desenho mínimo específico, sem introduzir uma fila/serviço distribuído por antecipação.

## 7. Requisitos de segurança e arquitetura

- AccountId provém da sessão/cookie ou bearer validado pelo middleware; nunca de campo, header ou claim fornecido sem validação pelo chamador.
- Membership/Owner e associação ao vault são obrigatórios. Entitlement é consultado depois de identidade e ownership e antes do reader/store; falta, expiração, revogação, inconsistência ou indisponibilidade negam.
- Manter `NoCloudEntitlementSource` na composição normal. Estados ativos, expirados e suspensos são exclusivamente sintéticos até autoridade persistente aprovada.
- A página de conta apenas apresenta DTO mínimo; não pode conceder direitos, alterar quota, promover plano ou iniciar cobrança.
- Preservar antiforgery em mutações por cookie, scopes próprios Desktop/extensão, rate limits e `Cache-Control: no-store` nas rotas protegidas.
- Desktop Free continua a operar e guardar dados localmente sem sessão, rede ou serviço Cloud. Nenhuma decisão de quota Cloud afeta o armazenamento local.
- Manter Clean Architecture existente: regra/caso de uso em `Web.Application`, adaptador SQL/ficheiros em `Web.Infrastructure`, host/UI em `Web`; sem lógica de negócio no endpoint e sem dependência nova sem justificação.
- SQL Server é a persistência Web. Qualquer migração deve ser aditiva, versionada e executada por comando explícito; nenhum DDL/migrator automático no arranque.
- Testes apenas com contas, ciphertext, bytes, SQL e diretórios descartáveis; nada de dados reais, migrações reais ou contacto de produção.
- Segredos, cookies, tokens, ciphertext de conteúdo e material de recuperação não entram em logs, métricas ou mensagens de teste.

## 8. Dependências B1 e riscos

### Dependências

1. A aceitação técnica B1 e os guards de sessão/AccountId/Owner são a base; não os reimplementar.
2. `NoCloudEntitlementSource` é o comportamento runtime atual e deve permanecer fechado. Não existe fonte persistente operacional aprovada.
3. O sistema já possui registos cifrados em SQL, metadata documental em SQL e chunks no `DiskDocumentContentStore`; quota atravessa duas persistências e requer prova de crash consistency.
4. `/account`, MFA, gestão de sessão e endpoints Desktop já existem; completar, não duplicar.
5. A árvore B1 tem alterações locais não commitadas e a worktree `cloud-rights-quota` tem WIP divergente. Ownership/baseline precisam de confirmação antes de copiar ou integrar qualquer conteúdo.

### Riscos técnicos

- Drift entre ledger, SQL e blocos após crash; SQL/filesystem não são transação distribuída.
- Corridas de reserva sob múltiplas instâncias, chunks concorrentes, cancelamento e resposta perdida.
- Subcontagem se serialização/metadados não forem canónicos; dupla contagem se SQL e ficheiro representarem o mesmo payload.
- Contradição comercial e fronteira de Família ainda sem decisão consolidada na worktree B1.
- Política provisória de 30 dias/retenção pode ser confundida com recuperação de conta/Cloud.
- Sem autoridade persistente, os testes só provam a lógica sob fake; não provam entitlement operacional.
- Startup Production least-privilege com SQL Server descartável continua gate de pré-produção, separado da aceitação B1.

## 9. Critérios de aceitação propostos

1. Âmbito B2 e questões pendentes aprovados; nenhum valor comercial ou política provisória silenciosamente promovidos.
2. Pro/Family apresentados com bytes explícitos depois de aprovada a unidade; Family só em E.
3. Todas as escritas relevantes reservam/consomem atomicamente sem exceder capacidade, sob concorrência real de SQL.
4. Idempotência por conta/operação mantém a mesma resposta e consumo em replay; fingerprint diferente conflita.
5. Substituições, eliminações, tombstones e versões não libertam bytes antes de remoção durável conforme retenção aprovada.
6. Falhas SQL/filesystem injetadas não produzem sucesso falso, débito duplicado, perda de versão anterior ou objetos órfãos sem reconciliação.
7. Reconciliador compara fonte materializada e ledger; dry-run não altera dados e reparação requer procedimento aprovado.
8. Cada negação ocorre antes de qualquer leitor/store/ledger e deixa SQL, filesystem, quotas e metadados sem alterações.
9. Testes provam AccountId server-side, Owner, isolamento entre contas/vaults, entitlement fail-closed, `no-store`, antiforgery, Desktop offline e scopes Desktop/extensão.
10. Restore, build Release sequencial, testes unitários, HTTP/SQL concorrentes sobre fixtures descartáveis e regressão integral passam; `git diff --check` limpo.
11. Migração, se necessária, é explícita/aditiva e ensaiada em SQL descartável por identidade separada; nenhum DDL automático no arranque.
12. Revisão independente aprova o incremento; aceitação técnica não implica autorização de pré-produção ou produção.

## 10. Confirmações registadas e pendências

1. A fronteira B2 = área de conta + direitos server-side + quota individual; D = Stripe/billing/subscrições/políticas comerciais; E = memberships/convites/quota agregada Família foi confirmada como direção. A divergência da spec canónica precisa de ser corrigida em revisão.
2. Capacidades/unidade confirmadas: Pro 5 GB decimal/5 000 000 000 bytes; Família 10 GB decimal/10 000 000 000 bytes/cinco contas totais. Não há enforcement no runtime.
3. Confirmar que a quota cobre ciphertext, envelopes/cabeçalhos e metadata lógica persistida; confirmar se deve haver exceções por tipo de objeto.
4. Na Fase D, decidir a regra provisória de 30 dias de leitura/exportação Web pós-termo e os prazos/condições finais de retenção; preservar os dados até decisão expressa.
5. O proprietário já decidiu não apagar automaticamente em downgrade e bloquear novas escritas acima da quota. Em D, definir leitura/exportação, período pago/tolerância e semântica de expiração.
6. Aprovar limites por documento/upload, reservas simultâneas e expiração/limpeza de reservas; os limites por request existentes serão preservados.
7. Cinco contas totais na Família, incluindo titular, confirmadas.
8. Extensão local fora da B2 confirmada; a direção futura de extensão local Free/Lifetime não fica cancelada.
9. Confirmar que PVCE, autoridade persistente e recuperação de conteúdo/chaves permanecem fora da B2 e indicar o documento canónico/ADR-0060 correto antes de qualquer fase futura que dele dependa.
10. Confirmar a worktree/base de implementação e ownership do WIP `cloud-rights-quota`, sem autorizar integração automática por esta decisão.

## 11. Recomendação

**A direção de âmbito e valores de produto B2 foi aprovada condicionalmente pelo proprietário.** Permanecem sujeitos a decisão as políticas pós-termo/retenção/downgrade em D e os limites de operação/reserva. O contrato técnico fornece uma base revisável, não comportamento validado. A primeira tarefa de execução, depois de autorização explícita, deve congelar o baseline B1 e rever o ciclo SQL/filesystem com fault injection antes de criar schema ou handlers. Ver o [relatório read-only de ciclo de uploads e estado documental](B2-upload-reservation-lifecycle-audit-2026-10-25.md).

Este documento não modifica a especificação canónica de 2026-10-22, código, limites de produto ou configurações. Não inicia B2.
