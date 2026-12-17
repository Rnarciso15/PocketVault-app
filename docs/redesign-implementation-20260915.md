# Redesign WPF — fases 1 e 2 (infraestrutura e primeiro fluxo)

Estado: **implementado e testado, por rever.** Branch local `redesign/wpf-fase-1-2`, a partir de
`af609fc` (fim da otimização pré-redesign). Sem push, sem tag, sem release.

Referência visual: `docs/redesign/ui-redesign-spec.md` e a tela `docs/redesign/canvas/` (ronda 2 do
fluxo principal, aprovada). A comparação foi feita com os mesmos ecrãs do protótipo desenhados no
Edge sem interface e a WPF desenhada pelos testes de render, nos mesmos tamanhos.

## Commits

| Commit | O quê |
|---|---|
| `e6dcd99` | Tokens do design system (cor, tipo, espaço, raio, tamanhos); chaves antigas apontadas para eles |
| `08147b8` | Componentes base: botões (5 variantes × 32/36/44), campos, interruptor, foco só de teclado, scroll, navegação, avisos em linha, atalho, monograma, superfície de diálogo; ícones de traço |
| `b1155dd` | Indicador de operação que só existe enquanto a operação decorre; zero animações sem fim em repouso, com teste |
| `f88ec48` | Shell: sidebar agrupada, barra de título só com os botões, avisos breves no lugar da barra de estado, diálogos de confirmação |
| `6efa369` | Unlock e MFA |
| `c5c76c7` | Entradas: lista densa virtualizada |
| `252c5b8` | Detalhe só de leitura ao lado da lista |
| `d541b59` | Criar/Editar como diálogo |
| `d703eff` | Tamanho mínimo medido na WPF; alinhamento do texto nos campos; renders a 125 % e 150 % |

Cada commit passou a suite completa ou, nos passos só de interface, o projeto de testes unitários
completo; a suite inteira corre de novo antes do benchmark.

## Fase 1 — infraestrutura visual

- **Tokens** em `VaultPalette.xaml` (partilhado com o Creator). As chaves `Vault*` continuam, com os
  valores novos, para as páginas ainda não migradas e para o Creator não mudarem de família. Os testes
  do Creator passam.
- **Componentes** em `Themes/Components.xaml`, com chave: uma página só muda de aspeto quando migra.
  Exceção implícita: a dica (`ToolTip`).
- **Foco** com `FocusVisualStyle`, que o WPF só mostra com o teclado — o equivalente a `:focus-visible`.
- **Classes de tamanho** (`WindowLayout.IsCompact/IsShort/IsTiny`) herdadas pela árvore a partir da
  janela; os estilos reagem sem saber de quem são filhos.
- **Avisos breves** (`ToastPresenter`): o `Status` continua a alimentar uma região viva invisível;
  resultados de ações viram aviso, mensagens de navegação não, e nada aparece com o cofre bloqueado.
  O aviso de cópia mostra quando a área de transferência é limpa, com a barra a avançar por passos de
  250 ms e não por animação.
- **Efeitos pesados:** saem os gradientes e elipses do ecrã bloqueado. O `VaultMotion` (abertura,
  desbloqueio, bloqueio, com blur) fica, como pedido, até haver substituição aprovada.
- **Sem bibliotecas novas.**

### ProgressRing (requisito da prioridade 8)

- O `ProgressRing` do WPF-UI deixou de ser usado. `BusyButtonContent` e os carregadores criam um
  `Spinner` leve quando a operação começa e retiram-no quando acaba (`BusyIndicator`). Um spinner
  deixado na árvore para sozinho quando fica escondido ou sai da árvore, e remove o relógio da árvore
  de tempo (não basta desligá-lo da propriedade).
