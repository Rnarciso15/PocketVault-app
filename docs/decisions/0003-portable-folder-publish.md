# ADR-0003: Use self-contained folder publication

Status: Accepted

> **Nota de 2026-10-01 (ADR-0037):** a publicação continua a ser esta pasta self-contained, mas deixou de ser «portátil» no sentido de correr de uma pen com os dados ao lado: os dados vivem em `%LOCALAPPDATA%\PocketVault`. O título da decisão (nome do ficheiro) mantém-se por história.

Publish self-contained for `win-x64` as a normal folder. Trimming, ReadyToRun, NativeAOT, and single-file are rejected for the MVP because compatibility, auditability, native SQLite/Argon2 assets, signing, and predictable no-extraction behavior matter more than package size or marginal startup gains.

