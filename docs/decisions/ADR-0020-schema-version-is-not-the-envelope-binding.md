# ADR-0020 — A versão de esquema não é a ligação criptográfica

**Estado:** aceite · **Data:** 2026-09-10 · **Contexto:** cofre de documentos, passo 4

## O problema

A tabela dos documentos exigia subir a `schema_version` do cabeçalho de 1 para 2. Ao ir escrever
essa migração, apareceu isto: **a `schema_version` está no contexto autenticado de todos os
envelopes do cofre e no AAD do cabeçalho.**

| Onde | Como |
|---|---|
| VEK embrulhada | `EnvelopeContext.SchemaVersion` **e** o AAD de `VaultHeaderContextCodec.Create` |
| Cada entrada | `EnvelopeContext(VaultEntry, keyId, header.SchemaVersion, …)` |
| Cada nota | idem |
| Envelopes FIDO e de segurança | idem |

Um `UPDATE vault_header SET schema_version = 2` não atualiza um cofre — **mata-o**. Verificado
num cofre sintético antes de se decidir seja o que for:

```
header.SchemaVersion             = 1
wrapped VEK ctx SchemaVersion    = 1
entry envelope ctx SchemaVersion = 1
AAD(schema 1) == AAD(schema 2)   = False
abrir depois de schema_version=2 -> VaultFormatException: The wrapped vault key context is invalid.
```

Com a password certa e o cofre são.

## As saídas consideradas

**Re-cifrar tudo na migração.** Desembrulhar a VEK, reembrulhar, e re-cifrar todas as entradas e
notas sob o contexto novo. Funciona, mantém o significado atual do campo, e é a operação mais
arriscada que a aplicação alguma vez faria: reescrever todos os segredos do cofre de uma vez, no
primeiro arranque depois de uma atualização, numa pen. Rejeitada.

**Não subir o esquema.** A tabela criada a pedido, como as `notes` e a `vault_security` foram.
Zero migração e zero risco, mas deita fora a recusa por versão — e a versão preparatória que a
publicou existiu precisamente para permitir este salto. Rejeitada.

**Separar as duas coisas.** Aceite.

## A decisão

Eram dois significados no mesmo campo, e nunca tinha incomodado porque a versão nunca tinha
subido. Passam a estar em dois sítios:

- **`VaultEnvelopeBinding.Version`** é a ligação criptográfica: o que prende um envelope ao seu
  propósito, à sua chave, ao seu registo e ao seu cofre. Vale 1, que é o valor que os cofres já
  escritos têm gravado nos seus envelopes — por isso nada existente precisa de ser tocado. Só
  muda se essa ligação mudar de forma, e nesse dia a migração terá mesmo de re-cifrar.
- **`VaultHeader.SchemaVersion`** é a estrutura da base de dados: que tabelas existem. Continua
  no AAD do cabeçalho, portanto mexer-lhe por fora continua a ser detetável. Quem a sobe
  reembrulha a VEK, que é um envelope só.

O mesmo raciocínio já tinha sido aplicado, uma semana antes, aos envelopes de um `.pvdoc`:
`DocumentPolicy.ContentSchemaVersion` é do formato do documento e não do cofre. A diferença é
que ali não havia nada escrito e aqui há.

## A migração

Explícita, e **não no desbloqueio**. Abrir o cofre para consultar uma password não pode custar a
compatibilidade com versões anteriores: quem nunca usar documentos nunca sobe de esquema. A
subida acontece quando alguém ativa os documentos, depois de lhe ser dito que o formato do cofre
vai mudar, que versões antigas podem deixar de o abrir, e que é uma vez só.

Pede a Master Password outra vez. Subir o esquema muda o AAD do cabeçalho, reembrulhar a VEK
exige a chave-mestra, e guardar a chave-mestra desde o desbloqueio só para evitar um diálogo
seria prolongar durante horas a vida do material mais sensível que existe.

```
esquema 1 → deriva → desembrulha → confere contra a sessão → reembrulha
          → transação { cria documents · confere a forma da tabela · regista · grava o cabeçalho } → commit
```

Tudo numa transação, e o cancelamento tem um ponto só: imediatamente antes do commit. Dentro de
uma transação já aberta, cancelar a meio de um lote não poupa nada — as escritas são revertidas
de qualquer maneira — e só acrescentaria sítios onde falhar. Qualquer falha antes do commit
deixa um cofre de esquema 1 com o embrulho antigo, que é o estado em que estava.

`CREATE TABLE IF NOT EXISTS` não olha para a forma do que já lá esteja, portanto a transação
confere as colunas depois de criar. Sem isso, um cofre com uma tabela `documents` de outra
proveniência passaria a declarar esquema 2 com uma tabela onde nada do que se espera cabe.

## Consequências

- Um cofre novo nasce em **esquema 1**, mesmo criado pela versão mais recente: não tem documentos,
  logo não tem a tabela. Há um caminho só para o esquema 2, e é a ativação.
- A validação do cabeçalho passa a aceitar um intervalo (1 a 2) em vez de um valor exato. Acima
  do máximo continua a ser `VaultSchemaTooNewException`; abaixo do mínimo, erro de formato.
- Entradas, notas e envelopes de segurança **não são lidos nem escritos** pela migração. Provado
  byte a byte em `MigratingAVaultWithoutDocumentsChangesTheSchemaAndNothingElse`.
- Uma versão já distribuída recusa um cofre migrado, que é o que se queria.
