#!/usr/bin/env bash
#
# Cerimónia da chave de recuperação do PocketVault Creator.
# OBSOLETO desde 2026-10-01 (ADR-0037): o Creator e o ReleaseTool que este script chama foram removidos.
# Corre DENTRO de uma sessão Linux Live. Não corre em mais lado nenhum.
#
#   sudo bash recovery-key-ceremony.sh /mnt/rec1 /mnt/rec2
#
# O que este guião faz de útil não é gerar a chave — são três linhas de openssl. É recusar-se a
# gerá-la enquanto o ambiente não estiver como foi decidido, e deixar um estado previsível se for
# interrompido a meio. Cada verificação aqui corresponde a um engano que se comete uma vez e se
# descobre tarde de mais.
#
# Este guião NUNCA monta nada. Os dois destinos têm de estar montados de antemão, por quem sabe
# quais são. Montar automaticamente seria escolher discos em vez de os confirmar.
#
# A privada em claro nunca é escrita num sistema de ficheiros: existe apenas num pipe do kernel,
# entre o genpkey e o pkcs8, e na memória do openssl. Os únicos temporários são o desafio e a
# assinatura de teste, que não são segredos.

set -euo pipefail
umask 077                      # antes de existir qualquer ficheiro, não a meio

ENVELOPE_NAME="pocketvault-recovery-2026.key"
PROBE_TEXT="pocketvault-recovery-restore-check"
KEY_ID="pocketvault-release-recovery-2026"

TMP=""
PARTIALS=()

red()   { printf '\033[31m%s\033[0m\n' "$*"; }
green() { printf '\033[32m%s\033[0m\n' "$*"; }
bold()  { printf '\033[1m%s\033[0m\n' "$*"; }

# Um ficheiro por promover nunca é deixado para trás. Ou o envelope existe completo, ou não
# existe: um .partial esquecido seria um envelope por abrir que ninguém sabe que está partido.
cleanup() {
    local partial
    for partial in ${PARTIALS+"${PARTIALS[@]}"}; do
        [ -n "$partial" ] && [ -e "$partial" ] && rm -f -- "$partial"
    done
    [ -n "$TMP" ] && [ -d "$TMP" ] && rm -rf -- "$TMP"
    return 0
}
trap cleanup EXIT INT TERM HUP

die() { red "ABORTADO: $*"; red "Nenhum envelope completo foi deixado para trás."; exit 1; }

# 24 hex maiúsculos em grupos de quatro. cut e não head: com pipefail, um head que fecha o pipe
# cedo mata o produtor com SIGPIPE e derruba o guião por um motivo que não é um erro.
fingerprint_of_b64() {
    printf '%s' "$1" | base64 -d | sha256sum | cut -c1-24 | tr 'a-f' 'A-F' | sed 's/.\{4\}/&-/g; s/-$//'
}

# ---------------------------------------------------------------------------------------------
# 0. Onde estamos
# ---------------------------------------------------------------------------------------------

[ "$(uname -s)" = "Linux" ] || die "Isto corre numa sessão Linux Live, não em $(uname -s)."
[ "$(id -u)" -eq 0 ] || die "Corre com sudo: as verificações precisam de ver montagens e swap."
for tool in openssl lsblk findmnt mountpoint sha256sum base64; do
    command -v "$tool" >/dev/null || die "Não há $tool nesta sessão."
done

OPENSSL_MAJOR=$(openssl version | sed -n 's/^OpenSSL \([0-9]\).*/\1/p')
[ "${OPENSSL_MAJOR:-0}" -ge 3 ] || die "Precisa de OpenSSL 3.x. Esta sessão tem: $(openssl version)"

