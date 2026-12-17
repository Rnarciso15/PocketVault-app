# Redesign WPF — fase 4 (Backups, Importar, Definições, Segurança)

Estado: **aprovada (2026-09-16).** Decisões fechadas e seguimento na Fase 4.1 (`docs/import-cancellation-fase41-20260916.md`). Branch local `redesign/wpf-fase-1-2`, a seguir ao fecho
da fase 3 (`c9e72df`). Sem push, sem tag, sem release; `RecoveryReleasePublicKey = ""` e
`ReleaseFeedEnabled = false` intocados. Baseline de comparação: `f4c8c09`.

Referência visual: a tela `docs/redesign/canvas/restantes.mjs` (secções 6–9), desenhada nos mesmos
tamanhos que os testes de render da WPF.

## Commits

| Commit | O quê |
|---|---|
| `a14d1fa` | Documentos: «A guardar…»/«A exportar…» nunca apareciam — o estado ocupado não estava ligado ao botão (regressão da fase 3, provada por teste) |
| `24f8170` | Backups no desenho aprovado |
| `ec78196` | Backups: o texto dos avisos passa à linha (cortava-se a 840 px) |
| `d32c35a` | Importar: Origem → Ficheiro → Confirmar → Resultado |
| `1c4e299` | Definições com separadores Geral · Segurança · Sobre |
| `0742155` | Segurança no desenho aprovado |

### Validação em Release (`0742155`, working tree limpa)

| Passo | Resultado |
|---|---|
| `dotnet build PocketVault.slnx -c Release` | sucesso, 0 erros, 1 aviso já conhecido (xUnit1025 em `TransitionsTests`) |
| PocketVault.UnitTests | 804 passaram, 0 falharam (eram 763) |
| PocketVault.IntegrationTests | 200 passaram, 0 falharam |
| PocketVault.Creator.UnitTests | 101 passaram, 0 falharam |
| PocketVault.Creator.IntegrationTests | 55 passaram, 1 ignorado (volume exFAT), 0 falharam |

## Backups

Confirmado no código antes de escrever o texto da página:

- «Criar backup» é um instantâneo `.pvbak` do `vault.db` — entradas, notas, definições e os metadados
  dos documentos. **O conteúdo de `data\documents` não entra.** A página diz isso, e diz a pasta.
