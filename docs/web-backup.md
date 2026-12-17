# Backup do PocketVault Server no deployment G4

O que guarda, como se agenda, como se restaura e como se prova que funciona. A decisão está no
[ADR-0035](decisions/ADR-0035-backups-do-web-por-rotina-no-host.md): é um script do host, **a API não tem nenhuma
rota de backup**. O [ADR-0037](decisions/ADR-0037-servidor-autoritativo-e-clientes-sincronizados.md) mantém a cópia
cifrada fora do host como **obrigatória**: o Server é autoritativo, mas nunca deve ser a única cópia física.

## O que cada backup tem

Uma pasta `BackupRoot\yyyyMMdd-HHmmss-<motivo>\` (motivo: `scheduled` ou `pre-update`):

| Ficheiro | O que é |
|---|---|
| `documents\` | Os blocos cifrados dos documentos já **committed**. Só existe com `-DocumentsPath` quando `Vault:DocumentsPath` está configurado. |
| `secrets\` | `recovery-secrets.json`, cifrado com DPAPI `LocalMachine`. **Só se restaura no mesmo G4.** |
| `appsettings.Production.json` | A configuração de Produção. |
| `manifest.json` | SHA-256 e tamanho de cada ficheiro de payload acima, exceto `backup.log` e o próprio manifest. |
| `backup.log` | O que foi feito. Sem passwords, sem ligação, sem conteúdo do cofre. |

## Preparar (uma vez)

1. **Pasta dos backups fora do site**, num volume com espaço: por exemplo `D:\PocketVaultBackups`. O script recusa uma pasta
   dentro da do site (uma atualização que a substituísse levava os backups).
2. **Palavra-passe da base para a conta da tarefa.** O script nunca a recebe. Cria o `pgpass.conf` **da conta que vai

   ```
   127.0.0.1:5432:<base>:<papel>:<password>
   ```

   por isso, se o ficheiro faltar, falha em vez de pedir a password.
3. **Agenda a tarefa** (PowerShell de administrador; ajusta os caminhos, a base e o papel):

   ```powershell
   $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument '-NoProfile -ExecutionPolicy Bypass -File C:\PocketVault\scripts\web-backup-g4.ps1 -SiteRoot C:\PocketVaultWeb -BackupRoot D:\PocketVaultBackups -Database <base> -Role <papel> -RestrictAcl'
   $trigger = New-ScheduledTaskTrigger -Daily -At 03:00
   Register-ScheduledTask -TaskName 'PocketVault Web backup' -Action $action -Trigger $trigger -User 'SYSTEM' -RunLevel Highest
   ```

   Se `Vault:DocumentsPath` estiver configurado no deployment, acrescenta `-DocumentsPath <pasta-configurada>` ao
   argumento da tarefa. Corre uma vez à mão (`Start-ScheduledTask 'PocketVault Web backup'`) e confirma que a pasta
   apareceu, que o `manifest.json` inclui o dump, a configuração e os ficheiros cifrados aplicáveis, e que
   `Get-ScheduledTaskInfo` diz `LastTaskResult = 0`.
4. **Alerta.** Se o script falha, escreve um evento no Registo de Eventos › Aplicação, fonte `PocketVaultWebBackup`,
   id 4201. Se queres ser avisado, agenda uma tarefa acionada por esse evento; sem isso, olha para o
   `LastTaskResult` da tarefa de vez em quando.
5. **Documentos (só quando `Vault:DocumentsPath` estiver configurado).** Acrescenta `-DocumentsPath <pasta-configurada>`
   ao argumento da tarefa do passo 3. O backup consulta a base para obter o número esperado de blocos por conteúdo e
   falha se faltar um bloco committed. Só entram blocos `.pvchunk` válidos; ficheiros temporários e uploads a meio
   ficam de fora.
6. **Cópia fora do host (obrigatória, ADR-0037).** Ver a secção própria abaixo antes de dar a operação por concluída.

## Antes de cada atualização


```powershell
.\scripts\web-backup-g4.ps1 -SiteRoot <pasta-atual> -BackupRoot D:\PocketVaultBackups `
    -Database <base> -Role <papel> -DocumentsPath <Vault:DocumentsPath> -Reason pre-update -RestrictAcl
```

Se `Vault:DocumentsPath` estiver configurado no deployment, acrescenta também
`-DocumentsPath <pasta-configurada>`. Confirma o caminho na configuração efetiva do processo IIS; não uses um valor
de exemplo nem suponhas que coincide com a pasta do site.

Os três últimos `pre-update` nunca são apagados pela retenção.

## Retenção

Ficam, na união: os 10 backups mais recentes; o mais recente de cada um dos 5 dias mais recentes; o mais recente de
cada uma das 4 semanas ISO mais recentes; e os 3 últimos `pre-update`. O resto é apagado no fim de um backup
bem-sucedido. Pastas com outro nome nunca se tocam.

## Provar que se restaura (uma vez por mês)

