# Release candidate 0.5.0 — o artefacto que vai ser validado e publicado

**Um artefacto só.** O que for validado fisicamente é exatamente o que for publicado. Se alguma
correção for precisa depois da validação, **este candidato deixa de valer**: gera-se outro e
repete-se a validação relevante. É por isso que existe um número de identidade.

Já aconteceu quatro vezes — três por defeito e uma por substituição — e estão todas registadas em baixo.

## Identidade

| | |
|---|---|
| Commit | `8bc4053` — carimbado dentro dos binários (`ProductVersion` = `0.5.0+8bc4053…`) |
| Versão | 0.5.0 (`FileVersion` 0.5.0.0) |
| Artefacto | `artifacts/rc-0.5.0/creator/` — Creator autónomo win-x64 com a distribuição PocketVault assinada lá dentro |
| Ficheiros | 890 |
| Bytes | 347 810 325 |
| **Identidade** | `DE96BA9AEBA835C7B9D26206A6B9AFEF14BEE235A00CB3D6DD07334D368DFF33` |
| Lista completa | `artifacts/rc-0.5.0/RC-0.5.0.sha256` |

A identidade é o SHA-256 da lista `sha256␣␣caminho` de todos os 890 ficheiros, ordenada por
caminho e unida por `\n`. Reproduz-se com o comando que a gerou; qualquer byte diferente em
qualquer ficheiro muda-a.

**A pasta `artifacts/` não está no repositório** (está no `.gitignore`), e é deliberado: 347 MB
de binários não pertencem ao histórico. O que fica versionado é este documento, com a identidade
— que é o que permite provar, depois, que o publicado é o validado.

## Os candidatos anteriores, e porque é que morreram

| Identidade | Commit | Porquê |
|---|---|---|
| `EE79579E…41C8` | `a38b7ce` | `DocumentContentStore.Sweep` existia, estava testado, e nenhum caminho da aplicação o chamava: apagar, substituir ou restaurar deixava `.pvdoc` cifrados a ocupar espaço indefinidamente |
| `CD2657AC…51C2` | `f4813a3` | Dois defeitos de comunicação na ativação do Cofre de Documentos: a falha só aparecia na barra de estado, e um cofre bloqueado a meio desaparecia por inteiro no `catch { }` do `AsyncRelayCommand` |
| `4002BE2C…BB16` | `8dadb14` | **Restaurar uma cópia pela interface nunca conseguia concluir.** Bloquear o cofre cancelava o token do próprio restauro, e a base de dados nunca era substituída |
| `C83388E7…7CB5` | `fe1a3b7` | **Superado, não reprovado.** Foi o candidato contra o qual o Bloco 0 foi provado, e cumpriu esse papel. Saiu por não trazer os redesigns das Notas (`e629f00`) e dos Documentos (`8bc4053`) |

Os três primeiros morreram antes de qualquer validação física. O quarto carregou o Bloco 0 até
ao fim e foi substituído, não reprovado. As cópias de referência dos quatro continuam
em `C:\Users\<user>\PocketVault-RC\`, cada uma com um `INVALIDADO.txt` ao lado. Não se validam,
não se correm, não se publicam. Ficam porque o registo do que se recusou tem valor.

### Cópia de referência — 2026-09-10

Porque o candidato só existia num sítio, e um sítio que está dentro de uma árvore de trabalho
com um `.gitignore` — um `git clean -xdf` distraído apagava-o, e reconstruir dá **outro**
artefacto com outra identidade.

```
C:\Users\<user>\PocketVault-RC\rc-0.5.0-DE96BA9A\creator\        (890 ficheiros, cópia byte a byte)
C:\Users\<user>\PocketVault-RC\rc-0.5.0-DE96BA9A\RC-0.5.0.sha256
```

Copiada sem reconstruir nada. A identidade foi recalculada nos dois sítios com o mesmo
algoritmo, e as duas dão `DE96BA9A…FF33`. A cópia foi ainda verificada de forma independente do
hash, pelo próprio Creator: *Verified 485 PocketVault files for PocketVault-0.5.0*.

**O que isto protege e o que não protege.** Protege de a árvore de trabalho ser limpa, do
`artifacts/` ser reconstruído por cima, e de a pasta do projeto desaparecer. **Não protege de
uma avaria do disco**: as duas cópias estão no mesmo volume, que é a única coisa disponível sem
tocar em unidades removíveis. Se quiseres uma cópia fora deste disco, é uma decisão à parte.
## Como foi construído

```powershell
# 1. A aplicação
scripts\publish-portable.ps1 -OutputPath artifacts\rc-0.5.0\app -Version 0.5.0

