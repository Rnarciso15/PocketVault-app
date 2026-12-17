# ADR-0030 — Tombstones da store cifrada e modelo de confiança

**Estado:** aceite · **Data:** 2026-09-20 · **Relacionadas:** ADR-0025, ADR-0028, ADR-0029

## Contexto

Hard delete funciona no `vault.db` Desktop local, mas não é suficiente para clientes que podem
ficar offline: um cliente antigo poderia reenviar um record apagado. O envelope atual não contém um
tipo de tombstone autenticado; o servidor zero-knowledge não consegue assinar, cifrar ou autenticar
um delete em nome do cliente sem alterar o protocolo.

## Decisão

A encrypted record store usa tombstones operacionais, não hard delete. Um delete CAS substitui o
estado atual por:

```text
VaultId, RecordType, RecordId,
State = Deleted,
Revision = tombstoneRevision,
Envelope = null,
AppliedStoreVersion
```

`tombstoneRevision` é uma nova revision aleatória gerada pelo cliente no mesmo intervalo Desktop.
O servidor aceita-a somente se o record ativo ainda tiver `expectedRevision`; na mesma transação
acrescenta a mudança ao log e incrementa `StoreVersion`. IDs tombstoned não são reutilizados. Não há
garbage collection de tombstones nesta fase: retenção e acknowledgements só serão decididos com o
protocolo de sync/offline.

### Limite de autenticidade

O tombstone não leva envelope porque o formato existente não tem `EnvelopePurpose`/payload de delete.
Logo não é autenticado pela VEK. Isto é aceitável apenas no modelo **honest-but-curious** para a
primeira store: o servidor autorizado preserva a mutation e a confidencialidade continua protegida.

Contra servidor malicioso/comprometido, o sistema não promete deteção de:

* omissão de records ou changes;
* replay de envelope/revision válidos;
* rollback para StoreVersion/história antigos;
* invenção de tombstone ou remoção de uma mudança;
* snapshots incompletos ou divergentes.

Esses ataques são disponibilidade/freshness, não adulteração AEAD do plaintext. `StoreVersion`
permite detetar alguns regressos acidentais observados por um cliente, mas não é uma âncora externa
autenticada e não resolve um servidor malicioso.

Se o produto passar a prometer delete autenticado ou anti-rollback contra servidor malicioso, será
necessário um protocolo adicional explicitamente desenhado — por exemplo um record de delete cifrado
tipado ou assinaturas/estado autenticado de cliente — com ADR, vetores, threat model e compatibilidade.
Não se inventa esse mecanismo nesta decisão.

## Sync e Documents

O log de tombstones e `StoreVersion` dá a fundação para clientes pedirem mudanças desde cursor e
aplicarem delete antes de reemitir records antigos. A resolução de edit-vs-delete, dispositivos,
acknowledgements, expiração de tombstones, conflitos e rollback continua fase de sync.

O mesmo modelo pode mais tarde referenciar `DocumentMetadata` e um store separado de chunks cifrados,
sem plaintext, mas documentos exigem o seu próprio protocolo de chunks, atomicidade, quotas, backup
e recuperação. Esta ADR não os acrescenta nem transforma envelopes de Note em blobs.

## Consequências

Não existe delete Web implementado. Não se altera `vault.db`, PVLT, PVHC, AAD, KDF, AES-GCM ou
`EnvelopePurpose`. Antes de UI CRUD é obrigatório implementar e testar a store/auth e decidir como o
Desktop aplica records/tombstones remotos sem perder o funcionamento offline.

**Emenda 2026-09-22.** A UI de CRUD Web foi construída antes de essa decisão estar tomada; fica
registado assim em vez de se fingir a ordem. A decisão está agora fechada na ADR-0031, que mantém o
modelo honest-but-curious desta ADR e acrescenta a participação do Desktop. O tombstone implementado
também divergia desta ADR — mantinha o envelope — e passou a anulá-lo, com a invariante imposta pela
base de dados.
