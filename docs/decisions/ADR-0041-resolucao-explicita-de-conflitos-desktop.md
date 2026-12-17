# ADR-0041 — Resolução explícita de conflitos no Desktop

**Estado:** aceite e implementada para entradas, notas e documentos · **Data:** 2026-10-05  
**Relacionadas:** ADR-0016, ADR-0029, ADR-0031, ADR-0039, ADR-0040

## Contexto

Uma escrita Desktop que o Server recusa por CAS permanece na `sync_outbox` no estado `Conflict`, com o envelope local
e a operação original. A história posterior pode aplicar o estado remoto ao cofre local. Isto conserva os dois
ciphertexts, mas ainda não dá uma decisão visível nem segura à pessoa: não é permitido escolher automaticamente pelo
relógio, pela ordem de chegada ou por qualquer regra de last-write-wins.

As revisões fazem parte do payload cifrado de entradas, notas e metadados de documentos. Por isso um envelope local
antigo não pode ser simplesmente reenviado com uma revisão diferente. Só a sessão Desktop que possui a VEK pode
decifrar, escolher e voltar a cifrar um resultado com uma revisão nova.

## Decisão

### A pessoa escolhe; a rede não escolhe

Cada conflito mostra o tipo, o identificador, a operação local e se o estado remoto é um registo ou uma eliminação.
Os conteúdos em claro só são abertos sob uma sessão desbloqueada e nunca são colocados em logs, mensagens de estado ou
armazenamento auxiliar. Adiar mantém a linha `Conflict` intacta e não bloqueia outros registos da outbox.

As opções são sempre explícitas:

- **manter remoto:** descarta a intenção local em conflito depois de a pessoa confirmar; não envia uma escrita;
- **manter local:** cria uma nova intenção, com nova revisão e idempotência, depois de decifrar e voltar a cifrar;
- **manter ambos:** quando há dois registos ativos incompatíveis, conserva o remoto no seu identificador e grava a
  versão local com um novo identificador, também decifrada e recifrada.

Não existe uma resolução automática nem baseada em timestamp. A interface explica que manter local depois de uma
alteração/remota ou eliminação remota publica uma nova alteração na ronda seguinte.

### Matriz de casos

| Local | Remoto | Manter local | Manter remoto |
| --- | --- | --- | --- |
| criar | criar | nova identidade local, para manter ambos | descarta a criação local |
| editar | editar | atualiza o mesmo ID com CAS sobre a revisão remota e revisão nova | descarta a edição local |
| editar | apagar | nova identidade local, para não ressuscitar silenciosamente o ID apagado | confirma a eliminação remota |
| apagar | editar | elimina o ID remoto com CAS sobre a revisão remota e tombstone novo | descarta a eliminação local |

O caso local/apagar contra remoto/apagar não requer escolha: ambas as intenções representam ausência e a confirmação
remota pode concluir a intenção local sem transportar plaintext. O mesmo modelo aplica-se a entradas, notas e
metadados de documentos; os blocos de documento não são duplicados ou enviados por esta ADR.

Esta convergência está implementada: quando o aplicador recebe o tombstone remoto, uma intenção local `Delete` já em
`Conflict` para a mesma identidade passa a `Applied` na mesma transação que escreve o tombstone e o cursor. Um intent
`Pending` continua a bloquear a aplicação remota, para não transformar uma operação ainda não confirmada numa escolha
implícita.

### Persistência e ciclo de vida

O envelope local continua na outbox existente até à escolha. O estado remoto já está no cofre local ou no tombstone
local, pelo que não se cria uma segunda cópia de ciphertext nem uma cache de plaintext. Ao escolher, o repositório
remove a linha `Conflict` e grava a decisão resultante e, quando aplicável, uma nova intenção numa só transação. Uma
falha antes do commit deixa o conflito original intacto; depois do commit a nova intenção é durável e usa uma nova
chave de idempotência.

O aplicador remoto pode avançar a projeção de um registo cujo intent já está em `Conflict`, mas não remove nem
substitui o envelope que ficou nessa linha da outbox. Assim, «manter remoto» conclui a escolha sem depender da rede, e
as escolhas futuras ainda possuem a versão local para decifrar e recifrar.

A resolução corre no portão de `VaultSession`. O código que re-cifra verifica a revogação imediatamente antes da
transação, como os CRUD normais. Os buffers de plaintext, VEK copiada e envelopes substituídos são limpos em `finally`.

## Consequências

- É necessária uma porta de repositório para ler e concluir uma linha em conflito atomicamente; não se altera o
  formato criptográfico nem o `vault_header.schema_version`.
- A porta `ReplaceSyncConflictAsync` troca uma linha `Conflict` por uma intenção `Pending` e atualiza a projeção local
  na mesma transação, devolvendo falha sem escrita se a revisão remota já mudou.
- O primeiro incremento cobriu entrada e nota. O segundo cobre apenas documento editar/editar: o registo remoto tem
  de continuar ativo, os metadados locais são recifrados para a sua revisão e o `contentId` não muda. O preflight de
  conteúdo existente confirma ou envia esse conteúdo antes de publicar o envelope; não há cópia, mudança de identidade
  nem reutilização de uma moldura `.pvdoc` sob outro documento.
- Documento apagar/editar não exige re-cifra: se a projeção remota ainda tiver o ID, «manter local» cria apenas um
  tombstone com CAS e revisão nova. Não lê, copia, exporta ou altera o conteúdo cifrado.
