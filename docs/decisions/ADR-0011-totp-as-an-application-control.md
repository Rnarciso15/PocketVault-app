# ADR-0011: TOTP as an application control, not as vault protection

Status: Accepted

## Context

The user asked for a second factor so that possession of the drive would not be
enough to open the vault, then chose TOTP on a phone over a hardware key after
being shown what each one buys.

`docs/future-second-factor.md` had already found the blocking argument, and it has
not gone away. RFC 6238 verification needs the shared secret. PocketVault is
offline and portable, so the only place that secret can live is the drive. An
attacker who takes the drive takes the secret with it; if they also obtain the
master password, they can generate valid codes themselves. Worse, they need not
bother: the code is checked by the application after the vault is already open, so
an offline attacker skips the check entirely and decrypts the database directly.

A hardware key with FIDO2 `hmac-secret` does not have this problem, because the
secret never leaves the device and participates in unwrapping the vault key. The
user does not have one and does not intend to buy one. That is a legitimate choice,
and this decision records what it costs rather than pretending it costs nothing.

## Decision

1. TOTP is implemented as an **application-level control**, verified after the
   master password has already opened the vault. It gates the interface. It does
   **not** take part in key derivation, key wrapping, or any AEAD context.
2. The secret is stored encrypted under the vault key, like any other secret, and
   is therefore readable exactly when the vault is already readable.
3. Every surface that offers or explains the feature must say what it does not do,
   in plain words, at the point of use. Enrolment that only says "protect your
   vault" is a lie by omission and is not acceptable here.
4. `threat-model.md` gains TOTP explicitly **out** of scope for drive theft and
   offline attack. `security-invariants.md` is unchanged, because no invariant
   moves.
5. The existing recovery key covers a lost phone. No new recovery mechanism is
   introduced, and the recovery path must not be weaker than the code it replaces.
6. RFC 6238 is implemented from the specification over .NET's HMAC primitives and
   proven against the published test vectors. No new dependency is taken for six
   digits and an HMAC, and nothing here is invented cryptography.

## What this protects, and what it does not

**Protects:** an unlocked computer left unattended, a household member or colleague
who knows or guesses the master password, and shoulder-surfing followed by someone
opening the application later. These are real and probably the likeliest ways this
vault gets opened by the wrong person.

**Does not protect:** a stolen or copied drive. Someone with the files and the
master password decrypts the database without ever running PocketVault, and the
TOTP secret is inside those files anyway. No amount of interface work changes this.

Anyone who wants the second property has to move to a factor whose secret never
sits beside the data — the FIDO2 path already plumbed in the tree, or a key file
kept off the drive. Both remain available and neither is authorised by this ADR.

## Consequences

The vault is meaningfully harder to open by hand and exactly as hard to open by
attack. The feature must never be described as protecting against drive theft, in
the interface, in the README or in a release note.

The secret is a long-lived credential for the phone application as well. Enrolment
shows it once, and the interface must warn that a screenshot of the QR or the
secret is the whole factor in plaintext.

## Rejected

**Deriving the vault key from the TOTP code.** A six-digit code has about twenty
bits of entropy and rotates every thirty seconds; using it as key material would
add a weak, expiring input to a key that must not expire.

**Storing the secret outside the vault, on the drive.** Anyone with the drive gets
both anyway, and it would put a bare secret in a file the vault does not
authenticate.

**Storing the secret with DPAPI on the computer.** It would break the promise that
the drive works on any Windows machine, and a factor that fails on a new computer
at the moment it is needed is worse than no factor.

**Calling it two-factor authentication.** It is a second step, not a second factor
in the sense that matters against the threat the user first described.

## Five-hour validation window — 2026-09-08

The user authorises remembering successful TOTP validation in process memory for five hours. Password unlocks do not extend the deadline. Normal locks and hiding to the tray retain this non-secret grant, while still disposing vault access. Expiry locks an open vault on activity or the ten-second timer. Volume removal and explicit process exit discard trust; restarting requires a code. No trust is persisted across process exits. Enrollment starts a fresh window; disabling TOTP revokes it. UTC and monotonic elapsed time bound the window. No storage format, key derivation or password rule changes.

## Implementation note — concurrent expiry observation (2026-10-24)

The five-hour policy is unchanged. The local WPF expiry callback now consumes an expired grant through `TryExpireVerification`; the TOTP service coordinates expiry observation, revocation and successful grant renewal so the UTC and monotonic bounds cannot be observed half-updated during a concurrent verification. Deterministic repeated-expiry regression coverage uses the existing `IClock` seam. No vault format, key derivation, or persistence changes.

Validation follow-up (2026-10-24): a lock/cancel that interrupts an in-flight MFA verification also revokes any grant written before the session operation observes revocation; ordinary post-authentication locks still retain trust. `EvaluateAutoLockAsync` captures the session identity and only locks if that same session remains current after expiry is claimed, preventing a delayed callback from locking a newly authenticated session. Deterministic unit coverage passed. Release build and Unit 1307/1307, Integration 397 passed/4 clipboard skips, and isolated Web Integration 293/293 passed. Full harness Web phase had SQL connection-refused failures; rerun in an isolated SQL test environment passed. No old production binary was run: the prior intermediate marker state is reconstructed in a deterministic test. Interactive WPF authentication remains unvalidated. The five-hour lifetime, mandatory MFA gate and client-side application-control limitation remain unchanged; no cryptographic or persistence behavior was added.

Validation follow-up (2026-10-24): `IClock` exposes monotonic timestamp/elapsed operations; production remains `Stopwatch`, while tests control UTC and monotonic time. The latest full harness run passed Release build, Unit 1308/1308, Integration 397/401 (four clipboard skips, zero failures), Web Integration 293/293, and the synthetic performance phase. SQL stayed healthy without restarts/OOM throughout. The harness status is still failed because the WPF runner exited before authentication (`Wait-Element` is undefined); WPF three-cycle validation remains open. See `docs/testing/WPF_DOCKER_TEST_REPORT.md`.
