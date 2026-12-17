# ADR-0038 — Sublinhado e imagens de documentos cifrados nas notas

**Estado:** Proposed · **Data:** 2026-10-09

**Relacionadas:** ADR-0017, ADR-0020, ADR-0026, ADR-0029, ADR-0030, ADR-0034,
ADR-0035, ADR-0036 e ADR-0037.

**Âmbito:** proposta para a aplicação Windows/Desktop instalada, com compatibilidade de
conteúdo entre clientes. «Portáteis» no nome do ficheiro refere-se à legibilidade e preservação
das notas; não significa Portable Mode, distribuição em pen nem uma decisão sobre caminhos
persistentes. O Server continua a ser a fonte da verdade; o Desktop actual ainda não está
integrado com a API.

Esta ADR aguarda aprovação explícita do conteúdo. Não altera o formato vigente e não autoriza
implementar sublinhado, resolver referências de imagens, modificar parsers ou migrar cofres.
As melhorias do editor WPF e dos anexos nas entradas podem avançar de forma independente.

## Contexto e evidência actual

O ADR-0017 guarda o conteúdo das notas como Markdown dentro de um payload cifrado
`VaultNote`. O parser reconhece um subconjunto pequeno; o que não reconhece permanece texto.
Imagens não fazem parte dessa decisão. O editor de blocos conserva a fonte dos blocos não
editados, que não deve ser substituída pelo resultado de uma renderização.

O `MarkdownDocument` actual interpreta `**` como negrito, `*` e `_` como itálico e acentos
graves como código. Reutilizar `__` para sublinhado alteraria o significado de notas existentes.
O Web apresenta `full.content` através de `textContent` e edita o conteúdo como texto; isso
permite um fallback legível se a forma do payload continuar compatível com o leitor, mas não
constitui prova de compatibilidade de uma extensão futura. O leitor actual do BrowserCore,
`src/PocketVault.BrowserCore/src/records/vault-note-payload.js`, exige exactamente sete
propriedades JSON: `id`, `title`, `content`, `category`, `createdUtc`, `updatedUtc` e `pad`.
Uma propriedade adicional provoca a recusa do payload antes de apresentar o conteúdo; o Web
actual não ignora campos novos.
Uma réplica Web v2 transporta notas, não os documentos referenciados (ADR-0026).

`DocumentMetadata` já contém `DocumentId`, `ContentId`, tipo, tamanho e hash autenticados,
bem como `LinkedEntryIds` dentro do envelope cifrado. Essa associação é a entradas, não a
notas. O conteúdo é lido através do serviço de documentos, com autenticação do cabeçalho e
dos blocos e concordância com os metadados. `Missing`, `Truncated` e falha de autenticação
não representam um documento vazio.

O Desktop já pré-visualiza documentos em memória. Actualmente admite documentos de até
25 MiB para pré-visualização, 40 milhões de píxeis declarados e descodificação reduzida a
2048 píxeis no maior lado. Várias imagens numa nota exigem também um limite agregado; os
limites de uma pré-visualização isolada não são um orçamento de uma nota inteira.

## Alternativas para sublinhado

| Alternativa | Benefício | Custo ou incompatibilidade |
|---|---|---|
| Continuar com os estilos actuais | Não alarga a gramática | Não satisfaz sublinhado |
| `++texto++` | Delimitador pequeno, legível e literal no parser Desktop actual | Extensão própria; colisões com texto antigo, escapes e activação têm de ser definidos |
| `[texto]{.underline}` | Intenção mais explícita | Sintaxe mais longa; não suportada pelos clientes actuais |
| `__texto__` | Marcador familiar | Colide com a interpretação actual de `_`; rejeitar |
| `<u>texto</u>` | Expressa o estilo | Introduz HTML no conteúdo; rejeitar como mecanismo de renderização |
| Formatação fora do Markdown | Representação estruturada do estilo | Exige payload novo, migração e coordenação com editores antigos |

**Recomendação proposta:** estudar `++texto++` como extensão restrita, sem a apresentar como
Markdown universal. Um cliente que consiga ler o payload mas não suporte a gramática mostra
o marcador e o texto; não precisa
de sublinhar para conservar a informação. Não se acrescenta um interpretador HTML.

A gramática candidata usa pares não vazios na mesma linha, sem aninhamento e sem atravessar
código em linha ou blocos de código. Um par incompleto permanece literal. Escapes e a forma
de escrever literalmente um par completo precisam de vectores comuns antes da aprovação da
gramática. Uma conversão nunca deve inferir que todos os `++` de uma nota antiga eram estilo.

## Alternativas para imagens