[ $# -eq 2 ] || die "Uso: sudo bash $0 <ponto de montagem da cópia 1> <ponto de montagem da cópia 2>"
MOUNT1="$1"; MOUNT2="$2"

bold "== Cerimónia da chave de recuperação do PocketVault =="
echo "openssl : $(openssl version)"
echo "umask   : $(umask)"
echo

# ---------------------------------------------------------------------------------------------
# 1. Rede desligada
# ---------------------------------------------------------------------------------------------

bold "-- rede"
LIVE_IFACES=$(ip -o -brief address show up 2>/dev/null | awk '$1 != "lo" && $3 != "" {print $1}' || true)
if [ -n "$LIVE_IFACES" ]; then
    ip -brief address
    die "Há interfaces com endereço: $LIVE_IFACES. Desliga a rede antes de continuar."
fi
green "OK  nenhuma interface com endereço além de loopback"
echo

# ---------------------------------------------------------------------------------------------
# 2. Swap desativada — antes de a chave existir, não depois
# ---------------------------------------------------------------------------------------------

bold "-- swap"
SWAP=$(swapon --show --noheadings 2>/dev/null || true)
if [ -n "$SWAP" ]; then
    echo "$SWAP"
    die "Há swap ativa. Corre 'sudo swapoff -a', confirma com 'swapon --show', e repete."
fi
green "OK  swapon --show vazio"

TMPFS_TYPE=$(findmnt -no FSTYPE --target /tmp 2>/dev/null || echo "?")
if [ "$TMPFS_TYPE" = "tmpfs" ] || [ "$TMPFS_TYPE" = "overlay" ]; then
    green "OK  /tmp é $TMPFS_TYPE (memória)"
else
    red "AVISO: /tmp é '$TMPFS_TYPE' e não memória. O desafio e a assinatura de teste não são"
    red "       segredos, mas numa sessão Live isto é inesperado — vale a pena perceber porquê."
fi
echo

# ---------------------------------------------------------------------------------------------
# 3. Discos: o que é removível, e o que está montado
#
# Só interessam dispositivos de tipo "disk". Isso exclui os loop devices do squashfs do próprio
# Live, que não são removíveis e apareceriam como se fossem disco desta máquina — um falso
# positivo que impediria a cerimónia de correr por um motivo que não existe.
# ---------------------------------------------------------------------------------------------

physical_disks() {
    lsblk -dno NAME,TYPE 2>/dev/null | awk '$2 == "disk" { print $1 }' | grep -Ev '^(zram|ram)' || true
}

is_removable() {   # $1 = nome do disco, ex: sdb
    local rm tran
    rm=$(lsblk -dno RM "/dev/$1" 2>/dev/null | tr -d '[:space:]')
    tran=$(lsblk -dno TRAN "/dev/$1" 2>/dev/null | tr -d '[:space:]')
    [ "$rm" = "1" ] || [ "$tran" = "usb" ]
}

partition_of() {   # $1 = ponto de montagem -> /dev/sdb1
    local source
    source=$(findmnt -no SOURCE --target "$1" 2>/dev/null) || return 1
    case "$source" in /dev/*) printf '%s' "$source" ;; *) return 1 ;; esac
}

parent_disk_of() { # $1 = /dev/sdb1 -> sdb
    local parent
    parent=$(lsblk -no PKNAME "$1" 2>/dev/null | awk 'NF{print; exit}' | tr -d '[:space:]')
    [ -n "$parent" ] || return 1
    printf '%s' "$parent"
}

bold "-- discos e montagens"
lsblk -o NAME,SIZE,TYPE,TRAN,RM,FSTYPE,LABEL,MODEL,MOUNTPOINT
echo

INTERNAL=""
while read -r disk; do
    [ -n "$disk" ] || continue
    is_removable "$disk" && continue
    while read -r mp; do
        [ -n "$mp" ] || continue
        INTERNAL="${INTERNAL}
  /dev/$disk -> $mp"
    done < <(lsblk -nlo MOUNTPOINT "/dev/$disk" 2>/dev/null | awk 'NF')
done < <(physical_disks)

if [ -n "$INTERNAL" ]; then
    printf '%s\n' "$INTERNAL"
    die "Há partições de disco não removível montadas. Desmonta-as antes de continuar."
fi
green "OK  nenhum disco interno montado"
echo

# ---------------------------------------------------------------------------------------------
# 4. Os dois destinos
#
# Mountpoints diferentes não chegam: dois pontos de montagem podem ser duas partições do mesmo
# disco, e duas cópias no mesmo suporte são uma cópia. A comparação é pelo disco físico pai, e se
# esse não puder ser determinado o guião pára em vez de assumir.
# ---------------------------------------------------------------------------------------------

bold "-- destinos"
declare -a MOUNTS=("$MOUNT1" "$MOUNT2")
declare -a PARTS=() DISKS=() TARGETS=()

for mount in "${MOUNTS[@]}"; do
    [ -L "$mount" ] && die "$mount é um symlink. Indica o ponto de montagem real."
    [ -d "$mount" ] || die "$mount não é uma pasta."
    mountpoint -q "$mount" || die "$mount não é um ponto de montagem. Este guião não monta nada por ti."

    part=$(partition_of "$mount") || die "Não consegui identificar o dispositivo de $mount."
    disk=$(parent_disk_of "$part") || die "Não consegui identificar o disco físico de $part. Não continuo sem isso."
    is_removable "$disk" || die "/dev/$disk (em $mount) não é removível. Esta cerimónia não escreve em discos desta máquina."

    target="$mount/$ENVELOPE_NAME"
    # -e segue symlinks e não vê um symlink pendurado; -L vê. Um destino que seja symlink faria o
    # openssl escrever através dele, para onde alguém decidiu, e não para o suporte.
    { [ -e "$target" ] || [ -L "$target" ]; } && die "$target já existe. Não é substituído."
    [ -L "$target.partial" ] && die "$target.partial é um symlink. Remove-o antes de continuar."

    PARTS+=("$part"); DISKS+=("$disk"); TARGETS+=("$target")
done

[ "${DISKS[0]}" != "${DISKS[1]}" ] \
    || die "Os dois destinos estão no mesmo disco físico (/dev/${DISKS[0]}). Duas cópias no mesmo suporte são uma cópia."

for index in 0 1; do
    part="${PARTS[$index]}"; disk="${DISKS[$index]}"
    printf '  cópia %d\n' "$((index + 1))"
    printf '    device      : %s\n'  "$part"
    printf '    disco pai   : /dev/%s\n' "$disk"
    printf '    modelo      : %s\n'  "$(lsblk -dno MODEL "/dev/$disk" 2>/dev/null | sed 's/  */ /g;s/^ *//;s/ *$//')"
    printf '    tamanho     : %s\n'  "$(lsblk -dno SIZE "/dev/$disk" 2>/dev/null | tr -d '[:space:]')"
    printf '    filesystem  : %s\n'  "$(findmnt -no FSTYPE --target "${MOUNTS[$index]}" 2>/dev/null)"
    printf '    mountpoint  : %s\n'  "${MOUNTS[$index]}"
    printf '    destino     : %s\n'  "${TARGETS[$index]}"
    echo
done

red "Confirma acima que estes dois suportes são as pens de recuperação,"
red "e que NENHUM deles é a pen do teu cofre."
printf 'Escreve "confirmo" para continuar: '
read -r answer
[ "$answer" = "confirmo" ] || die "Não confirmado."
echo

# ---------------------------------------------------------------------------------------------
# 5. Gerar
#
# Escrito primeiro como .partial e só promovido depois de validado. Um Ctrl+C a meio deixa um
# .partial que o trap remove; nunca um envelope incompleto com o nome de um envelope bom.
# ---------------------------------------------------------------------------------------------

ENV1="${TARGETS[0]}"; ENV2="${TARGETS[1]}"
PARTIALS=("$ENV1.partial" "$ENV2.partial")

bold "-- gerar (a frase-passe é pedida duas vezes; nunca vai por argumento)"
openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 2>/dev/null \
  | openssl pkcs8 -topk8 -v2 aes-256-cbc -v2prf hmacWithSHA256 -iter 600000 -out "$ENV1.partial"

# Sem pipe: com pipefail, um grep -q que fecha cedo mataria o produtor com SIGPIPE.
first_line=""
read -r first_line < "$ENV1.partial" || true
case "$first_line" in
    *"BEGIN ENCRYPTED PRIVATE KEY"*) : ;;
    *) die "O que foi escrito não é um PKCS#8 cifrado." ;;