- O `ProgressBar` indeterminado escondido nos Backups tinha o mesmo defeito e passou a `BusyIndicator`.
- `IdleAnimationTests` mostra a janela real fora do ecrã, percorre todas as páginas bloqueado e
  desbloqueado, e exige zero relógios `Forever` ativos e nenhum anel ou spinner na árvore. Um controlo
  positivo prova que a sonda vê um spinner ativo. **Contra o XAML anterior o teste falha com
  «15 ProgressRing na árvore em repouso»**, o número medido na prioridade 8.

### Notas (virtualização)

Não fazia parte dos cinco ecrãs. Fica para a construção da nova página de Notas, como combinado:
lista virtualizada em que o bloco em edição nunca é reciclado, e nova medição de 1 000 e 3 000 linhas.

## Fase 2 — Unlock → MFA → Entradas → Detalhe → Criar/Editar

### Comparação com o protótipo

| Ecrã | Igual ao protótipo | Diferente, e porquê |
|---|---|---|
| Unlock | Coluna de 360 px sem cartão; logótipo 44 px que sai abaixo de 540 px de altura; título 24/32, subtítulo 15/22; campo de 44 px com olho; primário 44 px; estados a desbloquear, erro no campo, confirmação diferente só na confirmação, sessão expirada e versão mais recente como aviso acima do título | — |
| MFA | Células 50 × 60, raio 8; linha de mensagem (dica, a verificar, erro, confirmado); Confirmar desativado até 6 dígitos; submissão ao 6.º dígito; «Cancelar e bloquear» | **Sem «Usar chave de recuperação · Futuro».** Não tem código por trás; mostrar na aplicação um controlo que não faz nada foi deixado para decisão tua. O abanão desceu de 380 para 200 ms, como a especificação pede |
| Entradas | Título 28/36 com contagem; «Nova entrada»; pesquisa de 48 px com `Ctrl K`; linhas de 56 px com monograma, nome, estrela e utilizador; copiar só no hover e no foco; sidebar agrupada | Aparece «Pasta: X ✕» quando se chega de Pastas, porque a caixa de escolha antiga saiu e tem de haver saída do filtro |
| Detalhe | Lista de 320 px (256 compacta); cabeçalho com monograma 44, nome, pasta, estrela, Editar; utilizador, password mascarada, revelar com «Esconde em N s», «Copiar password» → «Copiado», website, notas; aviso «Password copiada · limpa em 30 s» com barra | **Sem «Alterada a …»**: a entrada não guarda data de alteração, e inventá-la não é opção |
| Criar/Editar | Diálogo 560 px (520 compacta), cabeçalho e rodapé fixos, corpo com scroll; campos no tom de diálogo; Gerar ao lado da password; Pasta + Etiquetas; Notas; interruptor de favoritos; Eliminar discreto à esquerda; Cancelar e Guardar | A confirmação de eliminar continua a ser uma janela própria (restilizada), não uma camada dentro do diálogo. A barra de título fica por cima do escurecimento, para minimizar e fechar continuarem a responder |

Diferenças transversais:

- **Hover e premido mudam de imediato**, sem os 120 ms: um trigger de template não passa pelo
  `MotionPolicy`, e uma transição que ignora «Mostrar animações» do Windows é pior do que nenhuma.
  Os avisos também entram sem animação.
- **Espaçamento entre letras** dos rótulos de secção não existe no `TextBlock` do WPF.
- **Definições** abre, por agora, a página de Atalhos (que é parte de Definições); as páginas ainda não
  migradas mantêm o cabeçalho genérico, sem caminho de navegação.
- A lista pendente (Pasta) mantém o template do WPF-UI com as cores dos campos.

### Segurança e sessão

Nada do que protege o cofre foi alterado: AES-256-GCM, Argon2id (parâmetros), MFA, DPAPI/DeviceSecret,
Recovery Key, Emergency Lock, deteção da pen, limpeza da área de transferência, bloqueio automático,
backups, SQLite e o ciclo da sessão (revogação síncrona antes de qualquer animação).