| Alternativa | Benefício | Custo ou incompatibilidade |
|---|---|---|
| Referência no Markdown, por exemplo `![descrição](pvdoc:<documentId>)` | Ordem e texto alternativo ficam cifrados com a nota; a fonte continua legível | Nova gramática e resolução local; `pvdoc:` é apenas candidato, não protocolo aprovado |
| Metadados cifrados da nota com posições e referências | Referências estruturadas e separadas da gramática | Posições deixam de corresponder quando um cliente antigo edita texto; escritores podem perder campos desconhecidos |
| `LinkedNoteIds` nos metadados do documento | Facilita listar documentos associados a uma nota | Não representa ordem, múltiplas ocorrências nem texto alternativo; cria escritas em dois registos |
| Bytes/base64 dentro da nota | Um único registo | Amplifica tamanho e cópias de plaintext; contraria os limites e a separação do ADR-0017 |
| URL, caminho ou HTML de imagem | Facilita colar conteúdo | Rede arbitrária, caminhos e superfície de execução; rejeitar |

**Recomendação proposta:** uma referência no Markdown ao `DocumentId`, scoped ao cofre
aberto, com o texto alternativo na própria ocorrência. Não reutilizar `LinkedEntryIds` nem
guardar uma tabela de ligações em claro. A nota é a autoridade sobre as suas referências;
um índice inverso, se necessário, é temporário e construído só com notas decifradas.

No exemplo candidato, `<documentId>` representa um UUID não nulo em formato canónico
`xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx`, minúsculo e sem parênteses angulares no texto real.
O destino não aceita espaços, escapes percentuais, query, fragmento, hostname, caminhos nem
outro identificador. O parser reconhece uma referência tipada; nunca entrega a cadeia a um
resolver genérico de URI, ao navegador ou ao sistema operativo. O prefixo e a gramática
finais continuam sujeitos à decisão de activação e compatibilidade abaixo.

Texto que pareça uma referência `pvdoc:` dentro de código em linha ou de blocos de código
delimitados permanece literal, mesmo numa nota com a gramática activada. Nunca desencadeia
resolução, leitura de metadados ou conteúdo, nem qualquer outro I/O.

### Resolução e ciclo de vida propostos

1. Resolver apenas durante uma sessão desbloqueada, para o cofre e nota ainda seleccionados.
   Obter os metadados actuais pelo `DocumentId` e autenticar a identidade do envelope.
2. Usar o `ContentId` dos metadados autenticados para ler o documento através das fronteiras
   existentes. Conferir cabeçalho, blocos, tamanho e hash; só publicar a imagem depois de a
   leitura completa ser validada. A disponibilidade por tamanho é apenas uma indicação.
3. Interpretar a referência como «o conteúdo actual deste documento». Uma substituição futura
   do conteúdo muda o que a nota mostra. Fixar uma versão histórica exigiria outro desenho,
   incluindo retenção e backup; a revisão CAS não é uma prova de frescura (ADR-0030).
4. Importar e confirmar o documento antes de guardar a referência na nota. Se o segundo passo
   falhar ou houver conflito, conservar o documento na lista e o rascunho em memória. Não
   apagar automaticamente um documento que já possa ter sido usado por outra entrada ou nota.
5. Editar ou remover uma ocorrência altera apenas a nota, com a revisão optimista existente.
   Apagar uma nota não apaga documentos. Apagar um documento continua uma acção explícita,
   com confirmação de que as referências deixam de abrir; não reescreve notas em cascata.
6. No Server, respeitar tombstones e retenção existentes. Não reutilizar IDs apagados nem
   ressuscitar metadados por encontrar blocos retidos. Uma contagem de referências só pode ser
   apresentada como completa se todas as notas relevantes tiverem sido lidas com sucesso;
   não decifrar todo o acervo silenciosamente para produzir essa contagem.

Referências repetidas são válidas: duas ocorrências podem ter textos alternativos diferentes.
Uma única leitura por documento e versão de conteúdo durante a apresentação evita trabalho
duplicado, mas cada ocorrência conta para o limite da nota. Essa reutilização é só em memória
e pertence à geração da sessão; não é cache persistente nem cache offline.

### Erros e apresentação

| Situação | Resultado proposto |
|---|---|
| Sintaxe inválida, UUID nulo ou destino não permitido | Preservar a fonte literal; não efectuar I/O |
| Cliente que lê o payload mas não suporta a gramática | Apresentar fonte/descrição legível, sem resolver nem remover o marcador |
| Metadados ausentes ou documento apagado | Placeholder «Documento indisponível» e descrição; manter a referência |
| Metadados existem, conteúdo falta | «Conteúdo em falta»; orientar para restauro, sem simular imagem vazia |
| Conteúdo truncado, divergente ou não autenticado | «Não foi possível ler a imagem»; nenhum píxel parcial |
| Tipo não suportado ou limite excedido | Descrição e estado textual; a nota continua editável |
| Sessão bloqueada, nota/cofre trocados ou operação cancelada | Cancelar e rejeitar resultados tardios; retirar imagens e referências da vista |

