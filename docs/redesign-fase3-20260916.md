# Redesign WPF — substituição do VaultMotion e fase 3 (Favoritos, Pastas, Gerador, Notas, Documentos)

Estado: **aprovada e fechada (2026-09-16).** Branch local `redesign/wpf-fase-1-2`, a seguir às
Fases 1–2 aprovadas (`b40732c`). Sem push, sem tag, sem release; `RecoveryReleasePublicKey` e
`ReleaseFeedEnabled` intocados. O código destas cinco páginas não muda mais nesta fase; o commit
`f4c8c09` é a baseline das fases seguintes (`docs/performance-baseline-pos-fase3-20260916.md`).

Referência visual: a tela `docs/redesign/canvas/` (as páginas restantes, aprovadas). A comparação foi
feita com os mesmos ecrãs do protótipo desenhados no Edge sem interface e a WPF desenhada pelos testes
de render, nos mesmos tamanhos.

## Commits

| Commit | O quê |
|---|---|
| `690b946` | O `VaultMotion` sai da aplicação: transições curtas de opacidade e deslocação (`Transitions`) |
| `8762d38` | Peças partilhadas: menu de uma linha, etiqueta «Futuro · não implementado», painel lista+nota, ícones |
| `6491adf` | Favoritos e Pastas, com a pasta aberta como página e o diálogo de mudar o nome |
| `e40a3e2` | Gerador minimalista, com o teclado inteiro |
| `6a8a224` | Notas, com os blocos virtualizados |
| `619b33a` | Documentos, e o mínimo da janela a descer para 840 |
| `05f46bd` | A lista só avisa do que muda quando se escreve na pesquisa; a contagem passa a ser contada uma vez por filtro. Traz também o teste do menu de uma pasta (`TheRowMenuActsOnTheRowItWasOpenedFrom`), escrito antes e não referido na mensagem |
| `c975685` | Este relatório, estado e roteiro |
| `f4c8c09` | A especificação e a tela do protótipo aprovado (`docs/redesign/`), que estavam só na árvore local e que os relatórios citam |

Cada commit passou o projeto de testes unitários completo; a suite inteira (unitários, integração e
Creator) corre antes de cada benchmark.

### Validação final em Release (`f4c8c09`, working tree limpa)

| Passo | Resultado |
|---|---|
| `dotnet build PocketVault.slnx -c Release` (aplicação, Creator, ferramenta de release, fixture de atualização e testes) | sucesso, 0 erros, 1 aviso já conhecido (xUnit1025: `InlineData` repetido em `TransitionsTests`) |
| PocketVault.UnitTests | 763 passaram, 0 falharam |
| PocketVault.IntegrationTests | 200 passaram, 0 falharam |
| PocketVault.Creator.UnitTests | 101 passaram, 0 falharam |
| PocketVault.Creator.IntegrationTests | 55 passaram, 1 ignorado (exige um volume exFAT de teste; não se usou a pen), 0 falharam |

## O movimento: `VaultMotion` → `Transitions`

O `VaultMotion` fazia blur de janela inteira com `BitmapCache` e escala de camadas. Saiu da aplicação
(ficou no Creator, que ainda não foi redesenhado) e foi substituído por `Presentation/Transitions`:

- navegação: opacidade 0→1 mais 4 px de deslocação, 140 ms;
- camadas (desbloquear/bloquear): 160 ms e 120 ms, sem deslocação;
- diálogos: 160 ms de opacidade e uma escala de 0,98 quase impercetível;
- avisos breves: 160 ms de opacidade e deslocação;
- nada decorativo: a abertura de marca saiu, e a onda de aceitação do código MFA também — as seis
  células já ficam verdes;
- tudo com `FillBehavior.Stop` e limpeza no fim, e nada corre se o Windows tiver o movimento desligado
  (`MotionPolicy`), que é o que o `TransitionsTests` verifica.

### Medição (A/B intercalado, 5 corridas, cofre sintético de 286 entradas)

