# Decisões pendentes de segurança — auditoria PocketVault — 2026-10-16

Este documento regista decisões necessárias antes de remediar dois achados confirmados. A análise não alterou comportamento do produto e não concede autorização para migrar cofres, reparar caminhos ou remover ficheiros. As referências foram conferidas no código e nos ADRs em 2026-10-16; não foi aberto qualquer cofre.

## 1. Reparse points na raiz persistente (P2)

### Evidência atual

- `AppDataVaultPaths.ResolveUnderRoot` normaliza caminhos e `EnsureUnderRoot` verifica apenas o prefixo lexical. Não inspeciona componentes, atributos de ficheiro nem o destino físico depois de resolver junctions/symlinks.
- A raiz serve SQLite, backups, documentos, definições, licença e segredo do dispositivo DPAPI. O `TemporaryOpenStore` tem verificações próprias, mas não protege estes consumidores persistentes.
- É plausível que um processo com capacidade de modificar a árvore do perfil introduza um reparse point antes ou durante a utilização e redirecione operações para outro caminho do mesmo utilizador. O impacto demonstrável por código é violação da contenção esperada, corrupção ou indisponibilidade; não há evidência de elevação de privilégio, quebra criptográfica ou exfiltração de plaintext.
- Uma verificação de atributos seguida de `File.*` deixa uma corrida TOCTOU. Não foi reproduzida uma corrida nem foi verificada a ACL efetiva deste computador.

### Decisão necessária

Escolher o comportamento para uma raiz ou componente persistente já existente como reparse point. Recomendação: falhar fechado, preservar todos os ficheiros e não tentar copiar, apagar ou reparar automaticamente. Expor apenas uma mensagem segura e permitir recuperação manual/documentada. A implementação deve também decidir se o requisito é apenas detetar links existentes ou impedir substituição concorrente; para alegar contenção contra TOCTOU, preferir abrir componentes com handles Windows que não sigam reparse points e operar relativamente a esses handles. Uma verificação de caminho antes da abertura não basta.

### Validação exigida após aprovação

- Testes Windows sintéticos para junction/symlink em cada componente persistente relevante, destino externo e ficheiro final; verificar falha fechada e ausência de escrita/apagamento no destino.
- Teste de corrida de substituição se a implementação afirmar proteção contra TOCTOU; sem esse teste, documentar explicitamente o limite.
- Regressão para caminhos normais em `%LOCALAPPDATA%`, incluindo criação inicial e abertura/restauro. Nunca usar um cofre real.

## 2. Backup prévio antes da ativação do esquema de documentos (P2)

### Evidência atual

- ADR-0005 requer migração versionada, backup pré-migração validado, testes de compatibilidade e ADR para mudanças persistidas; a invariante 9 exige backup cifrado validado e transação.
- `VaultDocumentActivation` reembrulha a VEK e muda `schema_version`/AAD através de `MigrateToDocumentsSchemaAsync`, numa transação SQLite. A transação mantém o esquema anterior em falhas antes do commit, mas não cria um ponto de recuperação pós-commit.
- `SessionDocumentService.ActivateAsync` chama diretamente a ativação; não recebe `IBackupService`. A ativação é explícita e ocorre antes de os primeiros documentos serem escritos.
- A criação SQLite rápida verifica `integrity_check` e a existência de um cabeçalho. O percurso de preparação de restauro (`VaultRestoreService.PrepareAsync`) faz mais: copia para staging, abre com a Master Password, autentica o conteúdo cifrado dos registos e documentos e só promove se `CompleteAsync` for chamado. Descartar a sessão preparada limpa o staging sem promover a base. O `.pvbak` guarda a base de dados com payloads cifrados; não é um contentor `.pvbak-full` cifrado separadamente. Logo há um mecanismo local existente para validar recuperabilidade, embora não esteja integrado na ativação.
- `CoordinatedBackupService` adquire o grupo de operação do backup. A ativação já corre dentro de `DocumentWrite`; chamar o wrapper uma vez dentro desse contexto parece compatível. Não se deve adquirir externamente o mesmo grupo e depois chamar o wrapper, pois o coordenador não é reentrante.

### Decisão necessária

Definir que validação satisfaz ADR-0005 para esta migração e aprovar a criação automática do backup imediatamente antes do primeiro commit de ativação. Recomendação delimitada: criar o `.pvbak` através do `IBackupService` coordenado e validá-lo com `VaultRestoreService.PrepareAsync` usando a password já fornecida e a sessão viva, descartando a sessão preparada sem chamar `CompleteAsync`; só então migrar. Isso exercita a abertura e a validação integral do backup pelo caminho de restauro, sem expor material de chave novo. Falha de criação, espaço, password/abertura, validação ou staging deve impedir a migração. Preservar o backup resultante e não apagar cópias por esta alteração. Esta opção faz staging de uma cópia da base, executa a validação profunda de registos/anexos e pode acrescentar custo de I/O, espaço temporário e latência proporcional ao cofre; medir com dados sintéticos representativos antes de fechar o gate de desempenho. Não alterar formato criptográfico nem usar cloud.

### Validação exigida após aprovação

- Testes sintéticos para falha ao criar/validar backup (migração não acontece), validação de recuperabilidade via staging com sessão descartada e sem promoção, migração com backup criado, falha antes do commit (schema anterior utilizável) e sucesso/retoma idempotente.
- Verificar artefacto através do fluxo de validação aprovado, sem password ou conteúdo sensível em logs/diagnósticos.
- Testes de coordenação para comprovar ausência de deadlock com `DocumentWrite` e grupo de backup, limpeza do staging no caminho descartado e nenhuma alteração do destino pelo validador; medir custo de I/O/latência com dados sintéticos. Nenhuma migração em Production ou em cofre real.
- Se a definição aprovada alterar formato ou proteção criptográfica, parar e abrir ADR/migração/backup de compatibilidade conforme as regras do projeto.

