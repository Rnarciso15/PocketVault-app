# Cerimónia da chave de recuperação — Linux Live

> **Obsoleto desde 2026-10-01 (ADR-0037).** Esta cerimónia servia o Creator, que foi removido do projeto, e chama `tools/PocketVault.Creator.ReleaseTool`, que também foi removido: os comandos abaixo já não funcionam. Fica como registo do desenho. Se um dia houver outro mecanismo de atualização assinado, a cerimónia tem de ser reescrita de raiz.

**Estado: por correr.** Nada foi gerado. `RecoveryReleasePublicKey` está vazia, portanto a chave
não existe e nenhum Creator confia nela.

Desenho e alternativas em [ADR-0019](decisions/ADR-0019-release-key-roles-and-recovery.md).

## O que esta chave é

Uma saída para um único cenário: **não resta nenhuma chave operacional**. Serve para assinar uma
release que introduz uma chave operacional nova. Feito isso, volta-se ao fluxo normal e não é
usada outra vez.

**Uma chave, duas cópias do mesmo envelope.** Duas chaves diferentes seriam duas superfícies de
ataque e duas coisas para revogar; duas cópias do mesmo envelope cifrado são redundância contra um
suporte que morre.

## Antes de arrancar o Live

| | |
|---|---|
| **Live USB** | Qualquer distribuição com `openssl`. Ubuntu, Fedora, o que estiver à mão. |
| **Dois suportes** | Duas pens dedicadas. **Nenhuma delas é a `NARCISO_WORK`.** |
| **Frase-passe** | 6–7 palavras realmente aleatórias, de gerador ou dados. Não uma frase com sentido. |
| **Papel e caneta** | Para a chave pública e a impressão digital. |

A frase-passe não fica no PocketVault, em repositórios, nem na nuvem. Se o cofre e a chave de
recuperação dependessem um do outro, um desastre apanhava os dois.

## 1. Preparar o ambiente

Arranca o Live **sem ligar a rede**. Depois, e por esta ordem:

```bash
# rede: desligar tudo, com e sem fios
sudo nmcli networking off
sudo rfkill block all
ip -brief address          # confirma: só loopback

# disco interno: ver o que está montado, e desmontar o que estiver
lsblk -o NAME,SIZE,TYPE,MOUNTPOINT
# se alguma partição do disco interno estiver montada:
#   sudo umount /dev/nvme0n1p3      (ajusta ao que aparecer)

# swap: desativar ANTES de gerar seja o que for
sudo swapoff -a
swapon --show              # tem de sair vazio
```

**A ordem importa.** `swapoff` antes de gerar, não depois: o objetivo é que a chave nunca exista em
memória enquanto houver para onde a paginar.

`swapon --show` vazio é a confirmação que interessa. Uma sessão live pode ativar sozinha uma
partição de swap do disco interno ao arrancar — é precisamente esse o risco que este passo fecha.

## 2. Montar os suportes

```bash
lsblk -o NAME,SIZE,TYPE,MOUNTPOINT,LABEL     # identifica as duas pens
sudo mkdir -p /mnt/rec1 /mnt/rec2
sudo mount /dev/sdb1 /mnt/rec1               # ajusta aos dispositivos reais
sudo mount /dev/sdc1 /mnt/rec2
```

Confirma pelo `LABEL` e pelo tamanho que **não** é a pen do cofre antes de montar seja o que for.

## 3. Correr o guião

Os passos 3 a 8 abaixo estão automatizados em
[`scripts/recovery-key-ceremony.sh`](../scripts/recovery-key-ceremony.sh), que **se recusa a gerar**
enquanto o ambiente não estiver como foi decidido: rede com endereço, swap ativa, disco interno
montado, destinos no mesmo disco ou não removíveis, ou envelope já existente — qualquer uma aborta
sem escrever nada.

```bash
sudo bash recovery-key-ceremony.sh /mnt/rec1 /mnt/rec2
```

O que ele corre, e que também podes fazer à mão:

### 3.1 Gerar

```bash
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 \
  | openssl pkcs8 -topk8 -v2 aes-256-cbc -v2prf hmacWithSHA256 -iter 600000 \
      -out /mnt/rec1/pocketvault-recovery-2026.key
```

Pede a frase-passe duas vezes, no terminal. **Nunca `-passout pass:`** — aí ficaria no histórico da
shell e visível na lista de processos a qualquer coisa a correr ao mesmo tempo.

Dois comandos ligados por um *pipe*, e é aí que está o ponto: o `genpkey` escreve a chave em claro
para o **stdout**, o `pkcs8` lê-a do *stdin* e escreve já cifrada. **A privada em claro nunca chega
a existir como ficheiro.**

600 000 iterações de PBKDF2-SHA256 com AES-256-CBC. O `openssl genpkey -aes-256-cbc` sozinho também
cifrava, mas com as iterações por omissão — bastante mais baixas. Daí os dois passos.

## 4. Chave pública e impressão digital