O que mudou nos view models é apresentação, e está coberto por testes:

- `UnlockError`, `ConfirmationError` e `LockNotice` dizem **onde** mostrar o que o `Status` já dizia.
  Nenhuma decisão lê estas propriedades; a password continua a ser limpa exatamente como antes.
- O comando do código só executa com 6 dígitos; a verificação é a mesma. A submissão ao 6.º dígito usa
  esse comando, uma vez por código. Corrigido um defeito latente do `DigitCodeBox` que fazia um código
  posto pelo view model parecer escrito.
- O detalhe **não tem campo de password**. Revelar lê do cofre e segura o texto 15 s; sai ao fim do
  tempo, ao esconder, ao escolher outra entrada, ao fechar o detalhe, ao mudar de página e ao bloquear.
  Copiar usa o serviço de sempre com o tempo definido em Segurança.
- Os avisos breves são limpos em cada bloqueio, incluindo o de emergência.

### Responsividade

- **Tamanhos:** 1180×720, 900×560 e 910×480 (1366×768 a 150 %), com renders dos cinco ecrãs e dos
  estados principais; a compacta também a 125 % e a crítica a 150 %.
- **Tamanho mínimo medido na WPF** (`WindowMinimumSizeTests`):
  - altura: a navegação completa precisa de 425 px de conteúdo; a 440 px de janela corta, a 450 não
    → **MinHeight 450**;
  - largura: os cinco ecrãs cabem até 770 px (a 760 o nome no detalhe fica com 88 px); a página
    Documentos, ainda não migrada, encolhe a pesquisa abaixo de 160 px a 880 px → **MinWidth 890**.
  - O protótipo pedia ≤ 880. Com Documentos migrado, o mínimo medido desce para 770.
- **Textos longos:** nome de 55 caracteres, utilizador de 70 e endereço de 90 no detalhe, com quebra
  de linha; reticências na lista.
- **Listas grandes:** a lista usa `VirtualizingStackPanel` com reciclagem; com 300 entradas o teste
  exige menos de 40 linhas construídas. O benchmark mede 5 000.

## Performance budget

A/B intercalado na mesma sessão, com o mesmo harness externo compilado contra a baseline otimizada
(`af609fc`) e contra o redesign (`d703eff`). Só cofres sintéticos (286 e 5 000 entradas). Arranque,
memória e desbloqueio: 6 amostras por lado; CPU, animações e UI pós-desbloqueio: 3; Entradas,
pesquisa e abrir entrada: 2 por conjunto de dados. Regra da fase de otimização: **comprovada** quando
os intervalos não se sobrepõem e |Δ| ≥ 10 %; **sem diferença** quando |Δ| < 5 %; **inconclusivo** no
resto.

