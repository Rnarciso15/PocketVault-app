# ADR-0073 — Custódia da chave de assinatura das licenças Lifetime Local (PVLL/v1)

- **Estado:** **proposta, em revisão pelo proprietário** (2026-11-11). O **princípio** já está decidido no [ADR-0069](ADR-0069-decisoes-de-lancamento-2026-11-11.md) #6 (chave privada ECDSA P-256 offline e cifrada; emissão por serviço/processo só de assinatura controlado pelo proprietário; a chave nunca no host web nem no repositório). Tudo o que este ADR acrescenta (cerimónia, backups, fluxo de emissão, resposta a comprometimento) é **proposta** até ao «aceite» do proprietário. Nada aqui gera chaves, emite licenças, altera código, esquema ou produção.
- **Fecha o gate G-KEY** do [ciclo comercial Stripe](../commercial-stripe-lifecycle-2026-11-05.md) e o item 10 do [checklist de produção](../production-readiness-2026-11-11.md), depois de aceite e implementado.
- **Relacionadas:** [ADR-0051](ADR-0051-licenca-lifetime-local-assinada-offline.md) (formato PVLL/v1, keyring e limites), [ADR-0061](ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md) (ativação autenticada), [ADR-0064 comercial](ADR-0064-ciclo-comercial-stripe-e-entitlements.md), [ADR-0068](ADR-0068-decisoes-do-proprietario-g5-2026-11-11.md) #5 (disputa/reembolso), [ADR-0057 atualizações assinadas](ADR-0057-desktop-signed-updates.md) (precedente de chave offline). Desenho do serviço de assinatura: [licensing-signing-service-design-2026-11-11.md](../licensing-signing-service-design-2026-11-11.md).
- **Não altera:** formato PVLL/v1, algoritmo, cofre, Argon2id, AES-256-GCM, DPAPI, nem a invariante de caminhos (`AppDataVaultPaths`). Qualquer alteração de formato exige ADR próprio e migração versionada (regras do projeto).

## 1. Contexto e estado verificado no código (2026-11-11, `master` 38198439)

| Facto | Evidência |
|---|---|
| O keyring de produção do Desktop está **vazio** (`new TrustedLicenseKeyRing([])`); sem pública de release nenhuma licença comercial valida | `src/PocketVault.App/CompositionRoot.cs:67` |
| O keyring aceita até 32 públicas SPKI P-256, sem duplicados; `KeyId` ASCII alfanumérico/`-`/`_`, 1–64 | `TrustedLicenseKeyRing.cs`, `LicenseEnvelopeCodec.IsValidIdentifier` |
| O assinador recebe um handle `ECDsa` do operador, não gera, exporta nem persiste a chave | `EcdsaLifetimeLicenseSigner.cs` |
| O emissor chama `ILifetimeLicenseIssuanceAuthority.AuthorizeAsync(operationId)`; `operationId` = `grant_id` interno, nunca do cliente; devolve `LicenseId`, `AccountId`, revisão 1 | `LifetimeLicenseIssuer.cs`, `SqlServerLifetimeGrantStore.cs` |
| Concessão Lifetime só nasce de sessão Stripe **paga** com o mesmo montante/moeda/sessão; uma ativa por conta (índice único filtrado), uma por `license_id`, por tentativa e por sessão; segunda compra → `ManualReview` | `SqlServerBillingLifecycleSchema.cs`, [ciclo Stripe §2](../commercial-stripe-lifecycle-2026-11-05.md) |
| Hoje a entrega é **síncrona e assinada no processo web**: `POST /api/billing/licenses/lifetime` → `LifetimeLicenseDeliveryService` → emissor → assinador com chave em memória; só é composta com chaves **Sandbox** (`PocketVault:Licensing:Sandbox:LifetimePrivateKeyPkcs8Base64`), ignorada em Production | `BillingEndpoints.cs`, `BillingSandboxComposition.cs` |
| Cada reemissão atual usa `clock.GetUtcNow()`: o `IssuedAt` muda a cada chamada; a identidade da licença é `LicenseId`/revisão, não os bytes | `LifetimeLicenseIssuer.cs`; ADR-0051 |
| Existe um precedente de chave **offline**: `tools/PocketVault.UpdateManifestSigner` e o ADR-0057 (chave de atualizações offline, fora do repositório e do CI, rotação anunciando a chave seguinte antes de a usar) | ADR-0057 |