| Métrica | Antes (`b40732c`, com VaultMotion) | Depois (`Transitions`) | Referência: antes sem movimento |
|---|---:|---:|---:|
| RAM desbloqueada — privada | 184 MB [136–198] | **139 MB [138–140]** | 131 MB [130–143] |
| RAM desbloqueada — working set | 208 MB | 206 MB | 205 MB |
| Unlock total (Confirmar → lista) | 1353 ms | 1364 ms | 1371 ms |
| UI pós-desbloqueio (revelar → utilizável) | 135 ms | 136 ms | — |
| CPU em repouso, desbloqueado | 0,1 % de um núcleo | 0,1 % | — |
| Relógios ativos em repouso, desbloqueado | 0 | **0** | — |
| Relógios ativos em repouso, bloqueado | 1 (cursor do campo com foco) | 1 (o mesmo cursor) | — |

Os 45 MB de memória privada que o `VaultMotion` custava desapareceram, sem mexer no tempo de
desbloqueio nem na interação. O objetivo dos ~130 MB está cumprido a menos de 9 MB.

## As cinco páginas

### Favoritos

É a lista de Entradas com o âmbito dos favoritos: o mesmo cartão, a mesma linha, o mesmo detalhe e o
mesmo código. O que muda é o que tem de mudar — o título, o texto da pesquisa («Pesquisar nos
favoritos»), a estrela no estado vazio e a dica por baixo da última linha («Marca a estrela numa
entrada para a encontrares aqui»), que fica encostada à lista e não no fundo da página.

### Pastas

Passou de grelha de cartões a lista: pasta, «N entradas», e no hover ou com o foco do teclado o botão
«Mudar o nome» e o menu. Depois de uma linha fina vem «Sem pasta», e por baixo a nota que explica como
nasce uma pasta. O menu tem Abrir (Enter), Mudar o nome (F2) e — como no desenho aprovado — Eliminar
pasta desativada com a etiqueta de futuro: hoje uma pasta só desaparece quando a última entrada sai
dela, e não há onde guardar uma pasta vazia sem escrever nomes em claro no ficheiro de definições.

Abrir uma pasta deixou de ser um filtro com uma caixa: é a página da pasta, com caminho de volta a
Pastas, o nome como título, a contagem e «Mudar o nome» à direita. É Pastas que fica marcada na
navegação enquanto lá se está. Mudar o nome pergunta num diálogo, diz quantas entradas mudam, e
continua a reescrever entrada a entrada pelo caminho de sempre; a página segue a pasta renomeada.

**Saíram**: a grelha/lista alternável, a ordenação (nome A-Z, Z-A, mais passwords) e o cartão «Todas»,
que o desenho aprovado não tem — «Todas» é a página Entradas.

### Gerador

Uma password à vista, o comprimento e os tipos de carácter, numa coluna de 560 px. Mexer numa opção dá
logo outra password, em silêncio; o botão «Gerar outra» é que anuncia. Sem tipos escolhidos não há
password: o aviso diz porquê e Copiar, Gerar outra e Usar ficam desligados.

- **Cópias do segredo:** a password vive numa cadeia só — a que se vê, a que se copia e a que vai para
  a entrada. Saíram a caixa de texto editável que a duplicava e as linhas de composição e de força,
  que a voltavam a percorrer. O `char[]` do gerador continua a ser apagado assim que a cadeia existe,
  bloquear larga-a, e arrastar o deslizador tem 120 ms de atraso para não criar uma password por pixel.
- **Teclado:** todos os controlos são paragens de Tab pela ordem em que se leem (teste
  `EveryControlIsReachableByKeyboardInTheOrderItIsRead`). Dois defeitos reais apareceram por causa
  disso: o deslizador andava 0,1 e o encaixe no tique devolvia o valor — não se mexia com as setas —
  e a barra de deslocamento era uma paragem de Tab. Ambos corrigidos no sistema, para todas as páginas.

### Notas

A lista à esquerda (280 px, 232 compacta) com a nota aberta marcada; à direita o estado no topo,
Descartar e Guardar, o título como texto e a barra de formatação do desenho. O que não coube na barra
— subtítulo, lista numerada, código em linha, ligação a uma imagem — foi para o menu, com Eliminar
nota. A caixa de pesquisa existia e não filtrava nada; agora filtra por título e pasta (o conteúdo
continua de fora: procurá-lo obrigava a decifrar todas as notas).

