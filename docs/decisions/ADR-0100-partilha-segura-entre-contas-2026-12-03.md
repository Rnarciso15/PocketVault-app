# ADR-0100 — Partilha segura de elementos entre contas individuais (2026-12-03)

**Estado:** proposta, com o núcleo criptográfico implementado a 2026-12-03 (`Core/Cryptography/HpkeP256.cs`, `Core/Sharing/ShareEnvelope.cs`): HPKE modo base validado contra o vetor A.3 da RFC 9180 (Seal e Open reproduzem exatamente a saída oficial) e envolvente com AAD ligado a todos os identificadores, assinatura ECDSA do remetente e recusa de auto-partilha. **Servidor implementado a 2026-12-04:** migração aditiva `20261204000100_AccountSharing` (`account_sharing_identities`, `account_shares`, com CHECK e FK Restrict), `SqlServerSharingStore` (transações serializáveis, rotação de identidade revoga partilhas ativas), `SharingService` (auto-assinatura da identidade, formas, quotas, assinatura do remetente), rotas `/api/account/sharing/*` (cookie Web + antiforgery nas escritas, 404 neutro `recipient-unavailable`, limites de taxa), eliminação de conta que apaga ambos os lados, grants de runtime e contrato de esquema. Testado contra SQL Server real (store/permissões/esquema/ensaios de migração). Limites: o payload ainda não conta na quota de armazenamento do remetente (só limites de número e de tamanho); sem rotas Desktop por bearer. Falta, por esta ordem: testes HTTP das rotas, identidades/número de segurança no cliente, interface, expiração, revisão de segurança independente. A funcionalidade não tem interface e não deve ser anunciada.
**Contexto de produto:** adenda de 2026-12-02 ao `AGENTS.md` (sem Família, grupos, organizações ou equipas; só contas individuais). Substitui, para este fim, qualquer ideia de «cofre familiar partilhado».
**Relacionados:** ADR-0025 (fronteira zero-knowledge da Web), ADR-0027, `docs/security-invariants.md`, `docs/vault-format.md`.

## 1. Âmbito

- **Primeira fase:** partilhar **credenciais** e **notas** de uma conta individual para outra, com permissões de **ver** e **usar** (copiar/preencher). O destinatário não edita, não reparte e não exporta em claro por defeito.
- **Fase seguinte:** documentos (cifrados por blocos, mesma envolvente), depois edição.
- **Fora de âmbito:** grupos, organizações, equipas, papéis, transferência de propriedade de dados entre utilizadores, partilha com pessoas sem conta, cofre comum.

## 2. Modelo de ameaça

| Adversário | Capacidade | Objetivo da decisão |
| --- | --- | --- |
| Servidor curioso ou comprometido | lê tudo o que guarda, altera registos, substitui chaves públicas | nunca vê o conteúdo nem as chaves de elemento; a substituição de chave pública é detetável por verificação de identidade |
| Utilizador mal-intencionado | tenta ler partilhas alheias, forjar partilhas, enumerar contas | autorização por conta no servidor; envolventes só decifráveis pelo destinatário |
| Destinatário revogado | guardou cópia do que já viu | **não se promete apagar cópias já obtidas**; só se impede o acesso futuro |
| Atacante na rede | observa/altera tráfego | TLS e AEAD com dados associados; sem confiança no transporte para a confidencialidade |
| Dispositivo comprometido | lê memória ou ficheiros | fora de âmbito (limite já documentado do produto) |

## 3. Primitivas (sem criptografia inventada)

Só primitivas e construções padronizadas, já disponíveis em .NET e WebCrypto:

- **AEAD:** AES-256-GCM (já usado no cofre), nonce de 96 bits gerado por `RandomNumberGenerator` (nunca `Random`), etiqueta de 128 bits, regras de unicidade de nonce do cofre.
- **Chave de elemento:** 256 bits aleatórios por elemento partilhado (`RandomNumberGenerator`), nunca derivada da password.
- **Encapsulamento para o destinatário:** **HPKE (RFC 9180), modo base**, `DHKEM(P-256, HKDF-SHA256)` + `HKDF-SHA256` + `AES-256-GCM`. Implementação por composição de ECDH P-256, HKDF-SHA256 e AES-GCM da plataforma (.NET e WebCrypto), com a *key schedule* da RFC e **validação obrigatória contra os vetores de teste da RFC 9180** em ambos os clientes. Sem HPKE nativo, não se escreve uma variante própria.
- **Assinatura de identidade:** ECDSA P-256/SHA-256 (formato P1363), a mesma família já aceite no projeto.
- **Impressão digital:** SHA-256 sobre a codificação canónica das duas chaves públicas.

## 4. Identidade criptográfica por conta

1. Cada conta gera, **no cliente**, um par de chaves de **identidade/assinatura** (ECDSA P-256) e um par de **encapsulamento** (ECDH P-256).
2. As chaves privadas ficam cifradas sob a chave do cofre (metadados privados do cofre) e **nunca** chegam ao servidor em claro; entram no âmbito do kit de recuperação e das cópias de segurança.
3. O servidor guarda apenas as **chaves públicas** com a respetiva assinatura de auto-certificação e um número de versão.
4. **Verificação de identidade:** antes da primeira partilha, o remetente vê um **número de segurança** (impressão digital das duas chaves públicas, 60 dígitos e código QR) para comparar fora da aplicação. Estado por contacto: *não verificado* (confiança no primeiro uso, com aviso), *verificado*, *alterado* (a chave mudou: nova partilha bloqueada até nova confirmação).
5. Não há transparência de chaves nesta fase; é um limite assumido e documentado.

## 5. Formato da partilha

Por elemento partilhado (`share`):

- `share_id`, `owner_account_id`, `recipient_account_id`, `item_type` (credencial | nota), `item_version`, `created_utc`, `permissions` (ver, usar), `state` (ativa | revogada | expirada), `key_version`.
- `payload`: conteúdo do elemento cifrado com a **chave de elemento** (AES-256-GCM). Dados associados (AAD): `share_id | owner | recipient | item_type | item_version | formato`.
- `wrapped_item_key`: a chave de elemento encapsulada com HPKE para a chave de encapsulamento do destinatário; `info` do HPKE liga a `share_id` e às duas identidades.
- Assinatura do remetente (ECDSA) sobre o cabeçalho e os hashes, verificada pelo destinatário com a chave de identidade já verificada.
- Formato versionado; qualquer mudança futura segue a regra do projeto (ADR, migração versionada, cópia prévia, testes de compatibilidade, `docs/vault-format.md`).

## 6. Permissões e autorização

- O servidor autoriza por **conta**: só o remetente cria/revoga; só o destinatário lê o seu envelope; ninguém lista partilhas alheias. Respostas neutras para recursos de terceiros (sem enumeração).
- O destinatário **não reparte** (sem cadeia de partilhas) e a propriedade nunca se transfere.
- «Usar» permite copiar/preencher; «ver» mostra o conteúdo. Nenhuma das duas é aplicável como controlo forte contra um destinatário malicioso (limite honesto): servem para a intenção do remetente e para a interface.

## 7. Revogação, rotação e expiração

- **Revogar:** o estado passa a *revogada*, o servidor deixa de entregar o envelope e o destinatário apaga a cópia local no próximo sincronismo. **Não se promete apagar cópias já obtidas**; a interface diz-o.
- **Alterar o elemento:** gera nova `item_version` e **nova chave de elemento**, reencapsulada só para os destinatários ainda ativos (uma revogação nunca reutiliza a chave antiga).
- **Rotação de identidade:** gera novo par, assina a nova chave com a antiga quando possível, incrementa `key_version`; contactos ficam em estado *alterado* até confirmação.
- **Expiração opcional** por partilha, aplicada pelo servidor e pelo cliente.

## 8. Recuperação e eliminação de conta

