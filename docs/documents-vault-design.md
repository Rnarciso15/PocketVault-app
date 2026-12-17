# Cofre de Documentos — desenho da fase 4

Desenho consolidado, sem código. O backup completo tem documento próprio:
[full-backup-design.md](full-backup-design.md).

## Decisões fechadas

| | Decisão | Porquê |
|---|---|---|
| Armazenamento | Ficheiros fora do SQLite, metadados dentro | Um BLOB de 50 MB passa pelo journal duas vezes: minutos contra ~2 s |
| Bloco | 1 MiB | A pen faz 26,57 MB/s sequencial e 0,21 MB/s a 4K — duas ordens de grandeza |
| Chaves | Uma por **conteúdo**, HKDF do VEK | `contentId` e salt novos em cada escrita: duas escritas nunca cifram sob a mesma chave |
| Nonce | Aleatório, o do `AesGcmCryptoService` | Ver abaixo: a garantia vem da chave, e expor o nonce estragaria a invariante da camada |
| Identidade | `documentId` estável + `contentId` por versão | Um `contentId` é um só conteúdo, para sempre: fecha substituição por versão antiga e colisões na promoção |
| Integridade | AAD com vault/documento/conteúdo/índice/total | Reordenar, truncar e transplantar falham todos na autenticação |
| Segunda testemunha | SHA-256 do conteúdo na linha de metadados | Ficheiro e base de dados têm de concordar |
| Ligações N:N | Dentro dos metadados cifrados | Uma tabela de junção exporia o grafo em claro |
| Escrita | `.partial` → `flush` único → `rename` → linha | Nunca uma linha a apontar para um ficheiro que não existe |
| Enchimento | **Não** | Esconderia o tamanho a menos de 1 MiB e custaria 1 MB por documento de 30 KB |
| Limite | 250 MB por documento, constante de política | Onde a experiência deixa de ser honesta neste hardware |
| Deduplicação | **Não** | Revelaria igualdade de conteúdo e exigiria contagem de referências sob interrupção |
| Backup | `.pvbak` rápido **e** `.pvbak-full` na mesma versão | Um backup que só referencia ficheiros da mesma pen não protege da morte da pen |
| Restauro | Preparar → validar com password → promover → trocar a base de dados | Nada irreversível depois da troca |
| Restauro parcial | Só por ação explícita, e deixa marca no cofre | Sem recurso automático; a marca só sai quando a incoerência sair |
| Esquema | Recusa de esquema futuro publicada **antes** | Já feito, na versão preparatória |

## Nonce: aleatório, e porquê

O desenho previa nonce determinístico pelo índice do bloco. Ficou aleatório, e a escolha foi
feita com o problema à frente em vez de por omissão.

Determinístico obrigaria a expor um parâmetro de nonce no `AesGcmCryptoService`, cuja invariante
hoje é «o nonce é sorteado aqui dentro e não há maneira de o repetir». Trocar isso por uma API
onde quem chama *pode* repetir um nonce é enfraquecer a camada inteira por causa de um cliente.

E não é preciso. O que partiria o GCM é repetir um nonce **sob a mesma chave**, e aqui a chave
nunca se repete: cada escrita sorteia `contentId` novo e salt novo, e os dois entram na derivação.
Com ≤250 blocos por chave, a probabilidade de dois nonces coincidirem é da ordem de 2⁻⁸¹.

A garantia está onde tem de estar — em quem cunha os identificadores — e é verificada por testes
próprios: `EveryMintedContentIdentityIsNewAndDistinct`,
`EveryWriteMintsANewSaltEvenForTheSameContent`, `TheKeyOfOneVersionOpensNothingOfTheNext` e, no
armazenamento, `EveryWriteOfTheSameDocumentMintsANewContentIdAndANewSalt`. Se um dia o `contentId`
passar a vir de fora em vez de ser sorteado no armazenamento, esta decisão tem de ser reaberta ao
mesmo tempo.

## Ativar os documentos é um ato, não um efeito secundário

O esquema 2 não chega por abrir o cofre. Chega quando o utilizador pede documentos e confirma um
aviso que diz três coisas: **o formato do cofre vai ser atualizado**, **versões antigas do
PocketVault podem deixar de abrir este cofre**, e **é uma alteração única**. A Master Password é
pedida outra vez nesse momento, porque reembrulhar a VEK precisa da chave-mestra e essa não fica
guardada desde o desbloqueio à espera de vir a ser útil.

Quem nunca importar um documento nunca sobe de esquema, e o cofre continua a abrir em qualquer
versão que o abrisse ontem. O porquê e a mecânica estão no
[ADR-0020](decisions/ADR-0020-schema-version-is-not-the-envelope-binding.md).

## Versão de esquema dos envelopes de um documento