Para registar o ensaio e distinguir a verificação da base de dados do restauro completo do G4, usa a [checklist de recuperação real](web-g4-restore-checklist.md). O script abaixo é apenas o ensaio mensal da secção B dessa checklist.

```powershell
.\scripts\web-restore-drill.ps1 -BackupRoot D:\PocketVaultBackups -Database <base> -Role <papel-com-CREATEDB> `
    -ReplicaVerifier <pasta-do-site>\PocketVault.WebReplicaImport.exe
```

Confere o manifest, restaura o dump numa base de ensaio `<base>_restore_test` (nunca a de produção), confirma que as
tabelas existem e diz quantas linhas têm. Para cada conteúdo `committed` da base restaurada, copia os blocos cifrados
para uma árvore temporária vazia e confirma IDs, índices contíguos, contagem e soma de bytes cifrados. Confere também
que não existem blocos `.pvchunk` sem correspondência na base. Se ainda existir uma réplica estática configurada,
`-ReplicaVerifier` usa o leitor do site para a validar. O ensaio remove a base e a árvore temporárias no fim.
**Não toca no armazenamento ativo do site.** O papel precisa de permissão `CREATEDB`; se o da aplicação não a tem,
usa outro. `-Backup`, quando indicado, só aceita o formato de nome produzido pelo script; não aceita caminhos. Sai
com 0 se tudo confere. O registo JSON inclui a versão do ensaio, hash do manifest e contagens; cada
execução recebe um nome único e só é registada após a limpeza. O `-ReplicaVerifier` vem com o zip do G4 quando o
pacote é feito com `-WithTools`.

### Antes de uma migração de esquema Production

Usa especificamente um backup `pre-update` da mesma database que será migrada, criado nas 24 horas
anteriores à migração. Se `Vault:DocumentsPath` estiver configurado, inclui-o com `-DocumentsPath`;
se não estiver configurado, confirma antes que não existem blocos de documentos committed fora da
database. Depois do backup terminar com código 0, escolhe explicitamente essa pasta e corre o restore drill com o verificador
da réplica. Confirma no manifesto que todos os ficheiros de `documents/` esperados estão listados.
O registo JSON é escrito em `BackupRoot\restore-drills` apenas depois de a database
scratch ter sido apagada com sucesso:

```powershell
$backup = '<yyyyMMdd-HHmmss-pre-update>'
.\scripts\web-restore-drill.ps1 -BackupRoot D:\PocketVaultBackups -Backup $backup `
    -Database <base> -Role <papel-com-CREATEDB> `
    -ReplicaVerifier C:\PocketVaultWeb\PocketVault.WebReplicaImport.exe
```

Configura `PocketVault:SchemaMigrations:BackupRoot` e
`PocketVault:SchemaMigrations:RestoreProofPath` no `appsettings.Production.json`, apontando para
essa pasta e para o registo criado. O comando `--migrate-schema` recalcula os hashes antes de abrir
a ligação de migração e recusa prova ausente, adulterada, de outra base ou de um backup que não seja
`pre-update`. Se o restore drill ou a remoção da scratch falhar, não existe prova válida: resolve a
falha, faz novo backup `pre-update` e repete o ensaio. Nunca edites manualmente o JSON de prova.

## Cópia cifrada para fora do G4 (obrigatória, ADR-0036 F4)

Sem uma cópia de recuperação fora do G4, perder o disco pode tornar indisponível o armazém
operacional e os dados que ainda não tenham outro backup. A cópia fora do G4 é obrigatória antes
de ligar escritas em Production. Uma vez, fora do G4:
Este ensaio prova a consistência do backup local no próprio host. Não prova a leitura da cópia `.age` off-host nem a
recuperação completa noutro host: essa cópia deve ser decifrada fora do G4 e restaurada num ambiente limpo como parte
do gate real antes de ativar escritas em Production.

## Cópia cifrada para fora do host (obrigatória, ADR-0037)

Sem isto, a perda do disco do host pode destruir o estado autoritativo partilhado. Uma vez, fora do G4:

```powershell
age-keygen -o pocketvault-offsite.key
```

Guarda `pocketvault-offsite.key` (a chave **privada**) onde guardas os teus segredos — nunca no G4, nunca num
repositório. A linha `Public key: age1...` que o comando imprime é a que vai para o G4; só ela é preciso ali.

Depois de cada `web-backup-g4.ps1` (ou na mesma tarefa agendada, logo a seguir):

```powershell
.\scripts\web-backup-offsite.ps1 -BackupRoot D:\PocketVaultBackups -Destination \\outro-pc\PocketVaultBackups `
    -RecipientPublicKey age1................................................
```

O script recusa-se a mandar um backup se os hashes do `manifest.json` não conferem, se o manifest tem caminhos
inválidos ou se existe algum ficheiro de payload fora da lista autenticada. O `tar` inclui então apenas a pasta assim
validada, e o conteúdo é cifrado
com [age](https://github.com/FiloSottile/age) (um único executável portátil, sem instalação — descarrega-o dos
releases do projeto) para essa chave pública. `-Destination` pode ser outro disco, uma pasta de rede ou uma pasta
sincronizada com a nuvem: o que importa é ficar fora do G4. Repetir para o mesmo backup não faz nada (já lá está).