- As cópias ficam em `backups\` ao lado da aplicação, portanto na pen: perder a pen pode levar os
  backups. A página diz isso também.
- Restaurar continua: confirmação (foco em Cancelar) → password principal → planos do
  `VaultRestoreCoordinator` → bloqueio. Antes, guarda-se sempre um `pre-restore-*.pvbak`.

A página mostra o último backup em linguagem comum («há 2 dias», data por extenso), «Onde estão», a
lista (sem nomes de ficheiro; «guardado antes de um restauro» para os automáticos) com «Restaurar…» no
hover e no foco, e os erros com o que fazer. Formato, cifra e retenção não mudaram.

## Importar

Quatro passos com rodapé fixo, por cima do importador de sempre:

- **Origem** só troca as instruções: `ImportColumnMap.TryDetect` continua a reconhecer Google e Apple
  pelo cabeçalho, venha de onde vier (há um teste que importa um CSV da Apple com «Google» escolhido).
- **Ficheiro**: arrastar ou escolher; o caminho nunca aparece, só o nome.
- **Confirmar**: o que vai acontecer. A pré-visualização do protótipo não existe e está marcada
  «Futuro · não implementado» — não se criou parser nem leitura extra.
- **Resultado**: aviso para apagar o CSV, contagens, repetidas substituíveis, linhas rejeitadas num
  expansível fechado, «Importar outro ficheiro».

Um formato não reconhecido (ou ficheiro vazio) só se descobre ao importar, como antes; a página volta
ao passo Ficheiro com o aviso. Nada novo fica em memória: as passwords das repetidas continuam a ser
relidas do ficheiro só na segunda passagem.

Testado: formato inválido, ficheiro vazio e só com cabeçalho, repetidas e substituição, linhas
rejeitadas, cancelar, sucesso, 5 000 linhas, e o teclado/foco entre passos.

## Definições

Separadores **Geral · Segurança · Sobre**; cada separador é uma secção do shell, portanto «Segurança» na
barra lateral e o separador são o mesmo sítio. Sem «Aparência».

- **Geral**: integração com o Windows (mudou de Segurança para aqui, com o mesmo comportamento —
  Integrar, Reparar, Remover com confirmação, atalho no Ambiente de Trabalho aplicado ao mudar, como já
  era) e os atalhos, lidos do `ShortcutCatalog` (a mesma tabela que o teclado usa).
- **Sobre**: a versão vem de `AssemblyInformationalVersion`, que `publish-portable.ps1 -Version` grava.
  Nunca escrita à mão. Uma compilação local sem `-Version` mostra o valor por omissão do SDK (1.0.0) e o
  commit curto.

## Segurança

Revisão funcional feita antes de mudar. O que existe e ficou:

- **Password principal** — agora num diálogo, pela mesma `ChangeMasterPasswordAsync` (só passou a
  devolver se ficou feita). Os campos limpam-se em qualquer resultado; o diálogo fecha se o cofre
  bloquear.
- **Verificação em dois passos** — ativar num diálogo em dois passos: primeiro o aviso da ADR-0011 (o
  segredo ainda não existe), depois QR, chave e código. Fechar a meio corre o Cancelar de sempre.
  **Desativar pede confirmação** (foco em Cancelar); a operação por baixo é a mesma.
- **Chave de recuperação** — o estado real: mostrada uma vez, ao criar o cofre; não há ver, gerar outra
  nem usar dentro da aplicação. «Usar a chave para entrar quando perdes o telemóvel» está marcado
  Futuro. Não se implementou nenhum fluxo de recuperação.
- **Bloqueio automático**, **bloquear ao minimizar**, **limpar a área de transferência** e **revelação
  fixa de 15 s** (não configurável).

Não se inventou lista de dispositivos, TOTP por credencial, recuperação adicional nem opções de cifra.

### Sem «Aplicar»: o que muda e o que não muda

Antes, escolher um valor não fazia nada até carregar em «Aplicar definições». Agora cada escolha corre
**exatamente o caminho do botão**: valida contra os valores aprovados, guarda no cofre e só depois
configura o bloqueio. Por isso:

- Não se aceita nada que o botão não aceitasse, e nada fica em vigor antes de estar guardado.
- Uma gravação de cada vez; escolhas seguidas gravam os valores mais recentes (a última ganha).
- **Diferença:** se a gravação falhar, a página volta aos valores em vigor. Com o botão, uma falha
  deixava à vista valores que não estavam a ser usados — e sair da página sem carregar em Aplicar
  também.
- Ler as definições do cofre ao desbloquear não as regrava.

A conclusão é que a semântica e a segurança são as mesmas; só desaparece o estado intermédio «escolhido
mas não aplicado».

## Tamanho mínimo

Todas as páginas novas foram desenhadas a 840 × 450 (e a 150 %). Nenhuma sobe o mínimo; o
`WindowMinimumSizeTests` continua em 840 × 450.

## Performance (A/B intercalado contra `f4c8c09`)

Mesma sessão, mesma máquina (plano de energia Silent, não alterado), hosts compilados do mesmo harness:
`host-base-fase3` (`f4c8c09`) e `host-f4` (`0742155`), alternados corrida a corrida, só cofres
sintéticos. Regra: «comprovada» quando os intervalos [mín–máx] não se sobrepõem e |Δ| ≥ 10 %; «sem
diferença» quando |Δ| < 5 %. Os tempos absolutos desta tarde são ~2× os da manhã da baseline (ver
`performance-baseline-pos-fase3`); o que vale é a comparação lado a lado. Brutos e scripts:
`PocketVault-Perf\results\fase4-ab.jsonl`, `fase4-features.jsonl` e `results\fase4\`.

### Guardrails

| Métrica | Antes | Depois | Leitura |
|---|---:|---:|---|
| RAM desbloqueado — privada (MB, 286) | 142 [140–143] | 142 [142–143] | sem diferença |
| CPU em repouso desbloqueado (% de um core) | 0,1 [0–0,1] | 0 [0–0,3] | igual (~0) |
| Animações sem fim com o cofre aberto | 0 | 0 | igual |
| Indicadores escondidos a animar (bloqueado/aberto) | 0 / 0 | 0 / 0 | igual |
| UI pós-desbloqueio — revelar → utilizável (ms) | 201 [198–215] | 201 [201–433] | sem diferença |
| Pesquisa, um resultado (ms, 286) | 30,5 [29,7–39,6] | 30,1 [26,9–30,1] | sem diferença |
| Pesquisa, um resultado (ms, 5 000) | 29,1 [22,8–31,3] | 29,2 [27,7–39,6] | sem diferença |
| Desbloquear — Confirmar → lista (ms) | 1 803 | 1 787 | sem diferença |

### Páginas da fase 4

| Métrica | Antes | Depois | Leitura |
|---|---:|---:|---|
| Abrir Backups (ms, morna) | 4,0 [3,4–4,7] | 5,5 [5,1–5,6] | **regressão comprovada** (+1,5 ms) |
| Abrir Importar (ms, morna) | 2,3 | 2,4 | inconclusivo (+0,1 ms) |
| Abrir Definições (ms, morna) | 2,5 | 2,6 | inconclusivo (+0,1 ms) |
| Abrir Segurança (ms, morna) | 6,0 | 5,4 | inconclusivo |
| Abrir Importar, 1.ª vez (ms) | 7,8 [4,6–9,8] | 3,2 [3,0–3,8] | **melhoria comprovada** |
| Abrir Definições, 1.ª vez (ms) | 2,8 [2,1–4,0] | 9,7 [9,3–10,3] | **regressão comprovada** (+7 ms, uma vez por sessão) |
| Abrir Backups, 1.ª vez (ms) | 20 [15–36] | 27 [20–28] | inconclusivo |
| Criar backup (ms, sintético) | 26,7 [19–30] | 30,0 [29–34] | inconclusivo |
| Listar backups (ms, 3 cópias) | 8,8 [5,7–10] | 14,4 [13,8–16,9] | **regressão comprovada** (+5,6 ms) |
| Importar 1 000 linhas sintéticas (ms) | 286 [186–428] | 300 [294–312] | sem diferença (+5 %) |

Leitura: as três regressões são de milissegundos de um dígito e não crescem com o cofre. Listar backups
recria as linhas não virtualizadas (limitadas pela retenção a menos de 20) e calcula as datas por
extenso; abrir Definições a primeira vez constrói os três separadores e as sete linhas de atalhos. Não
se otimizou nada: nenhuma passa de 10 ms e nenhuma está no caminho do desbloqueio ou da pesquisa.
Abrir entrada (−13 %) e Documentos (−13 %) saíram melhores, sem mudança de código nessas páginas —
variação da sessão, não mérito da fase.

## Problemas encontrados

1. **Importar — cancelar a meio é reportado como sucesso (anterior à fase 4, existe em `f4c8c09`).**
   `CsvVaultImporter.Rows` deixa de ler em silêncio quando o token é cancelado, por isso nunca há
   `OperationCanceledException` e o relatório sai com `Cancelled = false`. A página mostra «N entradas
   importadas · de M linhas» em vez de «Importação cancelada». Nada é perdido nem escrito a mais — só a
   mensagem está errada. **Corrigido na Fase 4.1.**
2. **Documentos** tinha perdido o texto de ocupado nos botões (corrigido em `a14d1fa`).
3. **Avisos** (`Pv.Notice`) com conteúdo explícito não herdam o estilo de texto do modelo; cortavam a
   840 px. Corrigido em Backups e Importar seguindo o padrão de Documentos.

## Decisões (fechadas na revisão)

1. **Pastas:** repor «A mudar…» enquanto a mudança de nome corre — feito na Fase 4.1.
2. **Importar:** sem confirmação duplicada; o passo Confirmar é a confirmação — feito na Fase 4.1.
3. **Importar:** fica «Importar outro ficheiro»; ficam de fora «Porque é que apagar pode não chegar» e
   «O que é importado».
4. **Backups:** sem botão Atualizar (atualiza ao entrar, «Tentar outra vez» no erro).
5. **Definições › Geral:** ficam «Reparar», a explicação da integração e os sete atalhos.
6. **Cancelar importação:** corrigido já, numa fase funcional isolada (Fase 4.1).
7. As pequenas regressões medidas em Backups e Definições são aceites, sem otimização.

## Segurança e sessão

Não se tocou em formato do cofre, AES-256-GCM, Argon2id, envelopes, chave de recuperação,
DeviceSecret/DPAPI, formato dos backups nem compatibilidade. Testes só com cofres e ficheiros
sintéticos; nenhum teste nem benchmark abriu a pen real.