Descoberto ao construir o armazenamento. O contexto autenticado de um envelope leva uma versão de
esquema, e a escolha óbvia — a versão de esquema do cofre — seria uma bomba com temporizador: a
tabela `documents` sobe o esquema para 2, e o dia em que qualquer outra coisa o subir para 3
nenhum documento já escrito volta a abrir, com uma mensagem que não aponta para lado nenhum.

Os envelopes de um `.pvdoc` levam por isso `DocumentPolicy.ContentSchemaVersion`, que é do
**formato do documento** e só sobe se a estrutura de um `.pvdoc` mudar.

## Ordem de trabalho

1. ~~Recusar esquema futuro~~ — feito, versão preparatória, nove testes.
2. ~~Formato `.pvdoc`, chave por conteúdo, AAD~~ — feito, 33 testes de ataque antes de existir
   interface. O teste que percorre o cabeçalho byte a byte encontrou o byte reservado
   desprotegido; passou a ter de ser zero.
3. ~~Armazenamento: `.partial`, rename, varrimento, ordem das operações~~ — feito, 20 testes.
4. ~~Metadados, esquema 2, índice N:N em memória~~ — feito, 31 testes. A migração obrigou a
   separar a versão criptográfica da versão estrutural
   ([ADR-0020](decisions/ADR-0020-schema-version-is-not-the-envelope-binding.md)), e a ativação
   é explícita e com password em vez de automática no desbloqueio.
5. ~~`.pvbak` com manifesto, `.pvbak-full`, restauro por preparação, marca de restauro parcial~~ —
   feito, 36 testes de formato e 30 de restauro. A verificação profunda de todos os blocos passou
   a ser obrigatória no restauro completo.
6. ~~Importar, listar, exportar, apagar~~ — feito, 20 testes de integração e 18 de apresentação.
   Substituir conteúdo cunha `contentId` novo e só depois torna o antigo elegível para limpeza.
7. ~~Pré-visualização de imagens~~ — feito, 19 testes. Decifra para memória, nunca para ficheiro.
8. ~~Abrir fora~~ — feito, 47 testes. Cópia temporária na pen, nome original em pasta sorteada,
   varrimento antes de criar e ao desbloquear, e uma política explícita de tipos que o
   PocketVault não entrega ao shell. Desenho em [open-outside-design.md](open-outside-design.md).

Os backups trocaram de lugar com a interface a pedido: os testes de restauro parcial têm de estar
fechados antes de existir maneira de importar um documento pela aplicação.


Os números de desempenho vêm da caracterização real da pen em
[storage-characterisation.md](storage-characterisation.md): SEQ1M **26,57 MB/s** de escrita,
RND4K Q1T1 **0,21 MB/s** — cerca de **50 escritas de 4K por segundo**. Duas ordens de grandeza
entre uma coisa e a outra, e é isso que decide quase tudo o que se segue.

## 1. Porque é que os documentos não são BLOBs no SQLite

A regra já estava dada. Vale a pena ter o número que a justifica, porque é ele que também fixa o
tamanho do bloco mais à frente.

O cofre usa `journal_mode=DELETE` e `synchronous=FULL`, escolhidos para média removível. Inserir
um BLOB de 50 MB escreveria os 50 MB no *rollback journal*, depois os 50 MB na base de dados, e
faria `fsync` a ambos. O journal é escrito em páginas, o que cai no regime de escrita dispersa:

| Como | Contas | Tempo |
|---|---|---|
| BLOB de 50 MB no SQLite | ~100 MB, boa parte em páginas | **minutos** |
| Ficheiro de 50 MB em blocos de 1 MiB | 50 escritas sequenciais | **~2 s** |

Não é uma questão de elegância. É a diferença entre importar um PDF e desistir a meio.

## 2. Onde vivem as coisas

```
data/
  vault.db                      metadados cifrados (linha por documento)
  documents/
    a3/a3f1…c8.pvdoc            conteúdo cifrado, um ficheiro por documento
    7b/7b09…41.pvdoc
```

**Ficheiros fora do SQLite, metadados dentro.** Os metadados são pequenos, precisam de pesquisa e
de transações; o conteúdo é grande e não pode passar pelo journal.

**Repartido pelos dois primeiros hex do identificador.** Uma pasta com milhares de ficheiros é
lenta a enumerar em NTFS e desagradável no Explorador. Dois níveis chegam para qualquer volume
plausível aqui.

`data/` era ocultada com Hidden+System pelo Creator (removido, ADR-0037; hoje a pasta vive em `%LOCALAPPDATA%\PocketVault` e a ocultação, se for desejada, tem de ser feita pela própria aplicação), e `documents/` herda isso por estar lá
dentro — sem regra nova. Um cofre sem documentos **não tem a pasta**: ela nasce à primeira
importação, e um cofre existente que nunca importe nada fica byte a byte como está.

## 3. Formato `.pvdoc`

