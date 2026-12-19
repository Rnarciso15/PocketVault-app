# PocketVault — free, open-source Portuguese password manager

<img src="branding/pocketvault-primary-blue.png" width="96" alt="PocketVault logo">

PocketVault (also written **Pocket Vault** or **PocketVault Password Manager**) is a free, open-source password manager developed in Portugal by **Rodrigo Narciso** for Windows. The WPF desktop app keeps passwords, notes and documents in an encrypted local vault that works offline. An optional web vault and a Chrome extension use the same account, and everything is encrypted on your device before it syncs.

Official website: [pocketvault.pt](https://pocketvault.pt) ([Português](https://pocketvault.pt/) · [English](https://pocketvault.pt/en/))

Official Help Centre: [PT-PT](https://help.pocketvault.pt/pt-PT/) · [EN](https://help.pocketvault.pt/en/)

Windows app: [Microsoft Store](https://apps.microsoft.com/detail/9P9BGVMS9VXL)

**Identity:** This is the Windows PocketVault project maintained in `Rnarciso15/PocketVault-app`, not other products with the same or a similar name. The local Windows vault can be used offline without an account. Web access and optional encrypted cloud synchronisation have separate requirements; refer to the product documentation for details.

## Source layout

| Folder | Content |
|---|---|
| `src/PocketVault.Core`, `.Application`, `.Infrastructure` | Domain, cryptography and vault format; use cases; adapters |
| `src/PocketVault.App`, `.ClipboardGuard`, `.Sync` | Windows desktop app, clipboard protection, sync client |
| `src/PocketVault.Web`, `.Web.Application`, `.Web.Infrastructure` | Web vault, API and persistence (EF Core, SQL Server) |
| `src/PocketVault.BrowserExtension`, `.BrowserCore` | Manifest V3 extension and shared browser crypto |
| `tests/` | Automated tests (.NET and Node) |
| `tools/` | Helpers used by the test projects |
| `design-system/`, `branding/`, `marketing/` | Design tokens, brand assets, public website |

## Build and test

Requirements: Windows, .NET SDK 10 (see `global.json`), Node.js 24. Always build sequentially:

```powershell
dotnet restore
dotnet build PocketVault.slnx --configuration Release -m:1
dotnet test PocketVault.slnx --configuration Release --no-build -m:1
```

`PocketVault.Web.IntegrationTests` needs SQL Server. Tests use synthetic data only; never put real vaults, passwords or keys in this repository.

## Support

[Support PocketVault on Buy Me a Coffee](https://buymeacoffee.com/pocketvault) (optional).

## Licence

GNU AGPL-3.0-only. See [`LICENSE`](LICENSE), [`NOTICE`](NOTICE) and [`THIRD-PARTY-NOTICES`](THIRD-PARTY-NOTICES).