```bash
openssl pkey -in /mnt/rec1/pocketvault-recovery-2026.key -pubout -outform DER | base64 -w0; echo

openssl pkey -in /mnt/rec1/pocketvault-recovery-2026.key -pubout -outform DER \
  | sha256sum | head -c 24 | tr 'a-f' 'A-F' | sed 's/.\{4\}/&-/g; s/-$//'; echo
```

Cada um pede a frase-passe. Escreve **os dois valores no papel**.

Estes comandos foram validados contra a implementação do PocketVault com uma chave descartável: a
base64 e a impressão saem exatamente iguais às que o `--verify-recovery-key` calcula. A impressão
tem a forma `XXXX-XXXX-XXXX-XXXX-XXXX-XXXX`.

## 5. Segunda cópia — o mesmo envelope

```bash
cp /mnt/rec1/pocketvault-recovery-2026.key /mnt/rec2/pocketvault-recovery-2026.key
sha256sum /mnt/rec1/pocketvault-recovery-2026.key /mnt/rec2/pocketvault-recovery-2026.key
```

Os dois `sha256sum` têm de ser iguais. É uma cópia do ficheiro cifrado, não uma segunda geração:
**uma chave só**.

## 6. Confirmar antes de desligar

Ainda no Live, e a partir de **cada** suporte:

```bash
for m in /mnt/rec1 /mnt/rec2; do
  echo "== $m"
  openssl pkey -in $m/pocketvault-recovery-2026.key -pubout -outform DER | base64 -w0; echo
done
```

As duas linhas têm de ser iguais entre si e iguais ao que está no papel.

```bash
sync
sudo umount /mnt/rec1 /mnt/rec2
sudo poweroff        # desligar, não reiniciar e não suspender
```

## 7. Onde a privada em claro existiu, e por quanto tempo

| Passo | Privada em claro | Onde |
|---|---|---|
| `genpkey` | sim | stdout do processo → *pipe* do kernel, em RAM |
| `pkcs8` | sim | stdin do processo, em RAM, até cifrar |
| escrita em `/mnt/rec1` | **não** | só o PKCS#8 cifrado |
| `cp` para `/mnt/rec2` | **não** | cópia de ciframento |
| `openssl pkey -pubout` | sim | RAM, enquanto deriva a pública |

**Nenhum passo escreve a privada em claro num sistema de ficheiros.** O único ficheiro produzido é
o envelope cifrado.

O sistema de ficheiros raiz do Live é RAM (`tmpfs`/`overlay`) e nada é escrito lá. Com a swap
desativada, a RAM não pode ser paginada. Com `poweroff`, apaga-se.

Fica um resíduo, e digo-o em vez de o omitir: enquanto os processos corriam, a chave esteve em
memória do kernel e dos processos `openssl`. Isso é inerente a gerar uma chave em qualquer sítio e
só um ataque com acesso físico à máquina ligada o alcançaria. É o melhor que este procedimento
consegue dar.

## 8. Depois: fixar e verificar em Windows

Já no computador normal, com o suporte ligado:

```powershell
dotnet run --project tools/PocketVault.Creator.ReleaseTool -- --verify-recovery-key true `
  --envelope <pen>:\pocketvault-recovery-2026.key `
  --expect-public-key <a base64 do papel> `
  --fingerprint <a impressão do papel>
```

Pede a frase-passe, lê **do suporte**, e confirma as três coisas separadamente:

```
  [ OK ] assinatura de teste: a chave recuperada assinou e a assinatura verifica
  [ OK ] chave pública: corresponde à indicada em --expect-public-key (ainda não fixada no código)
  [ OK ] impressão digital: corresponde ao valor do papel
