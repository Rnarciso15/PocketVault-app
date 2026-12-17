# Redesign da UI — especificação para aprovação

Estado: **proposta, por aprovar.** Nada disto está implementado. O Figma é a fonte visual; este
documento é o contrato do que o design tem de respeitar e do que não pode perder.

Regra de ouro: **nenhuma decisão visual altera o modelo de segurança.** Cada ecrã mapeia para
comandos e estados que já existem nos view models; o que o pedido menciona e não existe está
marcado como **[não existe]** e fica fora do redesign.

---

## 1. Inventário das views WPF atuais

| View | Ficheiro | O que faz hoje |
|---|---|---|
| Shell | `MainWindow.xaml` | Barra de título Fluent, sidebar 208 px com 9 itens ao mesmo nível, breadcrumb «Início › secção», título + subtítulo, faixa de restauro incompleto, página, **barra de estado permanente** (live region), convite de integração com o Windows, camada de abertura (marca), camada do editor (modal com scrim) |
| Bloqueado | `LockedView.xaml` | Criar cofre (password + confirmação) ou desbloquear; 2.º passo TOTP no mesmo cartão (`DigitCodeBox`), «Confirmar código», «Cancelar e bloquear»; mensagem de estado; gradientes radiais de fundo |
| Acesso rápido / Favoritos | `FavoritesView.xaml` | Pesquisa (Ctrl+F), filtro por pasta, âmbito Todas/Favoritos, «Adicionar password» (Ctrl+N); cartões 3/2/1 virtualizados com copiar utilizador, copiar password (Ctrl+Shift+C), editar, website, estrela; estados carregar/vazio/sem resultados/erro |
| Pastas | `CategoriesView.xaml` | Pesquisa de pastas, mudar o nome de uma pasta (atualiza todas as entradas), grelha/lista, ordenar, cartão «Sem pasta», dica dispensável, ilustração |
| Editor de entrada | `EntryEditorView.xaml` | Nome, etiquetas, utilizador (+copiar), pasta (combo editável), password (revelar 15 s, copiar, gerar 20 carateres), website (+copiar, +abrir), notas, favorito, eliminar, descartar/guardar (Ctrl+Enter), rascunho protegido |
| Gerador | `GeneratorView.xaml` | Comprimento 4–256 (slider + campo), 5 opções, composição, copiar, gerar, «Usar nesta conta», nota «gerada localmente» |
| Notas | `NotesView.xaml` | Lista + pesquisa + nova; editor de superfície única por blocos (título, H1/H2, B/I, listas, tarefas, citação, código em linha, imagem, bloco de código com linguagem e copiar), eliminar, descartar, guardar, «Melhorar» desativado |
| Documentos | `DocumentsView.xaml` | Pesquisa, ordenação, cartões 288 px com selo pela **última** extensão, estado só quando não disponível, n.º de ligações, menu ⋮ (exportar, abrir fora, substituir); coluna direita: guardar ficheiro (≤250 MB), pré-visualização em memória, ações, apagar, cópias temporárias por limpar, documentos incompletos; ativação única do formato |
| Cópias de segurança | `BackupsView.xaml` | Lista (carregar/vazio/erro), atualizar, localização, criar, restaurar (aviso + bloqueio antes), última cópia |
| Importar | `ImportView.xaml` | Zona de largar/clicar CSV, ficheiro escolhido, importar com progresso e cancelar, resultado (importadas/duplicadas/total), substituir conflitos marcados, linhas rejeitadas, aviso para apagar o CSV |
| Segurança | `SecurityView.xaml` | Bloqueio automático (1/5/15/30 min, ao minimizar), código do telemóvel (aviso ADR-0011, QR, chave manual, confirmação, desativar), password principal (atual/nova/confirmar), revelação 15 s (informativo), área de transferência (10/20/30/60/120 s), integração com o Windows (estado, atalho no ambiente de trabalho, remover, explicação), «o que o PocketVault não protege» |
| Atalhos | `ShortcutsView.xaml` | Lista gerada do `ShortcutCatalog` (Ctrl+L, Ctrl+F, Ctrl+N, Ctrl+Enter, Ctrl+Shift+C, Esc) |
| Diálogos | `ConfirmDialog`, `DraftDecisionDialog`, `MasterPasswordPrompt`, `OpenOutsideDialog`, `MissingDocumentsDialog`, `MessageBox` | Confirmação destrutiva (vermelho, Cancelar por omissão), guardar/descartar/cancelar rascunho, password principal pedida no ponto de uso, abrir fora (3 respostas), documentos em falta (restauro parcial), informação |
| Controlos | `DigitCodeBox`, `RevealablePasswordBox`, `BusyButtonContent`, `ServiceIconView` | 6 células (colar, avanço, Backspace, setas, Home/End, animações de erro e aceitação), password com olho e ocultação automática, botão ocupado com atraso de 175 ms, ícone de serviço local (sem favicons externos) |
| Fora da janela | `App.xaml.cs` | Bandeja (abrir, bloquear, sair), instância única, temporizador de 10 s do bloqueio automático, **Emergency Lock** ao remover a pen |

