# ADR-0006: PocketVault Creator installs only a signed clean distribution

Status: Accepted (clean-install-only promotion superseded by ADR-0009; PocketVault Creator itself removed by ADR-0037)

See [ADR-0009](ADR-0009-pocketvault-creator-update-and-repair.md) for explicit update/repair, and
[ADR-0037](ADR-0037-desktop-instalado-sem-creator.md) for the decision to drop Creator and portable
distribution entirely. The original decision below is retained as history.

PocketVault Creator is a separate WPF application that prepares a new portable
installation at `X:\PocketVault`, where `X` is explicitly selected by the user.
It never opens, creates, copies or authenticates a vault, and it never receives a
password principal, salt, VEK, VaultId, database or PocketVault runtime data.

The Creator accepts only a bundled, release-produced `distribution\PocketVault`
payload. A versioned canonical manifest lists each allowed file by normalized
relative path, byte length and SHA-256. It is protected by a detached ECDSA
signature verified against a public key pinned by key ID in the Creator. The
private release key is external to source control and release artefacts; the
repository deliberately contains no production key. Until release signing is
provisioned, the Creator refuses a production payload while tests use generated
synthetic keys only.

The Creator copies into a same-volume `.pvc-staging-<guid>` directory, verifies
every copied hash, then promotes it to `X:\PocketVault` only if that destination
does not exist. It never overwrites, merges, formats or removes arbitrary files.
On cancellation/failure, cleanup is limited to staging folders containing its
matching ownership marker. Same-volume directory promotion narrows ordinary
failure exposure but does not claim crash atomicity on exFAT or protection against
power loss or physical removal.

Drive discovery includes Windows `DriveType.Removable` volumes and volumes whose
storage bus reports USB, accommodating USB devices reported as `Fixed`; network,
optical, unknown and unready drives are excluded. No destination is selected
automatically.
