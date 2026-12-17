# ADR-0017: Encrypted notes, stored as Markdown

Status: Accepted

## Context

The vault held one kind of record: a login entry, a handful of short fields, padded to a
bucket between 256 and 4096 bytes. The request was for notes — formatted text, headings, lists,
and fenced code blocks with syntax highlighting for C#, KQL, SQL, JSON, XML, JavaScript and
PowerShell — and, later, a document vault.

Two questions had to be answered before any code: what a note is stored as, and where it sits
relative to entries.

## Decision

### Markdown, not a WPF document

A note is a `string` of Markdown inside an encrypted envelope. Not a `FlowDocument`, not a
bespoke JSON tree.

The reason is what happens in ten years. A vault exported to plain text still yields readable
notes; a serialised XAML blob yields an artefact that needs this application, and this version
of WPF, to mean anything at all. That trade was accepted deliberately: no arbitrary colours,
fonts or nested tables, in exchange for content that outlives the program holding it.

The user chose this explicitly when offered the alternative of a richer structured format.

### A separate table, a separate purpose

Notes live in a `notes` table of `(note_id, revision, envelope)`, mirroring `entries`, and the
envelope carries `EnvelopePurpose.VaultNote` rather than `VaultEntry`. The purpose is
authenticated, so an envelope written as a note cannot be read back as a password, or the
reverse; the note id and vault id are in the same authenticated context, so a note cannot be
moved between records or between vaults. There are tests for all three.

Reusing the entries table with a discriminator was rejected: it would have put two record
shapes behind one model and made every entry read pay for a column it does not use.

### Created on demand, like the security metadata

The table is created with `CREATE TABLE IF NOT EXISTS` the first time notes are touched, which
is exactly what ADR-0010 did for `vault_security`. This is purely additive — nothing existing
changes shape, no versioned migration is required, and a vault that never stores a note never
grows the table. A vault written before notes existed reads as having none.

`IVaultRepository` gained the note methods as default interface implementations, the same
pattern the security metadata used, so nothing that implemented the interface before had to
change to keep compiling.

### Its own padding ladder

Entries pad to 256–4096 and then to whole 4 KiB blocks. Notes start at 512 and double to
64 KiB. A note is usually a few hundred bytes and occasionally tens of kilobytes, so padding
the small ones to a 4 KiB block would be a large relative cost for no extra secrecy. The size
still leaks an order of magnitude, exactly as it does for entries, and nothing finer.

Content is capped at 256 KiB. That keeps a note inside the same "encrypt it whole, hold it in
memory" model the rest of the vault uses. Anything file-shaped belongs in the document vault,
which is designed for streaming and is a separate decision.

### Hand-written parser and highlighter

Neither the Markdown reader nor the syntax highlighter is a dependency.

For Markdown, a full CommonMark implementation brings HTML passthrough with it, and HTML in a
note is a rendering surface a password manager has no business interpreting. The subset here is
headings, lists, emphasis, inline code and fenced blocks; anything unrecognised stays literal
text, which is the safe direction to fail in — a reader sees the characters they typed rather
than losing them to a rule they never asked for.

For highlighting, the honest description is a lexer, not a parser. It knows strings, comments,
numbers and keywords, which is what the eye needs. It does not know scope, types or validity,
and where a language needs real structure to be coloured properly — XML being the obvious one —
the result is an approximation. A property test asserts that tokenising and re-concatenating
returns the input unchanged for every language, because a scanner that drops a character drops
it from the note.

## Consequences

Notes reuse the entry security model wholesale: same envelope, same AEAD, same authenticated
context, same optimistic-concurrency revisions, same `ThrowIfRevoked` barrier before every
write as security invariant 16 requires. What is new is one table, one purpose byte and one
padding ladder.

The editor is a plain text box over Markdown with buttons that insert markers, not a WYSIWYG
surface. A rich editor would round-trip its own model back to Markdown on every keystroke, and
every round trip is a chance to lose what the user wrote.

## What this does not do

- **No images.** Inline images are blobs, and blobs belong to the document vault's design. v1
  is text.
- **No search inside notes.** The list shows titles; content is decrypted only when a note is
  opened. Searching content would mean decrypting every note on every keystroke.
- **No note is a password.** The preview allows selection so a reader can copy a command out of
  a code block, and that copy goes through the ordinary system clipboard rather than the
  vault's owned-clipboard path — so it carries no automatic expiry. Notes are not secrets with
  a lifetime; if a note holds a credential, it is the user's decision and not one this design
  protects against.
- **The size of a note is still visible** to whoever holds the file, to the nearest bucket, as
  it is for entries.
