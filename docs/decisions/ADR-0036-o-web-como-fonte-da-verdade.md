> **Emenda de produto, 2026-10-10:** [ADR-0046](../decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# ADR-0036 — O Web passa a ser a fonte da verdade do cofre

**Estado:** aceite, **em execução por fases**; classificação do Desktop como legado **substituída pelo ADR-0037** · **Data:** 2026-09-27
**Relacionadas:** ADR-0025, ADR-0028, ADR-0029, ADR-0030, ADR-0031, ADR-0034, ADR-0035, ADR-0037
> **Revisto em 2026-09-30 pelo [ADR-0038](ADR-0038-desktop-como-produto-e-web-mantido.md):** o Desktop deixa de ser
> «legado» (decisão 1 e contexto) e passa a ser o produto; o Web fica mantido. As restantes decisões continuam em vigor.

**Estado:** aceite, **em execução por fases** (F1 a F5 feitas; ver «Estado da execução») · **Data:** 2026-09-27
**Estado:** **substituído pelo [ADR-0037](ADR-0037-servidor-autoritativo-e-clientes-sincronizados.md) em 2026-10-01** · **Data original:** 2026-09-27
**Estado:** aceite, **em execução por fases** (F1 a F7 feitas; F8 e gates operacionais pendentes;
ver «Estado da execução») · **Data:** 2026-09-27 · **Estado revisto:** 2026-10-06
**Relacionadas:** ADR-0025, ADR-0028, ADR-0029, ADR-0030, ADR-0031, ADR-0034, ADR-0035
**Altera:** a decisão do ADR-0025 de que o Desktop é a fonte da verdade e o servidor nunca escreve o cofre. As decisões de
zero-knowledge do ADR-0025 (o servidor nunca vê a password, a chave nem texto em claro) **mantêm-se por inteiro**.
**Não altera:** PVLT, os AAD, o KDF e o propósito de nenhum envelope que já exista. Não há criptografia nova.

**Nota de supersessão (ADR-0037, 2026-10-07):** mantém-se a decisão de que o Server é a fonte da
verdade, de que guarda envelopes cifrados e de que o backup gate é obrigatório. Apenas a classificação
do Desktop como produto legado, constante da decisão 1 e do seu contexto, foi substituída: Windows é
cliente oficial de primeira classe. O texto abaixo fica preservado como registo da decisão histórica.
> idempotência e as comportas de produção. Já não vigora a decisão de tratar o Desktop como legado, de chamar ao Web
> fonte da verdade ou de tornar o G4 um elemento conceptual. O ADR-0037 mantém as fundações técnicas e redefine a
> autoridade no PocketVault Server, com Web e Desktop como clientes oficiais.

## Contexto

O Desktop WPF era a «v1». O dono decidiu que vai ser descontinuado: pode continuar a usar-se, mas a ideia é usar só o G4,
com o Web a fazer tudo o que o Desktop fazia (criar, editar e apagar entradas, notas, pastas, favoritos, etiquetas e
documentos). No momento da decisão, o Web de produção era só de leitura: lia uma réplica estática (`replica\vault.json`, importada uma vez de um
`.pvbak`), as rotas de escrita cifrada existem mas só estão mapeadas em Development e Testing, e a interface não tem
nenhum formulário.

Se o Web escreve e o Desktop deixa de ser o sítio onde as coisas vivem, o G4 passa a ser a **única cópia** do cofre. Isto
não é uma mudança de interface: muda onde estão os dados, o que se perde se o disco falhar e o que os backups têm de cobrir.

## Decisão

   chaves de idempotência), com os blocos dos documentos em disco. O Desktop passa a *legado*: continua a abrir um `.pvbak`
   e serve de leitor de emergência, mas o que se edita nele já não chega ao Web nem vice-versa (não há sincronização, ADR-0031
   fica por implementar e sem prazo). Tem de haver um aviso no Desktop para ninguém editar lá a pensar que ficou guardado.
   **A classificação Desktop como legado e o aviso associado estão supersedidos pelo ADR-0037;** a fonte Server e o restante
   modelo desta decisão continuam válidos.
2. **Zero-knowledge inalterado.** O browser deriva a chave (Argon2id), abre o cofre e cifra e decifra localmente. O servidor
   valida só a forma (tamanhos, identificadores, revisão) e guarda bytes opacos. Nada de texto em claro, índices em claro,
   arbitragem por relógio do cliente ou chave no servidor.
3. **O cabeçalho do cofre vai para a base** (`vault_headers`): formato, esquema, parâmetros do KDF, salt, identificador da
   chave e chave embrulhada, copiados byte a byte do que o Desktop escreveu. Uma linha por cofre, escrita uma vez pela
   importação e nunca substituída. Mudar a password principal reembrulha a chave e fica **fora deste ADR**.
4. **As leituras passam a vir do armazém**, num snapshot vivo lido numa só transação (fase F3). O ficheiro da réplica fica
   só para a importação e como recurso atrás de uma flag durante a rodagem.
