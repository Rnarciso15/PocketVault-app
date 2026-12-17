# Backup completo `.pvbak-full` — desenho

Fecha a parte que faltava do [cofre de documentos](documents-vault-design.md): conseguir pegar
num backup, numa pen nova e num PocketVault limpo, e ter tudo de volta.

## 1. O fluxo criptográfico, explícito

### Não há chave de backup, e isso é a decisão

A pergunta era de que chave deriva o KEK do backup. **Não deriva de nenhuma, porque não existe.**

Fui impreciso quando disse que o backup «leva o VEK embrulhado, o salt e os parâmetros de KDF»,
como se o backup fizesse esse embrulho. Não faz. O backup **transporta o `vault.db` tal e qual**, e
é o cabeçalho do cofre, lá dentro, que já contém as três coisas:

```
vault_header
  ├ salt                 16 bytes
  ├ kdf_algorithm        Argon2id
  ├ kdf_memory_kib       256 MiB      ┐ parâmetros
  ├ kdf_iterations       3            │ com que a
  ├ kdf_parallelism      4            ┘ MasterKey foi derivada
  ├ vault_id
  ├ vault_key_id
  └ wrapped_vault_key    envelope AES-256-GCM
```

Desembrulhar é o que já acontece hoje em `VaultService.OpenAsync`, sem alteração nenhuma:

```
MasterKey = Argon2id(masterPassword, header.salt, header.kdfParameters)      → 32 bytes
AAD       = VaultHeaderContextCodec.Create(header)                            → 55 bytes
            formatVersion ‖ schemaVersion ‖ vaultId ‖ kdfAlgorithm
            ‖ memoryKiB ‖ iterations ‖ parallelism ‖ salt ‖ purpose
contexto  = (WrappedVaultKey, vaultKeyId, schemaVersion, vaultId, vaultId)
VEK       = AES-256-GCM-Decrypt(header.wrappedVaultKey, MasterKey, AAD, contexto)
```

E depois, por conteúdo:

```
contentKey = HKDF-SHA256(VEK, salt = documentKeySalt, info = "pocketvault/document/v1"
                                                             ‖ vaultId ‖ documentId ‖ contentId)
AAD do bloco = vaultId ‖ documentId ‖ contentId ‖ chunkIndex ‖ totalChunks ‖ totalPlaintextBytes
```

**Uma segunda chave derivada da password não acrescentaria força nenhuma.** Quem conseguisse
decifrar um manifesto cifrado com ela teria a password, e com a password abre o cofre que está no
mesmo ficheiro. Acrescentaria uma segunda derivação de 700 ms, um segundo conjunto de parâmetros
que pode divergir do primeiro, e um segundo sítio onde se pode falhar — sem fechar nada.

### O manifesto não é cifrado, e porquê

Restaurar para uma instalação limpa acontece **antes de existir chave nenhuma**: é preciso saber
que membros há e onde vão sem desbloquear coisa alguma.

Cifrá-lo também não esconderia o que interessa: os comprimentos dos membros estão na moldura do
contentor, portanto o número de documentos e os seus tamanhos continuariam observáveis. Para os
esconder a sério seria preciso cifrar o fluxo inteiro — e aí perde-se o restauro em fluxo e passa
a ser preciso a password para sequer listar o conteúdo do ficheiro.

O que ele revela é exatamente o que a §16 do desenho já dá por exposto, e está no
[modelo de ameaças](threat-model.md).

**Não ser cifrado não o torna adulterável com proveito**, e é isto que responde ao transplante:

| Tentativa | O que acontece |
|---|---|
| Trocar o `vault.db` pelo de outro cofre | não abre: a password do utilizador não desembrulha aquele VEK |
| Meter um `.pvdoc` de outro cofre | falha a autenticação: `vaultId` está no AAD e na derivação |
| Meter um `.pvdoc` de outro backup **do mesmo cofre** | é o mesmo ficheiro, byte a byte — não é um ataque, é uma cópia |
| Repor uma versão antiga de um documento | tem outro `contentId`; a base de dados restaurada não o referencia |
| Editar o manifesto | quando muito, um restauro que falha na validação; nunca um que passe por bom |