**Consequência de desenho:** a decisão #6 do ADR-0069 é incompatível com o fluxo síncrono atual em Production. O host web **não pode** assinar. A entrega passa a ser **assíncrona** (pedido → assinatura offline → entrega). O código de Sandbox pode manter assinatura em processo **apenas com chaves efémeras de teste**, e a composição de Production tem de recusar qualquer configuração de chave privada (teste a criar, §10).

## 2. Decisão proposta (resumo)

1. Existe **uma chave de assinatura PVLL de produção**, ECDSA P-256 (nistP256), gerada **offline**, numa máquina limpa, sem rede e testemunhada (§3). A chave privada **nunca** é escrita em disco em claro, nem entra no repositório, no host web, em CI, em chat ou em email.
2. A chave é guardada **cifrada** em dois suportes distintos, com passphrase **separada** (§4); partilha Shamir opcional da passphrase (§4.3).
3. Emissão por **processo de assinatura isolado e controlado pelo proprietário**, em máquina offline que **assina lotes** de pedidos trazidos por um «estafeta» manual (§6). Recomendação: **modelo C (lote assistido)**; o modelo B (serviço sempre ligado) e o D (KMS/HSM) ficam registados como alternativas e gatilhos de revisão.
4. A chave pública entra no keyring **por alteração de composição revista e numa release**, nunca no ficheiro de licença, nem descarregada em rede (§5).
5. Uma concessão por conta e uma licença por concessão, com defesas em três camadas: base de dados, ledger do assinador e conferência humana com a Stripe (§7).
6. Comprometimento da chave tem plano: rotação de emergência por **retirada da pública afetada e reemissão em lote** a partir da base de concessões, com comunicação (§9).
7. A chave de **Pro Cloud (PVCE/v1)** é **outra chave, com outro regime** (§11): este ADR cobre só PVLL.

## 3. Cerimónia de geração da chave

Objetivo: obter um par P-256 cuja privada nunca tocou numa máquina com rede ou num suporte não cifrado, e deixar prova de **quem, quando, onde e com que ferramenta**, sem registar o segredo.

**Pré-requisitos (a preparar antes do dia):**
- Máquina dedicada (portátil velho) com sistema reinstalado de um suporte oficial verificado, **sem rede** (Wi‑Fi/Bluetooth desligados por hardware ou removidos), sem contas cloud, histórico do clipboard e telemetria desativados, antivírus atualizado **antes** de cortar a rede. Alternativa aceitável: sistema live de arranque a partir de USB, sem disco interno.
- Ferramenta de assinatura (§6, documento de desenho) construída a partir de fonte **revista e etiquetada** (tag assinada); o SHA-256 do binário é registado antes da cerimónia e conferido no dia. Não existe ainda; é trabalho de implementação.
- Suportes novos e etiquetados: 2 pens/discos para a chave cifrada (marcas ou lotes diferentes), 1 para transporte de ficheiros públicos; envelopes invioláveis para o papel da passphrase/partes Shamir.
- Pessoa de confiança como **testemunha** (não precisa de perceber de criptografia; confirma o procedimento e assina o registo).