esac

sync -f "$ENV1.partial" 2>/dev/null || sync
mv -n -- "$ENV1.partial" "$ENV1"
green "OK  envelope cifrado em $ENV1"

cp -- "$ENV1" "$ENV2.partial"
sync -f "$ENV2.partial" 2>/dev/null || sync
SHA1=$(sha256sum "$ENV1" | cut -d' ' -f1)
SHA_PARTIAL=$(sha256sum "$ENV2.partial" | cut -d' ' -f1)
[ "$SHA1" = "$SHA_PARTIAL" ] || die "A segunda cópia não saiu igual. O suporte 2 pode estar mau."
mv -n -- "$ENV2.partial" "$ENV2"
PARTIALS=()
green "OK  mesma cópia em $ENV2"
echo

# ---------------------------------------------------------------------------------------------
# 6. Os dois ficheiros são o mesmo
# ---------------------------------------------------------------------------------------------

bold "-- sha256 dos envelopes"
SHA2=$(sha256sum "$ENV2" | cut -d' ' -f1)
echo "  $ENV1"; echo "    $SHA1"
echo "  $ENV2"; echo "    $SHA2"
[ "$SHA1" = "$SHA2" ] || die "As duas cópias diferem. Apaga ambas e repete."
green "OK  as duas cópias são o mesmo ficheiro"
echo