- Perder o cofre sem kit de recuperação perde as chaves privadas de identidade: as partilhas recebidas ficam ilegíveis até serem refeitas pelo remetente; as chaves antigas não são recuperáveis pelo servidor.
- Eliminar uma conta revoga e apaga as partilhas **enviadas** e **recebidas** por ela, sem apagar os dados da outra conta.

## 9. Isolamento e quotas

- Isolamento por conta mantém-se (nenhum pedido autorizado por identificador do cliente ou pela existência de uma partilha noutra conta).
- **Contabilidade:** o payload cifrado conta para a quota de armazenamento do **remetente**; o destinatário conta apenas o número de partilhas recebidas (limite técnico configurável) e o envelope (bytes mínimos). Limites iguais para todas as contas, nunca por plano. Nada é apagado automaticamente por excesso de quota e a exportação nunca é bloqueada.
- Limites por omissão a rever com a capacidade medida: partilhas ativas enviadas e recebidas por conta, taxa de criação por minuto.

## 10. Testes e gates antes de implementar

1. Vetores RFC 9180 (modo base, P-256/HKDF-SHA256/AES-GCM) nos dois clientes.
2. Testes de propriedades: troca de remetente/destinatário/`share_id` invalida a abertura (AAD); chave de elemento nova após revogação; nonce nunca repetido.
3. Testes de autorização e de isolamento (A não lê B, enumeração neutra, revogação efetiva no servidor).
4. Revisão de segurança independente do desenho antes de ativar a funcionalidade; nenhum dado real em testes.
5. Ficheiro `docs/security-invariants.md` e `docs/vault-format.md` atualizados na mesma alteração que introduzir o formato.

## 11. Consequências e limites assumidos

- Sem transparência de chaves nem recuperação de identidade pelo servidor.
- A revogação não apaga cópias já obtidas.
- A confiança no primeiro uso é aceitável apenas com aviso e com o número de segurança disponível.
- Esta proposta não altera o cofre local: continua utilizável sem conta, ativação ou licença.

## 12. Adenda de 2026-12-04 — estado de implementação, modelo de dados e ciclo de vida das chaves

**Estado:** implementada no servidor, no cliente Web e na criptografia partilhada; **desligada por omissão** (`PocketVault:Sharing:Enabled=false`: rotas inexistentes → 404 e interface ausente). Não está validada para uso público: ver §12.4.

### 12.1 Modelo de dados (para o modelo de dados final)

| Tabela | Chave primária | Chaves estrangeiras | Cardinalidade | Restrições |
|---|---|---|---|---|
| `account_sharing_identities` | `account_id` (`PK_account_sharing_identities`) | `account_id → accounts.account_id` (`ON DELETE RESTRICT`; a eliminação de conta apaga primeiro esta linha) | 0..1 por conta (uma identidade corrente; as anteriores não são guardadas) | `CK_account_sharing_identities_keys` (chaves públicas de 65 bytes, auto-assinatura de 64, `key_version ≥ 1`); `CK_account_sharing_identities_wrapped` (`wrapped_private` nulo ou exatamente 92 bytes) |
| `account_shares` | `share_id` (`PK_account_shares`, GUID gerado no cliente) | `owner_account_id` e `recipient_account_id → accounts.account_id` | N partilhas por conta como remetente e N como destinatário; limites configuráveis (100/100 ativas) | `CK_account_shares_parties` (remetente ≠ destinatário), `CK_account_shares_state`, `CK_account_shares_shape` (tamanhos de `enc`=65, `wrapped_item_key`=48, `nonce`=12, `signature`=64, payload ≥ 16), `CK_account_shares_accepted` (`accepted_utc ≥ created_utc`) |

Colunas relevantes de `account_shares`: `state` (1 ativa, 2 revogada), `accepted_utc` (nulo = pendente), `expires_utc`, `payload` (AES-256-GCM; só 16 bytes depois de revogada), `owner_key_version`/`recipient_key_version`. **Índices:** os das chaves primárias e os de consulta por remetente e por destinatário definidos em `20261204000100_AccountSharing`. **Migrations** (aditivas, nenhuma apaga histórico): `20261204000100_AccountSharing`, `20261204000200_AccountShareAcceptance`, `20261204000300_SharingIdentityWrappedPrivate`.