## 2. O que o redesign não pode perder

**Segurança e sessão**
- Criar cofre vs. desbloquear; a chave de recuperação mostrada **uma vez** na criação, com o texto do que não faz.
- Password tentada é limpa; confirmação errada só limpa a confirmação.
- 2.º passo: o cofre não é revelado antes do código; código errado não bloqueia; «Cancelar e bloquear»; expiração de 5 h com mensagem própria.
- Bloqueio por Ctrl+L, botão, bandeja, inatividade e ao minimizar; a chave é revogada **antes** de qualquer animação.
- Emergency Lock: ao retirar a pen, a aplicação revoga as chaves, bloqueia e **fecha sozinha** (até 2 s). Não há ecrã bloqueado depois disso; o design não deve prometer uma mensagem que ninguém chega a ler.
- Cofre de versão mais recente: diálogo «É preciso atualizar o PocketVault».
- Revelar 15 s; copiar com limpeza após N s; nunca password nos modelos de cartão/lista.
- Aviso ADR-0011 **antes** do botão de ativar o código; fundo branco no QR; aviso de capturas de ecrã.

**Estados partilhados** — carregar (atraso 175 ms), vazio, sem resultados, erro sanitizado, botão ocupado, restauro incompleto (faixa sem fechar), rascunho por guardar.

**Documentos** — selo pela última extensão (`.pdf.exe` = EXE), estado só quando não disponível, apagar fora do menu rápido, abrir fora com 3 respostas, cópias temporárias visíveis, ativação única com password pedida no ponto de uso.

**Importação** — nunca guarda o caminho, aviso do CSV sempre visível, conflitos substituíveis só enquanto o CSV existir.

**Acessibilidade** — nome acessível em todos os controlos com ícone, live regions, ordem de tab, foco preso no editor, Esc em cascata.

## 3. O que o pedido menciona e hoje não existe

| Pedido | Realidade no código | Tratamento proposto |
|---|---|---|
| «Usar outro método» no MFA | `OpenWithRecoveryAsync` existe na infraestrutura e nos testes, **mas nenhuma UI o chama**. Perder o telemóvel não tem caminho na aplicação. | Desenhado como «Usar chave de recuperação», **marcado «Futuro · não implementado»** na tela e no ecrã. A implementação é uma proposta separada (funcionalidade nova + revisão de segurança); nada de segurança muda nesta fase. |
| Dispositivos de confiança | Não há lista. Existe só a confiança de 5 h **em memória, deste processo**. `WindowsDpapiDeviceSecretStore` não é usado pela aplicação. | Ecrã honesto: «Esta sessão neste computador», sem lista inventada. |
| Recovery Key (ecrã) | Só o diálogo de criação. | Ecrã informativo. |
| TOTP numa credencial | Sem campo TOTP por entrada. | Não desenhado. |
| Definições (página) | As definições vivem em Segurança. | Reagrupar definições **existentes**. |
| Ctrl+K | O atalho é Ctrl+F. | Alias adicional no `ShortcutCatalog`. |
| Submissão automática do MFA | Só Enter ou botão. | Submeter ao 6.º dígito, uma vez por código. A verificação não muda. |