Os blocos passaram a ser virtualizados, em modo normal (sem reciclagem), e **o bloco onde está o
cursor fica fora da virtualização enquanto lá estiver** — é o que impede que rolar para longe leve com
ele o cursor, a seleção e o desfazer.

#### Medição das notas grandes (A/B intercalado, 3 corridas por tamanho)

Página antiga (uma caixa de texto por bloco) contra a página nova, com as notas sintéticas do harness:

| Métrica | 900 blocos (~1 000 linhas) | | 2 700 blocos (~3 000 linhas) | |
|---|---:|---:|---:|---:|
| | antes | depois | antes | depois |
| Abrir a nota até ficar parada | 1 445 ms | **46 ms** | 3 694 ms | **62 ms** |
| Abrir — só o comando | 30 ms | 10 ms | 62 ms | 24 ms |
| Medir outra vez o que está construído | 20 ms | 0,3 ms | 80 ms | 0,3 ms |
| Caixas de texto construídas | 1 000 | **15** | 3 000 | **15** |
| Elementos visuais na nota | 12 004 | 175 | 36 004 | 175 |
| Escrever uma tecla | 3,1 ms | **0,1 ms** | 6,4 ms | **0,2 ms** |
| Rolar até ao meio e ao fim | 0,8 ms | 70 ms | 2,3 ms | 74 ms |
| Partir o texto em blocos | 0,3 ms | 0,3 ms | 1,1 ms | 0,9 ms |

A única linha que piora é rolar, e é o preço com troco: antes já estava tudo construído porque se
pagaram 1,4 s (ou 3,7 s) a abrir; agora constrói-se pelo caminho. 70 ms é o salto inteiro — meio e
fim de uma nota de milhares de linhas —, não o custo de um fotograma.

### Documentos

A grelha de cartões deu lugar a uma lista de 380 px (290 compacta) com o selo da extensão — a última,
para um `.pdf.exe` mostrar EXE — e ao documento à direita: pré-visualização, nome, tipo, tamanho,
data, entradas associadas e as quatro ações numa linha que quebra em duas quando a janela é estreita,
com Apagar sempre à direita. O menu de ações rápidas dos cartões saiu: era uma segunda interface para
manter em sincronia. O aviso das cópias temporárias por apagar passou a estar na coluna da lista, e o
diálogo de abrir fora passou aos tokens, com as mesmas três respostas.

## Performance da Fase 3

A/B intercalado na mesma sessão, com o mesmo harness externo compilado contra a baseline das Fases
1–2 já sem `VaultMotion` (`690b946`) e contra a Fase 3. Só cofres sintéticos (286 e 5 000 entradas).
Regra de leitura: «comprovada» quando os intervalos não se sobrepõem e |Δ| ≥ 10 %; «sem diferença»
quando |Δ| < 5 %.

