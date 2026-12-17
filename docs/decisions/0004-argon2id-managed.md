# ADR-0004: Use a managed Argon2id implementation for Phase 1

Status: Accepted with review trigger

Use `Konscious.Security.Cryptography.Argon2` 1.3.1 for the initial crypto foundation. It is a stable, widely used, MIT-licensed managed implementation of Argon2 v1.3 and avoids native runtime prerequisites that would violate true portable execution.

`Sodium.Core` 1.4.1 was rejected because its own installation guidance states that Windows requires the Visual C++ Redistributable and that the binding is in maintenance mode. `LibSodium.Net` was rejected because its available release is pre-1.0 alpha. Isopoh was rejected because its latest package is older and explicitly single-maintainer.

The managed implementation cannot guarantee immediate erasure of its internal Argon2 working memory. PocketVault must zero buffers it owns, keep the KDF boundary narrow, test against independent vectors before release, and repeat this dependency review during Phase 9 or when a mature portable binding becomes available.

The package is pinned to 1.3.1. Any version or provider change is a cryptographic migration decision requiring an ADR and compatibility vectors.

Primary references reviewed on 2026-09-03: [RFC 9106](https://www.rfc-editor.org/rfc/rfc9106.html), [Konscious source](https://github.com/kmaragon/Konscious.Security.Cryptography), [NuGet package](https://www.nuget.org/packages/Konscious.Security.Cryptography.Argon2/1.3.1), [Sodium.Core portability notes](https://github.com/ektrah/libsodium-core/blob/master/INSTALL.md), and [libsodium Argon2id API](https://doc.libsodium.org/password_hashing/default_phf).