## 4. Arquitetura de informação

```
Sidebar
├── COFRE:        Entradas (home) · Favoritos · Pastas
├── CONTEÚDO:     Notas · Documentos
├── FERRAMENTAS:  Gerador · Importar · Backups
└── rodapé:       Segurança · Definições · Bloquear (Ctrl L)
```

- 9 destinos ao mesmo nível passam a 3 grupos + rodapé; «Atalhos» entra em Definições.
- Ronda 1: o item chama-se «Entradas» e não «Todas», para coincidir com o título da página.
- «Pastas» e não «Categorias»: é a palavra que o editor, o renomear e os dados já usam.
- Sai o breadcrumb; sai a barra de estado permanente → toasts + live region invisível que
  continua a receber `Status`. A expiração das 5 h passa para o ecrã bloqueado; a remoção da pen fecha a aplicação.
- **Segurança**: Password principal · Verificação em dois passos · Chave de recuperação · Esta
  sessão · Bloqueio automático · Área de transferência · O que não protege.
- **Definições**: Windows neste computador · Atalhos de teclado · Sobre.

## 5. Design system

### Cores

| Token | Valor | Uso |
|---|---|---|
| `bg/app` | `#0F1014` | fundo |
| `bg/sidebar` | `#131419` | sidebar |
| `surface/1` | `#17181E` | campos, cartões necessários |
| `surface/2` | `#1D1E25` | hover, menus |
| `surface/3` | `#24252D` | pressed |
| `border/subtle` | `#26272F` | separadores |
| `border/strong` | `#3A3B46` | contorno de campos |
| `text/primary` | `#EDEDF2` | |
| `text/secondary` | `#A3A4B0` | 7,7:1 |
| `text/tertiary` | `#878893` | 5,0:1 sobre surface/1 — placeholders, metadados |
| `text/disabled` | `#5E5F6A` | desativado |
| `accent/text` | `#2F81F7` | ícones/texto de acento (4,7:1) — Slate & Azul, 2026-09-30 |
| `accent/fill` | `#2F81F7` | azul de marca, navegação e seleção. O botão primário usa `#226CD8` com texto branco (4,99:1); hover usa `#2570DC` (4,74:1) para cumprir AA em texto normal. |
| `accent/hover` | `#4C93FF` | |
| `accent/pressed` | `#1F63D1` | |
| `accent/subtle` | `#14213D` | navegação ativa |
| `focus/ring` | `#79B8FF` | 2 px, só teclado |
| `success` | `#3DD68C` | mantido |
| `warning` · `warning/subtle` | `#FFC56C` · `#2B2314` | mantido |
| `danger/text` | `#FF9AA9` | mantido |
| `danger/fill` | `#B3263A` | destrutivo (branco 6,4:1) |
| `info` | `#6BA8FF` | mantido |

### Tipografia

`Segoe UI Variable` (sistema; `Segoe UI` no Windows 10) — nada a embutir na pen. Mono:
`Cascadia Mono, Consolas`.

| Estilo | Tamanho / linha | Peso |
|---|---|---|
| Display | 28 / 36 | Semibold |
| Title | 20 / 28 | Semibold |
| Subtitle | 16 / 22 | Semibold |
| Body | 14 / 20 | Regular |
| Body strong | 14 / 20 | Semibold |
| Caption | 12 / 16 | Regular |
| Section label | 12 / 16, maiúsculas | Semibold |
| Value | 16 / 24 | Regular |
| Mono | 16 / 24 | Regular |
| Code digit | 24 / 32 mono | Semibold |

