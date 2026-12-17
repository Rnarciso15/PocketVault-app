# Vendored Argon2id

PocketVault vendors selected files from:

- Package: `argon2id`
- Version: `1.0.1`
- Upstream repository: `openpgpjs/argon2id`
- License: MIT
- npm package:
  `https://registry.npmjs.org/argon2id/-/argon2id-1.0.1.tgz`
- npm integrity:
  `sha512-rsiD3lX+0L0CsiZARp3bf9EGxprtuWAT7PpiJd+Fk53URV0/USOQkBIP1dLTV8t6aui0ECbymQ9W9YCcTd6XgA==`

The upstream MIT license is preserved in `LICENSE`.

## Where the files live

The package is split across two places since the browser code is built with Vite, and both keep a
copy of `LICENSE`:

- `lib/*.js` are here, in `src/PocketVault.BrowserCore/src/kdf/argon2id/`. They are **inputs to the
  bundle**: Vite inlines them into the vault page's script, so the browser no longer fetches these
  files as they are. The hashes below are of these inputs, unchanged by the move.
- `dist/*.wasm` stay in `src/PocketVault.Web/wwwroot/security/argon2id/dist/`, served exactly as
  vendored, because the Web adapter `Client/security/argon2id-loader.js` fetches them by absolute
  path at run time and passes their bytes to BrowserCore.

## Vendored files

SHA-256 values from the unmodified npm 1.0.1 package:

- `lib/argon2id.js`
  `B8BC291837A1379336110F6A30F0F68BCE7A88A17299A8980AE4CB9B7DBC20B4`
- `lib/blake2b.js`
  `DB62F6C855236A248E2DEDFD7B9E09C60406377488246E834B2C6747E1EA58F9`

- `dist/simd.wasm`
  `50647E10FC8E0ADBA4F60726F3F0D77DB0E3C73516B05A83AD10390B3A8B4B0E`
- `dist/no-simd.wasm`
  `1F16D8DE5A6D8A3A4FAD5885C4784F57713D3626FD7D55F852FD79ECADBC4F8E`

## PocketVault compatibility patch

`lib/argon2id.js` is intentionally modified.

Upstream 1.0.1:

    const passwordBYTES_MIN = 8;

PocketVault:

    const passwordBYTES_MIN = 1;

Reason:

The existing PocketVault Desktop cryptographic contract accepts any
non-empty master-password byte sequence. Existing valid Desktop vaults
therefore may have master passwords shorter than 8 UTF-8 bytes.

The upstream JavaScript wrapper rejects those inputs before Argon2id is
executed. The underlying implementation was verified to interoperate with
PocketVault Desktop for the frozen three-byte UTF-8 password `abc`.

PocketVault continues to reject an empty master password.

SHA-256 of the patched `lib/argon2id.js`:

`5E14477D93770E4871227E7786C3BA9177BBE90941CFFEF36837A18A6545348F`

The remaining vendored files are byte-for-byte identical to the npm 1.0.1
package at the hashes listed above.

## Interoperability protection

PocketVault tests freeze both:

- the existing Unicode Desktop/Web Argon2id vector;
- a short-password Desktop/Web vector using the synthetic password `abc`.

Both use the production PocketVault parameters:

- Argon2id
- memory: 262144 KiB
- iterations: 3
- parallelism: 4
- output: 32 bytes

The Web interoperability test loads the vendored production JavaScript and
WASM assets directly rather than deriving through the npm dependency.

## Review limitations

Vendoring and interoperability tests do not constitute an independent
cryptographic audit.

The JavaScript implementation creates temporary password-derived data that
cannot all be explicitly zeroed, and WebAssembly memory lifetime is subject
to browser/runtime behavior.

The current upstream build process has not been established as a
reproducible build of these exact WASM binaries. The reviewed npm binaries
are therefore retained by exact hash rather than rebuilt locally.