```
"PVDOC\0"            6 bytes   magia
formatVersion        1 byte    = 1
reserved             1 byte    = 0
headerLength         4 bytes   little-endian
headerEnvelope       n bytes   CryptoEnvelope, purpose VaultDocumentHeader
  ├ totalChunks, totalPlaintextBytes, chunkSize
  ├ sha256 do conteúdo em claro
  └ documentKeySalt (32 bytes)
repetido totalChunks vezes:
  chunkLength        4 bytes   little-endian
  chunkEnvelope      m bytes   CryptoEnvelope, purpose VaultDocumentChunk
```

O byte reservado **tem de ser zero**, e a leitura recusa o ficheiro se não for. Não foi assim que
nasceu: um teste que percorre o cabeçalho byte a byte mostrou que era o único sítio onde uma
alteração não tinha efeito nenhum — nada o autenticava e nada o verificava. Um byte que ninguém
verifica diverge em silêncio entre quem escreve e quem lê, e serve de canal a quem escreva o
ficheiro.

O envelope é o que já existe — `CryptoEnvelope` v2, AES-256-GCM, com `EnvelopeContext` a ligar
propósito, chave, versão de esquema, identificador do registo e **identificador do cofre**. Dois
propósitos novos: `VaultDocumentHeader` e `VaultDocumentChunk`. Distintos para que o cabeçalho de
um documento não possa ser apresentado como um bloco, nem o contrário — a mesma disciplina que já
separa uma nota de uma entrada.

### Blocos de 1 MiB

Escolhido pela medição, não por gosto. Um documento de 50 MB:

| Bloco | Operações | Regime | Tempo |
|---|---:|---|---:|
| 4 KiB | 12 800 | RND4K, ~50 IOPS | **> 4 min** |
| 64 KiB | 800 | intermédio | dezenas de s |
| **1 MiB** | **50** | **SEQ1M** | **~2 s** |
| 4 MiB | 13 | SEQ1M | ~2 s, mais RAM |

Acima de 1 MiB não se ganha tempo e perde-se granularidade de cancelamento e memória. Abaixo,
cai-se depressa no regime que a pen não sabe fazer.

## 4. Chave por documento

```
documentKey = HKDF-SHA256(
    ikm  = VEK,
    salt = documentKeySalt,                     32 bytes aleatórios, no cabeçalho
    info = "pocketvault/document/v1" ‖ vaultId ‖ documentId )
```

Duas razões, e a segunda é a que interessa:

**Orçamento de nonces.** Um único VEK a cifrar todos os blocos de todos os documentos com nonces
aleatórios de 96 bits aproxima-se do limite de aniversário mais depressa do que é confortável.
Uma chave por documento reinicia essa contagem.

**Nonce determinístico.** Com chave própria por documento, o nonce passa a ser o índice do bloco —
12 bytes com o índice nos 8 inferiores. Não há sorteio, logo não há repetição possível por azar.

Isto assenta num invariante que tem de ser respeitado em todo o lado:

> **Uma chave de conteúdo serve para uma única passagem de escrita.** Editar não reescreve o
> ficheiro: gera conteúdo novo, com identificador novo, salt novo e chave nova.

Sem isso, reescrever com a mesma chave e os mesmos índices seria reutilizar nonces — que em GCM
não é uma fraqueza, é uma perda total.

### Duas identidades, e não uma

A revisão do restauro (§9) mostrou que um só identificador não chega. Se o `documentId` ficasse
igual quando o conteúdo muda, dois ficheiros diferentes podiam existir com o mesmo nome ao longo
do tempo — e o restauro teria de decidir qual deles é o bom, com uma versão antiga a autenticar
tão bem como a nova.

| | O que identifica | Muda quando |
|---|---|---|
| `documentId` | o documento como o utilizador o vê: nome, ligações, histórico | nunca |
| `contentId` | **um** conjunto de bytes cifrados, um ficheiro `.pvdoc` | a cada edição |

O ficheiro chama-se `<contentId>.pvdoc`. A chave deriva do `contentId`; o AAD liga os dois. A
linha de metadados é indexada por `documentId` e aponta para o `contentId` atual.

Isto resolve três coisas de uma vez: **um `contentId` corresponde a um único conteúdo, para
sempre**, portanto substituir por uma versão antiga não engana ninguém (a antiga tem outro
`contentId` e não é referenciada); editar não perde as ligações, porque o `documentId` sobrevive;
e a promoção no restauro nunca precisa de sobrepor um ficheiro existente — ver §9.

## 5. Reordenação, truncatura e transplante

Cada bloco leva como dados autenticados adicionais:

```
vaultId ‖ documentId ‖ contentId ‖ chunkIndex ‖ totalChunks ‖ totalPlaintextBytes
```