O manifesto é um índice para planear o trabalho. **A validação é feita contra os membros, nunca
contra o que o manifesto diz sobre eles.**

### Identificador próprio do backup

Sim: `backupId`, um GUID gerado a cada backup, no manifesto ao lado do `vaultId` e da data. Não
tem papel criptográfico — serve para nomear a pasta de preparação do restauro, para o relatório
final dizer o que foi restaurado, e para distinguir dois backups do mesmo cofre feitos no mesmo
dia.

### O cenário de recuperação, verificado

> pen nova + PocketVault limpo + `.pvbak-full` + Master Password → cofre completo

**Funciona, e sem qualquer estado da instalação original.** Verifiquei o que o cofre precisa:

| O que é preciso | Onde está |
|---|---|
| Salt, parâmetros de KDF, VEK embrulhado | `vault_header`, dentro do `vault.db` |
| Entradas, notas, metadados de documentos | tabelas do `vault.db` |
| Definições, segundo fator, chaves de recuperação | `vault_security`, dentro do `vault.db` — desde o ADR-0014 |
| Salt de cada conteúdo | no cabeçalho de cada `.pvdoc` |
| Conteúdo dos documentos | os `.pvdoc` |

Não há nada em `%LocalAppData%`, no registo, nem em ficheiros ao lado. O `config/security.json`
que existiu é legado: `VaultSecuritySettingsStore` migra-o para dentro do cofre à primeira leitura
e apaga-o do disco. A integração com o Windows guarda estado local, mas é sobre atalhos e não
sobre o cofre.

## 2. Formato

```
"PVBAKFULL\0"     10 bytes   magia
formatVersion      1 byte    = 1
reserved           1 byte    = 0
manifestLength     4 bytes   little-endian
manifest           n bytes   JSON UTF-8
membros            repetido: [comprimento 8 bytes LE][bytes]
```

```json
{
  "formatVersion": 1,
  "backupId":  "…",
  "vaultId":   "…",
  "createdUtc": "2026-09-09T18:00:00Z",
  "schemaVersion": 2,
  "members": [
    { "kind": "database", "name": "vault.db", "bytes": 262144, "sha256": "…" },
    { "kind": "document", "contentId": "…", "documentId": "…",
      "name": "a3/a3f1….pvdoc", "bytes": 1048640, "sha256": "…" }
  ]
}
```

Os membros aparecem pela ordem do manifesto, e **a base de dados vem primeiro**. Não é indiferente:
um ficheiro cortado a meio ainda dá passwords e notas, e diz que documentos faltam. Ao contrário,
daria documentos e nenhuma forma de os ler.

**Contentor sequencial e não zip**, pelas razões já registadas: comprimir bytes cifrados não ganha
nada, e o zip guarda o índice no fim — um ficheiro truncado deixa de ser legível de todo, que é o
oposto do que se quer num artefacto de recuperação.

## 3. Restauro por preparação

A objeção estava certa e a minha proposta anterior estava errada. Eu tinha proposto extrair
diretamente para `data/documents/`, argumentando que ficheiros não referenciados são inofensivos.
São — mas isso escreve bytes por validar dentro do acervo vivo, e faz depender a limpeza de um
varrimento conduzido por uma base de dados que ainda não mudou. Preparar primeiro é estritamente
mais seguro e o custo é pequeno.

**A preparação fica no mesmo volume**, em `data/.restore-<backupId>/`. Isto importa: promover passa
a ser um `rename` e não uma segunda cópia. Numa pen a 26,57 MB/s, copiar duas vezes duplicaria o
tempo de um restauro inteiro.

### Algoritmo

```
 1. ler o manifesto; recusar se a magia, a versão ou o vaultId não fizerem sentido
 2. calcular o espaço necessário e recusar já se não couber
 3. PREPARAR   para cada membro, em fluxo:
                 escrever em data/.restore-<backupId>/<nome>
                 calcular SHA-256 enquanto escreve
                 recusar se o comprimento ou o hash não baterem com o manifesto
 4. VALIDAR    a base de dados preparada abre como SQLite
               o seu schema_version é suportado por esta versão
               desbloquear com a Master Password
               o conjunto de documentos referenciados ⊆ conjunto preparado
               o cabeçalho de cada documento referenciado autentica
 5. PROMOVER   rename de cada .pvdoc preparado para data/documents/<shard>/
               (nunca sobrepõe: ver colisões)
 6. TROCAR     a base de dados, pelo caminho atómico que o restauro já usa hoje,
               que preserva a anterior como pre-restore-*.pvbak
 7. RECUPERAR apagar os .pvdoc que o cofre que aterrou não referencia
 8. LIMPAR    apagar a preparação
```