```

Sai com erro se alguma falhar **ou se alguma não puder ser feita** — sem os três valores, a
verificação não prova que a cópia serve, e o comando diz isso em vez de dar bom.

Corre para **as duas cópias**.

Depois:

1. Fixar a pública em `PinnedDistributionTrustStore.RecoveryReleasePublicKey`.
2. A partir daí o `--verify-recovery-key` passa a comparar também contra o binário, e uma
   discordância aí significa que o que está publicado não é o que está no suporte.
3. Publicar a **0.5.0** com essa chave fixada. Só a partir dela é que a chave serve para alguma
   coisa.

## 9. Antes de a considerar operacional

**Repetir o passo 8 noutro computador, noutro dia.** Uma cópia verificada só na máquina que a
escreveu, minutos depois de a escrever, não provou grande coisa: não testou o suporte a frio, não
testou a frase-passe fora da memória de quem a acabou de inventar, e não testou que o ficheiro
sobrevive a ser transportado.

Até esse segundo teste passar nas duas cópias, a chave de recuperação **não conta** como uma saída
de desastre.

## 10. Arrumar

- Cada suporte vai para um sítio físico diferente. Duas cópias na mesma gaveta são uma cópia.
- A frase-passe fica separada de ambos. Se viaja com o suporte, é uma coisa só.
- No papel, junto a cada suporte: data, chave pública e impressão digital. Serve para reconhecer o
  envelope certo sem o abrir e sem a frase-passe — com dois anos pelo meio, é a diferença entre
  saber e supor.

## 11. Confirmar que não ficou onde não devia

```powershell
dotnet run --project tools/PocketVault.Creator.ReleaseTool -- --check-key true
```

Esperado:

```
pocketvault-release-2026-09        : OPERACIONAL   presente, não exportável
pocketvault-release-2026-01        : REFORMADA     presente, não exportável
pocketvault-release-recovery-2026  : RECUPERAÇÃO   ausente  ← tem de estar ausente
```

Se a de recuperação aparecer **presente**, alguma coisa a importou para esta máquina — perde-se
com ela e a razão de existir desaparece. Remover, e confirmar que os envelopes continuam bons.

## O dia em que fosse precisa

1. Provisionar uma chave operacional nova, não exportável, na máquina que passa a assinar.
2. Fixá-la no código e construir a release que a introduz.
3. Assinar essa release com a chave de recuperação:
   `--recovery-release sei-que-esta-e-a-chave-de-recuperacao` — pedida ao construir **e** ao
   assinar, porque assinar é uma invocação separada e é aí que a chave é usada.
4. Publicar. Os Creators aceitam porque confiam nela desde a 0.5.0, e mostram a atualização como
   **«Atualização de recuperação»**, com o aviso a dizer o que isso significa.
5. Voltar imediatamente à operacional nova. A release seguinte já é normal.
6. Retirar a operacional perdida do conjunto, uma ou duas versões depois.

## O que continua verdade

A chave de recuperação tem **o mesmo poder** que a operacional — não podia ser mais fraca sem
deixar de servir. O que a protege é estar offline, o uso ser deliberado, e a interface dizer alto
quando foi usada.

E não há revogação online. Se um envelope for roubado, a resposta é publicar uma versão que retire
a chave do conjunto, assinada com a operacional. Quem não atualizar continua a aceitar o que ela
assinar. É o preço de o Creator funcionar sem perguntar a ninguém em quem confiar.

---

## Revisão defensiva do guião — 2026-09-09

Feita antes de a cerimónia correr. Três pontos estavam mal e teriam dado problema.

| Ponto | Estado |
|---|---|
| `set -euo pipefail` | presente |
| `umask` restritivo antes de qualquer ficheiro | **corrigido** — estava só antes da geração, agora é a segunda linha |
| Nunca monta volumes | confirmado: exige mountpoints já montados, e aborta se não estiverem |
| Destinos em block devices físicos diferentes | **corrigido** — compara o disco pai via `PKNAME` e aborta se não o conseguir determinar |
| Deteção de disco interno não confunde o Live | **corrigido** — só considera `TYPE=disk`, o que exclui os `loop` do squashfs |
| Symlinks nos destinos | **corrigido** — `-L` no mountpoint, no destino e no `.partial` |
| Ficheiros existentes abortam antes de escrever | confirmado, agora também para `.partial` |
| Temporários removidos com `trap` | **corrigido** — `EXIT INT TERM HUP`, não só `EXIT` |
| Ctrl+C deixa estado previsível | **corrigido** — escreve `.partial`, valida, e só depois `mv` |
| `sync`, unmount, eject, `poweroff` no fim | **corrigido** — inclui `eject` de cada disco pelo nome real |
| Imprime device, disco pai, modelo, tamanho, filesystem, mountpoint | **corrigido** — os seis campos, para cada destino |

### Os três que teriam falhado a sério

**Os `loop` do squashfs seriam lidos como disco interno montado.** A sessão Live monta o seu
próprio sistema de ficheiros em `loop0`, `loop1`…, que não são removíveis. A deteção anterior
percorria todos os dispositivos e teria abortado sempre, com uma mensagem a dizer que havia disco
interno montado quando não havia. Agora filtra por `TYPE=disk`.

**`head` num pipe com `pipefail`.** `sha256sum | head -c 24` fecha o pipe assim que tem 24 bytes,
o produtor apanha `SIGPIPE`, e com `pipefail` o guião morre por uma coisa que não é um erro. Como
depende de temporização, funcionava nos testes e falharia uma vez em cada tantas. Passou a `cut`,
que lê tudo. O mesmo com `head -1 ficheiro | grep -q`, agora substituído por um `read` sem pipe.

**Um Ctrl+C a meio da geração deixava um ficheiro com o nome de um envelope bom.** Meio escrito,
por abrir, e indistinguível de um válido até ao dia em que fizesse falta. Agora escreve-se
`.partial`, valida-se o cabeçalho, e só depois `mv`. O `trap` remove `.partial` em `EXIT`, `INT`,
`TERM` e `HUP` — verificado com um `SIGINT` real.

### Verificado, não assumido

`bash -n` passa. O `trap` foi exercitado com um `SIGINT` real e removeu o `.partial`. A função da
impressão digital correu cinco vezes seguidas sob `set -euo pipefail` sem falhar. `PARTIALS=()`
vazio não rebenta com `set -u`, graças a `${PARTIALS+"${PARTIALS[@]}"}`. A leitura do cabeçalho
sem pipe funciona.

O `cleanup` corre duas vezes num `INT` — uma pelo `INT`, outra pelo `EXIT`. É inofensivo porque é
idempotente, e é preferível a arriscar não correr.