| Ataque | O que falha |
|---|---|
| Trocar dois blocos | `chunkIndex` no AAD não bate |
| Cortar o fim do ficheiro | `totalChunks` no AAD e no cabeçalho; a leitura conta antes de dar por boa |
| Copiar um `.pvdoc` de outro cofre | `vaultId` no AAD, e a chave deriva do `vaultId` |
| Passar um documento por outro | `documentId` e `contentId` no AAD, e a chave deriva do `contentId` |
| Repor uma versão antiga do mesmo documento | tem outro `contentId`, e a base de dados não o referencia |
| Trocar o cabeçalho | o cabeçalho é ele próprio um envelope autenticado com `vaultId` e `documentId` |

Há ainda uma segunda testemunha independente: a linha em SQLite guarda `totalChunks` e o
**SHA-256 do conteúdo em claro**. Ler um documento verifica os dois registos um contra o outro.
Divergirem significa adulteração ou corrupção, e em qualquer dos casos o documento não é
devolvido.

O SHA-256 do conteúdo é calculado à medida que se escreve e conferido à medida que se lê, sem
segunda passagem.

## 6. Metadados cifrados

Tabela nova, com a mesma forma das que já existem:

```sql
CREATE TABLE documents (
  document_id BLOB PRIMARY KEY NOT NULL CHECK (length(document_id) = 16),
  revision    INTEGER NOT NULL CHECK (revision > 0),
  envelope    BLOB NOT NULL);
```

Dentro do envelope (propósito `VaultDocumentMetadata`): o `contentId` atual, nome do ficheiro,
extensão, tipo, tamanho em claro, SHA-256 do conteúdo, número de blocos, datas, e **a lista de
entradas associadas**.

A linha é indexada pelo `documentId`, que nunca muda. Editar troca o `contentId` a que aponta —
e por isso as ligações e o histórico sobrevivem a uma edição.

## 7. Associação N:N

**As ligações vivem dentro dos metadados cifrados do documento**, como uma lista de identificadores
de entrada. Não há tabela de ligação.

A alternativa — uma tabela `document_links(document_id, entry_id)` — seria consultável, e exporia
em claro o grafo de quem se liga a quem. Os identificadores já estão em claro nas tabelas (é
assim desde sempre), mas o **grafo** é informação nova: revelaria que três documentos pertencem à
mesma entrada sem que ninguém decifre nada.

Como já se decifram todas as entradas ao desbloquear para construir a projeção, decifrar também
os metadados dos documentos custa o mesmo e o índice N:N constrói-se em memória, nos dois
sentidos. O preço é que mudar uma ligação reescreve uma linha de metadados — pequena, e uma só.

**Documentos são independentes.** Um documento com zero ligações é normal, não é um órfão.
Apagar uma entrada não apaga documentos: retira-a das listas dos documentos que a referenciavam.

## 8. Interrupção e remoção da pen

A ordem das operações é a proteção, e é sempre a mesma: **nunca uma linha de metadados a apontar
para um ficheiro que não existe.**

**Importar**

1. escrever `…/<id>.pvdoc.partial`, bloco a bloco;
2. um `flush` no fim — **não** um por bloco (ver §11);
3. renomear para `.pvdoc`, que é a fronteira de atomicidade;
4. só então inserir a linha em SQLite.

Uma queda em qualquer ponto antes do 4 deixa, no pior caso, um ficheiro que ninguém referencia.

**Apagar:** a linha primeiro, o ficheiro depois. Mesmo raciocínio, mesmo lado seguro.

**Varrimento:** ver §8.1. Não é uma linha de rodapé — o `Sweep` existia, estava testado, e
**nenhum caminho da aplicação o chamava**. Ficou escrito aqui como se corresse durante meses.

## 8.1. Recuperar o espaço dos órfãos

Um `.pvdoc` sem linha que lhe aponte é inerte: sem a VEK são bytes sem sentido, e não há caminho
até ele pela aplicação. O que ele é, é **espaço ocupado para sempre** — e havia três formas de
o produzir: apagar, substituir, restaurar.

A estratégia tem duas camadas, e a segunda existe porque a primeira pode falhar.

**Imediata, onde a informação está fresca.**

| Quando | O quê |
|---|---|
| Apagar | a linha sai primeiro; o ficheiro a seguir, e só depois de confirmar que nenhuma outra linha o referencia |
| Substituir | conteúdo novo promovido → linha atualizada → **só então** o antigo fica elegível |
| Restaurar | depois da troca da base de dados, o que o cofre que aterrou não referencia é apagado |

**Uma falha de limpeza nunca desfaz uma operação já consistente.** Se o Windows recusar apagar
o ficheiro — alguém tem-no aberto —, o apagamento do documento continua feito e a substituição
continua feita. Lançar aí faria uma limpeza falhada parecer uma operação falhada, e o
utilizador repetiria o que já aconteceu.

