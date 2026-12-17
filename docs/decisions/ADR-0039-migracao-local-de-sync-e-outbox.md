# ADR-0039 — Migração local de sync, outbox e tombstones

**Estado:** aceite, fundação, aplicação local e push remoto implementados parcialmente · **Data:** 2026-10-02  
**Relacionadas:** ADR-0002, ADR-0010, ADR-0020, ADR-0037, ADR-0038

## Contexto

O Desktop precisa de conservar a intenção de sync mesmo sem rede, depois de fechar ou depois de um reinício. O
`vault.db` atual só guarda entradas, notas, documentos e metadata de segurança; ainda não tem cursor, tombstones ou
fila durável. Esta mudança tem de respeitar a regra de que `vault_header.schema_version` é parte do AAD e não um
contador de migrações.

## Decisão

### Migração aditiva própria

A migração local de sync é identificada pela linha `schema_version = 3` da tabela `migrations`. Esse número é a versão
da migração da estrutura local, não o `vault_header.schema_version`, que permanece no valor criptográfico que o cofre já
usa. A migração é aplicada por `SyncSchemaMigrationService`, que cria primeiro um backup cifrado validado através de
`IBackupService` e só depois pede ao repositório a transação SQLite.

A transação cria e valida exatamente estas tabelas:

- `sync_outbox`: operação, tipo, identidade, CAS, revisão nova, envelope já cifrado, chave de idempotência, data e
  estado (`Pending`, `Applied` ou `Conflict`);
- `sync_cursor`: uma linha singleton com `StoreVersion`, inicialmente zero;
- `sync_tombstones`: tipo, identidade e revisão da eliminação aplicada localmente.

Nenhuma destas tabelas guarda plaintext, password, VEK, bearer ou chave-mestra. A forma das tabelas é verificada depois
de `CREATE TABLE IF NOT EXISTS`, para que uma base com uma tabela de outra origem falhe fechada.

### Limite desta fatia

O repositório já conserva e lê as intenções e o estado de reconciliação, e os CRUD de uma entrada, nota ou documento
individual passam a gravar a linha e a intenção na mesma transação quando a migração existe. O desbloqueio normal do
Desktop garante a migração depois de um backup cifrado prévio, e a importação em lote de entradas grava um intent por
item na mesma transação que o ciphertext. `SyncOutboxSender` já envia uma intenção com a sua chave de idempotência e
marca o resultado local; a credencial Desktop já só chega ao handler HTTP como lease descartável obtido sob o portão
da sessão. A App já compõe uma ronda explícita que envia a outbox e lê a história até ao cursor atual, sem rede em
background. Um conflito mantém o ciphertext e o intent local, e a ronda devolve a contagem total de conflitos ainda
por resolver para que a interface não os apresente como sucesso limpo.
`SyncRemoteApplyService` já aplica um batch coalescido de ciphertexts/tombstones e cursor numa
transação SQLite, e recusa um registo com intent local pendente. Faltam as provas ponta-a-ponta contra o Server real
e a resolução que preserve ambos os lados de um conflito.

Para documentos, a passagem de push tem uma pré-condição adicional: a `Application` abre cada envelope pendente só
durante a sessão para identificar o conteúdo, autentica o `.pvdoc` local e confirma primeiro os bytes opacos no
Server. Um conteúdo já committed é comparado pelo cabeçalho cifrado e não é reescrito. Enquanto um envelope
`Pending` ou `Conflict` lhe apontar, o conteúdo fica fora da limpeza/varrimento, incluindo depois de uma substituição
local. Download/restauro e limpeza de uploads abandonados continuam fora desta decisão; a retoma do protocolo já é

## Credencial local do Desktop

O token opaco emitido pelo Server é guardado como bytes ASCII no campo `DesktopSyncCredential` do
`PrivateEnvelope`, cifrado com a VEK e autenticado pelo contexto de metadados privados já existente.
O armazenamento não altera tabelas nem `vault_header.schema_version`; leitores anteriores ignoram o
campo JSON desconhecido. A API devolve uma cópia temporária para o pedido de rede e limpa a cópia
carregada dos metadados; o consumidor tem de limpar a sua cópia depois da utilização. `SessionSyncCredentialProvider`
obtém essa cópia sob o portão da sessão e `SyncBearerHandler` assume a posse para um único pedido, limpando-a no fim;
o handler recusa cookies e headers de autenticação introduzidos pelo chamador. O bloqueio revoga a VEK e não existe
uma credencial adicional em estado de sessão.

## Consequências

- Um backup pré-migração válido existe antes da primeira alteração estrutural.
- Cofres de esquema 1 e 2 mantêm a mesma ligação criptográfica; não há re-cifra nem mudança de AAD.
- A outbox pode ser repetida sem perder a chave de idempotência, e `409` pode ser registado como conflito sem apagar o
  ciphertext local.
- A durabilidade da tabela, por si só, não prova atomicidade com a edição: o gate da Fase 3 continua aberto.

## Compatibilidade

`SyncSchemaMigrationTests` prova backup antes da migração, idempotência da migração, preservação de uma entrada já
existente, cabeçalho sem alteração, round-trip da outbox/cursor/tombstone, recusa de uma intenção inválida,
atomicidade dos CRUD de entrada perante um conflito CAS, migração no unlock e intents por item em importação batch.
O mesmo conjunto confirma que uma falha no meio de um batch faz rollback conjunto dos ciphertexts e intents, e que uma
intenção pendente sobrevive à revogação da VEK e a uma nova abertura do repositório.
`SyncOutboxSenderTests` confirma create/update/delete, preservação da chave de idempotência, conflito não bloqueante,
falha de transporte pendente e recusa de uma intenção local inválida antes de haver pedido HTTP.
Os testes de integração cobrem aplicação remota atómica, tombstone/cursor, proteção de intent pendente e rejeição após
o lock da sessão.
