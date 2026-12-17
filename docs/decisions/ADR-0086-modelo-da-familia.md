# ADR-0086 — Modelo da família: pagamento, pertença, autorização, quota e ciclo de vida (2026-11-12)

Estado: **aceite em 2026-11-18** com as respostas P-01 a P-15 ([ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md), adenda 2), o adenda de 2026-11-17 do [ADR-0092](ADR-0092-projeto-academico-sem-comercializacao-2026-11-17.md) (Família de demonstração com **150 MB** partilhados, 5 lugares, teto Cloud global de **15 GB** e 25 contas, tudo rotulado como valores de simulação) e os **rulings R-16 a R-23** da secção «Decisão de fecho» abaixo. Os rulings onde o proprietário não respondeu seguem a recomendação da especificação, ou divergem dela com justificação escrita, e ficam **registados para confirmação** (secção «Rulings para confirmar»). **Pagamentos só em Stripe Sandbox** ([ADR-0077](ADR-0077-demonstracao-academica-sandbox-e-github-2026-11-11.md), ADR-0092 #2): nada é cobrado, publicado nem migrado em produção por este ADR; o esquema `family_*` já está na migration `20261114000200_AcademicFamilyGroups` (escrita, **não executada** por este trabalho) e o billing da Família no script aditivo de Sandbox. Executa as decisões do ADR-0084 (ponto 2, ponto 3 e adenda 2: P-01 a P-06, P-08, P-12 a P-14). Especificação de desenho: [perfil-familia-logos-tutorial-2026-11-12.md](../specs/perfil-familia-logos-tutorial-2026-11-12.md) §4, §5, §7 e §8; em caso de divergência vale este ADR, e o que a implementação faz de diferente da especificação está na secção «Estado da implementação».

## Contexto

O plano Família (titular + quatro membros, bolsa comum de **150 MB de demonstração** (ADR-0092; o desenho original previa 10 GB), 4,99 €/mês ou 49,99 €/ano, ambos valores de demonstração) existe só como catálogo: `FamilyCloudOffer` com `Available = false` e `FamilyEligibility(false, …)` ([ADR-0055](ADR-0055-family-plan-and-billing-gates.md)). Não há tabelas, rotas nem UI. O ADR-0055 e o ADR-0040 mantêm duas restrições: cada pessoa tem **conta e cofre próprios** e **não há cofre partilhado** (sem chaves nem envelopes partilhados entre contas). O Pro Cloud individual já tem um ciclo de vida verificado em Stripe Sandbox: `CheckoutService`, `BillingWebhookProcessor` (assinatura, inbox com deduplicação, subscrição relida da API), `ProCloudLifecycle` (funções puras e monótonas), `IProCloudRightsReader` e `AccountEntitlementResolver`, mais a política de disputas e reembolsos ([ADR-0083](ADR-0083-politica-de-disputas-reembolsos-e-dados-de-faturacao-2026-11-11.md)) e a eliminação de conta ([ADR-0080](ADR-0080-eliminacao-de-conta-2026-11-11.md)). As tabelas `billing_*` estão **fora** do baseline EF e do contrato de produção ([ADR-0076](ADR-0076-migrations-ef-sql-server-e-leases-de-upload.md) #8).

O proprietário respondeu que uma família só existe se o plano for pago, mesmo em Sandbox («tudo montado como se fosse real, mas não é»), e que não há concessão administrativa (P-01). Também pediu tetos por membro (P-02), que o titular veja imagem, email completo, MB/GB e nome de cada membro (P-04), que o titular dissolva a família sozinho (P-05) e que remover e dissolver exijam código novo do Authenticator (P-13).

## Decisão

### 1. Princípios invioláveis

1. **A conta que age vem sempre da sessão** resolvida no servidor. Nenhuma rota aceita `accountId` do cliente como autoridade. `membershipId`, `inviteId` e `familyId` de uma rota são verificados **na mesma consulta** contra o grupo da conta da sessão; qualquer falha ⇒ `404` uniforme.
2. **A hierarquia exprime só responsabilidade pela subscrição.** Titular e membros têm contas e cofres próprios. A família **nunca** cria `vault_memberships`, nunca partilha chaves e nunca dá leitura de envelopes de outra conta. Sem cofre partilhado.
3. **O catálogo dá o tamanho (150 MB de demonstração, 5 lugares), nunca o direito.** O direito deriva do estado persistido da subscrição.
4. **Falha fechada:** se o estado da subscrição ou do grupo não puder ser lido, o direito é negado, o que não apaga nada.
5. **Pagamentos só em Stripe Sandbox.** A oferta Família só é registada na composição Sandbox (Development/Testing, `sk_test_`, `livemode=false`). Em Production não há rota, Price ID nem leitor de direitos de família, **mesmo que o catálogo marque a oferta como disponível** (barreira dupla: composição e catálogo).
6. **Credenciais:** mutações de família só com cookie Web + antiforgery. O bearer de conta Desktop só lê. Os bearers da extensão e de sync Desktop são recusados em todas as rotas de família. Nenhuma ação de família na extensão.

### 2. Nascimento: o pagamento cria o grupo (≠ recomendação anterior; P-01)

1. A conta autenticada inicia o Checkout do plano Família (o mesmo caminho do Pro Cloud, plano `FamilyCloud`). Pré-condições verificadas no servidor **antes** de contactar a Stripe: conta sem subscrição Pro ativa, sem pertença ativa a qualquer família, sem outra tentativa Família pendente, Price IDs de Família configurados (só na composição Sandbox) e catálogo ativo, válido e com `FamilyCloud.Available = true`. Falha ⇒ `409` (`pro-cloud-active`, `already-in-family`) ou `503 checkout-unavailable`.
2. O **webhook** (assinatura verificada, `livemode=false`, deduplicação por `event.id`, subscrição **relida da API Stripe**; os eventos são só gatilhos e chegam fora de ordem) classifica a subscrição pelos Price IDs. Só a combinação «base Família» entra no ramo Família; qualquer outra (extras, membros adicionais, mistura com Pro) marca `UnauthorizedPriceCombination` e abre revisão **sem criar grupo**. O redirect de sucesso do Checkout nunca concede nada.
3. O estado da subscrição é calculado pelo **mesmo** `ProCloudLifecycle.ApplySubscription` (sem segunda implementação) e guardado em `billing_family_subscription_state` (chave: conta titular). Numa **única transação SQL**, se o estado concede acesso e o titular não tem grupo ativo: cria-se `family_groups`, a pertença do titular, a linha de lock `family_quota_locks` e a auditoria `group-created` (ator Sistema). É idempotente: o índice único filtrado por titular impede um segundo grupo ativo, e a repetição do mesmo evento ou de eventos diferentes para a mesma subscrição não duplica nada.
4. **Conflito residual** (a conta ganhou uma pertença entre o checkout e o webhook): não se cria grupo, não se concede direito e abre-se o caso de revisão `FamilyProvisioningConflict`; o operador decide. Para a evitar, aceitar um convite é recusado a uma conta com tentativa Família pendente.
5. **Primeira versão: só a base** (5 pessoas, 150 MB de demonstração). Membros adicionais (1,49 €/mês) e extras de armazenamento ficam fora; a combinação de preços não autorizada é tratada como em 2.
6. **Administração:** `/admin` tem só leitura agregada e «Terminar direito» para `FamilyCloud`. Não existem rotas administrativas de criar, renovar ou dissolver famílias, nem `family_demo_terms`, nem coluna de origem.

### 3. Estados

| Objeto | Estados | Notas |
|---|---|---|
| Grupo (`family_groups.status`) | 1 Ativo, 2 Dissolvido | `dissolved_reason`: 1 titular, 2 conta do titular eliminada, 3 direito terminado pelo operador |
| Pertença (`family_memberships`) | 1 Ativa, 2 Terminada | `ended_reason`: 1 removido, 2 saiu, 3 conta eliminada, 4 grupo dissolvido. Uma pertença ativa por conta (índice único filtrado) |
| Convite (`family_invites`) | pendente, aceite, revogado, expirado | Derivado de datas, como `account_invites`; validade de 14 dias |
| Direito do grupo (derivado, não guardado) | ativo, suspenso (disputa), expirado (período pago terminou), revogado | Conjunção: grupo Ativo ∧ estado da subscrição concede acesso no instante ∧ sem suspensão por disputa ∧ não `Revoked` |

### 4. Autorização

| Ação | Titular | Membro | Conta sem família | Outra família | Bearer Desktop de conta | Bearer sync / extensão |
|---|---|---|---|---|---|---|
| Ver `GET /api/family` | vista completa | vista própria | `{ role: "none" }` | — | só leitura | recusado |
| Convidar, revogar convite | sim (sessão + antiforgery) | `404` | `404` | `404` | recusado | recusado |
| Aceitar convite | `409 owner-cannot-join` | `409 already-in-family` | sim (nome completo; `family-checkout-pending` bloqueia) | — | recusado | recusado |
| Definir teto de membro | sim | `404` | `404` | `404` | recusado | recusado |
| Remover membro | sim, **com código novo** | `404` | `404` | `404` | recusado | recusado |
| Sair | `409 owner-cannot-leave` | sim, sem código | `404` | `404` | recusado | recusado |
| Dissolver | sim, **com código novo e frase** | `404` | `404` | `404` | recusado | recusado |
| Partilhar/retirar o seu avatar | — | sim | `404` | `404` | recusado | recusado |
| Ver o avatar de um membro | sim, só do seu grupo | `404` | `404` | `404` | recusado | recusado |

«Código novo» é o mecanismo de uso único do ADR-0080 #1 (código TOTP atual, com `last_step`, ou código de recuperação), com erro genérico `400`, `429` no bloqueio por tentativas e o código nunca registado. Não se cria uma janela de «MFA recente» por sessão.

### 5. Quota, bolsa e tetos por membro (≠ P-02)

1. **Bolsa:** para uma conta com pertença ativa e direito ativo, o uso que conta é a **soma dos membros ativos** (as mesmas somas de `GetLogicalUsageAsync`: envelopes vivos, documentos confirmados, reservas ativas) e o limite é a quota do grupo. O número mostrado e o aplicado vêm da mesma contabilidade.
2. **Teto por membro** (`family_member_caps`): perfis **Passwords 250 MB**, **Notas 2 GB**, **Documentos 5 GB** e **personalizado** (10 MB até à bolsa; R-18). O teto é o **total de bytes lógicos do membro** (R-18), guardado em bytes resolvidos no momento da gravação. Os perfis standard são aceites mesmo acima da bolsa de 150 MB («sujeitos à bolsa»): o limite efetivo é sempre o menor dos dois e a bolsa nunca é excedida. A soma dos tetos pode exceder a bolsa. O titular não tem teto. Ausência de linha = sem teto individual.
3. **Decisão de uma escrita** com delta positivo `d`, dentro dos locks: recusa `quota-exceeded` se `uso_bolsa + d > quota`; recusa `member-cap-exceeded` se `uso_membro + d > teto`. Escritas que **não aumentam** o uso nunca são recusadas por estas regras. Baixar um teto abaixo do uso atual não apaga nada: bloqueia só aumentos.
4. **Ordem de locks fixa:** `family_quota_locks` (se houver pertença ativa) → `account_quota_locks` → resto. Todos os escritores (registos, reservas de upload, eliminação de conta) seguem-na. O escritor lê a pertença e o teto, adquire os locks e **revalida** (pertença e versão do teto) já com os locks; se mudaram, repete uma vez ou responde `503`. Lock ocupado ⇒ `503` (`QuotaLockUnavailableFilter`). Aceitar, remover, sair, dissolver e alterar teto correm com o lock da bolsa.
5. **Métrica indisponível é indisponível:** leitura falhada ⇒ `usage: null`; nunca uma estimativa.
6. **Precedência com Pro individual (P-14):** uma conta com Pro individual ativo pode aceitar o convite, com aviso; enquanto a pertença e o direito da família estiverem ativos, o consumo conta para a bolsa e a quota individual não se soma. Sem cancelamento automático.

### 6. Convites

Desenho do ADR-0078 reutilizado: código aleatório de 256 bits, só o **hash** guardado, uso único, 14 dias, no **fragmento** do URL; consumo por `UPDATE` condicional + inserção da pertença (e do teto proposto) na mesma transação. O email do convidado **não é guardado** (só no payload protegido da fila de email, anulado após o envio). Resposta ao titular sempre `202`, exista ou não conta com aquele email. Aceitação recusada com o mesmo `400 invite-invalid` para código inválido, expirado, revogado, usado, grupo dissolvido ou sem lugares. Não há rota de pré-visualização (seria um oráculo). O convite de família **não dispensa** o convite de registo do beta (P-03). O ecrã de aceitação mostra o consentimento: o titular vê nome e apelido, **email completo** e espaço usado e pode definir um limite; só vê uma imagem se o membro a partilhar; não vê passwords, notas, documentos nem a fotografia privada. Conta sem nome e apelido completa-os antes de aceitar.

### 7. Remoção, saída e dissolução

- **Remover** (titular, código novo) e **sair** (membro): pertença Terminada com o motivo, lugar livre de imediato, avatar apagado na mesma transação. A conta, o cofre e os dados do membro **não são tocados**. O direito Cloud do ex-membro termina; aplica-se a regra de cancelamento já existente: **30 dias** de leitura e exportação pela Web contados de `ended_utc`; sync e escrita bloqueados; email de aviso (melhor esforço). O titular não pode sair nem ser removido.
- **Dissolver** (titular, sozinho, sem transferência de titularidade; ≠ P-05): `POST /api/family/dissolve` com código novo e frase `DISSOLVER A FAMÍLIA`. **Antes de qualquer escrita local** cancela a subscrição Família na Stripe com `cancel_at_period_end=true` (idempotente); falha ⇒ `503` e nada é feito. Depois, numa transação com o lock da bolsa: convites revogados, pertenças dos membros Terminadas (motivo 4), avatares apagados, grupo Dissolvido (motivo 1). Os membros ficam com 30 dias de leitura e exportação. **Proposta (P-19):** o titular mantém o período já pago como Pro individual com a quota base do Pro até ao fim desse período. Operação idempotente (`404` no segundo pedido).
- **Fim do período pago sem renovação:** o direito expira para todos; o grupo mantém-se Ativo/«expirado» e reativável por nova subscrição do mesmo titular; a janela de 30 dias aplica-se a todos. Sem dissolução automática nesta fatia (P-19).

### 8. Eliminação de conta (extensão do ADR-0080)

A transação ganha passos sem alterar a ordem dos locks já existentes; o lock novo entra antes de todos: (1) lock da bolsa se houver pertença ativa (ocupado ⇒ `503`, nada apagado); (2) no ramo titular, `IAccountDeletionBilling` cancela a subscrição Família **antes de qualquer escrita local** (falha ⇒ `503`); (3) lock da quota da conta, da linha da conta e revogação (inalterado); (4) membro: pertença Terminada (motivo 3), avatar apagado, auditoria `member-account-deleted`; (5) titular: convites revogados, pertenças Terminadas (motivo 4), avatares apagados, grupo Dissolvido (motivo 2), aviso a cada membro (melhor esforço), membros em janela de 30 dias; (6) restantes passos inalterados. As linhas `family_*` ficam com identificadores de contas em tombstone, sem dados pessoais, como `billing_*`. O registo de perfil e os ícones saem com os registos do cofre. Nome, apelido e `display_name` são limpos no tombstone.

### 9. Reembolsos, disputas e fim de direito (extensão do ADR-0083)

1. **Âmbito por origem:** o processador compara o identificador da **subscrição** da cobrança com `billing_family_subscription_state` (⇒ direito `FamilyCloud`) e com `billing_subscription_state` (⇒ `ProCloud`); nenhuma ⇒ `DisputeAccountUnresolved`, sem suspensão. A conta continua a resolver-se no servidor, nunca a partir de dados do cliente.
2. **Reembolso** abre `RefundReceived` e **nada mais**: nenhum direito muda, nem do titular nem dos membros (ruling 5).
3. **Disputa aberta ou perdida suspende** o direito `FamilyCloud` ⇒ **todos os membros** perdem sync e escrita enquanto durar; ganha/terminada levanta-se; nada é apagado (rulings 1 a 4). A suspensão por disputa continua a ser a fonte de verdade e não a flag reescrita por reconciliação.
4. **«Terminar direito»** (única via de retirar um direito) aceita `{ "right": "FamilyCloud" }`, com `CustomerSupportOperate` e MFA recente, auditado: estado `Revoked`, período pago a terminar agora, grupo Dissolvido (motivo 3) pela via da dissolução, pertenças Terminadas (motivo 4).
5. **Membros inocentes (proposta, P-20):** mantêm sempre 30 dias de leitura e exportação a contar da dissolução, mesmo quando o direito do titular é `Revoked` (divergência deliberada da fórmula do Pro individual, em que `Revoked` não tem janela).

### 10. Visibilidade, imagem e privacidade (≠ P-04)

- O **titular** vê, por membro: imagem de família (se partilhada), nome e apelido, **email completo**, estado, data de entrada, espaço usado (MB/GB) e teto. Não vê conteúdo, nomes de ficheiros, contagens por tipo nem a fotografia privada. O **membro** vê o nome do titular, o seu uso e teto e o estado da bolsa; não vê os outros membros.
- **Avatar de família:** objeto **separado** da fotografia privada, **fora do formato E2E** ([ADR-0085](ADR-0085-formato-dos-registos-de-perfil-e-icones.md) #9). Opt-in do membro, desligado por omissão, revogável a qualquer momento. JPEG 128×128, ≤ 16 384 bytes, re-codificado no cliente (sem metadados). O servidor valida **a estrutura sem descodificar e sem dependência nova** (SOI/EOI, marcadores SOF0 128×128, DQT, DHT, SOS, DRI; sem APPn nem COM; tipo `image/jpeg`; tamanho) e guarda o SHA-256. Guardado em `family_member_avatars` **em claro para o servidor**; só existe com pertença Ativa e é apagado em retirada de consentimento, saída, remoção, dissolução e eliminação de conta. Entrega só ao titular do próprio grupo, de `'self'` (`<img>`), com `nosniff`, `Content-Security-Policy: default-src 'none'`, `Cache-Control: private, no-store` e `ETag`; `404` uniforme. `img-src 'self'` e o resto da CSP **não mudam**. O texto de consentimento diz que o servidor e o titular veem a imagem e que a fotografia privada continua cifrada e só do membro.
- Os DTO nunca contêm `accountId`, tokens, ciphertext ou conteúdo do cofre, nem email de pessoas fora do grupo. O email completo dos membros só aparece na vista do titular.

### 11. Registo com Nome e Apelido (≠ P-12)

`accounts` ganha `first_name` e `last_name` (nulos nas contas existentes; obrigatórios por regra da Application nos registos novos, 1 a 64 caracteres, sem caracteres de controlo, NFC); `display_name` mantém-se e passa a ser gravado como `"<nome> <apelido>"`. Mesmo com SSO, o formulário pede os dois campos. **Contas existentes** cujo `display_name` é o email: por confirmar (P-17); a recomendação é uma **regra de leitura** (nome igual ao email ⇒ «Sem nome»), **sem migração de dados**, aviso não bloqueante e preenchimento obrigatório antes de aceitar um convite de família.

### 12. Esquema, privilégios mínimos, auditoria e retenção

- **Duas partes, deliberadamente.** **Parte A (migration EF, contrato de produção):** `family_groups`, `family_memberships`, `family_invites`, `family_member_caps`, `family_member_avatars`, `family_quota_locks`, `family_audit`, mais `accounts.first_name/last_name`. Têm de estar no contrato porque a eliminação de conta e a contabilidade de quota correm também em Production e têm de tocar nelas, mesmo que lá nunca exista uma família. **Parte B (script aditivo de billing Sandbox, como `SqlServerBillingDisputeSchema`):** `billing_family_subscription_state` e as extensões dos `CHECK` de plano e de direito; fora do contrato de produção, só por comando de Sandbox. Promover o billing ao contrato é o gate G-SQL, que este ADR **não** decide.
- **Privilégios do papel de runtime:** `SELECT, INSERT` e `UPDATE` só das colunas de estado em `family_groups`, `family_memberships`, `family_invites`, `family_member_caps`, `family_quota_locks`; `SELECT, INSERT` em `family_audit`; `SELECT, INSERT, UPDATE(image, image_sha256, updated_utc)` e **`DELETE`** em `family_member_avatars` (único `DELETE` novo, justificado: dado pessoal que tem de desaparecer); `UPDATE(first_name, last_name)` em `accounts`. Sem `DELETE` nas restantes, sem DDL, sem acesso a `accounts` além do existente. Verificado com utilizador restrito, como em `AccountDeletionRuntimePrivilegeTests`. Na parte B, `SELECT, INSERT, UPDATE` das colunas de estado em `billing_family_subscription_state` via `BillingRuntimeGrantMatrix`.
- **Auditoria imutável:** `family_audit` só de acrescento, com `CHECK` de ação em lista fechada (`group-created`, `group-dissolved`, `invite-created`, `invite-revoked`, `invite-accepted`, `member-removed`, `member-left`, `member-account-deleted`, `cap-set`, `avatar-shared`, `avatar-removed`, `right-ended-by-operator`) e trigger `trg_family_audit_immutable` (`AFTER UPDATE, DELETE`, `RAISERROR` + `ROLLBACK`), exigido pelo contrato de prontidão. **Sem emails, nomes, códigos, valores de teto nem domínios.**
- **Retenção (P-08):** registos que provam a relação comercial (`family_groups`, `family_memberships`, `family_audit`, `billing_family_subscription_state`) seguem a retenção de faturação (hipótese de 10 anos, a confirmar com o contabilista); convites expirados ou revogados purgam-se aos 90 dias por tarefa administrativa com credencial própria; avatares apagam-se ao terminar a pertença.
- **Migração:** migration EF tipada com identificador posterior a `20261111020000_AccountDeletion`; atualização do contrato, da prontidão, do preflight (`tools/PocketVault.DatabasePreflight`) e da matriz de privilégios; **backup verificado antes de `--migrate-schema`**; `EfSchemaMigrationCompatibilityTests`. Nenhuma migração em produção sem autorização expressa.

## Testes obrigatórios (resumo; lista completa na especificação §14)

Autorização por rota (titular, membro, sem família, outra família, sessão revogada, cada tipo de bearer, sem antiforgery); enumeração (mesmas respostas); convites (consumo atómico com dois pedidos simultâneos, lugares, expiração, revogação, idempotência); checkout e webhook (duplicado e fora de ordem ⇒ um só grupo; combinação não autorizada; `livemode=true` ignorado; **a composição de Production não regista rota, Price ID nem leitor**); bolsa e tetos com **concorrência** (N uploads do mesmo membro junto ao teto nunca o excedem; ordem de locks sem deadlock); disputas e reembolsos por âmbito; dissolução e remoção com código (sem código, errado, reutilizado ⇒ mesmo `400`; Stripe indisponível ⇒ `503` sem escrita); avatar (validador, entrega, apagamento em todas as saídas, CSP inalterada); eliminação de conta (lock ocupado, Stripe indisponível, tabelas sem dados pessoais); privilégios exatos; auditoria sem dados pessoais. Dados sintéticos; Stripe só falso/gravado ou Sandbox.

## Alternativas consideradas

| Alternativa | Porque não |
|---|---|
| Concessão administrativa de famílias com prazo (a recomendação anterior) | Contraria a resposta P-01; o caminho do pagamento já está verificado e fica exercitado ponta a ponta em Sandbox |
| Tudo (incluindo `family_*`) no script aditivo de Sandbox | A eliminação de conta e a quota correm em Production e dependem de `family_*`; ficaria um contrato de produção que referencia tabelas que só existem em Sandbox |
| Tudo no baseline EF, incluindo o estado de subscrição Família | Mete billing no contrato de produção, o que o ADR-0076 #8 deixou deliberadamente fora (G-SQL) |
| Reaproveitar `billing_subscription_state` para a Família | Uma conta pode ter Pro e Família; o desenho do Pro trata a segunda subscrição como «concorrente» da primeira |
| Janela de «MFA recente» por sessão para as ações destrutivas | Cria estado de sessão novo; o código de uso único do ADR-0080 já existe, com bloqueio por tentativas |
| Avatar como registo cifrado do cofre | O titular não o poderia ver; contraria P-04 |
| Avatar via Canvas ou origem externa | Complica a CSP sem ganho; `<img>` de `'self'` mantém `img-src 'self'` |
| Teto por membro como percentagem da bolsa | Quebra quando o catálogo muda o tamanho da bolsa; bytes resolvidos à escrita são previsíveis |
| Dissolução só por suporte ou eliminação de conta (a recomendação anterior) | Contraria P-05 |
| Cofre partilhado entre membros | Fora de âmbito; exige ADR criptográfico próprio (ADR-0040/0055) |

## Consequências

- Fatia 1 grande: pagamento, pertença, quota com tetos, avatar e dissolução num só ADR; o plano divide-a em tarefas pequenas com testes primeiro.
- O servidor passa a conhecer a relação titular–membros, o email e o nome de cada membro (já os conhece por conta) e, por opção do membro, uma imagem pequena. O consentimento diz-o antes de aceitar.
- A ordem de locks bolsa → conta passa a ser invariante de todos os escritores de quota; é o maior risco de regressão, com teste de concorrência como critério de saída.
- O Pro individual e a Família ficam mutuamente exclusivos na compra (P-16) mas não na pertença (P-14).
- Em Production nada muda para o utilizador: as tabelas existem vazias e a oferta não existe.

## Custo se estiver errado

- **Tetos mal interpretados** (por tipo em vez de total): migração aditiva de `family_member_caps` e nova regra no escritor; os dados não se perdem.
- **Esquema em duas partes mal cortado:** mover tabelas entre contrato e script exige nova migração e atualização de preflight; o custo cresce depois de existirem bases migradas.
- **Avatar legível pelo servidor:** superfície nova (A21); remove-se desligando a rota e apagando a tabela, sem tocar nos cofres.
- **Email completo ao titular:** exposição maior do que a mascarada; reversível trocando o DTO, mas o consentimento já dado perde precisão; por isso o texto de aceitação é parte do contrato.
- **Corrida pagamento-sem-grupo:** em Sandbox o custo é uma revisão manual; se um dia for real seria um reembolso, razão para a reconciliação e o caso `FamilyProvisioningConflict` existirem desde já.
- **Disputa do titular a suspender inocentes:** mitigado por só suspender (nunca apagar) e pela janela de 30 dias dos membros (P-20).

## Decisão de fecho: rulings R-16 a R-23 (2026-11-18)

Respondem às perguntas P-16 a P-23 da especificação §16.2, que o proprietário não respondeu. «Recomendação» = a da especificação; «≠» marca uma divergência dela.

| # | Pergunta | Ruling | Justificação | Estado |
|---|---|---|---|---|
| R-16 | Pro Cloud individual ativo pode comprar também a Família? | **Não**: o checkout recusa (`SubscriptionAlreadyActiveException`) antes de contactar a Stripe. Aceitar um convite continua permitido (P-14). Recomendação. | Evita duas subscrições na mesma conta e a lógica de subscrição concorrente; já é o comportamento de `CheckoutService` para qualquer plano pago. | Implementado e testado antes desta fatia |
| R-17 | Contas existentes cujo nome é o email | **Regra de leitura, sem migração de dados**: nome vazio ou com `@` conta como «sem nome» (`FamilyView.NameOrNone`); o titular nunca vê o email como se fosse o nome. Recomendação. O preenchimento obrigatório antes de aceitar um convite fica ligado ao registo com Nome e Apelido (P-12), **não implementado** nesta fatia. | Nenhuma alteração destrutiva e reversível; o email completo já é mostrado ao titular por P-04. | Regra de leitura implementada; P-12 por fazer |
| R-18 | Detalhes dos tetos | (a) **total do membro**, não por tipo (Recomendação); (b) o convite **não** propõe teto: o titular define-o depois na pertença (≠: a tabela `family_invites` do esquema académico não tem as colunas; evita uma migration só para isto); (c) mínimo do personalizado **10 MB** (≠ 100 MB: a bolsa de demonstração tem 150 MB e 100 MB deixaria o personalizado quase sem escolha); (d) o titular **não** tem teto (Recomendação). Os três perfis standard valem acima da bolsa; o personalizado vai até à bolsa. O perfil **não** é guardado: deriva-se dos bytes (250 MB, 2 GB e 5 GB são os três valores standard). | Mantém o esquema atual sem migration e a semântica «bolsa autoritativa, teto individual». | Implementado (`FamilyCaps`) |
| R-19 | Dissolução e fim da subscrição | (a) **≠**: na simulação, dissolver **não** mantém o período pago do titular como Pro individual; o titular fica, como os membros, com **30 dias de leitura e exportação** e sync/escrita bloqueados; (b) um grupo `expirado` fica Ativo e é reativado por nova subscrição do **mesmo** titular (o estado de billing tem por chave a conta titular e conserva o `group_id`), sem dissolução automática (Recomendação). | (a) Um direito Pro derivado de uma subscrição Família cria o caso «subscrição concorrente» que o ADR evita, não há dinheiro real em jogo e a recomendação ficava por implementar; o texto do ecrã já o diz sem promessas. **Reverter para a recomendação é uma decisão do proprietário** (custo: ler o estado de billing do titular depois da dissolução). | (a) comportamento implementado e testado; (b) coberto pelo desenho |
| R-20 | Janela dos membros quando o direito é `Revoked` | **Sim, 30 dias de leitura e exportação** a contar de `ended_utc`, também em «Terminar direito» e em disputa perdida (Recomendação). | Os membros não causaram a disputa. Diverge da fórmula do Pro individual, em que `Revoked` não tem janela. | Implementado (`IFamilyMembershipEndReader` no `AccountEntitlementResolver`) e testado |
| R-21 | Avatar de família | **Sim às três** (128×128 JPEG ≤ 16 KiB; pode partir de ficheiro novo; o Desktop do titular mostra-o) (Recomendação). | O desenho do §10 mantém-se. | **Não implementado** nesta fatia: o titular vê o monograma. Sem tabela, rota nem validador |
| R-22 | Price IDs de teste | O proprietário cria no painel Stripe **Test mode** os Price IDs mensal e anual **só da base** (5 pessoas); membros adicionais e extras ficam fora (Recomendação). Configuração: `Stripe:FamilyMonthlyPriceId`/`FamilyAnnualPriceId`. A oferta fica visível quando o catálogo ativo marcar `FamilyCloud.Available = true` e o preço de demonstração do catálogo (4,99/49,99 €) é o que a página mostra. | Combinação de preços diferente da base marca `UnauthorizedPriceCombination` sem criar grupo. | Configuração do proprietário; a semente do Sandbox marca a Família como disponível |
| R-23 | Logos: consentimento por dispositivo e teto de 500 sites | **Sim às duas** (Recomendação). | Pertence à fatia 3 (logos), fora desta tarefa. | Sem implementação |

### Outros rulings deste fecho

- **R-MFA («novo TOTP e MFA recente»).** Remover membro e dissolver exigem o **código novo de uso único** do ADR-0080 #1 (TOTP atual com `last_step`, ou código de recuperação): é a própria prova de MFA recente. **Não** se cria janela de MFA por sessão (já decidido no ADR). Rejeição ⇒ `400 stepup-invalid` genérico; bloqueio por tentativas ⇒ `429` com `Retry-After`; o código nunca é registado; um código de recuperação consumido é restituído se a remoção falhar a seguir.
- **R-11.** A aplicação continua só em pt-PT (recomendação mantida; não houve resposta).
- **R-sem-concessão.** Continua a não existir concessão administrativa de famílias, nem `family_demo_terms`, nem coluna de origem.

### Rulings para confirmar pelo proprietário

R-17 (preenchimento do nome só depois do P-12), R-18 (b) e (c), **R-19 (a)** (divergência de recomendação), R-21 e R-22. Os restantes seguem recomendação ou decisão já tomada.

## Estado da implementação (2026-11-18)

Todas as linhas correm em simulação (Stripe Sandbox), com dados sintéticos e sem migrations executadas.

| Requisito | Estado | Onde / prova |
|---|---|---|
| Checkout do plano Família (preço de demonstração do catálogo) | Já existente, só com Price IDs de teste e catálogo com a oferta disponível | `CheckoutService`, `SqlServerFamilyCheckoutEligibility` |
| Webhook com subscrição ativa cria grupo e titular, numa transação, idempotente | Já existente | `FamilyBillingLifecycleTests.PaidFamilySubscriptionCreatesExactlyOneGroup…` |
| Direito derivado do estado da subscrição | `AccountEntitlementResolver` compõe a Família: quota da bolsa, prevalece sobre o Pro individual enquanto a pertença durar; suspensa/revogada não concede | `AccountEntitlementResolverTests` (família) |
| Bolsa partilhada e tetos por membro | Bolsa 150 MB; perfis Passwords/Notas/Documentos/Personalizado; `PUT /api/family/members/{membershipId}/cap` com `{profile, bytes?}` (`profile: null` retira) | `FamilyCapsAndQuotaBoundaryTests`, `FamilyHttpBoundaryTests`, `FamilyGroupStoreTests` |
| Titular vê nome, email, MB/GB e estado; membro vê a bolsa e o seu uso; sem dados de cofres | `GET /api/family` por papel; rotas por `membershipId`, **sem `accountId` nos DTO**; uso nulo = «Indisponível», nunca zero | `FamilyViewDetailsTests`, `FamilyHttpBoundaryTests` |
| Remover membro e dissolver com código novo | Ver R-MFA | `HolderRemovalRequiresVerifiedFreshCode…`, `FamilyDissolutionServiceTests` |
| 30 dias de leitura/exportação na dissolução, remoção e saída | Resolver + `IFamilyMembershipEndReader` | `FormerMemberKeepsThirtyDays…`, `OperatorEndsFamilyRight…` |
| Quota autoritativa em SQL, ordem bolsa → conta, `READCOMMITTEDLOCK` | Já existente (ADR-0066 adendas); acrescentados testes de concorrência e invariantes de estrutura | `ConcurrentWritesByBothMembersNeverExceedThePool`, `ConcurrentWritesByOneMemberNeverExceedHisCap…`, `FamilyQuotaLockInvariantTests` |
| Eliminação de conta respeita a família | Já existente | `AccountDeletionFamilyTests` |
| Disputas por âmbito da subscrição Família; reembolso só abre revisão | Já existente; testado de ponta a ponta nesta fatia | `OpenDisputeOnTheFamilySubscription…`, `OperatorEndsFamilyRight…` |
| «Terminar direito» `FamilyCloud` | **Novo**: estado `Revoked`, grupo Dissolvido (motivo 3), pertenças Terminadas (motivo 4), convites revogados, tetos retirados, auditoria `EndFamily` | `OperatorEndsFamilyRightDissolvesGroupForEveryone…` |
| Gestão só na Web, Desktop lê e remete | Desktop usa o mesmo `GET /api/family` e abre `/account` | `FamilyViewModel` |
| Sem cofres partilhados | Nenhuma tabela, chave ou `vault_memberships` novos | — |

### Divergências deliberadas da especificação (esquema académico)

O esquema `family_*` da migration `20261114000200` é mais simples do que o §4.1 da especificação: chaves `group_id`/`holder_account_id`, `family_member_caps` por `(group_id, account_id)` sem coluna de perfil, sem `joined_utc`, sem avatar nem `first_name`/`last_name`. Esta fatia **não altera o esquema**: o perfil deriva-se dos bytes, a data de entrada não é mostrada e o aviso de «sem nome» é uma regra de leitura. Convites: o corpo de aceitação continua `{familyId, code}` com resposta `409` uniforme e o convite devolve `201 { inviteId, queued }` em vez de `202` e `400 invite-invalid` (a especificação §8.4); alinhar é trabalho futuro, sem impacto na segurança porque o código tem 256 bits e só o hash é guardado.

### Limites desta fatia

Sem avatar de família (R-21), sem Nome e Apelido no registo (P-12), sem alinhamento dos códigos de convite, sem teste ponta a ponta contra a Stripe real (Sandbox) nem contra SQL alojado, e **o direito Cloud continua sem fonte ligada ao acesso a `/api/vault*`**: a composição regista `NoCloudEntitlementSource` (G-WIRE, ver `docs/auth-fase1-5-homologacao-2026-11-06.md`), por isso nem o Pro nem a Família concedem sync pelo Web até esse adaptador ser ligado. O `AccountEntitlementResolver` já devolve o direito correto para a Família; ligá-lo é uma decisão própria.

## Relações

[ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md), [ADR-0085](ADR-0085-formato-dos-registos-de-perfil-e-icones.md), [ADR-0055](ADR-0055-family-plan-and-billing-gates.md), [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md), [ADR-0049](ADR-0049-identidade-administrativa-e-api.md), [ADR-0076](ADR-0076-migrations-ef-sql-server-e-leases-de-upload.md), [ADR-0077](ADR-0077-demonstracao-academica-sandbox-e-github-2026-11-11.md), [ADR-0078](ADR-0078-controlo-de-abuso-do-beta-publico-2026-11-11.md), [ADR-0080](ADR-0080-eliminacao-de-conta-2026-11-11.md) (a estender), [ADR-0083](ADR-0083-politica-de-disputas-reembolsos-e-dados-de-faturacao-2026-11-11.md) (a estender), [commercial-and-extension-decisions-2026-10-22.md](../commercial-and-extension-decisions-2026-10-22.md).

## Adenda (2026-11-24): direito Cloud real e janela dos ex-membros (ADR-0097)

O «G-WIRE» deste ADR fica fechado por [ADR-0097](ADR-0097-direito-cloud-real-g-wire-2026-11-18.md): quando SQL e Stripe Sandbox estão configurados, o titular e os membros com pertença ativa abrem o cofre Web e sincronizam com a quota da bolsa; uma disputa do titular fecha-os a todos. R-20 e R-19 (a) deixam de ser só indicador: a janela de 30 dias a contar de `ended_utc` (saída, remoção, dissolução, «Terminar direito») dá apenas leitura e exportação pela Web, e acabados os 30 dias fecha tudo. Testes: `Family_holder_and_member_share_the_cloud_and_a_dissolved_group_leaves_30_days_of_web_read_for_everyone`, `A_family_member_who_leaves_keeps_only_the_web_window_while_the_holder_stays_open` e `A_family_dispute_on_the_holder_suspends_every_member_and_the_operator_ending_the_right_leaves_the_innocent_window`.

## Adenda (2026-11-24): avatar de família, Nome e Apelido no registo e convite neutro (R-21, P-12, R-17)

Estado: **implementado localmente** (sem push, **migration escrita e exercitada só em LocalDB descartável, nunca executada contra uma base persistente ou de produção**, nada em produção; Stripe só Sandbox; dados sintéticos). Esta adenda substitui, para estes três pontos, as linhas R-17 e R-21 da tabela de rulings, o parágrafo «Divergências deliberadas» e os «Limites desta fatia». Migration: `20261124000100_FamilyAvatarsAndRegistrationNames` ([ADR-0076](ADR-0076-migrations-ef-sql-server-e-leases-de-upload.md), adenda de 2026-11-24).

### Avatar de família (R-21)

- **Objeto à parte, opt-in do membro.** `family_member_avatars` (uma linha por **pertença Ativa de um membro**; o titular nunca tem avatar). Separado da fotografia de perfil da conta (`account_profile_photos`, [ADR-0094](ADR-0094-fotografia-de-perfil-partilhada.md)): enviar, mudar ou retirar um não altera o outro. Legível pelo servidor e pelo titular do grupo; fora do cofre cifrado. O texto de consentimento (Web) diz que o servidor e o titular veem a imagem e que a fotografia privada continua cifrada e só do membro.
- **Pipeline único (divergência do §10).** O §10 previa validar só a estrutura JPEG «sem descodificar». Como o [ADR-0094](ADR-0094-fotografia-de-perfil-partilhada.md) entretanto introduziu o SkiaSharp e o processador de fotografia, o avatar **reutiliza esse processador**: o servidor descodifica e **re-codifica sempre** (corpo ≤ 2 MiB lido com tempo-limite antes de ocupar uma vaga, cabeçalho validado antes de alocar, ≤ 8192 px por lado e 8 Mpx, só JPEG/PNG estáticos, orientação aplicada, EXIF e restante metadata perdidos, **as mesmas duas vagas de descodificação** partilhadas com a fotografia, 429 + `Retry-After` se ocupadas). Saída: JPEG até **128 px e 16 384 bytes** (qualidades 85 a 20). Nunca se guarda o original, o nome do ficheiro nem o tipo declarado. O «nome aleatório» é o `avatar_id`: um GUID aleatório por envio, que é a única «versão» exposta no URL (`?v=`) e muda em cada substituição.
- **Esquema (migration escrita, não executada).** `family_member_avatars(membership_id PK/FK, avatar_id, image varbinary(max), image_sha256 binary(32), updated_utc)` e `CHECK (DATALENGTH(image) BETWEEN 1 AND 16384)`. **Correção da especificação:** `varbinary(16384)` não existe no SQL Server (o máximo explícito é 8000); o limite é a restrição, como na fotografia. A ação de auditoria `avatar-shared`/`avatar-removed` já estava na lista fechada da migration `20261114000200`; as linhas de auditoria só levam o identificador do grupo e do ator, nunca imagem, nome nem email.
- **Quota própria, estrutural.** Uma linha por pertença, 16 KiB cada, só membros: no máximo **(lugares - 1) × 16 KiB = 64 KiB por grupo** (≈ 1,6 MiB no teto de 25 contas), fora do contador de armazenamento Cloud do cofre. Não há contador novo.
- **Grants mínimos do runtime** (sem DDL): `SELECT, INSERT, DELETE` e `UPDATE(avatar_id, image, image_sha256, updated_utc)` em `family_member_avatars`; matriz, script `Grant-RuntimePermissions.sql` e oráculo dos testes alinhados (`RuntimeGrantScriptDriftTests`).
- **Rotas.** `PUT /api/family/me/avatar` (só membro, cookie + antiforgery, limite `family-avatar-writes` 5/10 min por conta e origem; `204`, `400 invalid-avatar`, `404` se não for membro, `413`, `429`), `DELETE /api/family/me/avatar` (idempotente, `204`), `GET /api/family/members/{membershipId}/avatar` (só o titular do **mesmo** grupo; `404` uniforme; `image/jpeg`, `nosniff`, `Cache-Control: private, no-store`, `Content-Security-Policy: default-src 'none'`, `ETag` do SHA-256 com `304`; limite `family-avatar-reads` 120/min). O cabeçalho do avatar sobrepõe-se à CSP global (mais estrita, nunca mais fraca); `img-src 'self'` não muda. **O bearer Desktop de conta pode ler** o avatar (só leitura): a linha «Bearer Desktop de conta: recusado» do §4 fica substituída, porque o R-21 exige que o Desktop do titular o mostre; as escritas continuam só por cookie Web.
- **Vistas.** O titular recebe, por membro, `avatarVersion` (GUID aleatório) e a Web/Desktop mostram a imagem ou um monograma; o membro recebe só `ownAvatarShared` (booleano). Um membro nunca vê o avatar de outro nem a versão de ninguém.
- **Ciclo de vida.** O avatar é apagado **na mesma transação** de: sair, ser removido, dissolução pelo titular, «Terminar direito» (operador), eliminação de conta do membro e do titular, e retirada do consentimento. As escritas tomam primeiro o lock da bolsa, como as saídas de pertença, por isso uma saída concorrente nunca deixa um avatar de uma pertença terminada (teste de corrida).
- **UI.** Web (`family.js`): consentimento + escolha de ficheiro + «Retirar a imagem» para o membro; imagem 40 px ou monograma para o titular; textos pt-PT informais ([glossário](../ux/glossario-pt-pt-2026-11-17.md)). Desktop (vista da Família, só leitura): lista de membros com a imagem do avatar (decodificada só em JPEG de ≤ 128 px, bytes limpos, falha ⇒ monograma) e, para o membro, a nota «Estás a partilhar a tua imagem…»; a gestão continua só na Web.

### Nome e Apelido no registo (P-12) e R-17

- **Obrigatórios** em todos os modos de registo (aberto/académico, por convite e de proprietário) em `POST /api/auth/register/begin`: `firstName` e `lastName`, 1 a 64 caracteres cada depois de aparados, NFC, sem caracteres de controlo, invisíveis (formato/separadores) nem «@», e o nome composto («Nome Apelido») até 128 caracteres. Falta ou valor inválido ⇒ `400 {"error":"invalid-name"}`. A validação só depende do corpo do pedido (nunca do email, convite nem do estado das contas), vem antes de qualquer hash de password ou acesso a SQL e por isso não é um oráculo de enumeração; um email já registado continua a receber a mesma resposta que um novo (decoy). O limite de pedidos por origem e o corpo máximo (8 KiB) mantêm-se.
- **Divergência do §11:** **sem colunas `first_name`/`last_name`**; o nome fica composto em `accounts.display_name` (128). Para o registo guardar o nome entre `begin` e `confirm`, `pending_account_registrations` ganha `display_name nvarchar(128) NULL` (a mesma migration); a conta nasce com esse nome ao confirmar o segundo fator.
- **Contas existentes: sem alteração destrutiva.** Nome vazio ou igual ao email (contém «@») é «Sem nome» **só na leitura** (`AccountDisplayName.IsMissing`, o mesmo critério de `FamilyView.NameOrNone`). `GET /api/account/profile` devolve `{displayName, nameRequired}` e `PUT /api/account/profile` (`{firstName,lastName}`, cookie + antiforgery, 10/10 min) completa o nome; o painel «O teu nome» da página Conta pede-o com aviso não bloqueante. O runtime já tinha `UPDATE(display_name)`: sem grant novo.
- **Convite exige nome.** Aceitar um convite com a conta «sem nome» devolve `409 name-required` e nada é consumido.

### Convite alinhado ao contrato neutro

- `POST /api/family/invites` devolve **`202 {inviteId, expiresUtc}`** (antes `201 {inviteId, queued}`), igual exista ou não conta com aquele email.
- `POST /api/family/invites/accept`: **`400 {"error":"invite-invalid"}`** idêntico para corpo mal formado, código inválido, expirado, revogado, usado, grupo dissolvido ou sem lugares; só situações do **próprio** chamador têm 409 distinto (`already-in-family`, `owner-cannot-join`, `name-required`). Compatível com os testes existentes (nenhum afirmava 201/409 de aceitação); o cliente Web e o texto de erro foram atualizados. **Limite conhecido:** o armazenamento só devolve «não» para os restantes impedimentos do próprio chamador (checkout de Família pendente, Pro individual ativo, quota); estes aparecem também como `invite-invalid` (não há estado novo no `IFamilyGroupStore`), por isso o utilizador não sabe qual foi a causa.

### Rulings para confirmar pelo proprietário (R-24 a R-27)

| # | Ruling | Justificação |
|---|---|---|
| R-24 | O avatar é re-codificado no servidor (SkiaSharp, mesmo processador da fotografia) em vez de validado por estrutura. | O pipeline já existe e está testado; evita um validador de JPEG à mão e remove metadata. Custo: o servidor descodifica a imagem (as duas vagas partilhadas limitam o CPU). |
| R-25 | Sem colunas `first_name`/`last_name`; nome composto em `display_name` (≤ 128; partes ≤ 64). | Evita DDL em `accounts`; duas partes de 64 não cabem juntas (a coluna tem 128). |
| R-26 | O bearer Desktop de conta lê o avatar (só leitura). | O R-21 pede que o Desktop do titular o mostre. |
| R-27 | Recusas do próprio chamador no convite que o armazenamento não distingue aparecem como `invite-invalid`. | Evita alterar o contrato do armazenamento nesta fatia; uniformiza para não revelar estado. |

### Testes (reais, sintéticos)

`FamilyAvatarStoreTests` (12, LocalDB), `FamilyAvatarHttpTests` (6), `FamilyInviteContractTests` (8), `AccountProfileNameTests` (3), `AccountDisplayNameTests`, `AcademicPublicRegistrationTests` (nome obrigatório e conta nascida com o nome), `OwnerBootstrapHttpTests`, `AccountDeletionFamilyTests` e `FamilyBillingLifecycleTests` (avatar apagado ao eliminar conta e em «Terminar direito»), `DesktopAccountGatewayTests`/`FamilyViewModelTests` (avatar no Desktop) e JS (`family-avatar`, `profile-name`, `academic-registration`, `account-enrollment`). Mutações mortas: apagar o avatar ao sair, ler sem exigir o titular do grupo, aceitar sem verificar a situação do chamador, ignorar o `invalid-name` no endpoint e na camada de serviço.

## Adenda — 2026-11-25 (convite repetido com a mesma `Idempotency-Key`)

`POST /api/family/invites` exige uma `Idempotency-Key` por convite. **Repetir a mesma chave não reenvia o email**: o armazenamento mantém o convite, o código e o email originais, e a resposta continua a ser `202 {inviteId, expiresUtc}` com o **prazo guardado** do convite (antes devolvia um prazo novo de 14 dias a partir de agora, que o convite não tinha). A resposta não promete envio. Para reenviar o email o titular usa uma **chave nova** (novo convite). O corpo continua igual quer exista ou não conta com o endereço, pelo que a anti-enumeração não muda.