Não afirmar «apagado» quando o cliente só sabe que a referência não resolve: omissão do Server
e backups parciais podem produzir o mesmo resultado. Falhar uma imagem não deve impedir o texto
da nota de abrir, nem autorizar regravar uma nota sem os marcadores originais.

URLs `http:`, `https:`, `file:`, `data:`, `blob:` fornecidos pelo conteúdo, caminhos relativos,
absolutos, UNC e HTML permanecem texto. Nunca originam navegação, downloads, pré-visualização
ou abertura externa. Um futuro Web Client pode obter ciphertext pela API já autorizada do
cofre; isso é diferente de usar um URL vindo da nota. Uma eventual URL de objecto criada pelo
cliente para bytes já autenticados tem vida curta e é revogada ao abandonar a vista/bloquear.
Essa implementação Web e a respectiva análise de CSP precisam de plano próprio.

## Limites, acessibilidade e limpeza propostos

Para a primeira implementação, propõem-se estes tectos, sujeitos a medição sintética antes
de serem aceites:

- Manter os limites de nota e envelope existentes. `Note.MaximumContentLength` mede unidades
  UTF-16; não converter silenciosamente esse limite em bytes UTF-8 por causa de esta ADR.
- Até 32 ocorrências de imagem por nota; as adicionais conservam a fonte e mostram um estado
  de limite, sem carregar conteúdo. Até duas leituras/descodificações em simultâneo.
- Só PNG e JPEG estáticos na primeira fase, validados pelo conteúdo e pelo decoder, não apenas
  pelo nome ou MIME. SVG, HTML, animações e formatos com referências externas ficam sem preview.
- Até 10 MiB de conteúdo por imagem, 16 milhões de píxeis declarados e 2048 píxeis no maior lado
  descodificado. Validar dimensões antes de descodificar. Um cliente sem decoder que respeite
  esses limites apresenta o fallback; não descodifica primeiro para medir depois.
- Até 64 MiB de memória de trabalho atribuída a imagens na vista, incluindo buffers e estimativa
  conservadora da descodificação. Carregar apenas ocorrências visíveis e libertar as restantes;
  não multiplicar o limite por 32. Medição deve incluir alocações nativas do decoder.
- Texto alternativo obrigatório na criação, até 512 unidades UTF-16, sem markup activo. Alt vazio
  vindo de edição manual produz «Imagem sem descrição»; não elimina a ocorrência. Escapar texto
  e delimitadores ao escrever a fonte. Os escapes finais fazem parte da gramática por aprovar.

O leitor de ecrã recebe a descrição e o estado da imagem. Acções explícitas de substituir,
remover referência ou abrir a página do documento têm nomes acessíveis, foco visível e operação
por teclado. Sublinhado é um estilo visual, não uma hiperligação nem o único sinal de informação.
O fallback deve conservar a descrição e permitir corrigir a fonte.

Preview não cria ficheiros temporários, miniaturas em disco, dados em AppData ou logs de
conteúdo/identificadores de ligação. Limpar buffers controlados em `finally`, cancelar leituras
e retirar fontes de imagem ao bloquear, fechar a nota, trocar cofre ou falhar a autenticação.
Bitmaps, strings geridas e memória do SO não oferecem uma garantia universal de zeroização;
não declarar essa garantia. Exportar ou abrir num programa externo continua uma acção explícita
com o fluxo e os avisos já existentes, nunca efeito de desenhar a nota.

## Backups e restauro

| Fluxo existente | Semântica exigida para referências |
|---|---|
| Backup rápido Desktop `.pvbak` | Guarda a base cifrada: notas e metadados presentes no snapshot. Não inclui os bytes `.pvdoc`; mostrar que imagens podem ficar indisponíveis num restauro noutra instalação |
| Backup completo Desktop `.pvbak-full` | Leva a base e os conteúdos referenciados pelos metadados do snapshot; não depende de conseguir interpretar o Markdown |
| Restauro rápido | Preservar IDs e texto; conteúdo local só serve se corresponder aos metadados restaurados e autenticar. Uma versão diferente não é substituto |
| Restauro completo | Validar o arquivo e os membros, preservar backup anterior e usar o coordenador existente; reavaliar saúde e referências após desbloquear |
| Backup operacional Server | Manter snapshot da base, blocos de documentos e cópia fora do G4, segundo ADR-0035/0036; referências continuam cifradas nas notas |

