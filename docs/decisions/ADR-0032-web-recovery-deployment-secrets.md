# ADR-0032: Web Recovery deployment secrets use DPAPI LocalMachine and a dedicated IIS identity

> **Estado atualizado em 2026-10-21: substituída por ADR-0056 para o deployment Web atual.** Este documento preserva a decisão e o desenho históricos. O arranque atual não lê `RecoverySecrets`, não requer DPAPI LocalMachine nem `PocketVault.WebRecoveryProvisioner`; usar a configuração ASP.NET Core descrita em [ADR-0056](ADR-0056-web-hosting-auth-and-recovery.md). Não provisionar o formato antigo em novos deployments.

## Context


## Decision

Production loads a versioned document below the deployment base directory. Runtime database access, the one-time bootstrap secret, and (in version 2) the separate migration connection string are independently protected with Windows DPAPI `LocalMachine` and fixed application entropy before use. The document contains ciphertext only. Version 1 remains readable for existing deployments; it does not contain a migration identity and therefore cannot run Production schema migrations.

`PocketVault.WebRecoveryProvisioner` is the only supported writer. It requires elevation, accepts only the deployment path, reads Production runtime and migration connection strings without echoing them, validates that the targets match and identities differ, generates 32 CSPRNG bytes for bootstrap, gives the Base64URL bootstrap value to the operator once, and configures the `secrets` directory for `SYSTEM`, local `Administrators`, and `IIS AppPool\PocketVaultRecovery`. The pool receives read/execute only. A pre-existing secrets directory or document is refused rather than silently changed. The explicit E2E identity mode retains the version 1 shape and its existing behavior.

`LocalMachine` is deliberate: the virtual IIS AppPool identity has no dependable user profile/provisioning lifecycle for `CurrentUser` DPAPI. Local administrators can access LocalMachine DPAPI material; the dedicated identity and narrow NTFS ACL protect it from the normal IIS process and unrelated local identities.

## Consequences

The G4 deployment is Windows-only. Losing a bootstrap secret before first passkey registration requires a deliberate reprovisioning after removing the old deployment secrets under administrative control. The mechanism protects deployment credentials, not the master password, the encrypted vault format, or a hostile administrator.

The schema migration command loads the migration connection only from this DPAPI document. It never accepts credentials on its command line. Normal Production runtime continues to use the runtime identity only. Updating a version 1 deployment to version 2 requires a planned reprovisioning after backup; the provisioner refuses to overwrite an existing document, so operators must follow an explicitly reviewed replacement procedure rather than deleting it casually.