| Métrica | Antes | Depois | Δ | Leitura |
|---|---:|---:|---:|---|
| RAM bloqueado — privada | 146 MB [145–152] | 142 MB [142–143] | −3 % | sem diferença significativa |
| RAM desbloqueado — privada | 173 MB [172–175] | 184 MB [182–194] | +11 MB (+6 %) | inconclusivo pela regra; intervalos disjuntos — **explicado abaixo** |
| RAM desbloqueado — working set | 216 MB | 207 MB | −4 % | sem diferença significativa |
| Startup — processo → primeiro render | 2 450 ms [2 334–2 584] | 2 558 ms [2 362–2 673] | +4 % | sem diferença significativa |
| Unlock total — Confirmar → lista (286) | 1 548 ms [1 515–1 655] | 1 438 ms [1 426–1 471] | −7 % | inconclusivo |
| UI pós-unlock — revelar → utilizável (286) | 297 ms [285–337] | 193 ms [189–217] | −35 % | **melhoria comprovada** |
| Entradas — voltar sem mudanças (286) | 3,4 ms | 2,5 ms | −25 % | **melhoria comprovada** (a melhoria da P5 mantém-se) |
| Favoritos — voltar sem mudanças (286) | 4,1 ms | 2,8 ms | −31 % | **melhoria comprovada** |
| Entradas — voltar sem mudanças (5 000) | 3,8 ms | 2,7 ms | −30 % | **melhoria comprovada** |
| Pesquisa — um resultado (286 / 5 000) | 60,8 / 101 ms | 16,4 / 23,2 ms | −73 % / −77 % | **melhoria comprovada** |
| Pesquisa — limpar, lista inteira (286 / 5 000) | 76,1 / 87,9 ms | 16,8 / 29,3 ms | −78 % / −67 % | **melhoria comprovada** |
| Abrir entrada (286 / 5 000) | 17,6 / 17,5 ms (editor) | 9,9 / 13,8 ms (detalhe) | −44 % / −21 % | mais rápido, mas **não é o mesmo trabalho**: antes abrir era o editor |
| CPU em repouso — bloqueado | 64,8 % de um núcleo [51–68] | 0,6 % [0,5–0,9] | −99 % | **melhoria comprovada** |
| CPU em repouso — desbloqueado | 53,7 % [53–61] | 0,1 % [0–0,2] | −100 % | **melhoria comprovada** |
| Animações sem fim ativas em repouso — indicadores escondidos | 30 (bloqueado e desbloqueado) | 0 | −30 | **melhoria comprovada** |
| Animações sem fim ativas em repouso — cursor do campo com foco | 1 (bloqueado) | 1 (bloqueado) | 0 | igual: é o cursor a piscar na password, visível e legítimo |

- **Listas virtualizadas:** depois do desbloqueio a lista tem 11 linhas construídas; os visuais da
  janela desceram de 3 325 para 2 803.
- **CPU absoluto:** a baseline mediu aqui 51–68 % de um núcleo, contra 2–3 % na tabela final da
  otimização desta manhã, com o mesmo código. Nesta sessão o WPF regista uma taxa de render de 300 fps
  (`animationRenderRate`), e os 30 relógios dos anéis desenham a essa taxa. A comparação é válida por
  ser na mesma sessão; os valores absolutos dependem do estado da máquina.

### De onde vêm os +11 MB de memória privada

Não é heap gerido (+3 a 4 MB, dos componentes e ícones) e o GC até tem menos 14 MB comprometidos.
Uma experiência com três variantes, intercalada, decide:

| Variante (3 amostras) | Antes | Depois |
|---|---:|---:|
| Padrão | 174 MB | 194 MB |
| Sem movimento (`--no-motion`) | 139 MB | **130 MB** |
| 20 s em repouso depois do desbloqueio | 170 MB | 189 MB |

**Sem as transições do `VaultMotion` (blur + `BitmapCache`), o redesign usa 9 MB a menos do que a
baseline.** O acréscimo vem dos recursos nativos de render das transições, que custam ~35 MB na
baseline e ~55–64 MB com os ecrãs novos, e não descem sozinhos em 20 s. Porque custam mais com os ecrãs
novos não está provado (as amostras mostram 160 e 194 MB, o que aponta para o momento da libertação).

O `VaultMotion` ficou intocado, como pedido. O orçamento «~155 MB desbloqueado» não é cumprido com ele
ligado; sem ele o redesign fica em ~130 MB. A especificação aprovada já prevê encurtar e tirar o blur.

## Por rever

1. «Usar chave de recuperação · Futuro» fora do ecrã do MFA.
2. «Alterada a …» fora do detalhe, por falta de dado.
3. MinWidth 890 enquanto Documentos não migrar (acima do ≤ 880 do protótipo; cabe em 910).
4. Hover sem transição de 120 ms.
5. Confirmação de eliminar como janela e não como camada.
6. **`VaultMotion`:** mantê-lo custa ~55–64 MB de memória privada desbloqueada; aprovar a substituição
   sem blur é o que devolve o orçamento de memória.
