# Deployment de autenticação da conta Web

> **Estado vigente (ADR-0056, 2026-10-21):** a aplicação já não exige `RecoverySecrets`, DPAPI `LocalMachine` ou provisionador no servidor. O SQL runtime e demais opções vêm da configuração ASP.NET Core, tipicamente variáveis `ConnectionStrings__PocketVaultAuth`, `PocketVault__Auth__OwnerBootstrapCode` e `PocketVault__Auth__OwnerBootstrapCodeExpiresUtc` no painel. A migração SQL continua um comando explícito com uma ligação diferente. O primeiro registo Owner exige código aleatório de uso único com expiração UTC; sem código ou prazo válido, o registo fica fechado.

## Data Protection e MonsterASP.NET

O host Web fixa `ApplicationName` como `PocketVault.Web` para manter isolamento e compatibilidade de cookies/tokens entre versões. O projeto não define uma pasta própria para o key ring: em IIS, conserva os defaults ASP.NET Core. Novos segredos TOTP de conta usam Data Protection com finalidade versionada; valores DPAPI antigos permanecem legíveis para migração e devem ser substituídos por reinscrição de TOTP. O TOTP administrativo local tem fronteira própria. Não configurar key ring numa pasta temporária ou de publish. Consultar [pré-produção MonsterASP Free](monsterasp-free-preproduction.md) para validar a persistência do key ring após recycle/redeploy.

Antes de autenticação no MonsterASP, validar no alvo a localização efetiva do key ring e continuidade após recycle/redeploy com um cookie sintético. Esta validação ainda não foi executada. A configuração sensível fica fora do pacote e do repositório. No bootstrap inicial, configurar também o prazo UTC round-trip (`PocketVault__Auth__OwnerBootstrapCodeExpiresUtc`); o registo recusa código sem prazo ou após expiração. Não usar dados reais antes de haver backup/restauro aprovados e limites do alojamento confirmados.

The Web account boundary is separate from browser vault unlock and the encrypted record store.
explicit non-wildcard `AllowedHosts`, a canonical non-empty
`PocketVault:WebAuthn:InitialVaultId` (the section keeps the name it had when it also held a passkey's
relying party; `RpId` and `Origins` are no longer read, ADR-0033), and a temporary first-Owner bootstrap code supplied outside source
control. `InitialVaultId` is not a secret: it is the canonical GUID already present in the
`VaultHeader` of the encrypted Vault that this deployment will serve. It is selected by the
operator; it never comes from the browser, a registration or sign-in request or an encrypted-record route.

The RP identity is never inferred from a request or forwarded header. A future reverse proxy must
be listed explicitly as trusted before forwarded headers are enabled. Tailscale is network defence
in depth, not account authentication or vault authorization. Development uses only
`https://localhost:7083` and synthetic data. When `VaultReplica:Path` is configured in
Development, the host derives the initial identity from the strict local replica header and rejects
a separately configured `InitialVaultId` if it differs. Generate the synthetic v2 fixture first;
never copy a production VaultId or replica into this repository.

The authentication schema contains `accounts`, `totp_credentials`, `totp_enrollments`, `vaults`,
`vault_memberships`, `web_sessions`, `desktop_clients`, bootstrap state and migration history. `desktop_clients`
stores only the SHA-256 digest and operational metadata of a revocable credential bound to one vault. `passkey_credentials` and
`webauthn_challenges` are still created but are no longer used.

The Browser Extension public client is configured explicitly in
`PocketVault:ExtensionAuth`: `ClientId`, the 32-character Chromium `ExtensionId`, the exact
`RedirectUris` entry `https://<ExtensionId>.chromiumapp.org/`, `Scopes` containing only
`vault.read`, and `CorsOrigins` containing only `chrome-extension://<ExtensionId>`. Invalid or
incomplete configuration leaves the extension routes unmapped. The access token lifetime is
centrally bounded to 1–30 minutes and defaults to 30 minutes; authorization codes default to five
minutes and OAuth/management transactions to ten. No client secret or refresh token is configured.

Extension authorization uses a dedicated server page and same-origin TOTP POST protected by
antiforgery. The first approval, added scopes, and a revoked grant require explicit consent again.
Each TOTP is checked by the existing account lockout and anti-replay store. This flow does not
create or reuse the Web session cookie. The authorized-apps page requires TOTP and uses one-time,
CSRF-bound revocation transactions; revoking a grant revokes its access tokens. Bearer access is
limited to `vault.read`, the account's owner vault IDs, and the live encrypted vault header.
Web cookie authentication, antiforgery, and write-route behavior remain unchanged.

The separate encrypted-record store contains only opaque envelopes and revisions. Neither boundary
uses Desktop `vault.db`, plaintext, master password, MK, VEK or `CryptoKey`; the Server-side Desktop credential exists,
O armazenamento local protegido e a coordenação de sync continuam em evolução e não substituem os gates operacionais
de backup/restauro. The development replica is mapped only in Development and is never a Production API surface.

## Uploads de documentos abandonados

O Server só limpa uploads abandonados se o operador definir `Vault:DocumentUploads:CleanupAfterHours` com um inteiro
positivo. A rotina corre no arranque e depois, no máximo, uma vez por hora. Para cada upload anterior à idade
blocos cifrados em disco. Um upload que tenha sido committed em concorrência fica intacto. Começar com 24 horas é uma
política operacional razoável para o MVP; o valor depende da ligação e do tamanho dos documentos e deve ser registado
no procedimento do host.
