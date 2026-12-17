# ADR-0015: Remove the YubiKey dependency, keep the seam it plugged into

Status: Accepted

## Context

ADR-0010 regularised the security metadata that arrived without process, and left one
question open in as many words: either FIDO2 gets wired to unlocking under its own
decision, or the `Yubico.YubiKey` dependency goes. It has stayed open since.

The user has since chosen TOTP as the second factor (ADR-0011), knowing and accepting
that it does not protect a stolen drive the way a hardware key would. That choice
makes FIDO2 not the next thing, nor the thing after. Meanwhile the dependency ships:
`Yubico.YubiKey.dll`, `Yubico.Core.dll` and the native `Yubico.NativeShims.dll` are
**5.2 MB of the 189 MB installation**, travelling on the drive in service of code
nothing can reach.

ADR-0010 said keeping it was "a choice that costs every day and earns nothing". This
is the day that stops.

## Decision

**The `Yubico.YubiKey` package and `YubicoFido2FactorProvider` are removed.** Those
are the only two places that touch the vendor: one `PackageReference` and one file.

**Everything else stays**, and the boundary is deliberate:

- `IExternalKeyFactorProvider` remains. It is our own contract, costs nothing, and
  describes a factor whose secret never leaves the device — the property TOTP does
  not have. A future factor, hardware or otherwise, plugs into it without redesign.
  `VaultSecurityServiceTests` already exercises it through a fake provider, so it
  stays covered rather than becoming untested scaffolding.
- `AddFidoFactorAsync`, `OpenWithFidoAsync` and `DeriveFidoEnvelopeKey` remain, for
  the same reason and at the same cost: zero bytes.
- **Every format constant remains**: `VaultKeyEnvelopeKind.Fido`,
  `EnvelopePurpose.FidoWrappedVaultKey`, `FidoFactorRecord`, and the `FidoEnvelopes`
  and `FidoFactors` fields of the security metadata.

That last point is not caution for its own sake. ADR-0010 rejected deleting this code
with a specific argument that still holds: removing a reader without removing the data
is how a format acquires an unreadable corner. Vaults written by earlier builds may
carry these fields, and a value that has ever been persisted is not free to reuse.
The enum values stay spent.

## Consequences

The installation loses 5.2 MB and three assemblies, one of them native. On a drive
that writes slowly that is time saved on every update, and it is 5.2 MB of
third-party code that no longer runs on machines the user borrows.

**Bringing FIDO2 back is a fresh decision, not a revert.** Restoring the package would
mean re-reviewing the vendor at whatever version is current, and answering what
`docs/future-second-factor.md` still asks and this ADR does not: recovery after losing
the key, resistance to an offline copy of the drive, and what happens on a new
computer with no network. None of that is settled by re-adding a `PackageReference`.

The recovery key keeps working exactly as before: it derives from the master key and
the recovery key together and never involved a hardware factor.

## Rejected

**Removing the contracts and the service methods too.** They are ours, they cost
nothing on disk, and they are the reviewed shape of a factor that participates in
unwrapping the vault key. Deleting them would throw away a design in order to save
zero bytes, and the next attempt would start from a blank page.

**Removing the format constants.** See above: enum values that have been persisted
are spent, and a reader removed without its data leaves a corner nothing can read.

**Keeping the package until FIDO2 is actually built.** That is the position ADR-0010
left in place, and it has cost 5.2 MB on every install since, for a capability with
no route to the user and no date.
