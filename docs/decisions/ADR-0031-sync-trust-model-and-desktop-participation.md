# ADR-0031 — Modelo de confiança do sync e participação do Desktop

**Estado:** aceite como registo histórico; participação do Desktop e semântica offline substituídas/adiadas pelo ADR-0037 · **Data:** 2026-09-22 · **Relacionadas:** ADR-0014, ADR-0016, ADR-0028, ADR-0029, ADR-0030, ADR-0037

**Nota de evolução (ADR-0037, 2026-10-07):** o modelo em que o Desktop confirma primeiro no SQLite
local, nunca espera pela rede e mais tarde sincroniza já não descreve o cliente Windows aprovado. O
Windows passa a cliente oficial do Server; o P0 da extensão também fala directamente com a API.
Cache offline, escritas offline, conflitos e revogação de réplicas continuam por decidir e exigem
uma ADR própria antes da fase P2. As observações honest-but-curious, leakage de metadata e limites
anti-rollback desta ADR/ADR-0030 continuam válidas; os contratos CAS/idempotência/tombstone dos
ADRs 0029/0030 não são removidos por esta nota.
**Estado:** aceite, direção confirmada pelo ADR-0037; transporte Desktop exercitável, resolução de conflitos pendente · **Data:** 2026-09-22 ·
**Relacionadas:** ADR-0014, ADR-0016, ADR-0028, ADR-0029, ADR-0030, ADR-0037

> Estado de execução em 2026-10-02: o Desktop tem outbox/cursor/tombstones, autenticação bearer por instalação,
> push/pull explícito e recuperação por snapshot. Uma resposta CAS em conflito conserva a intenção e o envelope local
> na outbox, e a interface avisa que há conflitos por resolver. Ainda falta a comparação e escolha explícita entre
> ambos os lados.

## Contexto

A ADR-0028 adiou a integração da store com o Desktop para "uma fase explícita de sync". A ADR-0030
fechou com um ponto obrigatório por decidir: **como é que o Desktop aplica registos e tombstones
remotos sem perder o funcionamento offline**. A UI de CRUD Web foi construída entretanto; a decisão
continuava por tomar, e sem ela o change log do servidor não tem cliente.

A ADR-0029 já decidiu revision, `StoreVersion`, cursores e idempotência. Esta ADR não os repete:
fecha o modelo de confiança da história e o que o Desktop passa a fazer.

## Decisão

### 1. Honest-but-curious, dito por extenso

O change log **não** acrescenta proteção criptográfica. `revision` e `StoreVersion` vivem fora do
payload autenticado, portanto um servidor malicioso continua a poder omitir alterações, repetir um
envelope válido, recuar a história, inventar tombstones ou servir vistas divergentes a clientes
diferentes, sem que o AEAD o detete. O AEAD protege o **conteúdo** de cada envelope, não a
frescura nem a completude do conjunto.

Isto é aceite nesta fase e não é escondido. Resolver rollback e omissão exige estado externo de
confiança ou metadados autenticados pela VEK, e ambos mudam o formato: ficam para uma ADR própria,
quando houver necessidade real.

Uma propriedade barata fica de graça e é registada como tal: como `StoreVersion` incrementa
exatamente uma vez por mutação aceite, é **contíguo**, e um cliente deteta um buraco no meio da
história. Não deteta uma cauda truncada — um servidor que simplesmente pare de contar parece um
servidor sem novidades. É deteção de perda acidental, não uma defesa.

### 2. Identidade de dispositivo: decisão posterior

> **Nota de 2026-10-01:** revisto pelo [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md) (aceite): passa a haver um identificador e uma credencial por dispositivo, para revogar e auditar, nunca para arbitrar escritas. O texto abaixo é o original.

Não se cria `DeviceId`, tabela, serviço ou coluna. O cursor é por cofre e por cliente: cada cliente
guarda **localmente** a sua posição, e o servidor não precisa de saber quantos clientes existem nem
quais são. O `future-sync-and-web.md:17` é explícito quanto a não acrescentar preparação
especulativa, e a ADR-0028 já tinha marcado `DeviceId` como "não agora".

Gestão e revogação de dispositivos continuam a depender de uma decisão que ainda não é precisa:
representar a instalação, o computador ou o browser, e o que fazer com clones de uma pen.

> **Atualização de 2026-10-01:** a [ADR-0038](ADR-0038-autenticacao-desktop-e-contrato-minimo-de-sync.md) fecha este
> ponto. A unidade revogável é uma instalação explícita (`ClientId`), não um fingerprint do dispositivo; uma pen
> portátil conserva a identidade e uma cópia byte a byte conserva também a mesma unidade de revogação.

### 3. O Desktop nunca espera pela rede

Uma alteração local confirma-se no `vault.db` com as garantias atuais — transação, rollback
journal, `synchronous=FULL` — e só depois é oferecida à store. Sem rede, sem sync ativo ou com o
serviço em baixo, o cofre funciona exatamente como hoje; é o invariante do produto, não uma
preferência.

Daqui decorre que o Desktop tem de guardar localmente o que ainda não sincronizou, e que uma
alteração aceite localmente e recusada pelo servidor é um **conflito a resolver**, nunca uma
alteração perdida.

### 4. Eliminações locais passam a deixar rasto

Hoje o `DELETE` do `vault.db` é físico e não deixa nada, portanto uma eliminação feita offline não
tem como se propagar, e um cliente que volte ressuscita o registo. O Desktop passa a registar a
eliminação com a revisão do tombstone, no mesmo intervalo aleatório das outras revisões.

O registo vive numa **tabela aditiva própria**, seguindo o precedente do `vault_security`: não se
altera a forma de `entries` nem de `notes`, e **não se sobe `schema_version`**, que é AAD
autenticado de todos os envelopes e cuja alteração invalidaria o cofre inteiro
(`docs/vault-format.md:60-65`). Ainda assim é alteração de formato: exige migração versionada,
cópia de segurança cifrada pré-migração e testes de compatibilidade.

### 5. Conflitos preservam ambos os lados

Duas alterações a partir da mesma revisão preservam as duas, incluindo o ciphertext, até resolução
explícita do utilizador. Timestamps de cliente nunca arbitram. Nunca há *last-write-wins*
silencioso, e a política de edição contra eliminação é explícita e apresentada, não inferida.

## Consequências

- O sync é opcional e o Desktop continua a publicar-se sem rede quando não é ativado.
- A retenção de tombstones, os acknowledgements e a expiração de clientes antigos continuam por
  decidir; sem eles, um tombstone não pode ser recolhido com segurança.
- A mudança da password principal com clientes offline continua por coordenar: reembrulhar a mesma
  VEK não retira acesso a quem já a tem.
- Um cliente que perca a sua posição além do que a história cobre tem de ressincronizar por
  inteiro; o procedimento ainda não está escrito.

## Limitações conhecidas

- O servidor vê `AccountId`, `VaultId`, IDs opacos, revisões, tamanhos, cadência e momentos de
  sync. "Zero-knowledge" é sobre o conteúdo, não sobre a ausência de metadados.
- Sync não substitui backups: uma eliminação ou um erro propagam-se.
- O leitor cobre entradas, notas e metadados de documentos. Os blocos de documentos, o cabeçalho e a mudança da
  password principal continuam fora.