| Métrica | Antes (Fases 1–2) | Depois (Fase 3) | Leitura |
|---|---:|---:|---|
| RAM desbloqueada — privada | 139 MB [138–141] | **137 MB [136–139]** | sem diferença significativa |
| RAM desbloqueada — working set | 212 MB | 208 MB | sem diferença significativa |
| RAM bloqueada — privada | 138 MB | 123 MB | inconclusivo (a favor) |
| Arranque — processo → primeiro render | 1 680 ms | 1 621 ms | sem diferença significativa |
| Unlock total — Confirmar → lista | 1 073 ms | 1 047 ms | sem diferença significativa |
| UI pós-desbloqueio — revelar → utilizável | 146 ms | **114 ms** | melhoria comprovada |
| CPU em repouso, desbloqueado | 0 % de um núcleo | 0 % | sem diferença significativa |
| Relógios ativos em repouso, desbloqueado | 0 | **0** | sem diferença significativa |
| Relógios ativos em repouso, bloqueado | 1 (cursor) | 1 (cursor) | sem diferença significativa |
| Voltar a Entradas sem mudanças (286) | 2,4 ms | 2,3 ms | sem diferença significativa |
| Voltar a Entradas sem mudanças (5 000) | 2,7 ms | 2,8 ms | sem diferença significativa |
| Pesquisa — um resultado (286) | 12,7 ms | 15,2 ms | **regressão comprovada (+2,6 ms)** |
| Pesquisa — limpar a lista inteira (286) | 12,8 ms | 13,3 ms | sem diferença significativa |
| Pesquisa — um resultado (5 000) | 19,2 ms | 21,2 ms | inconclusivo |
| Abrir uma entrada (5 000) | 10,5 ms | 11,7 ms | inconclusivo |
| Scroll até ao fim (5 000) | 0,1 ms | 0,2 ms | inconclusivo |
| Abrir a página Pastas (morna) | 46,8 ms | **30,7 ms** | melhoria comprovada |
| Abrir a página Notas (morna) | 28,2 ms | 21,4 ms | inconclusivo (a favor) |
| Abrir a página Favoritos (morna) | 33,9 ms | 31,9 ms | inconclusivo |
| Abrir a página Gerador (morna) | 2,5 ms | 2,6 ms | sem diferença significativa |
| Abrir a página Documentos (morna) | 40,8 ms | 45,4 ms | inconclusivo (+4,5 ms) |

**A única regressão comprovada é a pesquisa com 286 entradas: 12,7 → 15,2 ms (+2,6 ms).** Já era
+4,3 ms antes de tirar os avisos a mais que a lista passou a emitir — o título, o texto da pesquisa e
o estado da pasta só mudam com o âmbito e com a pasta, não por escrever, e a contagem passou a ser
contada uma vez por filtro. O que sobra é o desenho novo da linha do título e a linha da dica. Para
escala: antes do redesign esta mesma pesquisa custava 61–73 ms.

**Decisão:** a regressão fica aceite e documentada, sem mais otimizações nesta área. Só se volta a
investigar se o A/B com datasets grandes mostrar crescimento relevante (com 5 000 entradas está hoje
em 19,2 → 21,2 ms, inconclusivo).

Abrir Documentos ficou ~4,5 ms mais cara (inconclusivo em três corridas): é o detalhe à direita, que
a grelha de cartões não tinha.

## Tamanho mínimo da janela

Com Documentos migrada, o mínimo foi medido outra vez pelo `WindowMinimumSizeTests`, que varre de
900 px para baixo em passos de 10:

- **840 × 450** (era 890 × 450). O que decide a largura é o detalhe de Documentos: a 830 px o texto do
  botão «Abrir fora…» já não cabe no botão.
- Abaixo de 770 px o nome no detalhe de uma entrada fica com menos de 96 px.
- O teste passou a medir o que a página nova pode cortar — a pesquisa e cada botão do detalhe — e a
  descontar as margens do `DesiredSize`, que faziam todos os botões parecer 8 px curtos.

Resposta à pergunta da revisão: **~840 px é alcançável; 770 px não**, porque as quatro ações do
documento deixam de caber sem as esconder num menu.

**Decisão:** o mínimo fica em **840 × 450**. Não se sacrifica layout nem legibilidade para tentar os
770 px.

## Testes

- `FoldersPageTests`, `FoldersRenderTests` — pastas por nome com «Sem pasta» no fim, pasta aberta com
  caminho de volta, mudar o nome (e cancelar), favoritos com o seu texto e a sua dica, mil pastas
  ainda virtualizadas, o menu com Eliminar desativada e marcada, e o diálogo de mudar o nome.
- `GeneratorPageTests` — abre com password, cada opção dá outra, sem tipos não há password, o
  comprimento exato manda, copiar diz «Copiado» e entrega a mesma cadeia, bloquear larga-a, e a ordem
  do teclado.
- `NotesVirtualizationTests` — mil e três mil linhas, o bloco em edição sobrevive a rolar até ao fim
  com o mesmo cursor e a mesma seleção, Tab passa ao bloco seguinte, escrever marca a nota, guardar e
  descartar acabam-na, e a pesquisa.