**Nada irreversível acontece depois do passo 6** — no sentido em que o cofre já está inteiro e
coerente. Os passos 7 e 8 são arrumação idempotente, e falhar em qualquer deles devolve zero e
segue: lançar aí faria arrumação falhada parecer restauro falhado, e o utilizador repetiria o que
já aconteceu. É esta ordem que responde a «rollback se a base de dados já foi promovida»: não é
preciso rollback, porque não há passo seguinte que possa falhar de forma significativa.

### O passo 7 apaga documentos, e isso tem de ser dito

Restaurar uma cópia **anterior** a documentos que foram importados depois dela deixa esses
documentos sem linha nenhuma a apontar-lhes. A partir do instante da troca não há caminho até
eles pela aplicação: os metadados que diziam o nome, o tipo e as ligações desapareceram com a
base de dados antiga. O que resta são bytes cifrados a ocupar espaço.

São apagados, e a contagem sai em `RestoreOutcome.DocumentsReclaimed` em vez de acontecer em
silêncio. **A consequência prática: um `.pvbak-full` antigo não é um botão de «anular» para os
documentos.** Recuar apaga o que veio depois. Se houver um documento importado depois da cópia
que interesse guardar, exporta-se **antes** de restaurar.

Este passo não pode ser deixado ao varrimento por sessão, e a razão é concreta: o varrimento
exige o esquema dos documentos, e um restauro pode trazer um cofre que ainda não o tem. Nesse
caso ninguém mais o faria, e o espaço ficava perdido para sempre. Aqui a lista de referências
existe, veio da base de dados preparada e validada, e é a única altura em que se sabe que
«vazia» quer mesmo dizer vazia.

É também o único varrimento que arruma as pastas de repartição vazias — com o cofre fechado não
há escritas a decorrer, e portanto não há nada para partir.

**Os passos 3 a 5 não tocam no cofre em uso.** Até ao passo 6, o cofre anterior está inteiro e
utilizável — os documentos promovidos são ficheiros que a base de dados atual não referencia.

### Porque é que a promoção nunca sobrepõe

Porque `contentId` identifica um conteúdo e não um documento (§4 do desenho). Dois ficheiros com o
mesmo `contentId` têm por construção os mesmos bytes. A colisão com conteúdo diferente deixou de
ser possível, e com ela desapareceu a necessidade de pôr ficheiros de lado durante a promoção —
que era precisamente o que criaria um estado meio-restaurado se a pen fosse removida a meio.

Foi a exigência de preparar que obrigou a separar as duas identidades. Sem ela, teria ficado com
um `documentId` a servir para as duas coisas e um caso de colisão sem boa resposta.

## 4. O que corre mal, e o que acontece

| Situação | Deteção | Estado final |
|---|---|---|
| **Colisão de `contentId` com ficheiro existente** | compara o SHA-256 | idêntico por construção: salta, não escreve |
| **Backup truncado** | comprimento do membro contra o manifesto, na preparação | recusa; nada promovido; preparação apagada |
| **Documento com tag inválida** | o cabeçalho não autentica, no passo 4 | recusa, nomeando o documento; nada promovido |
| **Base de dados válida, documento em falta** | referenciados ⊄ preparados, no passo 4 | recusa por omissão, **com a lista**; restauro parcial só com confirmação explícita |
| **Documento a mais, não referenciado** | referenciados vs preparados | não é promovido; contado no relatório |
| **Espaço insuficiente** | verificado no passo 2; se acontecer na mesma, falha no 3 | nada promovido; preparação apagada |
| **Pen removida durante a preparação** | escrita falha | cofre anterior intacto; preparação varrida ao desbloquear |
| **Pen removida durante a promoção** | rename falha | cofre anterior intacto: os já promovidos não são referenciados por ele |
| **Falha depois da troca da base de dados** | — | só resta limpeza, idempotente, retomada no arranque seguinte |

