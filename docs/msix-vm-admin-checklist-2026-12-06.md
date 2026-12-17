# Lista única de operações de administrador / manuais — VM de teste do MSIX

Tudo o que não está aqui já está preparado em `tools/vm/`. Nada abaixo foi executado por mim. Tempo estimado: 1–2 h (a maior parte é a instalação do Windows).

## A. No computador (anfitrião) — PowerShell **como administrador**
1. Verificar: `powershell -File tools\vm\01-host-check.ps1` (já confirmado: virtualização ativa, 31 GB RAM, 338 GB livres).
2. Ativar o Hyper-V **se** `Get-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All` disser `Disabled`: `Enable-WindowsOptionalFeature -Online -FeatureName Microsoft-Hyper-V-All -All` e **reiniciar**. (Neste PC o serviço `vmms` já corre; provavelmente passa-se este passo.)
3. Dar permissão ao utilizador: `Add-LocalGroupMember -Group 'Hyper-V Administrators' -Member $env:USERNAME`; **terminar sessão e voltar a entrar**. A partir daqui os passos seguintes não precisam de elevação.
4. Descarregar o ISO **Windows 11 Enterprise de avaliação** (90 dias, sem chave) em microsoft.com/evalcenter e guardá-lo fora de pastas pessoais, p. ex. `D:\ISO\win11-eval.iso` (aceitar os termos da avaliação é pessoal).
5. Criar a VM: `powershell -File tools\vm\02-create-vm.ps1 -IsoPath D:\ISO\win11-eval.iso` (geração 2, TPM, Secure Boot, 6 GB, 80 GB, rede NAT «Default Switch», sem integração de ficheiros; ajustar `-VmRoot` se D: não existir).

## B. Na consola da VM (manual)
6. Instalar o Windows 11 com **conta local** (sem conta Microsoft; «Não tenho Internet»/`oobe\bypassnro` se pedido). Atualizar.
7. Ativar modo de programador: Definições → Privacidade e segurança → Para programadores → «Modo de programador».
8. Instalar o Windows SDK (marcar *Windows SDK Signing Tools* e *Windows App Certification Kit*).
9. Copiar para `C:\pvtest` o `.msix` e o `.sha256` por disco virtual (`New-VHD`/ISO criada no anfitrião) — **não** com pasta partilhada. Verificar o SHA-256 na VM.
10. PowerShell admin na VM: `03-guest-prepare.ps1 -MsixPath C:\pvtest\<ficheiro>.msix` (certificado **de teste** com o Publisher do manifesto; só vale na VM).

## C. Checkpoints (anfitrião, sem elevação depois do passo 3)
`Checkpoint-VM -VMName PocketVault-Test -SnapshotName CP-00` após o passo 10 (Windows limpo); depois CP-01…CP-05 conforme `docs/msix-vm-validation-2026-12-06.md`. Em falha: `Restore-VMCheckpoint`.

## D. Depois dos testes (só com autorização final do utilizador)
Substituir o pacote no Partner Center pelo **mesmo** ficheiro testado (mesmo SHA-256), preencher o URL da privacidade (depois de publicadas as páginas legais) e o utilizador aceita pessoalmente IARC/declarações antes de submeter.