Um backup completo de um cofre já incompleto pode existir: `FullBackupService` reporta os
documentos em falta. Não o apresentar como recuperação garantida de todas as imagens.
O restauro não repara a nota removendo referências nem procura ficheiros por nome/hash fora
do store autorizado. Não mistura identificadores entre cofres. Substituir uma referência por
um documento reimportado, com ID novo, exige edição explícita da nota.

A limpeza de conteúdos órfãos continua a depender de uma listagem completa e autenticada dos
metadados de documentos. Não usar a contagem de referências nas notas para decidir apagar
ficheiros. Um documento sem qualquer referência de nota continua a ser um documento válido.
Retenção de tombstones/conteúdos no Server e cache offline mantêm as decisões existentes.
Esta proposta não cria exportação/restauro Desktop↔Server, nem permite activar escritas de
Production antes do backup gate do ADR-0036.

## Compatibilidade, activação e decisão ainda necessária

O payload e o envelope actuais não têm um campo de versão da gramática de notas. Interpretar
novas sequências automaticamente pode mudar a aparência e provocar leitura de documentos numa
nota antiga que só continha um exemplo. Um campo novo também não é automaticamente seguro:
um cliente antigo pode recusá-lo, ou ignorá-lo na leitura e perdê-lo ao guardar. O BrowserCore
actual recusa propriedades adicionais pela validação exacta das sete propriedades do payload;
acrescentar um campo de activação impede o fallback textual Web até haver suporte coordenado
no leitor Web.

Antes de aceitar esta ADR, escolher entre activação explícita versionada dentro do conteúdo
Markdown ou evolução versionada do payload com uma política de escritores antigos. A primeira
conserva melhor o fallback textual mas expõe um marcador de activação; a segunda exige provar
preservação/recusa nos clientes antigos. Não há autorização para usar apenas uma preferência
local da instalação: a interpretação deve acompanhar a nota entre clientes.

Qualquer alteração de formato persistido exige ADR aceite, migração versionada, backup cifrado
prévio validado, testes de compatibilidade e actualização de `vault-format.md`. Os números de
esquema e de ligação criptográfica são diferentes (ADR-0020); não incrementar o AAD ou mudar
PVLT/PVHC, KDF, nonces, propósitos ou `.pvdoc` para resolver uma decisão de apresentação.

Uma versão anterior à activação de documentos pode recusar um cofre em esquema 2. «Fallback
literal» só se aplica a clientes que já consigam abrir o formato do cofre e ler a forma do
payload. Requer manter essa forma ou coordenar suporte no leitor Web antes de a alterar; não
permite contornar a recusa por versão ou por propriedades adicionais. Réplicas sem documentos
e clientes sem preview que leiam o payload devem conseguir mostrar o texto. A extensão de
browser não ganha notas, renderização ou novos scopes por esta proposta.

## Gate de implementação e escolhas para o proprietário

Antes de mudar o estado para aceite, fechar:

Todas as escolhas seguintes continuam por resolver e exigem aprovação explícita; as
recomendações desta proposta e a aprovação do plano do editor/anexos não as fecham.

1. Marcador de sublinhado (`++` é a recomendação), escapes, nesting e activação/versionamento
   da gramática, com preservação de exemplos literais e de texto antigo.
2. Referência por `DocumentId` no Markdown (`pvdoc:` é candidato) e semântica de conteúdo
   actual, ou necessidade explícita de fixar uma versão histórica.
3. Limites propostos e conjunto inicial PNG/JPEG, depois de medir os decoders reais.
4. Política de edição por clientes antigos e âmbito do primeiro rollout: Desktop com fallback
   textual Web, ou renderização coordenada em ambos. A integração Windows/API continua separada.

Depois da aprovação da ADR é obrigatório um plano separado. A evidência desse plano inclui
vectores sintéticos Desktop/Web nos dois sentidos; abrir/guardar com clientes antigos;
round-trip de fonte desconhecida; código e marcadores literais; referências inválidas, repetidas,
apagadas e de outro cofre; MIME enganador, limites de memória e imagens malformadas; cancelamento,
lock e selecção tardia; CAS; backup rápido/completo e restauro com documentos em falta.
Também exige revisão independente de segurança/formato, acessibilidade por teclado/leitor de
ecrã e prova de que destinos não permitidos nunca provocam I/O.

## Resultado desta fase

A entrega é apenas esta proposta. Nenhum parser, payload, backup, documento de formato ou
política de armazenamento foi alterado. A aprovação do plano de melhorias do editor e anexos
não constitui aprovação destas extensões.