Duas destas merecem uma palavra a mais.

**Documento em falta.** Recusar por omissão, e não avançar em silêncio. Mas num desastre a
recuperação parcial pode ser melhor do que nenhuma, por isso há uma saída: mostrar a lista do que
falta e exigir confirmação. O que não pode acontecer é restaurar e o utilizador descobrir a falta
mais tarde, ao abrir um anexo.

**Documento a mais.** Não promover. Um documento que a base de dados restaurada não referencia é,
na melhor das hipóteses, espaço gasto; na pior, um documento apagado a ressuscitar.

## 5. Espaço e tempo

A preparação vive no mesmo volume, portanto o restauro precisa de espaço para os documentos que
ainda não existem **mais** o `vault.db` — e não do dobro do acervo, porque promover é `rename`.

Se o `.pvbak-full` também estiver na pen, some-se o tamanho do próprio ficheiro. **Restaurar a
partir de um ficheiro noutra unidade é mais rápido e precisa de menos espaço**, e é o que a
interface deve sugerir.

| | A 26,57 MB/s de escrita / 120 MB/s de leitura |
|---|---|
| Backup completo de 500 MB | ~19 s no melhor caso |
| Preparação de 500 MB | ~19 s |
| Promoção | renames — desprezável |
| Validação | um envelope de cabeçalho por documento, não os blocos todos |

A verificação completa, bloco a bloco, fica como opção explícita: é uma leitura e uma decifra do
acervo inteiro, e vale a pena quando se desconfia do suporte, não em todos os restauros.

## 6. Restauro parcial, e a marca que ele deixa

Ambas as decisões fechadas. O restauro completo **exige a Master Password**, e o parcial existe
mas nunca acontece sozinho.

### A ordem, com a password no meio

```
 3. PREPARAR
 4. VALIDAR    abrir o vault.db preparado
               desbloquear com a Master Password          ← nada é promovido antes disto
               referenciados ⊆ preparados
               autenticar o cabeçalho de cada referenciado
 4b. se faltarem documentos → PARAR e perguntar
 5. PROMOVER
 6. TROCAR a base de dados
```

Não há «restaurar agora, desbloquear depois», e é isso que dá valor ao passo 4: sem a chave, a
validação seria comparar hashes contra um manifesto que ninguém assinou.

### Faltando documentos, o restauro para

Recusa o completo, e mostra **a lista e a contagem exatas**. Duas ações, e nenhuma é automática:

| | |
|---|---|
| `Cancelar` | nada foi promovido; o cofre anterior está intacto |
| `Restaurar parcialmente` | confirmação própria, a dizer que **estes documentos não são recuperados deste backup** |

Sem recurso automático ao parcial. Um restauro que se degrada sozinho é um restauro em que o
utilizador descobre a falta ao abrir um anexo, meses depois.

### O cofre fica marcado

A marca vive **dentro do cofre**, em `VaultPrivateMetadata` — o envelope de propósito
`PrivateMetadata` que já existe e que só é lido depois do desbloqueio. Três razões, e a terceira é
a que decide:

- viaja com o cofre: mudar de pen não faz a incoerência desaparecer;
- é cifrada: que documentos faltam é informação do cofre, não do computador;
- só se vê depois de desbloquear, que é também o único momento em que se pode fazer algo quanto a
  ela.

```
restoreHealth
  ├ backupId          de onde veio o restauro
  ├ restoredUtc
  └ missing[]         { documentId, contentId, nome, tamanho esperado }
```

Escrita **na base de dados preparada, antes da troca** — nunca depois. O cofre que aterra já vem
marcado, e a troca continua a ser o último passo irreversível. É por isso que a password é precisa
no passo 4: sem ela não se poderia escrever esta marca.

A interface mostra, depois do desbloqueio: que houve um restauro incompleto, de que `backupId`
veio, quantos documentos faltam e quais. Um documento em falta aparece na lista identificado como
tal e falha ao abrir com essa razão, não com um erro genérico.