**Rede de segurança, uma vez por sessão.** Depois do desbloqueio, em segundo plano: ler todas as
linhas, e apagar os `.pvdoc` que nenhuma delas referencia. Apanha o que as limpezas imediatas não
apanharam — quedas entre o rename e a linha, versões anteriores do PocketVault que não limpavam
nada, ficheiros que estavam abertos na altura.

### As três regras que o varrimento não quebra

**Uma lista incompleta não varre nada.** `SnapshotReferencesAsync` decifra **todas** as linhas e
lança se alguma falhar. Uma lista mais curta mandaria apagar ficheiros bons cuja linha
simplesmente não se conseguiu ler. Pela mesma razão, um cofre **sem o esquema dos documentos**
recusa o varrimento: sem tabela, «não há referências» e «não sei quais são» são indistinguíveis,
e uma delas apaga o acervo inteiro. Um `data/documents/` que sobreviva a um restauro para um
cofre antigo fica onde está — perder espaço é melhor do que adivinhar.

**Só `.pvdoc` órfãos.** Não toca em `.partial`, nem em `.restore-…`, nem em `.open/`, nem em
ficheiros cujo nome não seja um identificador. Os `.partial` são o caso interessante: são
nossos, mas são o **meio de uma escrita**, e este varrimento corre com o cofre aberto — pode
haver uma importação a decorrer neste instante. O `FileShare.None` da escrita faria o
apagamento falhar em vez de estragar alguma coisa, mas não é por a corrida ser inofensiva que se
corre. **O preço, dito por inteiro:** um `.partial` deixado por falta de energia ou pela pen a
sair fica no dispositivo, e nada o remove.

**Pastas de repartição vazias só são arrumadas pelo restauro.** Pela mesma corrida ao contrário:
a pasta de uma escrita está vazia entre o `CreateDirectory` e o ficheiro, e apagá-la nesse
instante faria a importação falhar com «pasta não encontrada». O restauro corre com o cofre
fechado e não tem esse problema. São no máximo 256 pastas, e a escrita seguinte reutiliza-as.

### O que isto custa — medido, não estimado

Mil documentos sintéticos, mediana de cinco repetições, NVMe local:

| n | lista de referências | `ListContent` | varrimento (nada a apagar) | varrimento (tudo órfão) |
|---|---|---|---|---|
| 0 | 0,5 ms | 0,01 ms | 0,03 ms | 0,01 ms |
| 10 | 0,9 ms | 0,6 ms | 0,3 ms | 2,5 ms |
| 100 | 4,7 ms | 5,3 ms | 2,2 ms | 15,1 ms |
| 1000 | 32,3 ms | 35,7 ms | **9,7 ms** | 133,4 ms |

O número que decide não é o absoluto — estes são de NVMe e a pen é outra coisa — é a **razão**:
o varrimento custa cerca de um terço do `ListContent`, e o `ListContent` já corre a cada visita
à página Documentos. Uma travessia por sessão é mais barata do que abrir a página uma vez. Não
há aqui nada que justifique inventar marcadores ou caches.

A coluna «tudo órfão» é a que escala mal, porque são N apagamentos e não uma travessia. Numa pen
a ~50 IOPS de escrita, mil apagamentos são dezenas de segundos — e é por isso que corre em
segundo plano, fora do caminho do desbloqueio, e que o caso de massa (restaurar para trás) é
tratado pelo restauro e não fica à espera da sessão seguinte.

**Nada disto fala.** O varrimento não escreve na barra de estado, nem quando corre bem nem
quando falha: corre fora da thread da interface, de propósito, e uma arrumação falhada não é
notícia que dê para agir. A sessão seguinte tenta outra vez.

## 8.2. Remoção da pen

`VaultAccess.ThrowIfRevoked()` é chamado **antes de cada bloco**. A
importação pára no bloco seguinte em vez de continuar a escrever para um dispositivo que já não
existe, e a chave do documento — derivada do VEK — é zerada com ele. Isto encaixa no
[EmergencyLock](decisions/ADR-0016-emergency-lock-on-volume-loss.md) sem o alterar.

## 9. Backups e restauro

**É aqui que o desenho custa alguma coisa, e não vale a pena disfarçar.** Hoje um `.pvbak` é um
retrato coerente do `vault.db` — um ficheiro, e está tudo lá dentro. Com os documentos fora, deixa
de estar.

Duas espécies de backup, e a rápida continua a ser a predefinida:

| | Conteúdo | Velocidade | Protege de |
|---|---|---|---|
| `.pvbak` | só a base de dados, mais o manifesto dos documentos | segundos | erro no cofre, restauro de estado |
| `.pvbak-full` | base de dados **e** documentos | minutos | perder também os ficheiros |

O `.pvbak` passa a registar, dentro do envelope de metadados de backup que já existe, a **lista de
documentos referenciados com os seus SHA-256**. Restaurar um `.pvbak` verifica que cada documento
referenciado está presente e autentica; os que faltarem são **listados ao utilizador**, não
ignorados em silêncio. É a diferença entre um restauro que diz «faltam três documentos» e um que
mostra um cofre com anexos que rebentam ao abrir.

