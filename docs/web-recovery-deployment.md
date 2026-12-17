# PocketVault Web Recovery — G4 deployment (histórico)

> **Histórico de recuperação pré-ADR-0037.** Este guia descreve a antiga superfície Web estática e só de leitura,
> baseada em `replica\`. Não é o procedimento de deployment do PocketVault Server atual, que mantém estado
> autoritativo partilhado e tem sync Desktop. Para direção atual, consultar [architecture.md](architecture.md),
> [server-portability.md](server-portability.md) e [web-backup.md](web-backup.md). Mantém-se aqui apenas para
> recuperar ou compreender instalações antigas; não usar estes passos para declarar suporte de Production.

To update a site that is already running, follow [web-g4-update.md](web-g4-update.md) instead of publishing over it.

## Prepare the replica

Publish the Web host, importer and provisioner into the same dedicated Web deployment directory (the tools resolve their relative output below their own application directory):

Use `scripts/web-publish-next.ps1 -Output <nova-pasta> -WithTools` on the ASUS A15. It publishes
the Server, replica importer and recovery provisioner as self-contained `win-x64`, and refuses to
include the site's secrets, replica or Production settings. Copy the resulting folder to the G4
only through the reviewed update procedure in `web-g4-update.md`.

On the G4, place the `.pvbak` or `.pvbak-full` outside the IIS folder, then run the importer from its published directory:

```powershell
cd C:\PocketVaultWeb
./PocketVault.WebReplicaImport.exe --backup D:\Recovery\vault.pvbak --output replica\vault.json
```

The command validates a full container member-by-member, or validates a normal `.pvbak` as a bounded SQLite snapshot before reading its encrypted header/envelopes. It writes only an encrypted v2 replica, prints the `VaultId` for operational verification only, and never asks for or receives the master password. A normal `.pvbak` is sufficient for passwords and notes; it does not provide any separately stored document attachments.

## Import into the Server store (ADR-0036/ADR-0037)

Quando o PocketVault Server passa a manter o estado autoritativo partilhado, a réplica em ficheiro é substituída por
pasta publicada:

```powershell
cd C:\PocketVaultWeb
```

envelopes de entradas/notas em `vault_headers` e `encrypted_vault_records`. É idempotente para o mesmo ciphertext e
recusa o mesmo identificador com conteúdo diferente. Documentos ainda não são importados por este comando. Faça
primeiro backup da base de destino (`scripts/web-backup-g4.ps1 -Reason pre-update`), como em qualquer mudança de
armazenamento.

For a first move from the file replica to the Server store, run the migration command first, then
run this import once with the approved source backup and target credentials through
its protected prompt. Verify the reported `VaultId` against the approved source before setting
`Vault:ReplicaSource=Store`. On routine updates, do not repeat the import without a specific reason.
Keep `Vault:WritesEnabled=false`; the separate ADR-0036 backup/restore gate is still required before
enabling writes.

## Provision deployment secrets

Create the IIS Application Pool named `PocketVaultRecovery`, then run an elevated PowerShell once from the published folder:

```powershell
cd C:\PocketVaultWeb
.\PocketVault.WebRecoveryProvisioner.exe --deployment C:\PocketVaultWeb
```


Version 1 remains usable for normal runtime, but does not contain a migration identity. The migration
command fails closed if it is missing. The current provisioner deliberately will not upgrade or
replace an existing protected document; an existing G4 deployment with version 1 therefore needs a
separately reviewed secret-upgrade procedure before Production migrations can run.

## Production configuration

Publish the Web project into a dedicated IIS folder. Keep only non-secret configuration in a local `appsettings.Production.json` (excluded from the ZIP and source control):

```json
{
  "AllowedHosts": "<g4-name>.<tailnet>.ts.net",
  "VaultReplica": { "Path": "replica/vault.json" },
  "Vault": { "ReplicaSource": "Store", "WritesEnabled": false },
  "PocketVault": {
    "Deployment": { "Mode": "Production" },
    "ExtensionAuth": {
      "ClientId": "<client-id-publico-aprovado>",
      "ExtensionId": "<id-exato-da-extensao-publicada>",
      "RedirectUris": ["https://<redirect-exato-registado>"],
      "Scopes": ["vault.read"],
      "CorsOrigins": ["chrome-extension://<id-exato-da-extensao-publicada>"]
    },
    "SchemaMigrations": {
      "BackupRoot": "<pasta-de-backups-fora-do-site>",
      "RestoreProofPath": "<pasta-de-backups>\\restore-drills\\<prova>.json"
    }
  }
}
```

`RpId` and `Origins` are not needed any more (ADR-0033); a file that still has them is fine, they are ignored.


Preserve the existing PocketVault HTTPS binding, valid Tailscale certificate and approved `.ts.net`
origin. The update procedure currently records `host.tailnet.example:8003`; an observed
binding mismatch is STOP. Do not change Tailscale Serve `:8004`, create HTTP/wildcard/LAN/Internet
bindings, or affect HomeCloud/G4Explorer. The IIS application-pool identity needs read access to
the application role.

## First use and replacement

Open the exact HTTPS Tailscale URL, use the bootstrap secret once to register the Google Authenticator (or a passkey, on a build that still has them), then sign in with its code and unlock with the master password (ADR-0033). The browser receives ciphertext only and decrypts it locally. Re-running the importer replaces the static replica; restart the IIS application after a replacement. If bootstrap is lost before registration, an administrator must deliberately remove the protected deployment secrets and run the provisioner again; it cannot recover the old value.

The Web UI deliberately has no create, edit, delete, favorite-toggle, upload, or sync operation. Keep the original backup independently. The site itself is backed up by a scheduled routine, and restored with a drill you can run monthly: see [web-backup.md](web-backup.md).