### Quando a marca desaparece — e quando não

**Não desaparece no arranque seguinte.** O que acontece ao desbloquear é ser **recalculada**, não
limpa: para cada entrada de `missing`, verifica-se se o `.pvdoc` já está presente e se o documento
ainda é referenciado.

Uma entrada sai da lista por duas vias, e só por estas:

1. **o conteúdo apareceu** — outro restauro trouxe-o, ou o documento foi reimportado;
2. **o documento deixou de existir no cofre** — foi apagado, portanto já não falta nada.

Quando a lista fica vazia, `restoreHealth` é removido. **Não há «dispensar».** Um botão que
escondesse a marca deixaria um cofre a referenciar ficheiros ausentes com um aviso desligado, que
é pior do que não ter aviso nenhum. Aceitar a perda é uma ação real: apagar os documentos
afetados, o que os tira da lista por ser verdade e não por ser conveniente.

### Isto não é só do `.pvbak-full`

Consequência que vale a pena dizer: um `.pvbak` rápido também pode produzir um estado parcial. O
seu manifesto lista os documentos referenciados na altura, e restaurar um backup rápido antigo
pode referenciar documentos entretanto apagados, cujos ficheiros o varrimento já removeu.

**A mesma marca aplica-se aos dois.** O `restoreHealth` é sobre restauros, não sobre um formato.

### Retenção dos backups rápidos `.pvbak`

A retenção automática percorre apenas ficheiros `.pvbak` no diretório de backups. Antes de aplicar os limites (dez recentes, cinco diários e quatro semanais), valida a integridade SQLite e a presença de exatamente um cabeçalho de cofre. Um ficheiro inválido ou alheio fica intacto e não ocupa uma vaga; só backups validados podem ser removidos. As cópias `pre-restore-*` continuam fora desta retenção e não têm limite automático definido.


## 7. Fazer o backup: a ordem também importa aqui

Um backup completo tem duas metades — o retrato da base de dados e os ficheiros dos documentos — e
elas não são tiradas no mesmo instante. A ordem entre as duas decide se o backup nasce coerente.

**Retrato da base de dados primeiro; a lista de documentos sai desse retrato.**

Ao contrário — enumerar a pasta e só depois tirar o retrato — um documento importado no intervalo
entra na base de dados e não entra no arquivo. O backup nasceria a referenciar um documento que
não traz, e só se descobriria no dia do restauro, que é o pior dia possível para descobrir.

Na ordem certa, um documento importado no intervalo é apanhado pela enumeração e não é
referenciado pelo retrato: um membro a mais, que o restauro simplesmente não promove. **O erro
possível passa a ser o inofensivo.**

Melhor ainda, e disponível: passar a operação pelo `ApplicationOperationCoordinator`, que já
serializa backup e restauro contra as escritas do cofre. Aí não há intervalo nenhum. A ordem
acima continua a valer como defesa em profundidade, para o caso de a coordenação vir a mudar.

## Backup pré-migração Documents

`VaultDocumentActivation` preserva um snapshot `.pvbak` antes da alteração de schema/AAD. Em seguida usa a preparação profunda de restauro com a password e sessão vivas, exige cópia completa do mesmo `VaultId`, descarta a preparação sem promoção e só depois executa a transação. Falha em qualquer passo mantém o schema antigo. Esta validação não autoriza migração em dados de produção nem altera o formato; ver `docs/licensing-phase3b-2026-10-15.md` e o relatório da auditoria.

## O botão «Criar backup» (ADR-0068, 2026-11-11)

O botão do Desktop cria agora sempre um `.pvbak-full` através deste serviço, dentro da sessão do
cofre e do coordenador de operações (grupo exclusivo com o restauro). Acrescentou-se, sem mudar o
formato: verificação de espaço livre antes de escrever o contentor (`InsufficientBackupSpaceException`),
estimativa de tamanho sem chaves (`EstimateAsync`) e retenção própria dos `.pvbak-full` (mesma
política dos rápidos, validação estrutural barata). Detalhes em
[full-backup-button-2026-11-11.md](full-backup-button-2026-11-11.md).