**`wrapped_private` (varbinary(92), nulo)** contém exclusivamente `nonce(12) ‖ AES-256-GCM(privada de assinatura 32 ‖ privada de encapsulamento 32) ‖ etiqueta(16)`. O servidor só confere o tamanho; só a própria conta o lê (`GET /identity`); as outras contas nunca (`GET /contacts/{id}` não o inclui). O grant de `UPDATE` inclui `wrapped_private` na matriz de runtime e em `Grant-RuntimePermissions.sql`.

### 12.2 Quotas

O payload de cada partilha conta na quota de armazenamento do **remetente** (`DATALENGTH(payload)` + 189 bytes fixos de envolvente + 256 de metadados por linha; revogada mantém 16 bytes de payload) e no contador global `cloud_storage_usage`. Todas as operações (criar, revogar, expirar/purgar, rodar identidade, eliminar conta) tomam o `account_quota_locks` do remetente primeiro e o delta global por último, em transação serializável; a reconciliação inclui `account_shares`. Os limites de 100/100/64 KB continuam configuráveis (`CloudTechnicalQuotas`).

### 12.3 Ciclo de vida das chaves privadas de partilha

- **Geração:** no browser, ECDSA P-256 (assinatura) e ECDH P-256 (encapsulamento HPKE) com `crypto.subtle`; aleatoriedade só de `crypto.getRandomValues`. A auto-certificação NÃO prova a quem pertence a chave: a identidade só é confiada por um **código de contacto** (`pv1.<conta>.<16 bytes da impressão digital>`) trocado fora da aplicação e por comparação do **número de segurança** (60 dígitos, igual nas duas contas). A impressão digital verificada fica fixada por contacto (só impressões digitais em `localStorage`, nunca segredos); qualquer alteração (`changed`) bloqueia novas partilhas até nova verificação explícita.
- **Proteção em repouso:** o blob é cifrado com uma chave AES-256-GCM derivada por HKDF-SHA256 da chave HKDF do cofre (nunca da chave AES de entradas/notas/documentos), com rótulo próprio `pocketvault-sharing-identity-wrapkey-v1` e o identificador da conta. A chave de embrulho é derivada por operação, nunca guardada, e não é extraível; o AAD liga o blob à conta e à versão da identidade.
- **Bloqueio, logout e expiração da sessão:** `lock()` apaga a chave HKDF e a identidade em memória (`wipe`); `protect/recoverSharingIdentity` respeitam o prazo e a geração da sessão. Sem sessão desbloqueada as privadas são inalcançáveis.
- **Mudança da palavra-passe mestra:** o VEK é re-embrulhado mas não muda (`docs/vault-format.md`), logo o blob continua válido. **Recuperação da conta/reinstalação/novo dispositivo:** quem recupera o cofre recupera o mesmo VEK e portanto a mesma identidade; se o blob não abrir (outro cofre), o cliente devolve `unrecoverable` e nunca substitui a identidade em silêncio.
- **Rotação:** ação explícita (versão seguinte); o servidor revoga as partilhas enviadas com a chave anterior e os contactos veem `changed`.
- **Eliminação de conta:** a linha da identidade e as partilhas enviadas e recebidas são apagadas na mesma transação; os bytes libertados saem do contador global.

### 12.4 Critérios ainda por cumprir antes de qualquer ativação

Revisão técnica assistida concluída e achados tratados (não é auditoria profissional externa nem certificação); rotas Desktop por bearer com audiência/âmbito/dispositivo; teste de fuga de segredos nos registos; ensaio ponta a ponta Desktop; decisão do proprietário. Nenhuma ativação em produção sem estes critérios.

### 12.5 Desktop — avaliação (2026-12-04), ainda não implementado