## 3. Corrida entre autenticação tardia e logout na extensão (P2 candidato, corrigido localmente após aprovação)

### Evidência atual

- `account-session.storeAccessToken` desbloqueia a sessão e aguarda `store.set`; `logout` bloqueia, lê o bearer existente e depois aguarda `store.remove`. Não há epoch nem fila partilhada entre as mutações.
- `pkce-client.exchangeAuthorizationCode` chama `storeAccessToken` depois do exchange OAuth. O router verifica `generation` depois do handler terminar; essa verificação não desfaz um `store.set` que já terminou.
- Nesta continuação, um probe Node determinístico adiou `store.set` até depois de `remove`: a instância atual ficou signed-out, mas nova instância restaurou AUTHENTICATED. O resultado confirma o interleaving no fake, não a semântica runtime de `chrome.storage.session`.
- A UI do popup desativa Login durante autenticação e só oferece Logout em estado autenticado. Isso reduz a reprodução por um único popup, mas não prova coordenação entre contextos/lifecycle real de `chrome.storage.session`. Não há evidência de acesso a plaintext nem de bypass server-side; o impacto observado é bearer persistente após a expectativa de logout.

### Decisão tomada e correção local

O proprietário aprovou a remediação. `account-session.js` agora invalida a geração no início do logout e serializa escrita/remoção do token. Uma resposta OAuth obsoleta não desbloqueia a sessão; a limpeza do token recém-emitido é best effort. PKCE, permissões e duração não foram alterados.

### Validação realizada e limite restante

- Teste determinístico com `store.set` atrasado: logout antes de libertar o set deve resultar em ausência de token, estado SIGNED_OUT na instância atual e após reinício.
- Teste de exchange OAuth que termina depois da invalidação, confirmando que token/resposta stale não é persistido.
- Executar a suite Node da extensão; validar ordem de lifecycle sem credenciais em Chromium isolado, se a extensão já puder ser carregada sem instalar em perfil pessoal.
- `npm test` passou 63/63 em 2026-10-16, incluindo os casos acima. Classificar a correção como coberta por fakes sintéticos; não como validação do lifecycle real de `chrome.storage.session` ou da interface autenticada.

Validação já executada nesta continuação: `node --test tests/auth.test.mjs` passou 16/16; o probe determinístico reproduziu `AUTHENTICATED` após logout e reinício. Os 16 testes existentes não cobrem a escrita tardia; a regressão continua necessária.

## 4. Limites Admin e auditoria SQL (P2 operacional condicional)

Revisão independente confirmou limites de corpo próprios no middleware: 4 KiB em `/api/admin/auth`, 1 MiB nas restantes mutações, incluindo leitura chunked antes do binding. Logo a hipótese de que a API Admin depende apenas do default Kestrel de 30 MB está corrigida. Ainda assim, para pedidos sem credenciais, o middleware lê/bufferiza até ao limite e o binding pode ocorrer antes de o endpoint filter produzir 401; o limiter por IP é 10/min auth e 120/min API, com fila zero, mas não fixa concorrência. Requests distribuídos e topologia proxy continuam sem validação runtime.




Separadamente, recusas `authentication_required` em endpoints Admin geram escrita SQL síncrona. O rate limit é por IP/instância; `admin_auth_audit` é append-only e não tem retenção/partição/limite global. Se a superfície for exposta a rede não confiável, origem distribuída pode causar crescimento duradouro; a configuração real do host não foi validada. A decisão de retenção, arquivo e limite de capacidade continua com o proprietário; não inventar valores nem expurgar registos sem aprovação. Antes de distribuição pública, validar edge/proxy e carga concorrente/distribuída em ambiente isolado.

## Estado

O achado 1 (reparse/TOCTOU) continua aberto; nenhuma store foi integrada. O achado 2 (backup prévio da migração Documents) foi corrigido localmente após aprovação, conforme `docs/current-status.md`. O achado 3 (escrita OAuth tardia após Logout) foi corrigido localmente após aprovação: serialização das mutações, invalidação de geração e regressões sintéticas; `npm test` passou 63/63 em 2026-10-16. Não há validação da API real `chrome.storage.session` em fluxo autenticado. Este brief não autoriza alterações adicionais de produto. O achado 4 requer decisão de política operacional antes de host público. Outros gates — limites agregados de memória/snapshots, acessibilidade assistiva, lifecycle MSI e deployment/restauro externo — continuam no relatório e no handoff atuais.

### Validação posterior da corrida OAuth

Após a aprovação do proprietário, `account-session.js` passou a serializar `store.set`/`remove`, e o Logout invalida a geração antes de aguardar I/O. A resposta OAuth obsoleta é recusada e a limpeza best-effort do token emitido é tentada. `npm test` passou 63/63; inclui `logout waits for a pending token write`, `OAuth token response completing after logout cannot restore the stale session` e `logout closes the token-read race`. Os testes usam storage/fetch fakes e tokens sintéticos; a semântica/lifecycle do `chrome.storage.session` real continua por validar.

**Correção local de migração — 2026-10-16:** o backup pré-migração foi implementado após aprovação. A migração só ocorre depois de snapshot `.pvbak`, validação profunda/restaurável e descarte da preparação; falha mantém esquema antigo. Testes focados e limites em `docs/current-status.md`. A revisão de segurança ainda encontra reparse/TOCTOU por resolver: segue em desenho/prova e nenhum store foi migrado.
