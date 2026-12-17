# «Criar backup» passa a criar o backup completo — desenho (2026-11-11)

Executa a decisão 3 do [ADR-0068](decisions/ADR-0068-decisoes-do-proprietario-g5-2026-11-11.md):
ligar o `.pvbak-full` ao botão **Criar backup** do Desktop. Não muda nenhum formato: o contentor,
o manifesto, a ordem dos membros e o restauro são os de [full-backup-design.md](full-backup-design.md)
e [vault-format.md](vault-format.md). O que muda é quem chama `FullBackupService` e o que a página
mostra. Por isso não há ADR novo nem migração.

## O que existia

| Peça | Estado antes desta fase |
|---|---|
| `FullBackupService.CreateAsync(VaultAccess, …)` | completo e testado, mas **nenhum código de produção o chamava** |
| `VaultRestoreService` / `VaultRestoreCoordinator` | já restauram `.pvbak` e `.pvbak-full` (farejam a magia), com password, integridade e marca de restauro incompleto |
| `BackupsViewModel.CreateAsync` | `IBackupService` → `SqliteBackupService` → só a base de dados |
| Lista de backups | só enumerava `*.pvbak`; um `.pvbak-full` não aparecia |
| Cartão «Onde estão» | dizia que os ficheiros dos Documentos «não entram» |

## Decisão

**O botão cria sempre um `.pvbak-full`.** Um cofre sem documentos produz um `.pvbak-full` só com a
base de dados (alguns centenas de bytes de manifesto a mais); um cofre com documentos leva-os.

Alternativas consideradas:

| Alternativa | Porque não |
|---|---|
| Completo só quando há documentos; `.pvbak` quando não há | O tipo do ficheiro mudaria sozinho no dia em que se importa o primeiro documento; dois caminhos de código, dois conjuntos de testes, duas retenções para manter sincronizadas; e a lista mostraria tipos diferentes para a mesma ação do utilizador. O ganho (poupar um manifesto de poucas centenas de bytes) não compensa. |
| Deixar ao utilizador escolher o tipo | Pergunta que o utilizador não tem como responder bem; a falha (esquecer os documentos) só se descobre no restauro. |
| Manter o botão como está e acrescentar outro botão | Deixa o caminho seguro menos visível do que o inseguro. |

Os `.pvbak` rápidos **continuam a existir** onde sempre existiram — backup antes de importar,
antes de migrar o esquema, antes de atualizar a sincronização, `pre-restore-*` — porque nesses
pontos o que interessa é um retrato da base de dados, rápido, a seguir ao qual vem uma operação que
os próprios documentos não alteram. O que muda é só o botão.

## Fluxo

```
Criar backup (botão)
 1. estimar: tamanho da base de dados + soma dos .pvdoc em data/documents   (sem chaves)
 2. se a estimativa passar de 512 MiB → perguntar, a dizer o tamanho e quantos documentos
 3. coordenador de operações (BackupCreate, grupo exclusivo com o restauro)
      └ sessão do cofre (RunWithAccess)  →  FullBackupService.CreateAsync(access, progress, token)
 4. verificar espaço livre antes de escrever o contentor; recusar com mensagem própria
 5. depois do sucesso: aplicar a retenção aos .pvbak-full; atualizar a lista
```

- **Espaço.** O retrato da base de dados já ocupa espaço; o contentor ocupa base + documentos.
  Depois do retrato, `FullBackupService` exige `base + documentos + folga` livres na pasta dos
  backups (a mesma folga do restauro, `FullBackupLimits.FreeSpaceHeadroomBytes`) e, se faltar,
  lança `InsufficientBackupSpaceException` antes de escrever o primeiro byte do contentor. Se o
  disco encher na mesma a meio, a escrita falha com `IOException` e o `finally` apaga o temporário.
- **Cancelamento.** O botão ganha **Cancelar** enquanto corre. O token passa por todo o caminho
  (`Task.Run` do retrato, escrita membro a membro, releitura de verificação). Cancelar apaga o
  temporário e o retrato; o cofre não é tocado (o retrato é uma leitura). O bloqueio do cofre
  (manual ou automático) revoga a sessão e cancela da mesma maneira.
- **Nomes.** Os existentes: `backup-<guid>.pvbak-full`. Sem data nem nomes de documentos no nome
  do ficheiro (ADR-0014). Temporários: `.backup-<guid>.pvbak-full.tmp` e `….db.tmp`, ocultos.
- **Integridade.** `FullBackupService` já relê o que escreveu e confere todos os SHA-256 antes de
  mover o ficheiro para o nome final. O restauro continua a pedir a Master Password e a verificar
  tudo como antes (não é alterado).
- **Documentos em falta no momento do backup.** O serviço já leva tudo o resto e devolve a lista
  (`MissingAtBackupTime`). A página diz **quantos** ficaram de fora, num aviso persistente, e
  nunca os nomes: nomes de documentos são metadados cifrados e não vão para o texto de estado.

## Lista, tipo, tamanho e retenção

- `SqliteBackupService.ListAsync` passa a enumerar `*.pvbak` **e** `*.pvbak-full`. Os restantes
  chamadores da lista são só a página de Backups; as migrações e o kit de recuperação filtram por
  extensão e não mudam.
- `BackupDescriptor.IsFull` (derivado da extensão). Cada linha diz o tipo e o tamanho:
  «Completo · 12,4 MB · a mais recente» ou «Só a base de dados · 432 KB».
- **Retenção.** A política é a que já existe (10 mais recentes, um por dia nos últimos 5, um por
  semana nas últimas 4), extraída para uma função partilhada, e aplicada **separadamente** a cada
  tipo. Um `.pvbak-full` só entra na contagem — e só pode ser apagado — se passar uma validação
  estrutural barata (magia, manifesto, tamanhos dos membros contra o comprimento do ficheiro);
  ficheiros inválidos ou alheios ficam intactos e não ocupam vaga. `pre-restore-*` continua fora.
- **Consequência de espaço, dita ao utilizador:** com documentos grandes, até ~19 backups
  completos ocupam ~19 vezes o acervo. A página mostra o tamanho que um backup novo vai ocupar, e
  o Help diz-o. Rever os números da retenção por tipo é um follow-up possível, não uma decisão
  tomada aqui.

## Apresentação

- Painel de progresso (como o da importação CSV): `ProgressBar` `Pv.ProgressBar`
  (`AutomationProperties.Name`, `LiveSetting=Polite` no texto), `BusyIndicator` (que já respeita
  a `MotionPolicy`) e botão **Cancelar** com nome acessível. A barra não anima por conta própria;
  só avança com o progresso real.
- Linha «Um backup novo ocupa cerca de X, com N documentos.» na página, atualizada com a lista.
- Cartão «Onde estão» passa a dizer o que o backup leva: entradas, notas, definições **e os
  ficheiros dos Documentos**, encriptados. Mantém o aviso de que vive no mesmo computador.

## Fora do âmbito (não feito, por decisão)

- `pre-restore-*` continua a ser uma cópia rápida só da base de dados.
- Sem copiar o backup para fora do computador, sem agendamento, sem nuvem.
- Sem alteração à retenção dos `pre-restore`.