**Passos:**
1. Verificar o hash do binário da ferramenta e o estado «sem rede» (adaptadores desligados) e registar versão do SO.
2. Gerar o par com o CSPRNG do sistema (`ECDsa.Create(ECCurve.NamedCurves.nistP256)` ou equivalente da ferramenta) **em memória**. Nunca com `Random`; nunca com semente fornecida pelo utilizador.
3. Exportar a privada **diretamente** como PKCS#8 cifrado (`EncryptedPrivateKeyInfo`, PBES2 com PBKDF2‑HMAC‑SHA256 e AES‑256, contagem de iterações elevada — valor a fixar na implementação, ≥ 600 000 como mínimo de partida; ver §12) com a passphrase escolhida no momento. A privada não decifrada nunca é gravada em disco. A passphrase é digitada no ecrã sem eco, com ≥ 6 palavras aleatórias (diceware) ou ≥ 20 caracteres aleatórios, e **não** é guardada no mesmo suporte.
4. Calcular e **mostrar** a chave pública (SPKI DER, Base64) e a **impressão digital** = SHA-256 do SPKI (hex). Derivar o `KeyId` proposto: `pvll-` + primeiros 16 bytes dessa impressão em hex minúsculo (37 caracteres, dentro da regra de identificadores; segue a convenção do ADR-0057 para o `keyId` das atualizações). 
5. **Prova de integridade do par sem emitir licença:** assinar uma mensagem de teste com **domínio separado** (por exemplo `PocketVault.KeyCeremony.v1\0<data><fingerprint>`), verificar com a pública e confirmar. **Nunca assinar um PVLL sintético com a chave de produção**: seria uma licença válida para qualquer instalação que a importe.
6. Escrever a chave cifrada nos 2 suportes (cópias idênticas), reler e voltar a decifrar cada uma (com a passphrase) para provar legibilidade e igualdade de hash do ficheiro cifrado.
7. Limpar a memória/ficheiros temporários; desligar a máquina; selar suportes e passphrase/partes em envelopes etiquetados.
8. Preencher o **registo da cerimónia** (modelo abaixo), assinado por proprietário e testemunha.
9. Fora da máquina offline, o proprietário leva **só** o ficheiro de registo e a pública (SPKI + fingerprint) e abre um PR de composição (§5).

**Registo da cerimónia (público no repositório depois de revisto; contém só dados não secretos):**

| Campo | Conteúdo |
|---|---|
| Data/hora, local (descritivo) | [A PREENCHER PELO PROPRIETÁRIO] |
| Participantes | nomes ou iniciais do proprietário e da testemunha |
| Máquina e SO | identificação da máquina (sem números de série pessoais), versão do SO |
| Ferramenta | versão, commit/tag, SHA-256 do binário |
| Chave | `KeyId`, SPKI Base64, **fingerprint SHA-256** |
| Cópias | n.º de suportes, etiquetas (ex. «PVLL‑A», «PVLL‑B»), locais de custódia (descrição genérica) |
| Passphrase | **apenas** o método de custódia (ex. «envelope selado, local X; partes Shamir 2‑de‑3 com A, B, C»); nunca o valor |
| Verificações | resultado da prova de integridade (passo 5) e da releitura (passo 6) |
| Assinaturas | proprietário e testemunha |

O registo **não contém** a privada, a passphrase, o conteúdo dos envelopes, nem capturas de ecrã com segredos. Fotografias/capturas, se existirem, só do estado «sem rede» e do fingerprint.

## 4. Armazenamento cifrado e cópias de segurança

### 4.1. Formato e camadas

- Ficheiro `pvll-<keyId>.p8.enc` = PKCS#8 cifrado com PBES2 (§3 passo 3). É um formato padrão do .NET/OS, não criptografia inventada.
- Camada adicional recomendada: o suporte inteiro cifrado (BitLocker To Go ou VeraCrypt) com **outra** passphrase. O proprietário decide se compensa a complexidade (§12).
- Na máquina de assinatura, o ficheiro é lido, decifrado **em memória** pelo tempo de uma sessão de assinatura e descartado; nunca em ficheiros temporários, pagefile sem proteção ou clipboard.