### Espaço, raio, tamanhos

- Espaço 4 · 8 · 12 · 16 · 20 · 24 · 32 · 40 · 48 · 64.
- Raio 4 (chips) · 6 (campos, botões) · 8 (menus, cartões) · 12 (diálogos).
- Controlos 32 · 36 · 44 (autenticação). Ícones 16/20 px, Fluent System Icons (já no WPF-UI).
- Sidebar 200 px; margem de conteúdo 40 px (28 na janela compacta); formulários até 720 px.
- Nenhum texto abaixo de 12 px; nenhum alvo abaixo de 32 px.

### Estados e movimento

| Estado | Regra |
|---|---|
| Hover | superfície +1 degrau · 120 ms |
| Pressed | +2 degraus · sem escala |
| Focus | anel 2 px `focus/ring`, só teclado |
| Selecionado | `accent/subtle` + barra 2×16 px |
| Disabled | `text/tertiary`, sem hover |
| Entrar (menu, toast) | opacidade + 4 px · 160 ms |
| Camada (editor, diálogo) | 200 ms · sair 120 ms |

Sem blur de janela, sem escalas decorativas, tudo pelo `MotionPolicy`.

## 6. Componentes

- **Navegação**: `Sidebar`, `NavSection`, `NavItem`, `SidebarFooter`.
- **Página**: `PageHeader`, `SearchField` (+`Kbd`), `Toolbar`.
- **Ações**: `Button` (primary/secondary/ghost/destructive × 32/36/44 × default/hover/pressed/focus/disabled/busy), `IconButton`, `Menu`.
- **Formulários**: `TextField`, `PasswordField`, `Select`, `Checkbox`, `Toggle`, `Slider`, `SegmentedControl`, `CodeInput` (vazio/preenchido/foco/erro).
- **Conteúdo**: `EntryRow`, `DetailField`, `SecretField` (máscara, revelar com contagem, copiar), `FolderRow`, `DocumentTile`, `NoteListItem`, `Chip`.
- **Feedback**: `Toast`, `InlineNotice`, `EmptyState`, `LoadingState`, `ErrorState`, `ProgressBar`, `ConfirmDialog`, `LiveRegion`.

## 7. Ecrãs

1. Unlock — desbloquear · a desbloquear · erro · sessão expirada · atualizar a aplicação · criar cofre · confirmação diferente
2. MFA — a escrever · a verificar · código errado · confirmado · chave de recuperação (futuro)
3. Entradas (home) · 4. Pesquisa (resultados, sem resultados) · 5. Favoritos
6. Pastas (lista, dentro, mudar o nome) · 7. Detalhe (mascarada, revelada, copiada)
8. Criar/editar (nova, editar, rascunho) · 9. Gerador · 10. Notas · 11. Documentos
12. Backups (lista, restaurar) · 13. Importação (escolher, a importar, resultado)
14. Segurança (hub) · 15. Verificação em dois passos (desativada, inscrição, ativa)
16. Esta sessão · 17. Alterar password principal · 18. Chave de recuperação · 19. Definições
20. Estados: vazio · a carregar · erro · confirmação destrutiva · bloqueado · restauro incompleto

## 8. Diferenças face à UI atual

- Sidebar agrupada; sem breadcrumb nem barra de estado.
- Home: lista densa com detalhe à direita, em vez de grelha de cartões.
- Detalhe só de leitura antes de editar (hoje clicar abre o editor modal).
- Menos cartões: espaço e títulos em vez de molduras.
- Ecrã bloqueado sem cartão e sem gradientes fortes; MFA mínimo.
- Pastas numa só lista, sem ilustração nem alternância grelha/lista.
- Segurança como hub de linhas em vez de mural de cartões.
- Superfícies carvão em vez de azul-marinho; acento mais contido.

## 9. Melhorias de UX