- `DocumentsPageTests` — contagem, pesquisa, o que está em falta, as quatro ações num sítio só e o
  diálogo de abrir fora.
- `WindowMinimumSizeTests` — o mínimo medido, com Documentos a decidir a largura.
- Os testes de desenho passaram a correr sem movimento: uma transição apanhada a meio deixava as
  imagens a meia opacidade.

## Decisões tomadas (aprovadas na revisão)

Fecham a fase como estão:

- **Movimento:** `VaultMotion` substituído por transições de opacidade e deslocação de 120–160 ms, sem
  blur e sem nada decorativo; respeita o movimento desligado do Windows.
- **Pesquisa:** regressão de 12,7 → 15,2 ms (286 entradas) aceite e congelada.
- **Notas:** virtualização por blocos com o bloco em edição fora dela; rolar do meio ao fim a ~70 ms é
  o preço aceite de abrir 25× a 60× mais depressa.
- **Janela:** 840 × 450.
- **Mantidas das Fases 1–2:** a ligação «Usar chave de recuperação» fica fora do MFA, «Alterada a…»
  fica fora do detalhe, hover imediato, e a confirmação de eliminar continua como janela.

### Funcionalidades deliberadamente de fora ou mudadas de sítio

1. **Pastas:** saíram a alternância grelha/lista, a ordenação (A-Z, Z-A, mais passwords) e o cartão
   «Todas». O desenho aprovado não os tem; «Todas» é a página Entradas.
2. **Notas:** a barra de formatação ficou com os sete botões do desenho; subtítulo, lista numerada,
   código em linha e ligação a uma imagem passaram ao menu «⋯» (nada se perdeu, mudou de sítio).
3. **Notas:** a pesquisa passou a filtrar — antes era uma caixa que não fazia nada. Filtra por título
   e pasta, não pelo conteúdo.
4. **Gerador:** saíram a linha de composição (A–Z, a–z, 0–9, símbolos) e a de força, que o desenho não
   tem e que obrigavam a percorrer a password outra vez. A página passa a abrir já com uma password
   gerada, como no desenho: enquanto lá se está, existe um segredo em memória (largado ao bloquear).
5. **Documentos:** saiu o menu «⋮» de cada cartão (as mesmas ações estão no detalhe) e o cartão «Há
   documentos incompletos» (cada linha em falta já o diz, e o detalhe repete-o).
6. **Pastas:** «Eliminar pasta» aparece no menu, desativada e marcada «Futuro · não implementado».
   Hoje uma pasta só desaparece quando a última entrada sai dela.

## Baseline para as próximas fases

`f4c8c09`, com a worktree `PocketVault-baseline-fase3` e o projeto
`PocketVault-Perf\src-base-fase3\PocketVault.PerfBaseline.Fase3.csproj`. Valores, ambiente, ficheiros
brutos e como comparar: `docs/performance-baseline-pos-fase3-20260916.md`. Em resumo — RAM
desbloqueada ~137 MB, 0 relógios ativos com o cofre aberto, CPU em repouso ~0 %, UI pós-desbloqueio
114 ms, pesquisa 15,2 ms (286), abrir Pastas 31 ms, Notas 21 ms, Documentos 45 ms, e notas de
1 000/3 000 linhas a abrir em 46/62 ms com 15 caixas de texto construídas. Qualquer comparação futura
faz-se em A/B intercalado na mesma sessão: um passe único na tarde do fecho saiu ~2× mais lento em
todos os tempos (plano de energia Silent), com memória e repouso iguais.

## Segurança e sessão

Nada mudou. Não se tocou em AES-256-GCM, Argon2id, MFA, DPAPI/DeviceSecret, chave de recuperação,
bloqueio de emergência, deteção da pen, área de transferência, bloqueio automático, backups nem SQLite.
As páginas novas usam os comandos e serviços que já existiam: mudar o nome de uma pasta continua a
reescrever entrada a entrada, copiar passa pelo serviço vigiado da área de transferência com o mesmo
tempo de vida, e a pré-visualização de um documento continua a ser decifrada só para memória.
