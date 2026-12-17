# ADR-0029 — Mutations cifradas Web: CAS, idempotência e cursor

**Estado:** aceite · **Data:** 2026-09-20 · **Relacionadas:** ADR-0025, ADR-0027, ADR-0028

## Contexto

AES-GCM protege um envelope que um cliente consegue validar, mas o servidor zero-knowledge não
consegue validar o plaintext/AEAD. A store precisa de aceitar apenas mutations estruturalmente
válidas, autorizadas e condicionais, sem confundir revision de record com um cursor de alterações.

## Decisão

### Revision e CAS

`Revision` existente mantém o papel de CAS por record:

* create: browser ou Desktop gera uma revision aleatória em `1..2^62`, compatível com a política
  Desktop; o servidor só valida intervalo e ausência prévia do record;
* edit: cliente gera nova revision aleatória, diferente da `expectedRevision`; o servidor aplica
  `Active AND Revision == expectedRevision` de forma atómica;
* conflito: não escreve, não incrementa cursor e devolve `409` sem conteúdo do record;
* o servidor não gera nem interpreta revision de envelope ativo.

Revision continua opaca e não autenticada dentro do payload. É suficiente para CAS contra uma store
honesta, não para frescura, conflito multi-device, replay ou rollback.

### StoreVersion

Cada vault tem `StoreVersion` server-side monotónico. Uma mutation aceite incrementa-o **uma vez**
na mesma transação que altera `VaultRecord` e acrescenta `VaultChange`; conflitos e retries
idempotentes não incrementam. Ele é distinto de revision: identifica a posição ordenada na história
da store, não a versão semântica de uma Note.

Um futuro pedido `changes since N` pagina `VaultChange` por `(VaultId, StoreVersion)` e devolve um
cursor seguinte/snapshot consistente. Nunca usa timestamps de cliente para ordenar nem resolver
conflitos. O cursor expõe cadência de writes e número de alterações; esse leakage é aceite e
documentado, não é escondido por cifragem.

### Idempotência

Cada create/edit/delete inclui `IdempotencyKey`: UUID aleatório de 128 bits, gerado por CSPRNG. A
store retém por 30 dias o resultado de uma chave scoped a `(AccountId, VaultId, operation kind,
IdempotencyKey)`, a impressão SHA-256 dos bytes canónicos do request ciphertext-only e o resultado
normalizado.

Repetir a mesma chave com a mesma impressão devolve o resultado original sem nova write ou novo
StoreVersion. A mesma chave com payload diferente falha fechada com conflito público. A expiração
de 30 dias limita retenção; depois disso o cliente não pode assumir retry idempotente e deve
reconciliar via cursor antes de tentar de novo. Nenhuma chave ou impressão contém plaintext.

### Contratos conceptuais

```text
POST /api/vaults/{vaultId}/records
{ recordType, recordId, revision, envelope, idempotencyKey }

PUT /api/vaults/{vaultId}/records/{recordType}/{recordId}
{ expectedRevision, revision, envelope, idempotencyKey }

DELETE /api/vaults/{vaultId}/records/{recordType}/{recordId}
{ expectedRevision, tombstoneRevision, idempotencyKey }
```

Respostas de sucesso contêm apenas `recordId`, `revision`, `state` e `storeVersion`. `401`, `404`,
`409`, `413`, `429` e `503` não expõem envelope, path físico, diagnóstico criptográfico nem
estado plaintext; depois de autenticado, membership ausente e record/vault inexistente recebem o
mesmo `404` público. Os limites iniciais são os já aceites pelo formato: 1 MiB + 128 bytes para
`VaultEntry` e 512 KiB + 128 bytes para `VaultNote`. Todos os unsafe requests exigem auth,
membership, CSRF e HTTPS; têm `Cache-Control: no-store`.

O browser valida e cifra antes do request; Desktop/browser validam AEAD, purpose, VaultId e RecordId
quando consomem a mutation. O servidor só faz validação estrutural e autorização, nunca afirma que
o envelope é criptograficamente autêntico.

## Testes obrigatórios antes de implementação

Autorização, vault errado, sessão revogada/expirada, CSRF, duplicate ID, CAS concorrente, retry
idempotente com resposta perdida, mesma key/payload diferente, atomicidade de `StoreVersion`,
paginação/snapshot, limites e ausência de logs de request body. A interoperabilidade browser encrypt
→ Desktop decrypt e Desktop encrypt → browser decrypt, incluindo AAD/purpose/IDs/padding/PVLT, é um
gate anterior a qualquer mutation runtime.

## Emenda 2026-09-22 — o que foi implementado, e o que ficou de fora

Implementados: revision aleatória gerada pelo cliente em `1..2^62` — a store implementada antes
disto gerava-a e incrementava-a, e foi corrigida — `StoreVersion` monotónico e contíguo, a linha de
`vault_changes` na mesma transação da mutação, e o cursor `GET /api/vaults/{id}/changes?since=N`,
paginado a 500.

**A idempotência ficou deliberadamente por implementar.** Uma `IdempotencyKey` e a sua retenção de
30 dias só servem para um cliente que repita um pedido depois de perder a resposta, e não existe
nenhum: o browser trata `409` sem retry. Construir agora a tabela de retenção seria preparação
especulativa, que o `future-sync-and-web.md:17` pede para não fazer. Entra com o cliente de sync do
Desktop, que é o primeiro que vai mesmo repetir pedidos.

Nota de transporte: revision e `StoreVersion` atravessam a fronteira HTTP como texto decimal
canónico. O intervalo chega a 2^62 e um número JSON só é exato até 2^53-1.