- Documento criar/criar, editar/apagar e «manter ambas» criam uma nova identidade local. O armazenamento autentica
  cada bloco da moldura original, decifra-o e recifra-o imediatamente com `documentId`, `contentId`, salt, chave
  derivada e AAD novos; o plaintext não é persistido nem materializado como conteúdo integral em memória. Se a
  transação da outbox falhar, o ficheiro novo é removido e o conflito original mantém-se.
- O incremento implementado lista conflitos sem envelope nem plaintext, permite confirmar «manter remoto» e, para
  entradas/notas, permite «manter local»: o conteúdo local é decifrado e recifrado sob sessão aberta com uma revisão
  nova sobre a projeção remota. Para entradas/notas ativas permite também «manter ambas», que conserva a projeção
  remota e cria uma nova identidade para a local. Para documentos, a UI também permite «manter local» em editar/editar
  e apagar/editar. A eliminação só aceita uma linha que ainda esteja no estado `Conflict`.
- A escolha «manter ambos» cria uma nova identidade e é visível como novo registo, não tenta fundir plaintext.
- Uma pessoa pode adiar indefinidamente, mas snapshot recovery continua bloqueado enquanto existir trabalho não
  resolvido, preservando a regra do ADR-0040.

## Provas exigidas

- nenhuma resolução escreve ou perde envelope antes da confirmação explícita;
- lock durante decifrar/recifrar não publica resultado;
- reinício antes/depois do commit deixa respetivamente o conflito original ou a nova intenção, nunca ambos pela metade;
- os quatro casos da matriz são testados com dois clientes offline e ciphertext sintético;
- não há plaintext, TOTP, bearer, VEK ou exceções remotas sensíveis em logs, base ou mensagens.

**Estado da prova (2026-10-02):** duas réplicas SQLite, criadas a partir do mesmo cofre sintético, cobrem
criar/criar, editar/editar, editar/apagar e apagar/editar. Em cada caso a projeção remota pode avançar, mas o intent
local em conflito conserva o seu ciphertext até à escolha. O caso apagar/apagar converge para o tombstone remoto. Isto
prova a semântica local de conflito; não substitui o ensaio ponta-a-ponta Desktop → Server.

`ReplacingAConflictUpdatesTheProjectionAndOutboxAtomically` prova também a porta transacional: uma revisão remota
desatualizada preserva o conflito original; a revisão atual troca a projeção e a intenção numa só transação.
`KeepingALocalEntryUpdateReciphersItOverTheRemoteRevision` prova a escolha de entrada: a versão local é recifrada,
fica pendente sobre a revisão remota e deixa de existir como conflito. A apresentação exige confirmação antes de a
chamar. `KeepingALocalNoteUpdateReciphersItOverTheRemoteRevision` aplica a mesma prova a notas.
`KeepingALocalDocumentUpdateReciphersMetadataWithoutChangingItsContentIdentity` aplica a prova ao subconjunto
editar/editar de documentos: a intenção nova usa CAS sobre a revisão remota, os metadados locais ficam cifrados com
revisão nova e o `contentId` permanece o mesmo. `SyncConflictPresentationTests` confirma que a UI expõe os
resolvedores apropriados para todos os casos e confirma a criação de uma cópia local com nova identidade.
`KeepingALocalDocumentDeletePublishesATombstoneOverTheRemoteRevision` cobre apagar/editar com duas réplicas: o
tombstone pendente recebe CAS sobre a revisão remota, sem acesso ao conteúdo do documento.
`ReencryptingForANewDocumentIdentityStreamsTheSameContentUnderANewKey` prova a transformação de armazenamento: o
conteúdo resulta igual, mas a identidade, salt e chave derivada são novos. `KeepingALocalDocumentUpdateAfterRemoteDeleteReciphersItUnderANewIdentity`,
`KeepingALocalDocumentCreateWithARemoteIdentityCreatesANewDocumentAndContentIdentity` e
`KeepingBothDocumentUpdatesPreservesTheRemoteAndReciphersTheLocalVersion` cobrem respetivamente editar/apagar,
criar/criar e manter ambas com duas réplicas SQLite.
`KeepingBothEntryUpdatesCreatesANewIdentityForTheLocalVersion` prova que a escolha de entrada não substitui o
remoto: produz apenas uma nova intenção `Create` para a versão local.
`KeepingBothNoteUpdatesCreatesANewIdentityForTheLocalVersion` aplica a mesma prova a notas.
`DocumentConflictKeepBothReciphersAndPublishesTheLocalCopyThroughTheServer` acrescenta a prova HTTP contra
local com identidade e conteúdo recifrados e envia/commita os blocos opacos antes de publicar o novo envelope.
`DocumentConflictKeepLocalReciphersMetadataOverTheRemoteRevisionThroughTheServer` cobre a variante HTTP
editar/editar: a escolha mantém a identidade e o conteúdo já confirmado, recifra apenas os metadados sobre a revisão
remota e publica o `Update` com CAS.
Os quatro ensaios HTTP restantes fecham a matriz: `DocumentConflictKeepLocalDeletePublishesOnlyATombstoneThroughTheServer`
publica o tombstone sobre a revisão remota; `DocumentConflictKeepLocalAfterRemoteDeleteReciphersAndPublishesANewIdentityThroughTheServer`
e `DocumentConflictKeepLocalCreateWithRemoteIdentityReciphersAndPublishesANewIdentityThroughTheServer` verificam a
nova identidade e o conteúdo confirmado para editar/apagar e criar/criar; e
`DocumentConflictMatchingDeletesConvergesToTheRemoteTombstoneThroughTheServer` confirma apagar/apagar sem escolha
nem cópia de conteúdo.