Isto só funciona porque **os documentos são imutáveis**: editar cria um ficheiro novo. O
armazenamento é de acrescentar, nunca de alterar, e um documento referenciado por um backup antigo
continua a ser exatamente os mesmos bytes.

O `.pvbak-full` mostra tamanho e tempo estimados **antes** de começar, e é cancelável. A 26,57 MB/s,
500 MB de documentos são 19 s no melhor caso e bastante mais na prática.

O fluxo criptográfico completo, o formato e o algoritmo de restauro estão em
[full-backup-design.md](full-backup-design.md). O essencial:

### O requisito: recuperar sem a pen original

O critério é este e não outro — pegar num backup completo, numa instalação vazia, e ter de volta
passwords, notas **e** documentos, sem a pen de origem existir. Tudo o que se segue é o que isso
obriga.

**Formato separado, e não uma evolução do `.pvbak`.** Não é preferência: um `.pvbak` de hoje é um
ficheiro SQLite em bruto, e o restauro abre-o como tal. Qualquer forma de contentor é um formato
novo, portanto vão existir dois de qualquer maneira. Entre ter dois formatos declarados e um
formato que finge ser o mesmo e afinal tem duas leituras, o primeiro é mais honesto e mais fácil
de manter certo.

**Contentor sequencial próprio, não zip.** Comprimir dados já cifrados não ganha nada, e o zip
guarda o índice no fim — um ficheiro cortado a meio deixa de ser legível de todo. O contentor é o
mesmo padrão que já se usa no `.pvdoc`: magia, manifesto, e membros prefixados pelo comprimento,
escritos e lidos em fluxo. Nunca há um documento inteiro em memória, em nenhum dos sentidos.

```
"PVBAKFULL\0"    manifesto (comprimento + JSON)  →  membros: [comprimento][bytes]
                 vaultId, data, versão de formato
                 lista: nome do membro, tamanho, sha256
```

**O manifesto é estrutural e não é cifrado**, e isso é deliberado. Restaurar para uma instalação
vazia acontece **antes** de existir chave nenhuma: é preciso saber onde cada membro vai sem
desbloquear nada. O que ele revela — quantos documentos e que tamanhos — é exatamente o que a §16
já dá por exposto.

Não ser cifrado não o torna adulterável com proveito. Cada membro traz a sua própria autenticação:
a base de dados só abre com a password certa e os seus envelopes estão ligados ao `vaultId`; cada
`.pvdoc` autentica com AAD que liga `vaultId` e `documentId`, e a chave deriva do VEK. Trocar
peças dá um cofre que não abre ou documentos que não autenticam — nunca um restauro adulterado que
passe por bom. Os SHA-256 no manifesto servem para apanhar **corrupção** antes de se escrever seja
o que for, que é onde valem a pena.

### O restauro prepara antes de promover

A primeira versão deste desenho extraía os documentos diretamente para `data/documents/`,
argumentando que ficheiros não referenciados são inofensivos. São — mas isso escreve bytes por
validar dentro do acervo vivo. A ordem passou a ser **ler → preparar → validar tudo → promover os
documentos → trocar a base de dados no fim**, com a preparação no mesmo volume para promover ser
um `rename` e não uma segunda cópia.

Exigir a preparação obrigou a separar `documentId` de `contentId` (§4): sem isso havia um caso de
colisão — mesmo id, conteúdo diferente — cuja única saída era pôr ficheiros de lado a meio da
promoção, que é exatamente o estado meio-restaurado que se queria evitar.

### Onde o backup completo pode ser escrito — e a invariante que isto quebra

Um backup completo escrito na própria pen **não protege de nada** do que este requisito existe
para cobrir. Se a pen morre, morrem os dois.

Mas `SqliteBackupService` **impõe hoje** que o diretório de backups fique abaixo de
`AppContext.BaseDirectory`, e lança se não ficar. É uma invariante deliberada da regra portátil, e
o backup completo tem de a quebrar. Não em geral — de forma limitada e declarada:

- **só para o backup completo.** O `.pvbak` rápido mantém a regra e continua a viver na pen;
- **só para um destino escolhido no momento**, num diálogo de ficheiros. Nunca um caminho
  guardado, nunca automático, nunca uma predefinição;
- e a justificação de fundo: o que sai é **inteiramente cifrado**. Não há aqui o problema da
  exportação de documentos (§14), onde o que se escreve fora é texto em claro.

**O que isto significa, e a interface tem de o dizer:** o `.pvbak-full` contém o VEK embrulhado, o
salt e os parâmetros de KDF. Quem o tiver pode atacar a password principal offline, ao seu ritmo —
exatamente como quem tivesse a pen. *Guarda-o como guardarias a pen.* Não é um ficheiro que se
deixe numa pasta partilhada por ser «só um backup».