5. **Documentos** são o terceiro tipo de registo (`VaultDocument = 3`): os metadados cifrados no mesmo armazém, com o mesmo
   envelope; o **conteúdo em disco, fora da pasta do site** (`Vault:DocumentsPath`), um ficheiro por bloco cifrado
   (`{vaultId}\{contentId}\{índice}.pvchunk`). O servidor não aceita uma pasta dentro do site: arranca e recusa. Os bytes de
   cada bloco são os do `.pvdoc` do Desktop (envelope PVLT com AAD de cofre, documento, conteúdo, índice, total de blocos e
   tamanho total; chave do conteúdo por HKDF do VEK), para se poder montar um `.pvdoc` e lê-lo com o `PvDocFormat` do
   Desktop, que fica no repositório como **oráculo de formato**. O servidor só verifica que existem exatamente os blocos
   declarados e que cada um tem um tamanho possível (até 1 MiB + 94 bytes).
6. **Escritas repetíveis.** Cabeçalho `Idempotency-Key` (um GUID por operação, escolhido pelo cliente) nas escritas e nos
   blocos, com validade de 24 horas. A mesma chave com o mesmo pedido devolve a resposta da primeira vez; com outro pedido
   é um erro. Sem isto, uma resposta perdida numa rede móvel dava duplicados ou um falso conflito contra si próprio. O
   ADR-0029 tinha adiado isto à espera do sync, que já não vem.
7. **Limites por tipo:** entrada 1 MiB + 128, nota 512 KiB + 128 (o que o ADR-0029 já dizia e o servidor não fazia cumprir),
   metadados de documento 64 KiB + 128, no máximo 250 blocos por documento. Continuam a valer o tamanho de corpo por rota e
   os limitadores de taxa.
8. **A escrita em produção fica atrás de uma comporta**, `Vault:WritesEnabled` (desligada por omissão; só um `true`
   explícito liga). O site pode levar todo o código sem escrever nada. **Só se liga depois de a fase F4 estar cumprida:**
   backup completo (base, documentos e cópia **fora do G4**, cifrada) provado a restaurar num sítio limpo. A decisão 8 do
   ADR-0035 (destino só local por agora) deixa de valer nesse momento.
9. **Uma dependência nova**, a aprovar antes da fase F7 e registar em `docs/dependencies.md`: um SHA-256 em fluxo, auditado e
   sem código nativo, porque o WebCrypto só faz o resumo do buffer inteiro e o formato `.pvdoc` guarda o SHA-256 do conteúdo
   no cabeçalho. Não se escreve SHA-256 à mão.

## Consequências

- **O G4 é o único armazém operacional autoritativo;** os backups operacionais são cópias de recuperação, não stores
  concorrentes. A formulação histórica «única cópia» não descrevia esses backups e não deve ser interpretada literalmente.
  Qualquer defeito no caminho de escrita pode perder dados. Por isso: comporta desligada por
  omissão, backup completo e provado antes de ligar, idempotência, CAS por revisão, e apagar é um tombstone (o conteúdo dos
  documentos só sai do disco passado um período de retenção).
- **O que a confiança não cobre continua como no ADR-0030**: um servidor malicioso pode omitir, repetir ou reverter registos,
  porque a revisão e a versão do armazém não estão dentro do que é autenticado. Aceite e declarado; a mudança precisaria de
  outro ADR e de uma mudança de formato.
- **Migração de armazenamento.** As migrações são aditivas e idempotentes, e o site anterior ignora as tabelas novas, por
  isso voltar atrás (pelo IIS) não perde nada. Mesmo assim, antes de publicar esta versão no G4 faz-se um backup completo
  (`web-backup-g4.ps1 -Reason pre-update`), como manda o AGENTS.md para qualquer mudança de armazenamento.
- Ficam por fazer, e fora deste ADR: mudar a password principal, chave de recuperação, definições e o blob de metadados
  privados, sincronização com o Desktop, partilha e vários utilizadores.

## Alternativas rejeitadas

- **Web como cópia de trabalho com exportação de volta para o Desktop:** cumpria o ADR-0025 sem sync, mas o dono não quer o
  Desktop como destino, e ficariam duas cópias divergentes sem regra para as juntar.
  forma desproporcionada e a cópia dos blocos precisa de um manifesto próprio de qualquer modo.