### 4.2. Cópias

- **Duas cópias** em suportes **distintos** (tecnologia/marca/lote) e **locais físicos distintos** (por exemplo casa e cofre bancário ou pessoa de confiança). Nenhuma na cloud, no email, no repositório ou em dispositivos ligados à rede de forma permanente.
- Passphrase **separada dos suportes**, nunca no mesmo local nem no mesmo envelope que uma cópia; guardada em papel (selado) e/ou em gestor de passwords do proprietário **que não seja** o cofre PocketVault em produção.
- Verificação anual: numa máquina offline, decifrar cada cópia, assinar a mensagem de teste do §3 passo 5 e verificar contra a pública publicada; renovar o suporte de 2 em 2 anos (degradação de flash).

### 4.3. Partilha de segredo (Shamir) — opcional

Dividir a **passphrase** (não a chave) em partes 2‑de‑3 ou 3‑de‑5 (SLIP‑39 ou equivalente) e entregar partes a pessoas/locais de confiança resolve a **continuidade** (incapacidade ou morte do proprietário) sem ter um único ponto de falha. Custos: complexidade, risco de conluio/fuga de partes, necessidade de testar a recomposição. **Recomendação:** adotar para a passphrase só se o proprietário tiver pelo menos duas pessoas de confiança e executar o teste de recomposição na cerimónia. Decisão do proprietário (§12).

> Impacto da perda da chave: **licenças já emitidas continuam válidas** (a validação é offline e só precisa da pública). Perde-se a capacidade de emitir novas e de reemitir; recupera-se com uma **nova** chave (rotação, §5) e reemissão a partir da base de concessões.

## 5. Chave pública, keyring e rotação

- A pública (SPKI) e o `KeyId` entram em `TrustedLicenseKeyRing` na **composição Desktop** (`App/CompositionRoot.cs`) por PR revisto, com o registo da cerimónia e a impressão digital no corpo do PR e num documento do repositório. Release assinada/etiquetada. **Nunca** vem do ficheiro de licença, do servidor ou da rede (ADR-0051).
- **Ordem obrigatória para ativar uma chave nova:** (1) publicar a pública numa release; (2) esperar adoção razoável (as atualizações já são autenticadas pelo manifesto offline do ADR-0057); (3) só então começar a emitir com ela. Se se emitir antes, um Desktop antigo **não valida** licenças assinadas com a chave nova. A página de entrega deve avisar «atualiza o PocketVault» quando a validação falhar por `KeyId` desconhecido. (Esta mensagem é trabalho de implementação.)
- **Rotação normal** (preventiva, não é emergência): gatilhos propostos — 5 anos, mudança de custódia/pessoas, deteção de fragilidade no suporte, depreciação do algoritmo, ou o limite de 32 chaves a aproximar-se. Procedimento: nova cerimónia → nova pública na release com a(s) antiga(s) **mantida(s)** → período de adoção → emissão passa para a chave nova → a privada antiga é arquivada cifrada (para reemitir/validar se necessário) ou destruída por decisão do proprietário. As públicas antigas **não se retiram** em rotação normal (ADR-0051).
- Um `KeyId` nunca é reutilizado; um `KeyId` assinado no payload impede troca por alias.
- A impressão digital da pública de produção é publicada no repositório e (opcionalmente) no site/Help para quem quiser conferir. Um canal controlado pelo mesmo host não prova nada contra o host: a prova real é o PR revisto e a tag assinada.

## 6. Fluxo de emissão após o pagamento — modelos comparados

Comum a todos: o webhook Stripe verificado cria a concessão (`billing_lifetime_grants.Active`), como hoje. A **autoridade** de que a concessão é legítima continua a ser a base de dados do host + a Stripe; a custódia protege a **chave**, não impede que um host comprometido peça licenças para contas falsas (mitigação em §7.3).