# ---------------------------------------------------------------------------------------------
# 7. Pública e impressão digital
# ---------------------------------------------------------------------------------------------

bold "-- pública e impressão (frase-passe)"
PUB_B64=$(openssl pkey -in "$ENV1" -pubout -outform DER | base64 -w0)
FINGERPRINT=$(fingerprint_of_b64 "$PUB_B64")
green "OK  pública derivada"
echo

# ---------------------------------------------------------------------------------------------
# 8. As três verificações, em cada cópia
# ---------------------------------------------------------------------------------------------

bold "-- verificação de cada cópia"
TMP=$(mktemp -d)
printf '%s' "$PROBE_TEXT" > "$TMP/probe"
printf '%s' "$PUB_B64" | base64 -d > "$TMP/pub.der"
openssl pkey -pubin -inform DER -in "$TMP/pub.der" -out "$TMP/pub.pem" >/dev/null

ALL_OK=1
for envelope in "$ENV1" "$ENV2"; do
    echo "  $envelope"

    THIS_PUB=$(openssl pkey -in "$envelope" -pubout -outform DER | base64 -w0)
    if [ "$THIS_PUB" = "$PUB_B64" ]; then green "    [ OK ] chave pública: igual à da cópia 1"
    else red "    [FALHA] chave pública: difere"; ALL_OK=0; fi

    THIS_FPR=$(fingerprint_of_b64 "$THIS_PUB")
    if [ "$THIS_FPR" = "$FINGERPRINT" ]; then green "    [ OK ] impressão digital: $THIS_FPR"
    else red "    [FALHA] impressão digital: $THIS_FPR (esperada $FINGERPRINT)"; ALL_OK=0; fi

    openssl pkeyutl -sign -inkey "$envelope" -rawin -digest sha256 -in "$TMP/probe" -out "$TMP/sig"
    if openssl pkeyutl -verify -pubin -inkey "$TMP/pub.pem" -rawin -digest sha256 -in "$TMP/probe" -sigfile "$TMP/sig" >/dev/null 2>&1
    then green "    [ OK ] assinatura de teste: assina e verifica"
    else red "    [FALHA] assinatura de teste"; ALL_OK=0; fi
done
echo

[ "$ALL_OK" -eq 1 ] || die "Alguma verificação falhou. Apaga os dois envelopes e repete a cerimónia."

# ---------------------------------------------------------------------------------------------
# 9. A folha para o papel
# ---------------------------------------------------------------------------------------------

bold "======================= ESCREVE ISTO NO PAPEL ======================="
echo
echo "  data          : $(date -u '+%Y-%m-%d %H:%M UTC')"
echo "  keyId         : $KEY_ID"
echo "  impressão     : $FINGERPRINT"
echo "  sha256 env.   : $SHA1"
echo
echo "  chave pública (base64 de SPKI DER):"
echo "  $PUB_B64"
echo
bold "===================================================================="
echo
bold "-- fechar o ambiente, por esta ordem"
echo "  sync"
echo "  sudo umount '$MOUNT1' '$MOUNT2'"
echo "  sudo eject /dev/${DISKS[0]}"
echo "  sudo eject /dev/${DISKS[1]}"
echo "  sudo poweroff        # desligar: não reiniciar, não suspender"
echo
bold "-- depois, no Windows, com cada suporte ligado, um de cada vez"
echo "  dotnet run --project tools/PocketVault.Creator.ReleaseTool -- --verify-recovery-key true \\"
echo "    --envelope <letra>:\\$ENVELOPE_NAME \\"
echo "    --expect-public-key $PUB_B64 \\"
echo "    --fingerprint $FINGERPRINT"
echo
echo "  Só depois de as DUAS cópias passarem as três verificações é que a pública é fixada"
echo "  em PinnedDistributionTrustStore.RecoveryReleasePublicKey."
echo
green "A privada em claro nunca foi escrita em disco. O único ficheiro produzido é o envelope cifrado."