**Restaurar uma cópia fora do G4** exige a chave privada, fora do G4:

```powershell
$restoreRoot = Join-Path $env:TEMP ("pocketvault-restore-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $restoreRoot | Out-Null
age -d -i pocketvault-offsite.key -o (Join-Path $restoreRoot 'backup.tar') 20260927-030000-scheduled.age
tar -xf (Join-Path $restoreRoot 'backup.tar') -C $restoreRoot
```

Executa isto apenas no ambiente isolado do ensaio abaixo, com `$restoreRoot` novo e vazio; não extraías o arquivo na
pasta do site, numa pasta de backup ativa nem num diretório com outros ficheiros. O resultado é a pasta que
`web-backup-g4.ps1` produziu, dentro de `$restoreRoot`.

### Ensaio da cópia fora do host (gate antes de Production)

site em Production. Usa uma cópia recuperada do destino off-host — não o backup local do G4 — para provar também a
chave privada, a integridade do pacote e a recuperação dos documentos:

1. Copia um `.age` do destino off-host para o ambiente isolado. Mantém a chave privada fora do G4 e não a copies para
   o repositório nem para o pacote restaurado.
2. Decifra e extrai para uma pasta temporária vazia. Se a decifra falhar, pára; não trates um ficheiro parcial como
   recuperação válida.
3. Confirma que a extração contém uma única pasta de backup esperada e executa o ensaio contra essa pasta, não contra
   `BackupRoot` no G4:

   ```powershell
   .\scripts\web-restore-drill.ps1 -BackupRoot $restoreRoot -Backup <nome-da-pasta-extraida> `
       -Database <nome-da-base-original> -Role <papel-isolado-com-CREATEDB> `
       -ReplicaVerifier <pasta-do-pacote>\PocketVault.WebReplicaImport.exe
   ```

   O ensaio valida o manifesto, restaura o dump numa base temporária e confronta os blocos cifrados committed com os
   metadados restaurados. Se a cópia não tiver `replica\` ou não for distribuído `PocketVault.WebReplicaImport.exe`,
   omite `-ReplicaVerifier`; a réplica estática é legado e não substitui a base autoritativa nem os documentos.
   documentos vazio e configuração recuperável. Mantém `Vault:WritesEnabled` desligado; não ligues a instância à
   origem Production. Verifica que a aplicação arranca, que a autenticação recuperável foi provisionada conforme o
   host (DPAPI `LocalMachine` não migra entre máquinas). Para a verificação funcional do cliente, usa uma conta e um
   documento sintéticos criados só nesse ambiente descartável; não abras nem registes conteúdo de contas recuperadas.
5. Confirma que a base e os diretórios temporários foram removidos e guarda o registo JSON emitido pelo ensaio junto
   da evidência operacional, fora do repositório.

Regista, sem segredos nem conteúdo, data UTC, nome do backup, SHA-256 do `.age`, SHA-256 do manifesto, identificador
arranque/autenticação, limpeza dos temporários e operador. Usa o [modelo de evidência](backup-recovery-evidence-template.md)
e guarda o registo fora do repositório. Um sucesso do `web-restore-drill.ps1` no G4 local,
isoladamente, não fecha este gate. Só a evidência do ensaio completo com a cópia off-host permite avaliar se é seguro
ligar `Vault:WritesEnabled` em Production.

## Restaurar de verdade

1. Põe o site offline (`app_offline.htm` na pasta do site).
2. Base: cria uma base vazia e restaura o `database.dump`:

   ```powershell
   ```
3. Ficheiros: copia `replica\` e `appsettings.Production.json` do backup para a pasta do site; `documents\`, se existir,
   para o `Vault:DocumentsPath` configurado. `secrets\` **só** se estás no mesmo G4 que o fez.
4. **Noutra máquina, `secrets\` não abre** (DPAPI `LocalMachine`). Corre outra vez o `WebRecoveryProvisioner`
   ([web-recovery-deployment.md](web-recovery-deployment.md)), que cria os segredos novos, e regista de novo o Google
   Authenticator com o segredo de arranque novo.
5. Tira o `app_offline.htm` e confirma o login com o código do Authenticator e que o cofre abre.

## O que este backup não protege

- **`secrets\recovery-secrets.json` só se restaura na mesma máquina** (DPAPI `LocalMachine`; ver acima).
- **Não substitui backups locais do Desktop nem uma prova de sync no deployment.** O Desktop já sincroniza com o
  Server através de HTTPS, mas a cópia local continua relevante para o seu uso offline e a matriz sintética não prova
  a configuração, TLS, permissões ou recuperação do G4. O backup do Server é o mecanismo de recuperação do estado
  autoritativo partilhado; não se liga `Vault:WritesEnabled` em Production antes do ensaio real documentado.
- Não guarda o código do site: esse vem do zip do `web-package-g4.ps1`.