**Antes de começar:** verificar o espaço livre no destino contra o tamanho estimado, e recusar em
vez de encher o disco e falhar no fim.

## 10. Limites de tamanho

| | Valor | Porquê |
|---|---:|---|
| Aviso por documento | 25 MB | acima disto a importação deixa de ser instantânea |
| Limite por documento | 250 MB | ~10 s de escrita pura no melhor caso; na prática vários múltiplos |
| Aviso de espaço | documentos > 25% do livre | uma pen cheia é um cofre que não grava |

Não são limites técnicos do formato — são o ponto onde a experiência deixa de ser honesta neste
hardware. O formato aguenta mais; a pen é que não.

## 11. Escrita: um `flush`, não cinquenta

O detalhe com maior impacto prático, e o mais fácil de errar.

`FlushFileBuffers` a cada bloco parece prudente e é caríssimo: cada um é uma ida ao dispositivo,
e num documento de 50 MB são 50 idas. Nesta pen isso pode custar mais do que a escrita toda.

E não compra nada. A atomicidade não vem do `flush` por bloco — vem do **rename**, que é a única
operação que decide se o documento existe. Um `flush` antes do rename garante que o que é
renomeado está no dispositivo. Um `.partial` a meio nunca é lido por ninguém, portanto o seu
estado intermédio é irrelevante.

## 12. Deduplicação — não

Armazenamento endereçado por conteúdo daria dedup de graça e traz três problemas:

- **revela igualdade**: dois documentos com o mesmo conteúdo passam a ser visivelmente o mesmo
  ficheiro, o que liga entradas que de outra forma não estariam ligadas;
- **contagem de referências** para poder apagar, que é estado partilhado a manter correto sob
  interrupção — exatamente o que §8 evita;
- **ganho perto de zero** num cofre pessoal com alguns PDFs.

Importar o mesmo ficheiro duas vezes dá dois documentos. É a resposta certa aqui.

## 13. Compatibilidade

- **Migração aditiva**: sobe a versão de esquema e cria a tabela `documents`. Nada existente é
  tocado, como nas notas.
- **Cofre sem documentos**: sem pasta `data/documents/`, sem linhas, sem diferença.
### Aplicação antiga a abrir um cofre novo — verificado, e a minha primeira leitura estava errada

Escrevi aqui, antes de olhar bem, que **não havia verificação nenhuma** da versão de esquema. É
falso, e a correção importa porque muda o tamanho do problema.

A verificação existe, em `VaultHeaderContextCodec.ValidateHeaderFields`, e corre ao **ler** o
cabeçalho — antes de `VaultService.OpenAsync` chegar a ver seja o que for. Tinha a forma
`header.SchemaVersion != 1`, portanto **um cofre de esquema 2 já era recusado** por qualquer
versão distribuída. Olhei para `VaultService`, vi a constante que nunca era comparada, e concluí
depressa de mais.

O que faltava não era a recusa. Era a **distinção**: recusar por «esquema mais recente» saía pela
mesma porta que um cofre corrompido, e chegava ao utilizador como *«não foi possível desbloquear o
cofre»* — a mensagem errada para quem tem a password certa, um cofre são, e só precisa de
atualizar a aplicação.

**Feito na versão preparatória:** `VaultSchemaTooNewException` própria, lançada quando o esquema é
*superior* ao suportado, com uma mensagem que diz para atualizar o PocketVault e nomeia as duas
versões. Um esquema mais antigo continua a ser recusado como formato não suportado — mandar quem
tem um cofre antigo «atualizar» não o levava a lado nenhum.

O suportado passa a viver num sítio só, `VaultHeaderContextCodec.SupportedSchemaVersion`, ao lado
da validação que o usa.

**A ordem continua a valer**, e por uma razão que não mudou: quando o suportado subir para 2, as
versões que já estão em pens têm de recusar. Recusam — mas só as que tiverem a mensagem certa é
que dizem porquê. Daí a versão preparatória sair sozinha.

## 14. Exportar e abrir fora

A maior superfície de risco de tudo isto, porque acaba em texto em claro fora do cofre.

**Exportar** para um local escolhido escreve o conteúdo em claro. É a decisão do utilizador e a
interface di-lo antes, sem rodeios.

**Abrir numa aplicação externa** obriga a um ficheiro temporário em claro:

- em `%LOCALAPPDATA%\Temp` da máquina, **nunca na pen** — na pen ficaria a viajar com o cofre;
- apagado ao bloquear, ao sair, e no arranque seguinte;
- e **não se garante** que desapareça: se a aplicação externa o mantiver aberto, ou a máquina for
  abaixo, o ficheiro fica. Isto diz-se ao utilizador na altura, e não numa página de ajuda.