| Critério | **A — Fila offline pura (manual, caso a caso)** | **B — Serviço de assinatura online isolado** | **C — Lote assistido (recomendado)** | **D — KMS/HSM na cloud** |
|---|---|---|---|---|
| Onde está a chave | Offline, cifrada | Cifrada em disco, **decifrada em memória** num processo ligado à rede (saída) | Offline, cifrada; só decifrada na máquina offline durante a sessão | Dentro do HSM do fornecedor, não exportável |
| Cumpre ADR-0069 #6 («offline e cifrada», «processo só de assinatura controlado por mim») | Sim | **Parcial**: a chave fica ligada a rede enquanto o serviço corre | **Sim** | **Não** (chave num fornecedor; muda o princípio) |
| Latência até ao cliente | Horas/dias, humana por pedido | Segundos | Horas até ao dia seguinte (lote) | Segundos |
| Esforço operacional | Alto por licença | Baixo | Baixo/médio: 1 sessão por lote | Baixo |
| Risco de roubo da chave | Muito baixo | **Médio/alto** (máquina online do proprietário, malware, acesso remoto) | Muito baixo | Baixo (política IAM), mas dependente do fornecedor |
| Risco de emissão fraudulenta por host comprometido | Baixo se houver conferência humana | **Alto** (assinatura automática de qualquer pedido) | Baixo com conferência e limites (§7.3) | Alto sem controlos adicionais |
| Dependências novas | Nenhuma de runtime | Máquina sempre ligada; autenticação host↔serviço | Ferramenta de estafeta e de assinatura (trabalho de implementação) | Fornecedor, custo, DPA, SDK |
| Escala | Má | Boa | Boa até centenas por lote | Muito boa |
| Reemissão em massa (§9) | Muito lenta | Fácil | **Fácil** (o assinador processa N pedidos) | Fácil |

**Recomendação: C (lote assistido) para o beta e o primeiro ano**, com estas regras:
1. O host regista o pedido e mostra «A licença será emitida no próximo lote (normalmente até X horas)». Um email transacional avisa quando estiver pronta; a conta mostra o estado.
2. Uma vez por dia (ou a pedido), o proprietário exporta o **ficheiro de pedidos** (§2 do documento de desenho), leva-o por suporte amovível à máquina offline, assina, e devolve o **ficheiro de licenças** ao host por uma importação autenticada.
3. A entrega ao cliente continua a ser autenticada por sessão e **idempotente**: devolve a licença já guardada; não volta a assinar.
4. Gatilhos para rever e passar a B ou D: > ~50 vendas/semana, queixas reiteradas de latência, ou se o proprietário aceitar um equipamento dedicado. B só com chave num **token de hardware** (PIV/YubiKey‑class, não exportável) e aprovação com PIN/toque, para que o malware não consiga assinar em massa — mas isso contraria o backup por duas cópias (a chave não seria exportável), pelo que exige novo ADR.

Alternativa registada: **token de hardware como armazenamento primário** (PIV com P‑256). Prós: chave não exportável, assinatura com PIN/toque. Contras: sem cópia de segurança do mesmo par (para continuidade teria de se gerar nova chave e rodar), dependência de driver/fornecedor, e a escolha do hardware não está feita. Não adotada nesta proposta.

## 7. Proteção contra emissão duplicada e indevida

### 7.1. Estado atual (verificado)
- `billing_lifetime_grants`: PK por `grant_id`; índices únicos `source_attempt_id`, `license_id`, `provider_session_id`, e **um `Active` por conta**. O código de concessão exige sessão `paid` com o montante e a moeda esperados.
- O emissor deriva `LicenseId` e `AccountId` **da concessão**, nunca do pedido do cliente; a revisão é 1.