- As rotas atuais são **exclusivas de cookie Web + antiforgery**: `TryAccount` exige `WebAuthKeys.IsWebCookie`. O bearer só é aceite por endpoints que declarem explicitamente `DesktopAccountBearerEndpoint` ou `ExtensionBearerEndpoint`; estas rotas não o declaram e portanto um token Desktop ou da extensão não as alcança. Nenhuma rota Web é reutilizada pelo Desktop.
- O Desktop precisará de um grupo próprio (`/api/desktop/sharing/...`) com `DesktopAccountBearerEndpoint`, âmbito `sharing` distinto do de sincronização, associação ao dispositivo registado, validação de audiência e de expiração em cada pedido, sem antiforgery (o bearer não é enviado automaticamente pelo browser), com os mesmos limites de taxa e as mesmas respostas neutras.
- O cofre local do Desktop continua separado da Cloud: a identidade de partilha só existe com sessão Cloud ativa e as privadas protegidas pela chave derivada do cofre Cloud; nunca com o cofre local sem conta. A criptografia do Desktop reutiliza `HpkeP256`/`ShareEnvelopeCodec` (C#), já interoperável com o cliente Web por vetores.
- Dependências por resolver: armazenamento seguro da fixação de contactos no Desktop (sem escrever no Registry; só `%LOCALAPPDATA%\PocketVault` via `AppDataVaultPaths`), MVVM para o código de contacto, número de segurança, convites e estado. Implementar depois do fecho da revisão técnica do servidor e do cliente Web.

### 12.6 Revisão técnica assistida de 2026-12-04 (não é auditoria profissional externa nem certificação)

Revisão só de leitura por um agente de segurança sobre servidor, criptografia, cliente e interface. Sem achados críticos ou altos; dois médios e vários baixos.

| Achado | Estado |
|---|---|
| M1 — encher a caixa de um destinatário com convites | **Corrigido:** limite de convites pendentes por par remetente–destinatário (`MaxPendingSharesPerPair`, 3 por omissão, configurável e validado), com teste. Continua em aberto: bloquear remetente / receber só de contactos verificados. |
| M2 — expiradas retidas e invisíveis ao remetente | **Parcial:** o remetente passa a ver e a poder revogar (reduzir ao resíduo) as expiradas; a purga automática continua a ser feita na criação seguinte. Falta uma tarefa periódica no servidor. |
| B1 — expiração e versões de chave não assinadas | **Corrigido pelo formato 2 (2026-12-04):** a expiração (int64 LE, segundos Unix, 0 = sem expiração) e as versões de chave do remetente e do destinatário (int32 LE) entram no AAD e, por isso, na assinatura. O servidor guarda exatamente o que foi assinado (expiração truncada a segundos); o cliente recusa o que expirou. |
| B2 — sem etiqueta de domínio na assinatura da envolvente | **Corrigido pelo formato 2:** a assinatura cobre `pocketvault-share-envelope-sig-v2` ‖ AAD ‖ partes com prefixo de comprimento (enc, chave de item embrulhada, nonce, payload). O formato 1 deixa de ser aceite (sem downgrade); a migração `20261204000400_ShareEnvelopeFormat2` só alarga `CK_account_shares_shape` a `format IN (1,2)`. |
| B3 — chave de encapsulamento sem validação na curva | **Corrigido** (`IsOnCurve` no registo), com teste. |
| B4 — oráculo de tempo teórico na criação | Aberto (risco baixo: exige GUID conhecido e 30 pedidos/10 min). |
| B5 — limites por conta e origem | Aceite; teto global mantém-se. |
| B6 — limpeza do clipboard às cegas | **Corrigido:** só limpa se o valor ainda lá estiver, e também ao bloquear. |
| B7 — rotação do destinatário perde partilhas recebidas | Aceite, avisado no diálogo de rotação; limpeza de obsoletas por fazer. |
| I1 — verificação por caixa de confirmação | Melhoria por fazer: colar o código do remetente. |
| I3/I5/I6 | Anotados (sem atualização de partilhas; zerar privadas em .NET; pins em `localStorage`). |

Critérios para ativação: purga periódica, rotas Desktop e teste ponta a ponta com o servidor real; decisão do proprietário.

### 12.7 Estado final de implementação e segunda passagem de revisão (2026-12-04)

Atualização dos achados de 12.6 depois de implementados purga, bloqueio, rotas Desktop, cliente WPF e testes ponta a ponta. Continua a ser revisão técnica assistida, não auditoria profissional externa.

| Achado | Estado |
|---|---|
| M1 — convites em massa | **Fechado:** limite por par mais bloqueio de remetentes (tabela `account_share_blocks`, migração aditiva `20261204000500_ShareSenderBlocks`). O bloqueio é neutro: o remetente bloqueado recebe o mesmo 404 `recipient-unavailable` de um destinatário inexistente, sem revelar o bloqueio. |
| M2 — expiradas retidas | **Fechado:** `SharingPurgeHostedService` (só registado com a funcionalidade ativa) reduz as expiradas ao resíduo e liberta a quota de forma atómica (bloqueio por conta primeiro, delta global por último). |
| B7 — rotação perde partilhas | **Fechado:** limpeza de partilhas obsoletas após a rotação (`CleanObsoleteAsync`, Web e Desktop). |
| I1 — verificação | **Fechado:** o remetente é verificado por colagem do código de segurança (`VerifySenderByCodeAsync`); a caixa de confirmação deixa de bastar. |
| I5 — privadas em memória | **Fechado no Desktop:** `SharingIdentityKeys` implementa `IDisposable` e zera as privadas; `Lock()` descarta-as. |
| Formato 1 | **Nenhum percurso o aceita:** o serviço só cria o formato 2, `ListReceivedAsync` e `AcceptAsync` filtram `Format == CurrentFormat`, o serviço Desktop ignora o resto e há testes sobre o esquema SQL que ainda o permite por compatibilidade histórica. |
| Rotas Desktop | `/api/account/desktop/sharing/*`: bearer do dispositivo com âmbito exato `account.sharing` (lista branca em `DesktopAccountProtocol.IsValidScope`), sem antiforgery, sem cookie; as rotas Web continuam exclusivas de cookie mais antiforgery. Sem o âmbito, 403. |
| Interoperabilidade JS↔C# | Vetor sintético versionado; identidade e envolvente seladas em JS abertas em C# e vice-versa; chave de embrulho idêntica entre plataformas (HKDF com GUID .NET mixed-endian). |
| Chave de embrulho no Desktop | Derivada dentro de `VaultSession.RunWithAccessAsync` (`SessionSharingKeyProvider`); a VEK nunca sai da sessão. |
| Confiança de contactos no Desktop | `%LOCALAPPDATA%PocketVaultsharingcontacts.json` (escrita atómica, sem Registry); estados não verificado/verificado/alterado. |

**Testes realmente executados (SQL Server real em Docker e LocalDB descartável):** integração Sharing 39/39 (inclui o ponta a ponta Desktop com duas contas fictícias e servidor real); ensaios de migração de produção 4/4 em LocalDB (migração 5, contagens 9/10 e histórico `10->19`); unitários 2221 (2 falhas de auditoria do design system na primeira passagem, corrigidas; 135/135 nas suites WPF/Sharing depois da correção); Node 663/663.

**Limites assumidos:** sem teste visual manual da vista WPF num Windows limpo; sem auditoria externa; `PocketVault:Sharing:Enabled` continua **desligado por omissão** e só o proprietário o ativa depois das validações e da autorização final.

## 13. Adenda de 2026-12-16 — auditoria sobre `integracao-final-2026-12-16` e decisões que ficam para o proprietário

**Estado:** a primeira fase (credenciais e notas) está implementada de ponta a ponta e **continua desligada por omissão** (`PocketVault:Sharing:Enabled=false`; sem a chave as rotas não existem e a interface Web e Desktop não oferece a ação). Nesta data confirmou-se, sobre o ramo `feat/partilha-segura-2026-12-16` (derivado de `integracao-final-2026-12-16`, `336ce974`), que o conjunto continua coerente depois da integração: build Release `-m:1` sem erros; unitários de envolvente, HPKE (vetor A.3 da RFC 9180), interoperabilidade JS↔C# e Desktop 33/33 e 8/8; integração Web com SQL Server real (LocalDB descartável) 39/39; cliente Web 38/38. Nada foi publicado nem migrado em produção.

### 13.1 Mapa requisito → implementação

| Requisito da fase 1 | Onde está |
|---|---|
| Chave por elemento, AEAD, HPKE para o destinatário, assinatura do remetente | `Core/Sharing/ShareEnvelope.cs` (formato 2), `Core/Cryptography/HpkeP256.cs`, `BrowserCore/src/sharing/*` |
| Identidade, código de contacto, número de segurança, estados não verificado/verificado/alterado | `Core/Sharing/SharingIdentityCodec.cs`, `Web/Client/security/sharing-client.js`, `Infrastructure/Sharing/FileContactTrustStore.cs` |
| Partilhar, listar enviadas/recebidas, aceitar, rejeitar, revogar, bloquear remetente | `Web/Auth/AccountSharingEndpoints.cs` (cookie + antiforgery) e `/api/account/desktop/sharing/*` (bearer, âmbito `account.sharing`) |
| Migrações apenas aditivas | `20261204000100` … `20261204000500` |
| Flag desligada no servidor | `Program.cs` (`MapAccountSharing` e purga só com a chave a `true`) |
| Interface | Web: `Client/ui/sharing-ui.js` (só com a chave ligada); Desktop: `SharingView` |

### 13.2 Divergências entre o texto original (§5–§7) e o implementado, agora assumidas

1. **Permissões «ver» e «usar» não existem no formato.** Quem abre a envolvente vê o conteúdo e pode copiá-lo; um controlo destes não é aplicável contra um destinatário malicioso (§6 já o dizia) e acrescentá-lo exigiria um formato 3. **Decisão:** retirar as permissões da fase 1. A interface não as promete.
2. **A partilha é um instantâneo imutável.** Não há atualização por `item_version`: alterar o elemento original não altera a cópia do destinatário. Para atualizar, o remetente revoga e partilha de novo (nova chave de elemento, novo `share_id`). A regra «nova chave após alteração» do §7 cumpre-se assim por construção. `item_version` fica a 1 por omissão no formato.
3. **Documentos** continuam fora (ver `docs/sharing-documents-viability-2026-12-05.md`); `ShareItemType` só admite credencial e nota.
4. §12.4 estava desatualizado: o teste de fuga de segredos nos registos (`Requests_carrying_key_material_and_payloads_never_reach_the_logs`), as rotas Desktop e o ensaio ponta a ponta já existem.

### 13.3 Correção desta data

Com a chave desligada, o Desktop mostrava «O serviço não está disponível» porque o 404 da sonda `/me` era tratado como falha de transporte. Agora o 404 da sonda é `SharingException("sharing-disabled")` e a vista diz «A partilha entre contas não está ativa neste servidor.»; erros 5xx e de rede continuam a ser «serviço indisponível». Teste: `DesktopSharingGatewayTests` (RED antes da correção).

### 13.4 Ainda em aberto (dependem do proprietário ou de terceiros)

- **Ativar ou não** `PocketVault:Sharing:Enabled` no servidor real, depois de: revisão de segurança independente (a de 2026-12-04 foi técnica assistida), aplicação das cinco migrações com os gates de backup/restauro, e teste manual WPF/Web num ambiente limpo.
- Aceitar este ADR (hoje «proposta»): recomenda-se aceitar o desenho com as divergências de 13.2.
- Transparência de chaves e recuperação de identidade pelo servidor continuam fora (limite assumido §11).
- Partilha de documentos e edição pelo destinatário: fases próprias, com novo formato e ADR.