# 2. O Creator
dotnet publish src\PocketVault.Creator.App\PocketVault.Creator.App.csproj `
  -c Release -r win-x64 --self-contained true -o artifacts\rc-0.5.0\creator -m:1 `
  /p:PublishSingleFile=false /p:PublishTrimmed=false /p:PublishReadyToRun=false `
  /p:DebugType=None /p:DebugSymbols=false `
  /p:VersionPrefix=0.5.0 /p:AssemblyVersion=0.5.0.0 /p:FileVersion=0.5.0.0 /p:InformationalVersion=0.5.0

# 3. A distribuição assinada, dentro do Creator
dotnet run --project tools\PocketVault.Creator.ReleaseTool -c Release -- `
  --creator artifacts\rc-0.5.0\creator --pocketvault artifacts\rc-0.5.0\app `
  --release-id PocketVault-0.5.0 --key-id pocketvault-release-2026-09 `
  --certificate-thumbprint 1B256C66C08FEFE641BB91B7D155223358865F8A

# 4. Conferência: o Creator verifica a sua própria distribuição
dotnet run --project tools\PocketVault.Creator.ReleaseTool -c Release -- `
  --creator artifacts\rc-0.5.0\creator --key-id pocketvault-release-2026-09 --verify-only true
# -> Verified 485 PocketVault files for PocketVault-0.5.0.
```

O passo 3 verifica a assinatura contra a chave pública fixada **antes** de escrever seja o que
for: se a privada não correspondesse à fixada, não sairia nada da ferramenta. Foi assim que a
chave órfã apareceu da primeira vez.

## Qual das duas cópias se corre

| | |
|---|---|
| `artifacts\rc-0.5.0\creator\` | **a que se corre.** Toda a validação física sai daqui |
| `C:\Users\<user>\PocketVault-RC\rc-0.5.0-DE96BA9A\creator\` | **a referência.** Não se executa, não se abre no Explorador, não se toca |

Executar o Creator não escreve nada ao lado dele: o único caminho que o faria é o do
auto-update, e com `ReleaseFeedEnabled = false` ele não corre. Mas a identidade de uma pasta
pode derivar sem ninguém decidir nada — um `desktop.ini` criado pelo Explorador, uma cache de
miniaturas, um ficheiro posto em quarentena pelo antivírus. Ter uma cópia que nunca é aberta
por nada tira essa possibilidade do caminho.

**Antes de publicar**, recalcula-se a identidade da **referência** e compara-se com
`DE96BA9A…FF33`. É essa que vai para a release.
## O que a validação física tem de cobrir

Tudo a partir de `artifacts/rc-0.5.0/creator/`, e de mais nada.

### 1. Creator, com as duas pens

- [ ] O Creator abre e lista as unidades removíveis.
- [ ] Atualizar a lista com uma pen a ser ligada e outra removida não estoira nem baralha a
      seleção (era o defeito da lista de unidades).
- [ ] Preparar a **pen A**. Confirmar que a pen fica com o launcher visível e o resto oculto.
- [ ] Preparar a **pen B**, com a primeira ainda ligada.
- [ ] Repetir a preparação sobre uma pen já preparada (atualização no sítio).

### 2. PocketVault, na pen preparada pelo Creator

- [ ] Criar um cofre. Confirmar que aparece «A criar cofre…» e que demora alguns segundos.
- [ ] Guardar a chave de recuperação.
- [ ] Criar entradas, uma nota, e confirmar o tempo de vida da área de transferência.
- [ ] **Ativar Documentos**: confirmar que o aviso diz que o formato muda e que versões antigas
      deixam de abrir, e que pede a Master Password.
- [ ] Importar um PDF e uma imagem. Confirmar a pré-visualização da imagem.
- [ ] Exportar um documento. Confirmar o aviso de texto em claro e o diálogo de destino.
- [ ] Abrir um documento fora. Confirmar o aviso de três respostas e que a cópia temporária
      desaparece depois de fechar o programa.
- [ ] Tentar abrir fora um `.exe` guardado no cofre: tem de recusar e sugerir exportar.
- [ ] Criar um `.pvbak-full`, restaurá-lo numa pen limpa, e confirmar que passwords, notas e
      documentos voltam todos.
- [ ] **Apagar um documento e confirmar que o ficheiro sai da pen.** `data\documents\` deve
      ficar sem o `.pvdoc` correspondente — é o varrimento imediato.
- [ ] **Substituir o conteúdo de um documento** e confirmar que fica **um** `.pvdoc` e não dois.
- [ ] **Recuar com um `.pvbak-full`**: importar um documento novo depois de uma cópia, restaurar
      essa cópia, e confirmar que a aplicação **pergunta antes** com a contagem, que diz no fim
      quantos apagou, e que o `.pvdoc` do documento mais recente desapareceu da pen.
- [ ] Confirmar que nenhuma destas operações deixa a aplicação lenta ou presa ao desbloquear —
      o varrimento por sessão corre em segundo plano e não deve notar-se.

### 3. EmergencyLock

- [ ] Com o cofre aberto e uma password copiada, **retirar a pen fisicamente**.
- [ ] Confirmar que a aplicação fecha e que a área de transferência é limpa.
- [ ] Repetir **durante uma importação de documento grande** — é o caso que o orçamento de saída
      passou a cobrir e que antes deixava o watchdog a fazer o trabalho.
- [ ] Repetir **imediatamente a seguir a desbloquear**, sem fazer mais nada — é a janela em que
      o varrimento de órfãos pode estar a correr em segundo plano. Trabalho não essencial, que o
      encerramento cancela; é o tipo de coisa que se prova com a pen na mão.
- [ ] Voltar a ligar a pen e confirmar que o cofre abre, que não ficaram `.partial` nem pastas
      `.open/` nem `.restore-…`.

### 4. Compatibilidade, que é o aviso das notas

- [ ] Abrir o cofre **já com Documentos ativados** usando a 0.4.14. Confirmar que recusa, que a
      mensagem é genérica, e que o cofre continua bom quando reaberto na 0.5.0.

## Depois da validação

Se tudo passar: publicar **este** artefacto, sem reconstruir. Antes de publicar, correr outra vez
o passo 4 e comparar a identidade acima.

Se algo falhar: corrigir, **gerar um candidato novo com nova identidade**, e repetir pelo menos a
parte da validação que a correção possa ter afetado. Um candidato corrigido não herda a validação
do anterior.

## Política da rede de segurança durante a validação — 2026-09-10

A cópia de segurança tirada **antes** da atualização da NARCISO_WORK não é um ficheiro
temporário do teste. É a rede de segurança, e só deixa de o ser quando existir outra rede
igualmente provada. A regra, por ordem:

1. **Antes de tocar na pen** — backup com a versão instalada, duas cópias fora da pen:
   - `C:\Users\<user>\PocketVault-Teste\backup-prova\` — a cópia-mestra. Nenhuma aplicação lê ou
     escreve nesta pasta.
   - `C:\Users\<user>\PocketVault-Teste\app-0.5.0\backups\` — a descartável, que é a que a
     aplicação de teste vê. Fica separada porque `SqliteBackupService.PruneRetention` **apaga**
     ficheiros nessa pasta (10 recentes + 5 diários + 4 semanais); a cópia-mestra nunca pode
     estar ao alcance dessa poda.
2. **Prova** desse backup: restauro num cofre descartável e verificação (Bloco 0).
3. Atualização da pen e restante validação física.
4. **Depois da atualização** — backup novo com a versão nova, copiado para fora da pen.
5. **Prova** do backup novo, com o mesmo critério do ponto 2.
6. **Só então** o backup antigo passa a substituído e elegível para remoção.

Enquanto o passo 5 não estiver feito, o backup antigo fica. Não se apaga «porque a validação
correu bem» — a validação da aplicação não é a prova do backup que a substitui.

Nota sobre o backup antigo: é um cofre **esquema 1**. Restaurá-lo depois da ativação dos
Documentos devolve o cofre ao estado anterior a esse dia, incluindo à compatibilidade com a
0.4.14. Os `.pvdoc` importados entretanto ficam na pen sem nada que os referencie — cifrados e
ilegíveis, mas a ocupar espaço, porque o varrimento de órfãos ainda não é chamado por nenhum
caminho da aplicação (ver `roadmap.md`, dívida para depois da 0.5.0).

## A instalação de teste, e como se prova que é o candidato

O Bloco 0 corre em `C:\Users\<user>\PocketVault-Teste\app-0.5.0\`, que é a **carga PocketVault
do candidato** — os 485 ficheiros que o Creator escreve numa pen — e não o Creator.

| | |
|---|---|
| Ficheiros | 485 |
| Bytes | 192 134 712 |
| **Identidade da carga** | `07E3591B36F1BE4BF52BE6881731335AE41609EE309409659BF5451A32CAB86F` |
| `ProductVersion` | `0.5.0+8bc40539f63dc66396f54eb0e2e613231ae20a45` |

Calculada com o mesmo algoritmo da identidade do candidato, sobre `artifacts/rc-0.5.0/app/` e
sobre a pasta de teste: **as duas dão o mesmo número**. A pasta `backups/` fica de fora da
conta, que é onde vivem os ficheiros do teste e não a aplicação.

**A prova que interessa mais** não é essa, é a outra: os 485 ficheiros foram conferidos um a um
contra `distribution/PocketVault/PocketVault.distribution.json` — tamanho e SHA-256 — e os 485
conformam. Esse manifesto é o que a assinatura ECDSA cobre e o que o Creator verifica antes de
escrever seja o que for numa pen. Portanto o que está a ser testado em `C:` é, byte a byte, o
que o Creator vai instalar na pen.

### Como isto se estragou uma vez, e o que fazer a seguir

Ao atualizar a pasta para o `4002BE2C` com a aplicação de teste **ainda a correr**, o Windows
recusou substituir os quatro ficheiros que o processo tinha abertos — `PocketVault.App.dll`,
`PocketVault.App.exe`, `PocketVault.Core.dll` e `PocketVault.Infrastructure.dll`. Ou seja,
exatamente os que levam o código. Ficaram 481 ficheiros novos e 4 antigos: framework do
candidato novo, PocketVault do antigo, e nenhum erro visível a dizê-lo.

**Fechar a aplicação antes de atualizar não chega como regra: a regra é conferir depois.** A
verificação contra o manifesto assinado apanha esta mistura de imediato, e é barata.

**E aconteceu outra vez, por um teste de bloqueio errado.** Da segunda vez perguntei ao sistema
se a pasta estava em uso abrindo `PocketVault.App.exe` com `FileAccess.Read` e `FileShare.None`.
Passou, e concluí que não havia nada a correr — mas uma aplicação .NET em execução **não**
tranca o apphost para leitura; o que ela tranca são `coreclr.dll`, `clrjit.dll` e `hostfxr.dll`,
e tranca-os para **escrita**. A pergunta certa é a que a substituição vai fazer:

```powershell
[System.IO.File]::Open("reclr.dll", "Open", "ReadWrite", "None")
```

Se isto lança, há uma aplicação a correr dali e o `robocopy` vai deixar a pasta a meio — 402 de
485, com os quatro assemblies do PocketVault entre os que faltam. O `robocopy` culpa a origem na
mensagem (`ERROR 32 ... Copying File <origem>`), o que faz perder tempo a olhar para o lado
errado.

## Bloco 0 — PROVADO, 2026-09-10

O backup do cofre real restaura. Provado em duas camadas, e a segunda é a que conta.

**Nos dados:** o `vault.db` que aterrou tem o `vaultId` do backup (`482FE835…`), **286 entradas**
— as mesmas que o ficheiro continha —, integridade SQLite `ok`, e a cópia dos dados anteriores
ficou guardada como `pre-restore-*.pvbak`, que era a promessa do diálogo de confirmação.

**Na aplicação:** as oito verificações funcionais passaram — desbloqueio com a Master Password
real, 286 entradas visíveis, entradas abertas ao acaso e conferidas, Favoritos, Categorias e
definições como estavam, e nenhum aviso, erro ou faixa no topo.

**O que o Bloco 0 não prova, e não devia:** que o fator de dispositivo sobrevive a mudar de
computador — não sobrevive, e é desenho (`%LOCALAPPDATA%`, DPAPI). O que o `.pvbak` garante é a
Master Password e a chave de recuperação.

**A cópia-mestra em `C:\Users\<user>\PocketVault-Teste\backup-prova\` continua intocada**, e fica
assim até existir um backup novo — feito depois da atualização da NARCISO_WORK — e também
provado. Ver a política de rotação acima.

### Cobertura do Bloco 2 ganha por acidente

O cofre restaurado foi levado para lá do que o Bloco 0 pedia: os Documentos foram ativados e um
ficheiro de 17,8 MB importado. `schema_version` 2, uma linha em `migrations`, uma em `documents`
e o `.pvdoc` no dispositivo. A ativação persiste e a importação conclui — na aplicação, e não
num teste. É a melhor prova que há de que `8dadb14` fechou o que tinha sido relatado.

## Pasta de teste apta para o Bloco 2 — 2026-09-11

`C:\Users\<user>\PocketVault-Teste\app-0.5.0\` contém a carga do `DE96BA9A`, conferida contra o
`PocketVault.distribution.json` assinado: **485 conformes, 0 diferentes, 0 em falta, 0 a
mais**. Os quatro assemblies do PocketVault conferidos um a um, `ProductVersion`
`0.5.0+8bc4053…`, e a identidade da carga igual em `artifacts/rc-0.5.0/app/` e na pasta.

### E um terceiro deslize ao atualizar, que também fica escrito

A primeira tentativa desta atualização correu `robocopy /MIR` **sem excluir** `data\` e
`backups\`. Para o `/MIR`, tudo o que não está na origem é «extra» e apaga-se: o log regista
oito linhas `*EXTRA`, e com elas foram o cofre de teste restaurado, o seu documento, o `.pvbak`
copiado e o `pre-restore`. Estavam salvaguardados antes da cópia, foram repostos, e cada um
confere byte a byte com a salvaguarda. **A cópia-mestra em `backup-prova\` nunca esteve em
risco** — vive fora da pasta que se espelha, que é exatamente porque vive lá.

**A regra que sai disto:** espelhar uma instalação que tem dados é `/MIR` com `/XD data backups`,
e nunca `/MIR` sozinho. Salvaguardar antes continua certo, mas é a rede e não o método.

## Bloco 2, Parte A — ENCERRADA com ressalva, 2026-09-11

No cofre restaurado real (`PocketVault-Teste\app-0.5.0`, `DE96BA9A`): desbloqueio, Notas,
Documentos, importar, exportar, abrir fora, substituir, apagar e lock/unlock — **OK na
aplicação**. O redesign das Notas e dos Documentos fica validado funcionalmente.

Verificado no disco, no fim:

| | |
|---|---|
| `data\.open\` | não existe — sem resíduo |
| `.partial` | 0 |
| `.pvdoc` / linhas `documents` | 1 / 1 — sem órfãos |
| Entradas | 286, intactas |
| Esquema | 2 · integridade `ok` · `vaultId` `482FE835…` |
| Nota `teste-bloco-2` | persistida |

**Ressalva — não provado fisicamente nesta execução:** que a substituição muda o `contentId`.
O documento substituído foi depois apagado, e as fotografias de antes e depois não foram
tiradas. O comportamento continua coberto pelo teste automatizado
`ReplacingContentMintsANewContentIdSaltAndKeyAndKeepsTheDocument`. Decisão do dono do
projeto: **não bloqueia o candidato**.

**Questão em aberto, sem bloquear:** o estado final tinha **1** documento (o original,
`57e20f90…`), e a conta esperada era **2** — original, mais dois importados, menos um apagado.
Explica-se sem defeito se os dois importados foram apagados no fim; seria defeito se uma das
importações não tivesse persistido. A Parte B fotografa cada importação no cofre descartável, o
que responde à segunda hipótese de forma independente.

## Validação final simplificada — decisão de 2026-09-11

A Parte B do Bloco 2 é **abandonada** por decisão do dono do projeto, e a validação física que
falta fica reduzida a isto, por esta ordem, sem testes manuais fora da lista:

1. **Bloco 4 — compatibilidade**, só com o cofre descartável: a 0.4.14 recusa um cofre em
   esquema 2, e o cofre continua íntegro ao voltar à 0.5.0.
2. **Bloco 1 — Creator na NARCISO_WORK**: atualizar a pen para o `DE96BA9A`, sem reconstruir;
   abrir o cofre real e confirmar as 286 entradas.
3. **Backup novo e provado** com a versão atualizada. Só depois a cópia em `backup-prova\`
   deixa de ser a rede de segurança.
4. **Bloco 3 — EmergencyLock**, os três cenários físicos, só depois do backup novo provado.
5. **Publicação**, só se tudo passar: cerimónia da chave de recuperação,
   `RecoveryReleasePublicKey`, `ReleaseFeedEnabled`, push, tag e publicação do **mesmo**
   `DE96BA9A`.

**O que fica fora e deve ser dito:** a primeira ativação dos Documentos com a password errada, o
`.pvbak-full`, o recuo com restauro e a recusa do Abrir fora a um `.exe` não são exercitados
fisicamente neste candidato. Têm cobertura automática — `CandidateFlowReproduction`,
`FullBackupRestoreTests`, `DocumentsPresentationTests` — e o recuo com restauro corre de ponta
a ponta em `ABackupRestoresThroughThePageWithTheRealLockInTheMiddle`.

**Registo do que aconteceu depois do B1:** o PocketVault do cofre atual continuava aberto, e as
operações seguintes caíram nele e não no descartável. O documento original foi substituído ou
reimportado, houve duas importações novas, um Abrir fora de um ficheiro pessoal — cuja cópia
em claro a própria aplicação apagou —, e por fim os três documentos foram apagados. O cofre
ficou coerente: 0 linhas e 0 `.pvdoc`, sem órfãos, integridade `ok`, 286 entradas e a nota
intactas. O conteúdo do documento original não volta de nenhum backup, porque os `.pvbak`
existentes são só da base de dados.

## Bloco 4 — SALTADO por decisão, 2026-09-11

Não corrido fisicamente. A garantia de que a 0.4.14 recusa um cofre em esquema 2 fica **provada
por leitura, e não por execução**: o código de `3c0e1b09` — pai direto do tag `v0.4.14-alpha`,
sem alterações em `src/` entre os dois — tem, em `VaultHeaderContextCodec.cs:32`,
`if (header.FormatVersion != CryptoEnvelope.CurrentVersion || header.SchemaVersion != 1) throw`.
Uma cópia verificada da 0.4.14 (485/485 contra o seu manifesto assinado) ficou em
`C:\Users\<user>\PocketVault-Teste\app-0.4.14\` para quando se quiser correr o teste.

O risco que isto deixa é pequeno e está delimitado: afeta só quem **ativar os Documentos** e
depois abrir o cofre numa 0.4.14. O cofre real não vai ativar os Documentos, portanto fica em
esquema 1 e continua a abrir na 0.4.14.

## Rede de segurança antes de atualizar a NARCISO_WORK — 2026-09-11

Antes de o Creator tocar na pen, o que ela tinha foi copiado para
`C:\Users\<user>\Desktop\PocketVault-antes-da-0.5.0\` (local, fora de qualquer sincronização):

| | |
|---|---|
| `pen\` | `PocketVault\` (a 0.4.14, o cofre e os backups), `PocketVault-Creator\`, `PocketVault-Creator-0.4.14\`, os dois atalhos e o `.pvc-operation.lock` — **2274 ficheiros** |
| `origem-E.sha256` | impressão digital de cada ficheiro tirada **na pen**; a cópia confere **2274/2274**, 0 diferentes, 0 em falta, 0 a mais |
| `pen\PocketVault\data\vault.db` | o cofre real no estado atual: integridade `ok`, **286 entradas**, esquema 1, `vaultId` `482FE835…` |
| `backup-provado\` | o `.pvbak` do Bloco 0, hash `23B58470…`, igual à cópia-mestra |
| `LEIA-ME - como voltar atras.txt` | os passos para repor a pen como estava |

Os atributos Oculto foram preservados na cópia, portanto repor é copiar de volta sem mais nada.
Não foi tirado um `.pvbak` novo antes da cópia; não é preciso, porque o próprio `vault.db` foi
copiado e conferido. A cópia-mestra em `backup-prova\` continua a ser a rede de segurança
**provada**, até existir um backup novo e provado da versão atualizada.

## Bloco 1 — Creator na NARCISO_WORK: FEITO, 2026-09-11

A pen foi atualizada pelo Creator do candidate, corrido a partir de
`artifacts\rc-0.5.0\creator\` depois de a sua identidade ter sido reconfirmada como
`DE96BA9A…FF33` e de o próprio Creator ter verificado a distribuição (*Verified 485*).

O que se sabia antes de carregar no botão, lido do código e da cópia da pen:

| | |
|---|---|
| Instalação na pen | 0.4.14, assinada com `pocketvault-release-2026-01`, com uma marca de dono válida → reconhecida e não bloqueada |
| Chaves que o Creator aceita | `2026-09` (operacional) e `2026-01` (antiga), as duas fixadas com a chave pública real |
| Versões | `0.4.14.0` → `0.5.0.0`: **Atualizar**, e não Reparar nem regressão de versão |
| O que podia ser apagado | só ficheiros do manifesto assinado da 0.4.14 que já não existem na 0.5.0; o cofre nunca esteve num manifesto |

Resultado reportado pelo dono do projeto: **correu tudo bem**. A rede de segurança
de antes da atualização está no Ambiente de Trabalho e verificada (ver a secção anterior).

**Por fazer, por esta ordem:** pôr na pen o Creator do candidate — não há auto-instalação, é
uma cópia manual verificada pela identidade —; criar e provar um backup novo com a versão
atualizada; e só então o Bloco 3.

### O Creator da pen passou a ser o do candidate — 2026-09-11

O Creator não sabe instalar-se a si próprio, portanto foi uma cópia manual de
`artifacts\rc-0.5.0\creator\` para `E:\PocketVault-Creator-0.5.0\`, a seguir a convenção que já
lá estava. A pasta ficou oculta e o atalho `E:\PocketVault Creator.lnk` passou a apontar para
o executável novo.

**Verificação feita na própria pen**, com o mesmo algoritmo da identidade do candidate:
890 ficheiros, identidade `DE96BA9AEBA835C7B9D26206A6B9AFEF14BEE235A00CB3D6DD07334D368DFF33`.
É byte a byte o candidate. Antes da cópia, a origem foi reconfirmada como `DE96BA9A` depois de
o Creator ter corrido a partir dela, para não levar para a pen uma deriva.

As pastas antigas `PocketVault-Creator-0.4.14\` (`1.0.0+3c0e1b09`, a que o atalho usava) e
`PocketVault-Creator\` (`1.0.0+add01276`, esquecida) **ficaram na pen**, para se poder voltar
atrás. Removê-las é uma decisão à parte.

## O cofre real passou a esquema 2 — 2026-09-11, 01:46:57

O backup tirado na pen já com a 0.5.0 (`backup-0ef5b71a…pvbak`, 258 048 bytes, criado às
07:12:03, hash `3E445A93…`, igual na pen, na cópia-mestra nova e na pasta de prova) mostra:

| | |
|---|---|
| Integridade | `ok` |
| Entradas | **286** — fecha o critério do Bloco 1: o cofre real abriu na 0.5.0 com tudo |
| Esquema | **2**, migração registada às `2026-09-11T00:46:57Z` (01:46:57 hora local) |
| Documentos | 1 linha |
| `vaultId` | `482FE835…`, o mesmo |

**Os Documentos foram ativados no cofre real e um ficheiro foi importado**, cerca de quinze
minutos depois da cópia de segurança do Ambiente de Trabalho (01:31) e depois da atualização
pelo Creator. Ficou registado antes, como decisão do dono do projeto, que os Documentos não
iam ser usados no cofre real — por isso isto fica escrito como um facto, e não como um passo
planeado.

**Consequências, as três definitivas:**

- A 0.4.14 deixa de abrir este cofre. É exatamente o aviso que abre as notas de lançamento.
- A rede de segurança do Ambiente de Trabalho é de **antes** da ativação. Voltar atrás com ela
  repõe o cofre das 01:31 em esquema 1 e perde tudo o que mudou depois, incluindo o documento.
  O `LEIA-ME` dessa pasta foi corrigido para o dizer à cabeça.
- Um `.pvbak` simples não carrega o conteúdo dos documentos. O backup `0ef5b71a…`, restaurado
  noutro sítio, pára e mostra que falta 1 documento — é o comportamento desenhado do restauro,
  mas significa que a prova deste backup não é «sem avisos» a não ser que se use um
  `.pvbak-full`.

## Achado: o `.pvbak-full` não tem caminho na interface — 2026-09-11

Ao escolher provar o backup novo com um `.pvbak-full`, verificou-se que **não é possível**:

- **Nenhum sítio da aplicação cria um.** A página de cópias tem Atualizar, Criar (o `.pvbak`
  simples, via `SqliteBackupService`) e Restaurar. O `FullBackupService` só é referido no próprio
  ficheiro e nos testes; `App.xaml.cs` não o liga.
- **A lista de restauro não o mostra.** `SqliteBackupService.ListAsync` enumera `*.pvbak`, e o
  motor de padrões do .NET não faz esse padrão apanhar `backup-….pvbak-full` — testado, não
  suposto. Um `.pvbak-full` posto em `backups\` fica invisível.
- **As notas de lançamento prometem-no** (linha 57): «Com esse ficheiro e a Master Password
  recuperas tudo numa pen vazia».

O formato, o serviço e o restauro por preparação existem e têm testes — o restauro até
reconhece um `.pvbak-full` pelo conteúdo. O que falta é a interface nas duas pontas.

**Correção a uma afirmação anterior deste documento:** na simplificação da validação ficou
escrito que o `.pvbak-full` «não é exercitado fisicamente mas tem cobertura automática». O
serviço tem; o caminho do utilizador **não existe**. Não era uma lacuna de validação, era uma
lacuna do produto, e passou despercebida porque o Bloco 3 original — o único que o teria
exercitado — nunca correu.

## Backup novo PROVADO, e a rede de segurança roda — 2026-09-11, 08:21

O backup tirado na pen já com a 0.5.0 foi restaurado numa instalação limpa do `DE96BA9A`
(`PocketVault-Teste\app-0.5.0-prova-backup\`), com o ficheiro do documento posto no sítio antes
de restaurar — que é o procedimento que as notas de lançamento agora descrevem.

| | |
|---|---|
| O restauro chegou ao fim | `pre-restore-b19a2a38…pvbak` escrito às 08:21:27, que só acontece na troca; nenhum `.restore-…` a meio |
| É o backup certo | `vaultId` `482FE835…`, **286 entradas**, esquema 2, 1 documento, integridade `ok`, a mesma hora de migração |
| O documento foi decifrado | o restauro recusa trocar a base de dados se algum bloco não autenticar com a chave restaurada; a troca aconteceu, portanto os 69,5 MB passaram a verificação completa. O ficheiro ficou no sítio, sem alterações |
| Na aplicação | desbloqueio com a Master Password real, entradas, categorias, favoritos e definições presentes, sem faixa de aviso |

**A rede de segurança provada passa a ser** `C:\Users\<user>\PocketVault-Teste\backup-prova-0.5.0\`:
`backup-0ef5b71a…pvbak` (hash `3E445A93…`) e `documents\81\81952f0e…pvdoc` (hash `FD165BB7…`).
Tem ainda uma cópia do `b8fbd59e` de ontem, posta ali por engano na primeira execução do comando
de cópia; é redundante.

**A cópia-mestra antiga em `backup-prova\` deixa de ser a rede de segurança e fica elegível para
remoção**, conforme a política de rotação. Não foi apagada. Continua a ser útil numa coisa só: é
o único backup em **esquema 1**, e portanto o único que a 0.4.14 abre.

**Segue-se o Bloco 3.** Um aviso escrito antes de ele correr: retirar a pen **durante uma
importação** pode deixar um `.pvdoc.partial` na pen, porque o `.partial` fica de fora da limpeza
de propósito e só uma escrita que termina o apaga — a dívida registada no roadmap. Se aparecer, é
esse caso conhecido e não uma falha nova. É texto cifrado parcial sem chave, e apaga-se à mão.

## A pen ficou só com a 0.5.0 — 2026-09-11

Primeiro uma passagem só de leitura, depois o apagamento, com guardas que recusavam avançar se
o atalho do Creator não apontasse para o 0.5.0, se a cópia de cada pasta no Ambiente de
Trabalho não tivesse os seus 890 ficheiros, ou se alguma das pastas a apagar contivesse
`data\`, `backups\` ou um `vault.db`.

| | |
|---|---|
| Restos da 0.4.14 dentro de `E:\PocketVault\` | **0** — o Creator confiou no manifesto antigo e removeu os obsoletos |
| Apagado | `E:\PocketVault-Creator\` (`1.0.0+add01276`) e `E:\PocketVault-Creator-0.4.14\` (`1.0.0+3c0e1b09`) |
| Ficou | o cofre (258 048 bytes, o tamanho do backup provado), os 3 backups, o documento, e o Creator `0.5.0` (890 ficheiros) |

As duas pastas apagadas continuam, byte a byte, em
`C:\Users\<user>\Desktop\PocketVault-antes-da-0.5.0\pen\`.

**Ainda em aberto:** o Bloco 3 (EmergencyLock) — os factos do cenário 1 e os cenários 2 e 3 — e
a publicação no GitHub. `RecoveryReleasePublicKey = ""`, `ReleaseFeedEnabled = false`, sem
push, sem tag, sem release.