- Encontrar e usar: Ctrl+K → Enter → Ctrl+Shift+C.
- Copiar diz quando a área de transferência é limpa.
- MFA submete ao 6.º dígito e aceita colar de uma vez.
- Revelar mostra a contagem dos 15 s.
- Um único botão primário por ecrã.
- Mensagens críticas onde a pessoa está a olhar.

## 10. Impacto na implementação WPF

- `VaultPalette.xaml` recebe os tokens; é partilhado com o Creator, que tem de ser verificado.
- WPF-UI 4.3 mantém-se; nenhuma biblioteca nova.
- Detalhe da credencial: view nova sobre comandos existentes; o view model distingue ver/editar.
- Home: `EntryRow` numa lista virtualizada; o `ResponsiveCardPanel` deixa de servir a home.
- Toasts: componente novo; `Status` continua a alimentar uma live region.
- Ctrl+K: entrada nova no `ShortcutCatalog`.
- Auto-submit MFA: evento no `DigitCodeBox`; `SubmitSecondFactorCommand` inalterado.
- `VaultMotion` (400–420 ms com blur) e o abanão de 380 ms ficam acima dos 120–200 ms: encurtar e tirar o blur.
- Testes: `PresentationTests` usa `FindName` em `WindowTitleBar`, `SearchBox`, `FavoritesPage`,
  `EditorLayer`, `CurrentMaster`, `SecretBox`, `RevealButton`, `RevealSurface`, `RevealedText`;
  `DigitCodeBoxTests` e `ShortcutsAndClipboardSettingTests` também tocam a UI.

## 11. Em risco de serem esquecidas

1. Faixa de restauro incompleto (sem fechar, em qualquer página).
2. Convite de integração com o Windows e «Não perguntar aqui».
3. Mensagem da expiração de 5 h. (Ao retirar a pen a aplicação fecha; não há ecrã a desenhar.)
4. Cópias temporárias por limpar e documentos incompletos.
5. Aviso do CSV em texto simples e conflitos na Importação.
6. Aviso ADR-0011 e aviso de capturas de ecrã na inscrição.
7. «Deixa em branco para manter a password atual».
8. Gerar password rápida no editor.
9. Renomear pasta e «Sem pasta».
10. Etiquetas.
11. Ativação única dos Documentos.
12. «O que o PocketVault não protege».
13. Chave de recuperação mostrada uma vez.
14. Bandeja (abrir, bloquear, sair).
15. Esc em cascata e foco preso no editor.
16. «A atualizar…» e o atraso de 175 ms dos botões ocupados.


---

## 12. Fase 2 — restantes ecrãs (ronda 3, por aprovar)

O fluxo principal da ronda 2 é a referência. Esta fase usa as mesmas peças (`docs/redesign/canvas/ds.mjs`)
e acrescenta só o que o resto da aplicação precisava: interruptor, controlo de deslizar, separadores,
menu, passos de assistente e diálogo genérico.

### 12.1 Ecrãs

