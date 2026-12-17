# ADR-0038 — Autenticação Desktop e contrato mínimo de sincronização

**Estado:** aceite, contrato e integração Desktop exercitável; prova ponta-a-ponta pendente · **Data:** 2026-10-01  
**Relacionadas:** ADR-0027, ADR-0029, ADR-0031, ADR-0033, ADR-0037

## Contexto

O Desktop precisa de aceder ao PocketVault Server sem enviar a password principal, reutilizar o cookie `HttpOnly` do
browser ou perder a sua natureza portátil. Também precisa de um contrato fechado para entradas, notas e documentos
antes de existir outbox ou escrita em rede. A sessão Web atual dura oito horas e depende de cookie e antiforgery; não é
uma credencial apropriada para um cliente nativo que pode passar longos períodos offline.

Esta decisão fecha o contrato mínimo. Não liga ainda o Desktop à rede, não ativa escritas em Production e não altera
PVLT, PVHC, `.pvdoc`, Argon2id, AES-GCM ou AAD.

## Decisão

### 1. A unidade revogável é uma instalação explícita

Ao ativar sync num cofre local, o Desktop cria um `ClientId` aleatório e um nome descritivo escolhido pelo utilizador.
Não deriva identidade do computador, volume, conta Windows, MAC address ou outro fingerprint. Uma instalação portátil
usada em vários computadores continua a ser o mesmo cliente. Uma cópia byte a byte da pasta portátil copia também essa
identidade; as cópias partilham a mesma unidade de revogação até uma delas ser registada novamente.

O servidor guarda apenas `ClientId`, `AccountId`, `VaultId`, nome, datas operacionais mínimas, hash da credencial,
validade e revogação. O `ClientId` não entra no envelope cifrado nem concede acesso por si só.

### 2. Registo por TOTP e credencial bearer opaca

O registo de uma instalação usa HTTPS e um código TOTP da conta. O código autentica a conta e o servidor confirma a
membership `Owner` do `VaultId`; nunca é reutilizado como chave do cofre. Num sucesso, o servidor devolve uma única vez
uma credencial aleatória de 256 bits produzida por `RandomNumberGenerator`. Guarda apenas SHA-256 da credencial,
associado à instalação e ao cofre.

Pedidos Desktop usam `Authorization: Bearer <credencial>`. A credencial é limitada a um cofre, tem validade absoluta de
90 dias e pode ser revogada imediatamente. Depois de expirar, o cofre local continua totalmente funcional offline;
apenas o sync exige novo registo com TOTP. O MVP não introduz refresh tokens nem JWT.

O utilizador gere instalações a partir de uma sessão Web autenticada: lista metadados mínimos e revoga uma ou todas.
Revogar impede novos pedidos, mas não apaga ciphertext já descarregado nem retira uma VEK que o cliente já possua.

No Desktop, a página Geral pede um nome local e um código TOTP apenas quando o utilizador escolhe ligar a instalação.
O pedido de registo é HTTPS, anónimo, sem cookie, sem redirects e sem repetição automática, porque o TOTP é de uso
único. A resposta só é aceite se reproduzir o `ClientId` enviado e a forma completa do contrato; o bearer é limpo da
resposta transitória depois de entrar no envelope privado cifrado sob a VEK. O código nunca entra em `server.json`, no
cofre em claro, logs ou mensagens de erro.

### 3. Armazenamento local portável

A credencial só fica disponível depois do unlock e é guardada como metadado privado cifrado sob a VEK, numa migração
local aditiva da fase seguinte. Não vai para Registry, AppData, configuração, argumentos, logs, crash reports ou DPAPI,
porque qualquer uma dessas opções quebra a portabilidade ou expõe o segredo. A migração tem backup cifrado
pré-migração e testes de compatibilidade, como exige o formato do cofre.

### 4. Dois esquemas de autenticação sem confusão

O middleware identifica explicitamente `WebCookie` ou `DesktopBearer`. Um pedido que apresente ambos é recusado. As
rotas continuam a autorizar `AccountId` e `VaultId` no servidor; para bearer, o `VaultId` tem ainda de coincidir com o
cofre ligado à credencial.

Antiforgery e validação estrita de origem continuam obrigatórios para autenticação por cookie. Não são exigidos para um
pedido bearer sem cookie, porque a credencial não é anexada automaticamente pelo browser; HTTPS, autorização,
rate-limit e idempotência continuam obrigatórios. Esta exceção é feita pelo esquema autenticado, nunca pela mera
presença de um header `Authorization`.

### 5. Vocabulário e transporte