A recomendação é a pré-visualização interna sempre que sirva, e o abrir fora como saída de
emergência com o aviso à frente.

## 15. Pré-visualização interna

Imagens decifradas **em memória**, apresentadas a partir de um `MemoryStream`, sem nunca tocar no
disco. Só formatos conhecidos (PNG, JPEG, GIF, BMP, WebP) e com limite de tamanho.

PDF exigiria um motor de renderização e uma dependência nova — fica de fora, explicitamente.

Uma nota vinda da [análise de memória](memory-analysis-20260909.md): os bytes decifrados de uma
imagem grande são um `byte[]` que vai para a Large Object Heap e cujo espaço fica comprometido no
processo mesmo depois de libertado — o mesmo fenómeno medido no buffer do Argon2id. Uma
pré-visualização de 20 MB deixa marca no consumo até o GC devolver o espaço.

## 16. O que fica inevitavelmente exposto

Sem disfarces:

| Exposto | Onde | Podia esconder-se? |
|---|---|---|
| **Quantos documentos existem** | contagem de ficheiros e de linhas | não, sem enchimento permanente |
| **Tamanho de cada documento**, a menos de um bloco | tamanho do `.pvdoc` | sim, com enchimento — ver abaixo |
| **Quando cada um foi adicionado** | data do ficheiro | **sim, e deve ser** |
| **Que linha corresponde a que ficheiro** | o id está no nome | não, e não revela mais nada |

Nada dos nomes, tipos, conteúdos ou associações aparece fora dos envelopes.

**Datas:** normalizar a data de modificação dos `.pvdoc` para um valor fixo. É barato e tira uma
linha do tempo a quem apanhe a pen.

**Tamanhos — decidido: sem enchimento.** Encher o último bloco até 1 MiB esconderia o tamanho a
menos de um mega, e faria um documento de 30 KB ocupar 1 MB. Numa pen lenta e finita é caro para o
que dá. A consequência aceite fica escrita aqui e no [modelo de ameaças](threat-model.md): **o
tamanho de cada documento é observável a menos de um bloco**, por quem tenha a pen ou um backup
completo. Somado ao número de documentos, isso permite inferências — um acervo com um ficheiro de
40 MB e vinte de 200 KB tem uma forma reconhecível.

## 17. Desempenho na pen, ponto a ponto

| Operação | Comportamento | Estimativa |
|---|---|---|
| **Importar** | sequencial em blocos de 1 MiB, um `flush`, um rename | 50 MB ≈ 2 s de escrita pura |
| **Escrita por blocos** | 1 MiB por operação, longe do regime 4K | ~26 MB/s; a 4 KiB seriam ~0,2 MB/s |
| **Metadados** | uma transação pequena, `synchronous=FULL` | ~40 ms, duas idas ao disco |
| **Backup rápido** | só a base de dados | segundos, como hoje |
| **Backup completo** | cópia sequencial dos documentos | 500 MB ≈ 19 s no melhor caso |
| **Restauro** | base de dados + verificação dos referenciados | leitura a ~120 MB/s, tolerável |
| **Cancelar** | entre blocos; apaga o `.partial` | imediato — sem `flush` por bloco, nada se perde |
| **Remover a pen** | pára no bloco seguinte, chave zerada, `.partial` varrido | sem linha escrita, sem referência pendurada |

A leitura é confortável (120 MB/s) e a escrita sequencial aceitável (26 MB/s). O que não se pode
fazer é aproximar-se do regime de 4K — e todas as escolhas acima existem para o evitar.

## 18. Nada por decidir

Todas as decisões estão fechadas e estão na tabela do início. As que levaram mais discussão, e o
que as fechou:

**Enchimento para esconder tamanhos** — não. A fuga aproximada de tamanho é aceite e está no
[modelo de ameaças](threat-model.md), com o que ela permite: um acervo com um ficheiro de 40 MB e
vinte de 200 KB tem forma reconhecível.

**Recusa de esquema futuro** — feito, na versão preparatória, antes de existir esquema 2. A minha
primeira leitura de que «não havia verificação nenhuma» estava errada: havia, e o que faltava era
distinguir «mais recente» de «corrompido» e dizê-lo. Ver §13.

**Backup completo** — na primeira versão que guarde documentos, e não depois. Obrigou a quebrar,
de forma limitada e declarada, a invariante que prende os backups à pasta da aplicação: um backup
escrito na própria pen não protege da morte da pen.

**Restauro por preparação** — a primeira proposta extraía direto para o acervo vivo. Preparar
primeiro é estritamente mais seguro, e exigi-lo obrigou a separar `documentId` de `contentId`, o
que por sua vez fechou a substituição por versão antiga. Foi a revisão que melhorou o formato.

**Restauro parcial** — permitido, nunca automático, e deixa marca dentro do cofre que só sai
quando a incoerência sair. Ver [full-backup-design.md](full-backup-design.md) §6.