| Ecrã | O que mostra | O que já existe por trás |
|---|---|---|
| Favoritos | A lista de Entradas filtrada, com a mesma pesquisa, hover e detalhe | `FavoritesViewModel.Scope = Favoritos` |
| Pastas | Lista com contagem, «Sem pasta», pesquisar, mudar o nome (diálogo), abrir → entradas da pasta | `CategorySummaries`, `RenameCategoryCommand`, `OpenCategoryCommand` |
| Gerador | Password, Copiar, Gerar outra; comprimento 8–64; maiúsculas, minúsculas, números, símbolos; «Mais opções»: evitar parecidos e comprimento exato 4–256; «Usar numa entrada» | `GeneratorViewModel` (4–256, `ExcludeAmbiguous`, `UseCommand`) |
| Notas | Lista + editor de superfície única, barra de formatação discreta, Guardar/Descartar explícitos, Eliminar no menu ⋮ | `NotesViewModel` e editor por blocos |
| Documentos | Lista (tipo, tamanho, data; estado só quando falta), pré-visualização, Exportar, Abrir fora, Substituir, Apagar, cópia temporária por apagar, diálogo «Abrir fora» com 3 respostas | `DocumentsViewModel`, `OpenOutsideDialog` |
| Backups | Último backup no topo, Criar backup, onde estão (com o aviso da pen e dos Documentos), lista com Restaurar, confirmação, erro recuperável | `BackupsViewModel` (`Latest`, `Location`, `Items`) |
| Importar | 4 passos — Origem, Ficheiro, Confirmar, Resultado — com rodapé fixo; formato não reconhecido; a importar com cancelar; repetidas substituíveis; linhas rejeitadas; aviso para apagar o CSV | `ImportViewModel`, `CsvVaultImporter` |
| Definições | Separadores Geral · Segurança · Sobre. Sem «Aparência»: não há nada configurável | `WindowsIntegrationViewModel`, `ShortcutCatalog` |
| Segurança | Password principal, verificação em dois passos (ativar em 2 passos com o aviso ADR-0011 antes; desativar), chave de recuperação (estado real), bloqueio automático e ao minimizar, limpeza da área de transferência, revelação fixa de 15 s | `SecurityViewModel`, `ChangeMasterPasswordAsync` |
| Estados globais | Bloqueio manual e automático, pen removida (≤ 2 s), operação em curso, erro recuperável, vazio, confirmação destrutiva, sucesso | `LockAsync`, `CompleteEmergencyLockUi`, `Status` |

### 12.2 Futuro — não implementado

Desenhado com contorno tracejado amarelo e a etiqueta «Futuro · não implementado». Nada disto tem
código por trás, e o protótipo nunca o apresenta como funcional:

- usar a chave de recuperação para entrar sem o telemóvel (MFA e Segurança);
- eliminar uma pasta;
- pré-visualizar as linhas antes de importar.

### 12.3 Decisões que precisam de aprovação

1. **Definições com separadores.** «Segurança» na sidebar abre Definições › Segurança; «Definições» abre Geral.
2. **Pastas.** «Nova pasta» explica que a pasta nasce ao guardar uma entrada; não cria nada sozinha.
3. **Importar.** A escolha da origem só adapta as instruções — o formato é detetado automaticamente. A confirmação, hoje um diálogo, passa a ser o passo 3.
4. **Definições aplicadas ao mudar.** O desenho não tem botão «Aplicar»; hoje o `ApplyCommand` existe e é explícito.
5. **Motivo do bloqueio.** «Bloqueado após 5 minutos sem uso» exige que a aplicação guarde porque bloqueou; hoje não guarda.
6. **Versão em Sobre.** A aplicação não mostra a versão em lado nenhum.
7. **Documentos em lista** em vez de grelha de cartões, com selos neutros (sem cor por tipo). A regra da última extensão mantém-se.
8. **Backups em linguagem comum.** «Backup» e datas por extenso; o nome do ficheiro sai da vista.
9. **Desativar dois passos com confirmação.** Hoje é imediato.
10. **Sem sombras.** Dicas, avisos e diálogos separam-se por contorno de 1 px; muda também o fluxo principal.

### 12.4 Estratégia para 910×480 (1366×768 a 150 %)

- A sidebar mantém o texto: os títulos dos grupos dão lugar a separadores e os itens baixam para 32 px.
- Barra de título de 32 px.
- O cabeçalho da página (título e ação principal) fica fixo; só o conteúdo faz scroll.
- Assistentes com o rodapé (Voltar/Continuar) sempre visível.
- Diálogos com cabeçalho e botões fixos e corpo com scroll.
- Unlock e MFA escondem o logótipo abaixo de 540 px de altura.
- Nenhuma letra abaixo de 12 px e nenhum alvo abaixo de 32 px.