- **Documentos dentro da pasta do site:** uma publicação (o G4 Explorer apaga o que o zip não traz) levava-os. Já aconteceu
  com `secrets\` e `replica\`.
- **Chave de idempotência derivada do conteúdo:** a mesma edição feita duas vezes de propósito seria confundida com uma repetição.

## Estado da execução (2026-09-27)

- **F1 feita:** este ADR; migrações `vault_headers`, `document_contents`, `write_idempotency` e o tipo de registo 3 (com a
  regra da base a recusar tipos desconhecidos); portas `IVaultHeaderStore`, `IIdempotencyStore` e `IVaultDocumentContentStore`
  limites por tipo no servidor; `Vault:WritesEnabled` e `Vault:DocumentsPath`. Nada disto está ligado a uma rota nova: o
  comportamento visível do site é o mesmo.
- **Adiado para a F7**:** a limpeza dos envios de documentos que não acabaram; a importação dos documentos de um `.pvbak-full`.
- **F4 feita:** `scripts/web-backup-g4.ps1` ganhou `-DocumentsPath`, que copia os blocos cifrados só dos documentos
  `state=2` (committed) em `document_contents` — um envio a meio ou abortado nunca entra, e um `.tmp` perdido ao lado de
  O `web-restore-drill.ps1` não precisou de mudar: o seu loop de manifesto já confere qualquer ficheiro listado,
  documentos incluídos. **A cópia fora do G4 passa a obrigatória** (a decisão 8 do ADR-0035 muda, como este ADR já
  anunciava): `scripts/web-backup-offsite.ps1` (novo) confere os hashes do backup local antes de mexer em nada, empacota
  com `tar` e cifra com [age](https://github.com/FiloSottile/age) para a chave pública do dono — a chave privada nunca
  está no G4, só a pública, que não decifra nada. O destino é uma pasta qualquer fora da dos backups locais (outro
  disco, rede, nuvem sincronizada); o script só copia para lá. Escrita atómica, idempotente, com a mesma retenção do
  duas mutações confirmadas a apanhar regressões. **Falta ainda, antes de ligar `Vault:WritesEnabled` em produção**: o
  dono correr os dois scripts no G4 a sério e provar um restauro completo (base, documentos e a cópia fora do G4) num
  sítio limpo — o que os scripts entregam, mas que só o dono pode exercer com os dados e a máquina reais. A exportação
  periódica para `.pvbak-full` (para o Desktop continuar como leitor de emergência) fica para um incremento a seguir:
  não é exigida pela decisão 8, e merece o seu próprio ciclo de testes contra o oráculo C#.
- **F5 em curso — alicerces do servidor:** `Idempotency-Key` (decisão 6) passa a obrigatório em `POST`/`PUT`/`DELETE` de
  `/api/vaults/{vaultId}/records/{entries|notes}`: falta ou não é um GUID → 400; a mesma chave com o mesmo pedido devolve
  a resposta da primeira vez (`IdempotencyGate`, novo, em `Web/Auth`) em vez de repetir a escrita; a mesma chave com um
  pedido **diferente** → 409; um pedido ainda em curso com a mesma chave → 409 também (nenhum dos dois se resolve
  tentando de novo de imediato). "O que importa" no pedido, para decidir se é uma repetição, é o método, a rota e os
  campos já validados do corpo — não os bytes crus, que variam com detalhes de serialização sem significado. Nova
  política de limitação de taxa `writes` (60/minuto, uma só janela para o site, como a `auth`) nas três rotas de
  escrita; o código de rejeição do limitador passou de 503 (o omisso da biblioteca, que diz a coisa errada) para 429 em
  ambas as políticas. Testado com 5 casos novos (repetição inofensiva, pedido diferente rejeitado, chave em falta,
  chave malformada, limite de taxa atingido), duas mutações confirmadas a apanhar regressões (a comporta a tornar-se
  opcional, e o caminho de repetição desligado). `no-store` e antiforgery já cobriam estas rotas antes desta fase.
  Falta ainda desta fase: dividir `vault-page.js`, os formulários de entrada e nota, a confirmação de apagar, a
  guarda de alterações por gravar, a resolução de conflitos 409 e o gerador de passwords.
- **F5 em curso — gerador de passwords:** `password-generator.js` (novo, `Client/security`) espelha byte a byte o
  `PocketVault.Core.Cryptography.PasswordGenerator` do Desktop — mesmos alfabetos, mesmos limites (4 a 256, 20 por
  omissão), mesmo conjunto de caracteres ambíguos (`Il1O0o`), a mesma garantia de pelo menos um carácter de cada
  classe pedida seguida de baralhar Fisher-Yates. Cada resultado vem de `crypto.getRandomValues` com amostragem por
  rejeição — a mesma técnica que o `RandomNumberGenerator.GetInt32` do .NET usa por dentro — nunca `Math.random`
  nem um `% alfabeto` sem rejeitar primeiro os valores que introduziriam viés. Testado com 11 casos (uma classe por
  cada carácter pedido mesmo no comprimento mínimo, exclusão de ambíguos ligada e desligada, os limites de
  comprimento a sério, e a rejeição de amostragem provada a acontecer, com uma mutação confirmada a apanhá-la se
  alguém a tirar). Ainda não está ligado a nenhum formulário — isso é o resto desta fase.
- **F5 feita — criar entradas e notas.** A "+" da barra superior abre um formulário na gaveta (não um pop-up: o
  mesmo padrão do resto do cofre), muda de "Nova entrada" para "Nova nota" consoante o separador ativo. Guardar
  cifra com `session.encryptEntry`/`encryptNote` (a `vault-entry-encryption.js`/`vault-note-encryption.js` já
  existentes) e manda só o envelope selado por `entriesClient.create`/`notesClient.create`
  (`vault-records-transport.js`, também já existente — este incremento ligou-o, não o escreveu), com um
  identificador de 16 bytes escolhido no momento; nunca um campo em claro chega perto do transporte. A entrada ou
  nota nova aparece de imediato na grelha, ordenada e selecionada, sem um segundo pedido para a ir buscar. O
  gerador de passwords da F5 anterior ganhou um botão no formulário. Uma "guarda de alterações por gravar"
  (`confirmLeaveDrawer`) cobre cancelar, trocar de separador e selecionar outra entrada ou nota enquanto o
  formulário tem algo escrito — só pergunta quando há alguma coisa a perder, nunca num formulário em branco, e um
  bloqueio forçado (inatividade, sessão perdida) continua a descartar sem perguntar, como sempre foi. Um servidor
  que recuse a escrita deixa o rascunho intacto no formulário, para nada se perder. `vault-records-transport.js`
  ganhou a `Idempotency-Key` que o servidor já exigia desde o incremento anterior — sem isto **nenhuma escrita do
  browser teria funcionado**, e foi corrigido antes de mais nada nesta fase. Testado com 24 casos novos
  (`vault-page-test.mjs`: abrir o formulário em branco com o foco certo, guardar com o envelope exatamente igual
  ao que a sessão selou, categoria em branco vira `null`, nome/título obrigatório, falha do servidor preserva o
  rascunho, sessão perdida bloqueia como em qualquer outro sítio, o gerador enche e revela o campo, cancelar sem
  ter escrito nada nunca pergunta, cancelar tendo escrito pergunta e respeita a resposta, e o mesmo para trocar de
  separador ou selecionar uma entrada; `vault-records-transport-test.mjs`: 6 casos da `Idempotency-Key`), com duas
  mutações confirmadas a apanhar regressões (a guarda desligada, e o envelope trocado pelo texto em claro). As
  afirmações do topo de `vault-page-test.mjs` que diziam "sem escrita" foram reescritas para as garantias novas —
  ainda sem verbo HTTP nem rota nomeados diretamente no ficheiro, e ainda nada que não seja o envelope selado
  chega ao transporte.
- **F5 feita — editar e apagar entradas e notas.** Os botões de lápis e caixote no cabeçalho do painel de leitura
  reaproveitam os MESMOS dois formulários da criação, agora pré-preenchidos. A diferença que importa: a réplica só
  de leitura (ADR-0026) nunca teve revisão nenhuma — só o cabeçalho e os envelopes — por isso editar ou apagar
  **procura sempre a revisão atual no armazém de escrita primeiro** (`findCurrentRecord`, um `list()` e um filtro
  pelo identificador; não há rota de leitura de um só registo no transporte, e não fazia falta abrir uma só para
  isto), nunca confia numa revisão inventada nem numa vinda da réplica. Uma entrada ou nota que exista só na
  interface diz isso, em vez de inventar uma revisão ou falhar calada. Apagar pergunta primeiro
  (`confirmDiscard`, o mesmo mecanismo da guarda de alterações por gravar) e nunca chega a tocar na rede se a
  resposta for não. Uma nota editada mantém o `createdUtc` original — só o `updatedUtc` muda — porque reescrever
  a data de criação seria mentir sobre a história da nota. **Resolver um conflito 409 com uma escolha na
  interface ("ficar com a minha" / "usar a do servidor") não está aqui**: por agora, uma escrita recusada porque o
  registo mudou entretanto (`VaultRecordConflictError`, distinguido de qualquer outra falha) mostra uma mensagem
  a dizer para fechar e reabrir — nunca sobrepõe às escondidas, nunca adivinha qual versão o dono quer, só ainda
  não oferece as duas lado a lado. Testado com 8 casos novos (editar pré-preenche e usa a revisão encontrada;
  uma entrada só na réplica recusa-se com uma mensagem; apagar pergunta, remove do servidor e da grelha, e nunca
  toca na rede se a resposta for não; um 409 ao editar mantém o formulário aberto com o que foi escrito e não
  muda a grelha; o mesmo par para uma nota, com o `createdUtc` a sobreviver ao editar), com duas mutações
  confirmadas a apanhar regressões (a recusa de editar uma entrada não importada desligada; a distinção do 409
  desligada). As afirmações do fim de `vault-page-test.mjs` voltaram a mudar, desta vez para confirmar que editar
  e apagar existem e continuam a nunca mandar o texto em claro.
- **F5 feita — resolver um conflito 409 com uma escolha na interface.** Editar uma entrada ou nota que mudou
  entretanto já não termina só numa mensagem a dizer para reabrir: o formulário mostra um aviso com duas opções,
  "Manter as minhas alterações" e "Usar a versão do servidor", e **a escolha é sempre do dono, nunca automática**.
  "Manter as minhas" procura a revisão atual (a mesma consulta ao armazém que já existia) e repete a escrita
  exatamente selada, sem pedir à sessão para cifrar outra vez; "Usar a do servidor" descarta o que estava
  escrito e mostra o que decifrar o envelope atual do servidor dá — nunca o que foi digitado localmente. Se a
  repetição voltar a dar 409 (alguém continua a editar ao mesmo tempo), o aviso fica, para se tentar de novo, em
  vez de desistir ou escolher por conta própria. Uma escrita nova (`create`) continua sem esta interface: um
  identificador de 128 bits a colidir é astronomicamente improvável, e a mensagem simples chega. Testado com 3
  casos novos (o aviso aparece em vez de uma mensagem simples; "manter as minhas" repete com a revisão
  encontrada de novo, nunca a antiga com que a edição começou; "usar a do servidor" mostra exatamente o que a
  sessão decifrou, nunca o texto local), com três mutações confirmadas a apanhar regressões (o aviso deixar de
  aparecer, a repetição a usar a revisão antiga, e a troca a manter o texto local em vez do do servidor). **Com
  isto a F5 está completa** nas garantias que prometia — falta só, como arrumação sem mudar comportamento,
  dividir `vault-page.js` (já com mais de 1300 linhas) em módulos mais pequenos.
- **F6 feita — mudar o nome e apagar uma pasta.** O favorito já era uma escrita desde a F5 (a estrela no painel de
  detalhes usa o mesmo caminho W2C do editor); o que faltava desta fase era mexer numa pasta inteira. Uma pasta
  continua a não ser um registo — é só a categoria que várias entradas partilham (`foldersOf`) — por isso não há
  nada para renomear ou apagar no servidor, só a categoria dentro de cada entrada que a tem. Os dois botões
  (lápis e caixote) só aparecem com uma pasta aberta. Mudar o nome pergunta o novo (`promptText`, injetável como
  `confirmDiscard`); apagar pergunta a confirmar primeiro, com o mesmo `confirmDiscard`, e **nunca apaga
  entradas** — só lhes tira a pasta. As entradas afetadas são lidas uma vez no início (a partir do que já estava
  decifrado); cada uma é depois reescrita à vez, nunca em lote e nunca dentro de uma transação, porque o servidor
  não sabe o que é uma pasta: a revisão é sempre procurada de novo (`findCurrentRecord`), o envelope atual é
  decifrado outra vez (nunca a cópia já em memória, para o caso de algo ter mudado entretanto) e só se a
  categoria decifrada ainda for a antiga é que a entrada é reescrita com a nova — caso contrário fica como está,
  sem escrita nenhuma. Uma entrada que falhe (conflito ou outro erro) não trava as outras; o aviso no topo diz
  quantas ficaram feitas e quantas não, e repetir a mesma operação depois só mexe nas que sobraram, porque as já
  convergidas deixam de corresponder e são ignoradas — é assim que fica "retomável" sem guardar estado nenhum
  algures. Testado com 6 casos novos (mudar o nome pede o texto e reescreve as entradas todas, sem olhar a
  maiúsculas; cancelar o texto ou repetir o mesmo nome não escreve nada; apagar pergunta, tira a categoria e
  nunca apaga a entrada; recusar a pergunta não mexe em nada; um conflito numa entrada não trava a reescrita das
  outras e fica para se tentar de novo; uma entrada que mudou de pasta noutro sítio entretanto fica como está,
  em vez de ser sobreposta), com duas mutações confirmadas a apanhar regressões (o erro de uma entrada a travar
  as outras; a verificação da categoria fresca desligada, que deixaria sobrepor uma mudança concorrente).
- **F7 em curso — a dependência do SHA-256 em fluxo, aprovada e provada.** O dono escolheu
  `@noble/hashes` (a candidata que a decisão 8 já apontava) entre as três hipóteses. `streaming-sha256.js`
  (novo, `Client/security`) só lhe dá a forma que o resto do código espera (`create()`/`update()`/`digest()`);
  não há SHA-256 nenhum escrito à mão aqui — vem inteiro do pacote, auditado e sem dependências. Registado
  em `docs/dependencies.md` como o AGENTS.md exige: proveniência, licença MIT, zero dependências transitivas
  (confirmado com `npm view`), sem ativos nativos, e o que uma cópia comprometida do pacote alcançaria
  (corromper ou mentir sobre um hash — nunca ver uma password mestra ou o VEK, que nunca lhe chegam perto).
  Provado contra o C# como oráculo, dos dois lados: um vetor sintético fixo de 2,5 MiB (a mesma fórmula do
  `PvDocFormatTests.Content`), fatiado no tamanho real do bloco (`DocumentPolicy.ChunkSize`, 1 MiB, o mesmo
  que o `IncrementalHash` do `PvDocFormat.WriteAsync` já usa), tem de chegar ao mesmo hash calculado em
  `streaming-sha256-test.mjs` e em `StreamingSha256OracleTests` (`PocketVault.UnitTests`) — nenhum dos dois
  lados chama o outro, o que os liga é o mesmo dígito hexadecimal fixo colado nos dois ficheiros. Ambos
  também reproduzem dois vetores publicados do NIST (a mensagem vazia; um milhão de "a"), independentes do
  vetor próprio deste repositório. Testado ainda: o dígito não depende do tamanho em que os blocos chegam
  (fatiado a 777 bytes dá o mesmo resultado que a 1 MiB); perder um bloco muda o resultado (prova de que o
  teste está mesmo a percorrer os bytes todos, não só a forma do ciclo). Uma mutação confirmada a apanhar
  uma regressão (um `update()` que engolia o bloco em vez de o processar). Isto é só o alicerce — ainda não
  há rota nenhuma nova, armazenamento de blocos no cliente, nem interface de envio; é o próximo incremento.
- **F7 em curso — as rotas do conteúdo, no servidor.** Documentos passam a ser o terceiro tipo do grupo
  `/api/vaults/{vaultId}/records/{recordType}` (o regex da rota e `ToRecordType` deixaram de fechar em
  `entries|notes`; o comentário que dizia isso foi corrigido). É só metadados — nome, tipo, hashes, até 256
  entradas ligadas — nunca os bytes; esses são um grupo à parte, `/api/vaults/{vaultId}/documents/{contentId}`,
  que este incremento acrescenta:
  - `POST` começa um envio (`totalChunks`, `totalContentBytes`); `PUT .../chunks/{índice}` escreve um bloco;
    `POST .../commit` confirma que todos os blocos declarados estão lá (`VerifyCompleteAsync`, já existente desde
    a F1) e guarda o cabeçalho cifrado; `GET .../chunks/{índice}` lê um bloco de volta, só depois de confirmado;
    `DELETE` desiste de um envio ainda a meio.
    (`Web.Application`/`Web.Infrastructure`) guarda o estado (a caminho / confirmado / desistido) de
    `document_contents`, só schema desde a F1. `BeginAsync`, `CommitAsync` e `AbortAsync` seguem o mesmo padrão
    do `IVaultHeaderStore`: repetir com os mesmos dados é inofensivo, repetir com dados diferentes é 409.
    `ListStaleUploadsAsync` já existe para a limpeza das 24 horas que esta fase ainda não liga a um temporizador
    — só a consulta, não o varrimento automático.
  - `Idempotency-Key` obrigatório em começar, confirmar e desistir, como as outras escritas (decisão 6); **não**
    em escrever um bloco — o próprio conteúdo já responde por si (os mesmos bytes repetidos não fazem nada,
    bytes diferentes no mesmo índice são 409), por isso pedir uma chave também aí só duplicava uma garantia que
    já existia, sem nada a mais para proteger.
  - Um bloco só se lê depois de confirmado (nunca a meio de um envio, que pode mudar) e só se escreve antes de
    confirmar ou desistir (nunca depois): as duas guardas são a diferença entre um envio ainda vivo e um já
    fechado, e cada uma tem o seu teste e a sua mutação confirmada a apanhar a falta dela.
  - Descoberta ao escrever os testes: `DocumentContentRow.TotalPlaintextBytes` fazia
    `WebLayerBoundaryTests`-like `Web_References_Core_But_Not_Desktop_Infrastructure_Or_Unlocked_Session_Types`
    falhar — essa fronteira recusa qualquer propriedade pública no `Web.Application` com "Plaintext" no nome, e
    nunca deveria ser enfraquecida para um caso que não é plaintext nenhum, só uma contagem de bytes; o campo
    ficou `TotalContentBytes`.
    confirmar sem começar, desistir, desistir de um confirmado, envios antigos), 13 pela rota HTTP real (o
    caminho feliz de dois blocos, começar duas vezes, sem `Idempotency-Key`, escrever antes de começar, escrever
    num já confirmado ou desistido, dois blocos iguais e diferentes no mesmo índice, confirmar incompleto,
    confirmar sem começar, ler antes de confirmar, ler um índice fora do total, desistir e repetir, desistir de
    um confirmado, um estranho ao cofre), mais 1 confirmando que "documents" funciona no grupo de registos como
    "entries" e "notes" já funcionavam. Quatro mutações confirmadas a apanhar regressões (a guarda de "só a
    caminho" ao escrever um bloco; a guarda de "só confirmado" ao ler um; a chave de idempotência a tornar-se
    opcional ao começar; a consulta de envios antigos a deixar de filtrar pelo estado).
- **F7 em curso — a cifra do documento no browser.** `document-encryption.js` (novo, `Client/security`)
  espelha o `PvDocFormat.cs` do Desktop byte a byte: o cabeçalho (identificadores, tamanhos, o SHA-256
  do conteúdo em claro, o salt da chave do conteúdo) é cifrado com a própria chave do cofre — o salt
  que gera a chave do conteúdo vive dentro dele, por isso tem de se poder ler antes de essa chave
  existir; cada bloco é cifrado com uma chave derivada só para este conteúdo (HKDF-SHA256 sobre a
  chave do cofre, salt aleatório, info a prender o cofre, o documento e o conteúdo), nunca a mesma
  chave do cabeçalho. A chave do cofre para derivar tem de já vir importada como uma `CryptoKey` não
  extraível para HKDF (nunca a AES-GCM que entradas e notas usam — o WebCrypto não deixa uma chave
  servir as duas coisas), e a chave derivada sai da derivação já como a sua própria `CryptoKey`
  AES-GCM não extraível: os bytes da chave do conteúdo nunca existem em JavaScript nenhum. O envelope
  na rede é o mesmo formato PVLT de sempre, mas o que a AES-GCM autentica não é só o cabeçalho de 66
  bytes: o cabeçalho do documento autentica também o cofre, o documento e o conteúdo (48 bytes); cada
  bloco autentica isso mais o seu índice, o total de blocos e o tamanho total em claro (64 bytes) —
  nunca guardados no envelope, sempre reconstruídos por quem lê a partir do que já sabe, tal como o
  Desktop já fazia. Testado com um vetor sintético gerado uma vez a partir do próprio `PvDocFormat`
  (`DeriveContentKey`, `HeaderAssociatedData`, `ChunkAssociatedData`, `AesGcmCryptoService`, com um
  nonce fixo em vez do aleatório de sempre) e congelado nos dois lados — o mesmo padrão que já liga os
  vetores de entradas e notas: o browser decifra os bytes do Desktop, reproduz-os byte a byte com a
  mesma cifra, e um novo `WebDocumentCryptoInteroperabilityTests` (`PocketVault.IntegrationTests`)
  decifra exatamente os mesmos bytes pelo caminho real do Desktop. Nenhum dos dois lados chama o
  outro; o que os liga é o mesmo vetor fixo. Testado ainda: um índice, contagem de blocos, tamanho
  total ou identificador errados são recusados (a autenticação, não uma comparação à parte, é quem
  recusa); um bloco não passa por cabeçalho nem o cabeçalho por bloco; um salt diferente deriva uma
  chave que não abre o conteúdo. Duas mutações confirmadas a apanhar regressões (o índice do bloco a
  deixar de entrar nos dados autenticados; os dados extra do cabeçalho a desaparecer da autenticação).
  Isto é só a cifra — ainda não há envio, descarga, nem interface nenhuma para documentos.
- **F7 em curso — envio e descarga ligados a sério.** `GET /api/vaults/{vaultId}/documents/{contentId}`
  (nova) devolve o estado, os totais e o cabeçalho cifrado de um conteúdo — o que faltava para uma
  descarga saber quantos blocos pedir e conseguir decifrar o cabeçalho antes de pedir o primeiro. A
  sessão do browser ganhou a segunda chave não extraível que a derivação HKDF exige (nunca a mesma
  que cifra entradas e notas — o WebCrypto não deixa uma chave servir as duas coisas), importada no
  mesmo instante do desbloqueio a partir dos mesmos bytes em claro, antes de os zerar; e quatro
  operações novas — cifrar/decifrar o cabeçalho, cifrar/decifrar um bloco — seguem exatamente a mesma
  disciplina de geração e bloqueio que já protegia entradas e notas, com a chave de um conteúdo
  derivada uma vez e reaproveitada para todos os seus blocos (nunca outra vez depois de um bloqueio:
  a lista dessas chaves é trocada por uma vazia nesse instante, não marcada campo a campo).
  `document-content-transport.js` (novo) fala as cinco rotas por HTTP — só um bloco não leva
  `Idempotency-Key`, porque o seu próprio conteúdo já responde pela mesma garantia que essa chave dá
  às outras. `document-upload.js` e `document-download.js` (novos) fazem o resto: começar, cifrar e
  enviar um bloco de cada vez com um SHA-256 em fluxo a acompanhar; ler o cabeçalho, pedir e decifrar
  cada bloco, e só aceitar o resultado se o hash declarado bater certo com o que foi lido — nunca antes.
  Cancelar (um `AbortSignal`) para a meio e, do lado do envio, pede ao servidor para desistir do
  conteúdo. Testado com cerca de 40 casos novos entre os ficheiros envolvidos (a transição pelo transporte, os
  limites de cada campo, um ficheiro de um bloco e de dois, o progresso relatado, o cancelamento a
  meio de um envio e de uma descarga, um cabeçalho cujos totais não batem com os do armazém, um hash
  que não bate), 7 mutações confirmadas a apanhar regressões (o cancelamento a deixar de avisar o
  servidor, o código de 413 a deixar de ser tratado como conflito, o corte exato de um bloco, a
  limpeza da cache de chaves do conteúdo ao bloquear, a chave de idempotência a aparecer onde não
  devia num bloco, a verificação final do hash, a concordância entre o cabeçalho e o armazém). Fica por fazer: onde é que `documentId`/`contentId` vêm quando o
  dono abre a página — o formato dos metadados do documento (o payload da entrada "documents") — e a
  interface em si; sem isso, estes módulos existem e estão provados, mas nada os chama ainda.
- **F7 em curso — o payload da entrada "documents".** `vault-document-payload.js`, `vault-document-context.js`
  e `vault-document-encryption.js` (novos) dão à linha de metadados de um documento — nome, descrição, tipo,
  hashes, até 256 entradas ligadas — o mesmo tratamento que uma entrada ou uma nota já tinham: propósito de
  envelope próprio (`VaultDocumentMetadata`, 12, distinto do cabeçalho e dos blocos do próprio conteúdo — nunca
  se lê uma linha de metadados como fosse um bloco, nem o contrário), o mesmo enchimento por escadas geométricas
  que esconde a ordem de grandeza e nada mais fino, e a mesma serialização byte a byte do `System.Text.Json` por
  omissão do `VaultDocumentPayloadCodec` do Desktop (não o `JSON.stringify` do browser, que escapa de outra
  forma). A sessão do browser ganhou `encryptDocumentMetadata`/`decryptDocumentMetadata`, com a mesma disciplina
  de geração e bloqueio de sempre — decifrar reaproveita o mesmo caminho genérico de AES-GCM que já servia
  entradas e notas, porque a autenticação de uma linha de metadados é só o cabeçalho de 66 bytes, sem dados
  extra (ao contrário do cabeçalho e dos blocos de um documento, que autenticam mais do que isso). Provado com
  um vetor sintético fixo, gerado uma vez a partir do próprio `VaultDocumentPayloadCodec` e do `CryptoEnvelopeCodec`
  reais (com uma classe temporária, `InternalsVisibleTo` incluído, apagada logo a seguir a capturar os bytes) e
  congelado nos dois lados: `WebDocumentMetadataCryptoInteroperabilityTests` (novo, C#) decifra-o pelo caminho
  real do Desktop, e `vault-document-encryption-test.mjs` reproduz-o byte a byte no browser e decifra-o de
  volta — nenhum dos dois chama o outro. Uma mutação confirmada (a verificação do `DocumentId` autenticado a
  desaparecer da identidade exigida ao decifrar). **Falta ainda desta fase**: nada liga ainda estes três
  módulos a `vault-page.js` — não há botão de enviar, lista de documentos, nem descarga na interface. Isso, e a
  limpeza automática dos envios de 24 horas, ficam para a seguir.
- **F7 feita — a interface: enviar, listar, descarregar, apagar.** Documentos ganham o seu próprio separador na
  barra lateral, ao lado de entradas e notas. Ao contrário de uma entrada ou uma nota, a metadada de um documento
  nunca esteve na réplica estática (essa forma é anterior a documentos existirem, ADR-0026): `loadRecords()` passa
  a ler `documentsClient.list()` a sério ao desbloquear, e decifra cada linha com `decryptDocumentMetadata` — o
  único dos três tipos que carrega da rota de escrita em vez do retrato já em mãos. O "+" da barra, que já mudava
  de sentido entre "Nova entrada" e "Nova nota", ganhou um terceiro: em "Documentos" abre um seletor de ficheiro
  escondido em vez de um formulário — um documento não tem campos para preencher antes de existir conteúdo para
  cifrar. Escolher um ficheiro liga `uploadDocument` (cifra e envia bloco a bloco, já provado sozinho) a um novo
  registo de metadados: os campos vêm todos do que o próprio envio devolve (`contentId`, `totalChunks`,
  `totalContentBytes`, o SHA-256 do conteúdo em claro) e do ficheiro escolhido (nome saneado sem barras nem dois
  pontos, tipo com um valor seguro por omissão); nenhum é escrito à mão. Selecionar um documento já decifrado não
  faz nenhuma decifra nova — o detalhe só mostra o que `loadRecords()` já tinha, ao contrário de uma nota, que
  decifra outra vez ao ser aberta. Descarregar chama `downloadDocument` (também já provado sozinho: lê o
  cabeçalho, confirma o hash, só entrega o `Blob` se bater tudo) e entrega o resultado a uma hiperligação
  `download` verdadeira — nunca ao servidor de novo. Apagar segue exatamente o padrão de uma entrada ou nota:
  confirmação, revisão procurada de novo no armazém de escrita, e só depois o pedido — os blocos em disco não são
  tocados por este incremento, porque essa é uma decisão do servidor (a retenção de 30 dias já prevista no ADR),
  não da interface. Um envio ou descarga falhados dizem-no num aviso e nunca bloqueiam o cofre; a sessão só
  bloqueia por perder a conta, exatamente como já acontecia para entradas e notas. Testado com 11 casos novos em
  `vault-page-test.mjs` (listar, selecionar sem decifrar de novo, descrição ausente escondida, abrir o seletor de
  ficheiro, enviar com sucesso e com falha, nome de ficheiro hostil saneado, descarregar com sucesso e com falha,
  apagar com e sem confirmação) e mais um em `ui-parts-test.mjs` para o ícone de documento; 3 mutações
  confirmadas a apanhar regressões (a saneação do nome do ficheiro, a confirmação antes de apagar, e — descoberta
  ao testar — que `documentsClient.list()` corre a sério em todo desbloqueio, o que obrigou as asserções de
  chamadas de rede a distinguir a leitura inicial das escritas). **Falta ainda**: editar o nome ou a descrição
  de um documento depois de enviado (só apagar existe); barra de progresso durante um envio grande; retomar um
  envio interrompido; a limpeza automática dos envios de 24 horas (a consulta já existe, falta o temporizador).
  Não foi possível verificar visualmente no browser desta vez — precisa de uma base de dados de desenvolvimento
  e segredos locais que este incremento não configurou; a cobertura é toda automatizada (~90 testes JS a simular
  o DOM completo, incluindo cada interação nova).
  **Correção pós-lançamento (mesmo dia)**: a verificação real do dono no G4 apanhou o que os testes automatizados
  não podiam — `vault-records-transport.js` tinha uma lista fechada de tipos de registo que nunca incluiu
  `"documents"` (o servidor já aceitava a rota; só o cliente ficou por atualizar), rejeitando o nome logo na
  construção do coordenador da página e partindo o cofre inteiro, entradas e notas incluídas, antes de sequer
  tentar um desbloqueio — um teste existente chegava a afirmar essa rejeição como correta. Corrigido a par de um
  segundo problema: `loadRecords()` isola agora a listagem de documentos no seu próprio try/catch, porque numa
  cópia de produção com `Vault:WritesEnabled` desligado essa rota nem está mapeada (`Program.cs`), e isso nunca
  devia impedir entradas e notas de abrir. Prova de que a interface por si só, mesmo bem testada, não substitui
  uma verificação real no ambiente onde vai correr.
- **Próximas:** editar metadados de um documento; a limpeza automática dos envios de 24 horas; verificação visual
  no G4 ou em Development pelo dono; dividir `vault-page.js` em módulos (arrumação, sem mudar comportamento); F8
  a produção.

## Listagem Web limitada — execução 2026-10-15


A rota `GET /api/vaults/{vaultId}/records/{recordType}` aceita `after` (GUID canónico opcional) e `limit` (1–100, por omissão 100), devolvendo `{records,nextAfter}`. O store usa keyset crescente por `record_id` e consulta até `limit + 1` linhas para detetar continuação. Cliente Web e leitor da réplica percorrem as páginas sequencialmente. Cada query PostgreSQL e resposta HTTP contém no máximo 100 registos; a lista completa acumulada no consumidor continua a ocupar memória proporcional ao total. As páginas não são uma vista transacional: escritas concorrentes podem fazer a lista refletir momentos diferentes. Não há limite agregado em bytes; 100 envelopes de entrada máximos contêm 139 827 200 bytes de caracteres Base64 e a página JSON completa é estimada em cerca de 139,84 MB (133,36 MiB), não 140 MiB. É uma estimativa do corpo, não uma medição de memória. O risco Minor mantém-se antes da exposição pública. O contrato não altera decisões anteriores nem `/sync-snapshots`.

**Correção de cursor — 2026-10-15:** `after` também é validado por identidade de cofre e tipo: cursor inexistente ou alheio recebe 400; um cursor tombstoned do mesmo conjunto continua válido. Testes de regressão: 2/2 novos e `EncryptedVaultRecordHttpTests` 18/18 com PostgreSQL descartável. A revisão final encontrou este caso após a suite integral; não foi repetida a suite completa depois da correção.