### 7.2. Camadas adicionais propostas
1. **Estado de emissão no host** (nova tabela, por migração explícita e com os gates de backup): uma linha por concessão, `UNIQUE(grant_id)` e `UNIQUE(license_id)`, estados `Pending → Signed → Delivered` (+ `Cancelled`, `Failed`), carimbos UTC, `key_id`, lote e o blob PVLL (público, 100‑150 bytes; **não** colocar em logs). A entrega devolve o blob guardado: o `IssuedAt` fica estável.
2. **Ledger do assinador (append‑only, offline):** regista `(grant_id, license_id, account_id, revision, key_id, SHA‑256 da licença, lote, instante)`. Recusa: (a) mesmo `grant_id`/`license_id` com `account_id` ou `revision` diferentes; (b) segundo `license_id` para o mesmo `account_id` sem autorização expressa de reemissão (§7.4); (c) pedidos acima do limite do lote ou da janela. O ledger é a defesa que **não depende do host**.
3. **Conferência humana:** cada pedido leva o `provider_session_id` Stripe (não vai para a licença). O proprietário confirma no Dashboard Stripe que cada sessão está paga e não reembolsada nem em disputa, e que o total de pedidos do lote coincide com as vendas Lifetime do período.
4. **Reentrega idempotente:** reinstalar o Desktop e pedir a licença outra vez devolve o mesmo ficheiro; reenviar um lote já processado não cria licenças novas (as linhas já estão `Signed`).

### 7.3. O que a custódia não resolve
Um atacante com controlo da base de dados do host pode criar uma concessão falsa. A conferência com a Stripe (7.2.3) e os limites do assinador (7.2.2) existem para o travar; não é possível uma garantia criptográfica. Documentar este limite no runbook.

### 7.4. Reemissão legítima
Perda do ficheiro, reinstalação ou mudança de PC: **reentrega do mesmo ficheiro**, sem nova assinatura. Nova assinatura só para (a) rotação de emergência (§9), (b) correção de erro com decisão registada do proprietário. Transferência de titularidade fica fora (não decidida; ver §12).

## 8. Revogação