**Requisito de implementação:** o `MinHeight="580"` da `MainWindow` tem de descer para **≤ 460** e o
`MinWidth="900"` para **≤ 880**; caso contrário a janela não cabe num portátil 1366×768 a 150 %.

### 12.5 Leveza

- Sem `BlurEffect` nem `DropShadowEffect` (o `VaultMotion` atual usa blur em 400–420 ms: sai).
- O único fundo translúcido é o escurecimento sob diálogos, um `SolidColorBrush` com alfa.
- Linhas de altura fixa (52/56 px) → `VirtualizingStackPanel` com reciclagem em Entradas, Favoritos, Pastas, Notas, Documentos e Backups.
- Animações só de estado, 120–200 ms, através do `MotionPolicy`.
- Sem imagens decorativas.

### 12.6 Limitações de WPF encontradas

1. **Documentos não virtualizam hoje.** A grelha usa `WrapPanel`, que não virtualiza; com centenas de documentos a árvore visual cresce por inteiro. A lista resolve.
2. **Editor de notas por blocos.** Cada bloco é um `TextBox`; notas longas criam árvores grandes, e virtualizar `TextBox` perde o cursor ao reciclar. Medir antes de decidir.
3. **Foco só com teclado.** WPF não tem `:focus-visible`; os templates próprios precisam de `IsKeyboardFocused` (e não `IsFocused`) para o anel não aparecer ao clicar.
4. **Ações no hover dentro de listas virtualizadas.** Os botões têm de viver no template com visibilidade por `IsMouseOver`/`IsKeyboardFocusWithin`, e continuar anunciáveis pelo leitor de ecrã.
5. **Avisos breves.** Não existe componente; é uma camada com temporizador e `AutomationProperties.LiveSetting`.
6. **`text-wrap: balance` não existe.** Títulos longos quebram de forma normal.
7. **Segoe UI Variable.** O WPF não usa os eixos variáveis; a família nomeada tem de ser verificada no Windows 10, com `Segoe UI` como alternativa.
8. **Interruptor, deslizar e separadores** existem no WPF-UI, mas com o aspeto do Fluent: exigem template próprio para seguirem estes tokens.
9. **Contorno de campos.** O `border/strong` fica abaixo de 3:1 contra o fundo; o campo identifica-se pelo rótulo e pelo preenchimento. É uma escolha consciente, a rever se um teste com utilizadores mostrar dificuldade.

### 12.7 QA da ronda 3

Renderizados 137 ecrãs no Edge em quatro tamanhos: 1180×720, 900×560 a 125 %, 1280×672 a 150 % e 910×480 a 150 %.

**Problemas encontrados e corrigidos**

- Gerador: o botão Copiar mostrava os dois ícones em simultâneo.
- Pastas: «Eliminar pasta» partia-se em duas linhas no menu.
- Documentos e Notas na janela compacta: o atalho «Ctrl K» comia o texto da pesquisa.
- Backups: «Onde estão» só aparecia depois de scroll; subiu para logo a seguir ao último backup.
- Importar: o foco estava na opção não escolhida e parecia haver duas selecionadas.
- Estados globais: a folha cortava a última linha.

**Interação testada no navegador**

- Gerador: Tab percorre Copiar → Gerar outra → Comprimento → interruptores → Mais opções; as setas mudam o comprimento e geram de novo; com todos os tipos desligados aparece o aviso e Copiar fica desativado; «evitar parecidos» exclui 0 O 1 l I; comprimento exato 120 aceite; Copiar → Copiado.
- Backups · restaurar: o foco começa em Cancelar; Tab e Shift+Tab ficam presos no diálogo; Esc cancela e devolve o foco ao botão que o abriu.
- MFA (ronda 2): escrita sequencial, Backspace, colar, erro, verificação, submissão ao 6.º dígito e perda de foco.

**Limites do QA:** é um navegador e não o WPF; a ferramenta entrega as teclas de forma assíncrona, por
isso o estado foi confirmado no fim de cada sequência e não a cada tecla.