O vocabulário fechado é `entries`, `notes` e `documents`. `documents` nesta rota significa o envelope de metadados; os
blocos `.pvdoc` usam as rotas próprias. IDs são GUID `D` não vazios. `Revision` e `StoreVersion` atravessam JSON como
texto decimal canónico. Envelopes atravessam como Base64Url canónico e respeitam o limite do respetivo tipo.

O Desktop lê páginas de, no máximo, 500 alterações. Cada alteração activa transporta o envelope cifrado da revisão que
descreve; tombstones transportam `null`. O Server guarda esse envelope no change log a partir da migração aditiva
`20261002_change_log_envelopes`, para que o cliente não tenha de ler depois o estado actual, que pode já estar noutra
revisão. Histórico anterior pode ter envelope nulo e exige ressincronização completa. Um cursor só avança depois de todos os efeitos da página estarem
duravelmente aplicados. Uma página contraditória, fora de ordem ou acima do limite é recusada. O servidor pode omitir ou
recuar história segundo o modelo honest-but-curious já aceite; este contrato valida coerência, não prova completude.

Se o cursor local não existir ou deixar de ser aceite, o cliente constrói uma projeção remota nova: captura a posição
do servidor, enumera os registos ativos dos três tipos, reaplica alterações posteriores à posição capturada e só então
troca a projeção de forma atómica. A outbox local permanece separada e é reconciliada depois. O servidor sinalizará
história expirada com `410 Gone`; enquanto não houver retenção, a história começa em zero e esse resultado não ocorre.
A API de snapshot consistente do Server está materializada e paginada conforme ADR-0040. O leitor Desktop valida a
identidade da vista, a posição, os tipos, revisões e envelopes antes de os entregar à aplicação. O acumulador lê todas
as páginas e o histórico posterior, e a projeção, tombstones e cursor são trocados numa transação SQLite; outbox
pendente ou em conflito aborta sem escrita. A raiz de composição Desktop cria o transporte com a credencial bearer
real e o endpoint portátil escolhido pelo utilizador, apenas durante uma ação explícita sob sessão aberta; `410` ativa
esta recuperação. Faltam as provas ponta-a-ponta de lock, reinício e Server real.

### 6. Falhas, repetição e idempotência

- leituras podem repetir, no máximo três vezes, `408`, `429` e `5xx`, com backoff exponencial e jitter; não repetem
  automaticamente `4xx` permanentes;
- escritas só repetem com a mesma chave de idempotência e exatamente o mesmo pedido;
- `401` significa credencial ausente, expirada ou revogada; `404` também oculta um cofre não autorizado; `409` é
  conflito CAS ou reutilização incompatível da chave; `410` exige ressincronização completa; `413` excede limites;
- operações de metadados têm timeout de 15 segundos; transferências de blocos têm timeout próprio por operação e são
  canceláveis;
- mensagens, telemetria e exceções nunca incluem credenciais, TOTP, envelopes, plaintext, chaves ou corpos de resposta.

`PocketVault.App` não referencia HTTP. O transporte fica em `PocketVault.Sync`; os casos de uso e a coordenação ficam
em `PocketVault.Application`; persistência local fica em `PocketVault.Infrastructure`; só o composition root liga os
adaptadores.

## Consequências

- A fase seguinte pode criar a migração de credenciais, cursor, outbox e tombstones sem reabrir o modelo de auth.
- O servidor possui a migração aditiva `desktop_clients` e endpoints para registar, listar e revogar instalações. Só o
  hash do bearer é persistido; expiração, membership ativa e binding ao cofre são verificados em cada resolução.
- A experiência offline não depende da validade da credencial.
- Clones de uma instalação portátil não são distinguíveis sem registo explícito novo; isto é apresentado como limitação,
  não resolvido com fingerprinting.
- O suporte de `documents` no leitor do change log e a leitura estrita de envelopes ativos dos três tipos são
  alterações aditivas implementadas nesta fase.
- O transporte de mutações dos três tipos envia apenas envelopes já cifrados, CAS e a chave da futura outbox. Não
  repete automaticamente, valida a confirmação de identidade/revisão e entrega `409` ao futuro coordenador como
  conflito explícito.
- A migração local que guarda a credencial sob a VEK, o unlock com backup pré-migração e a outbox local pertencem à
  fase 3 e estão implementados. `SessionSyncCredentialProvider` lê a credencial só sob o portão da sessão e entrega a
  posse dos bytes a `SyncBearerHandler`; este recusa cookies ou autorização injetada pelo chamador e limpa o lease no
  fim do pedido. A coordenação entre transporte, sessão e aplicação local está limitada a uma ação explícita da
  interface. A prova ponta-a-ponta contra o Server e cenários de lock/rearranque continuam pendentes.