- **Revogação lógica (disponível):** `billing_lifetime_grants.status = Revoked` (reembolso total decidido pelo operador, ADR-0068 #5; disputa perdida; fraude). Efeito: deixa de ser entregue/reemitida, deixa de contar para o desconto Pro (servidor), `Pending` passa a `Cancelled`.
- **Revogação técnica de uma licença já instalada: não existe.** O PVLL/v1 não tem expiração nem verificação online; uma cópia continua válida no PC (ADR-0051, limitações). Os textos legais não podem prometer o contrário.
- **Possível evolução (não decidida, exigiria ADR e nenhuma alteração de formato PVLL/v1):** lista de `LicenseId` revogados dentro do **manifesto assinado de atualizações** (ADR-0057), aplicada quando o Desktop a vir; falha‑aberta se nunca a vir. Custo: fora do âmbito do beta.

## 9. Resposta a comprometimento da chave

**Gatilhos:** suspeita razoável de acesso à privada ou à passphrase (suporte perdido/roubado, malware na máquina de assinatura, partes Shamir comprometidas), licenças falsas encontradas, ou a privada aparecer em local indevido.

1. **Contenção imediata:** parar os lotes; desativar a importação de licenças no host; registar o incidente (sem segredos).
2. **Avaliar o alcance:** compara o **ledger** do assinador e a tabela de emissão do host com as licenças em circulação. Uma licença falsa não pode ser distinguida de uma legítima pela assinatura (o `IssuedAt` é assinado pelo atacante); só a **lista de concessões legítimas** do servidor permite distinguir.
3. **Rotação de emergência (ao contrário da normal):** nova cerimónia → nova pública (`KeyId` novo) → release com a nova pública e **sem a pública comprometida** → reemissão em lote, com a chave nova, de **todas** as concessões `Active` da base (mesmo `LicenseId`/`AccountId`, `IssuedAt` novo, revisão 2 se se decidir usar a revisão como época — decisão do proprietário, §12). O Desktop que instalar a release deixa de aceitar licenças da chave comprometida e pede ao cliente que descarregue a nova no portal. É esta a «invalidação por época».
4. **Limite honesto:** Desktops que não atualizem continuarão a aceitar licenças da chave comprometida; as licenças falsas continuam a funcionar nessas instalações. A retirada da pública «pode invalidar licenças legítimas» (ADR-0051), por isso o fluxo de reemissão automática tem de existir **antes** de publicar a release.
5. **Comunicação:** email a todos os titulares Lifetime (via outbox, sem links com tokens), aviso na aplicação (barra de estado) e no site/Help, texto sem alarmismo: o que aconteceu, o que está afetado (licença Lifetime, não o cofre nem as passwords), o que fazer (atualizar e descarregar novamente), e como pedir ajuda sem enviar segredos. Notificar a CNPD apenas se houver dados pessoais envolvidos (o PVLL contém um GUID de conta e não é segredo, mas a avaliação cabe ao jurista).
6. **Pós‑incidente:** revisão da causa, ajustes à custódia, atualização deste ADR e do registo.

## 10. Registo e auditoria (sem segredos)

- **Host:** tabela de emissão (estados e carimbos), eventos de entrega (conta, concessão, resultado, sem o blob), falhas de importação. Os logs de aplicação **nunca** incluem o conteúdo da licença, a passphrase, chaves, nem o pedido completo (ADR‑0051: a prova não é segredo, mas contém o GUID da conta).
- **Assinador:** ledger append‑only e registos de sessão (quem, quando, ferramenta, lote, contagens, hash do ficheiro de entrada/saída). Sem passphrase, sem chave, sem a licença completa.
- **Cerimónias e rotações:** registo do §3 no repositório (público).
- **Retenção e acesso:** definidos pelo proprietário (§12); administração só por identidade administrativa existente (ADR‑0049).

## 11. Âmbito: o que este ADR não cobre

- **Pro Cloud (PVCE/v1):** é outra prova, expira em ≤ 7 dias e tem refresh frequente (ciclo Stripe §2/§5); a sua emissão tem de ser **online** no host. É necessária **outra chave**, outro `KeyId`, outro keyring e outra decisão de custódia (por exemplo, segredo só no host via variável de ambiente ou KMS, com raio de impacto limitado pela curta validade). **Nunca reutilizar** a chave PVLL, a das atualizações, a TLS, a do cofre ou qualquer segredo de cliente. Fica para ADR próprio.
- **Chave das atualizações Desktop (ADR-0057):** já é offline; pode partilhar o kit e a testemunha da cerimónia, mas é um **par de chaves diferente**.
- **Assinatura Authenticode do MSI:** decisão separada (ADR-0069 #8).

## 12. Testes a criar quando houver implementação

(Nenhum foi escrito nesta fase; todos com chaves efémeras de teste e dados sintéticos.)

1. **Produção sem chave privada:** a composição de Production recusa `LifetimePrivateKeyPkcs8Base64` ou equivalente e não regista `LifetimeLicenseSigner` nem `LifetimeLicenseIssuer` no contentor; busca estática por `ImportPkcs8PrivateKey`/`ImportEncryptedPkcs8PrivateKey` fora de `tools/` e dos testes (regra de arquitetura).
2. Tabela de emissão: unicidade por `grant_id`/`license_id`, transições válidas e inválidas, concorrência (dois pedidos simultâneos para a mesma concessão geram uma só linha), entrega idempotente (bytes iguais, `IssuedAt` estável).
3. **Ficheiro de pedidos:** formato estrito (versão, comprimento, GUIDs, sem campos extra); rejeita duplicados, `license_id` repetido, `account_id` com segundo `license_id`, lote acima do limite, ficheiro truncado/alterado (hash de transporte).
4. **Assinador:** assina exatamente o que `EcdsaLifetimeLicenseSigner` assina hoje (golden bytes PVLL/v1), verifica com o `SignedLicenseVerifier` e o keyring de teste; recusa `LicenseId` já visto com dados diferentes; ledger resistente a reexecução; falha segura com passphrase errada sem deixar ficheiros; limpeza de memória e de temporários.
5. **Importação de licenças no host:** valida cada licença com a pública do keyring do host antes de gravar; recusa `KeyId` desconhecido, conta/licença que não coincidem com o pedido, produto/direitos errados.
6. **Rotação:** keyring com duas públicas valida licenças de ambas; retirar uma deixa de validar as suas licenças; Desktop antigo recusa `KeyId` novo com a mensagem correta.
7. **Emergência:** simulação de reemissão em lote mantém `LicenseId`/`AccountId` e valida com a nova chave.
8. **Logs:** testes de «sem segredos» (passphrase, chave, blob completo) em logs do host e do assinador.
9. **Cerimónia (não automatizável):** ensaio completo com chave descartável numa máquina limpa, com o registo preenchido e a restauração a partir de cada cópia.
10. Revisão de segurança independente do desenho do ficheiro de pedidos e do ledger antes de o aceitar.

## 13. Alternativas consideradas

- **Chave em variável de ambiente do host (como o Sandbox):** rejeitada — contraria o ADR‑0069 #6; um host comprometido assina licenças ilimitadas.
- **Chave no repositório, em CI ou no mesmo segredo que Stripe/SMTP:** rejeitada — superfície e raio de impacto.
- **Reutilizar a chave de atualizações:** rejeitada (ADR‑0057): mistura de fronteiras e de rotação.
- **Chave por licença/derivada da conta:** invalida a arquitetura de keyring público (ADR‑0051); fora de âmbito.
- **Assinar tudo no Desktop do cliente:** impossível sem expor a privada.

## 14. O que falta decidir (proprietário)

1. Aceitas o **modelo C** (lote assistido) para o beta, com latência de até um dia, e os gatilhos para rever? Ou preferes B com token de hardware?
2. **Camadas de proteção do ficheiro da chave:** só PKCS#8 cifrado ou também BitLocker/VeraCrypt? Contagem de iterações e política de passphrase.
3. **Shamir** na passphrase: sim/não, 2‑de‑3 ou 3‑de‑5, e quem são os custodiantes. Plano de sucessão em caso de morte ou incapacidade.
4. Locais e custodiantes físicos das duas cópias; calendário da verificação anual.
5. Quem é a **testemunha** da cerimónia; data alvo (antes do primeiro lote real) e máquina dedicada.
6. Limites de lote (n.º máximo por lote e por dia) e a janela de entrega prometida ao cliente.
7. **Revisão como época:** usar `Revision` (uint32) para marcar reemissões de emergência, ou manter 1 e confiar só na retirada da pública?
8. **Transferência/reemissão por mudança de titular** e **reembolso:** política (afeta §7.4 e §8); texto legal em [reembolsos](../legal/politica-de-reembolsos-disputas-e-cancelamentos.md).
9. Retenção do ledger do assinador e dos registos de emissão (RGPD, [privacidade](../legal/politica-de-privacidade.md)).
10. Quando entrar a chave pública na release (precisa de uma versão do Desktop e do plano de atualização): coordenar com o item 12 do checklist.

## 15. Consequências

- O primeiro Lifetime pago em Production não pode ser entregue antes de: ADR aceite, cerimónia feita, pública na release, tabela de emissão e fluxo de lote implementados, e testes do §12 verdes.
- A entrega passa de síncrona a **assíncrona**: UX, emails e página da conta têm de refletir «pendente».
- Há trabalho manual recorrente do proprietário (lotes, verificação anual) e um ponto único de continuidade (a passphrase); o plano de sucessão é parte da decisão.
- A segurança do beta fica no limite do que foi decidido: a custódia da chave não substitui o pentest, o parecer de segurança «NÃO APTO» de 2026-10-28 nem os gates de produção.
