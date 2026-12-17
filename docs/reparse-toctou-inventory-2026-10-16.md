# Inventário de I/O para reparse/TOCTOU

**Data:** 2026-10-16
**Estado:** inventário read-only; não constitui remediação.
**Perímetro:** `%LOCALAPPDATA%\PocketVault` e `%TEMP%\PocketVault-*` de `TemporaryOpenStore`, ambas aprovadas como raízes protegidas.

## Conclusão

`AppDataVaultPaths` (`src/PocketVault.Core/Persistence/AppDataVaultPaths.cs`) limita paths normalizados por prefixo lexical; não mantém handles nem impede troca entre validação e I/O. A migração tem de cobrir os consumidores abaixo. A abertura SQLite está concentrada em mais pontos que o repositório principal, por isso uma factory/VFS único será necessária. Nenhum store foi migrado nesta fase.

| Superfície | Consumidores | Operações atuais que precisam de fronteira por handles |
|---|---|---|
| SQLite principal `data\vault.db` | `Infrastructure/Persistence/SqliteVaultRepository.cs`; composição em `App/CompositionRoot.cs`; deteção em `App/ShellViewModel.cs` | Criação da pasta, conexões por `DataSource`, existência via `File.GetAttributes`; VFS para toda abertura e sidecar, handles para consulta/criação da pasta. |
| SQLite de backup/restauro | `Infrastructure/Backups/SqliteBackupService.cs`; `VaultRestoreSession.Validation.cs`, `.Completion.cs`; sessions/staging | Snapshot origem/destino, validação read-only, staging e promoção. Todos os bancos, inclusive temporários, precisam de VFS; toda promoção/limpeza precisa de operações relativas a handles. |
| Documentos cifrados e shards | `Infrastructure/Documents/DocumentContentStore.cs` | Diretórios, `.partial`, leitura, rename, delete, enumeração recursiva e sweep de órfãos. O sweep não pode seguir substituição de diretórios/shards. |
| Backups `.pvbak` | `Infrastructure/Backups/FullBackupService.cs`, `SqliteBackupService.cs`; composição em `App/CompositionRoot.cs` | Enumerar, criar/copy, mover/replace, retenção e apagar; temporários e arquivos que contêm snapshot. Preservar validação profunda/restore gate aprovado. |
| Restauro e staging | `Infrastructure/Backups/VaultRestoreService.cs`, `VaultRestoreSession.cs`, partes `Staging`, `Validation`, `Completion` | Ler origem, extrair staging, database e documentos, backup de preservação, promover atomicamente e limpar. Uma falha não pode remover backup nem objetos fora da raiz. |
| Configuração | `Infrastructure/Security/JsonSecuritySettingsStore.cs`, `JsonLegacySecuritySettingsFile.cs`; `Infrastructure/Persistence/JsonDesktopServerEndpointStore.cs` | Exists/read, criação de pasta, escrita temporária, replace/rename e delete. `EnsureUnderRoot` não fecha TOCTOU. |
| Licença | `Infrastructure/Licensing/LocalLicenseStore.cs` | Read, write temp, replace e cleanup do ficheiro PVLL. |
| Segredo DPAPI | `Infrastructure/Security/WindowsDpapiDeviceSecretStore.cs` | Diretório, read, temp, move, overwrite e delete; DPAPI protege conteúdo, não resolução de path. |
| Estado/ícone Windows | `Infrastructure/Windows/WindowsIntegration.cs` | Ler/escrever `integration.json`, criar/remover root/ficheiros e estado/icon. |
| Plaintext temporário | `Infrastructure/Documents/TemporaryOpenStore.cs` sob `%TEMP%\PocketVault-*` | Criar raiz de sessão, ACLs, lifecycle temporário de plaintext, read/write, limpeza e locks. Root fica separado do persistente e não pode ser partilhado entre sessões. |
| UI/arranque | `App/ShellViewModel.cs`, `App/Presentation/BackupsViewModel*.cs`, `App/App.xaml.cs` | A UI expõe/localiza paths; `ShellViewModel` consulta DB por path. `SingleInstanceGuard` recebe path apenas para derivar nomes de sincronização, sem I/O de ficheiro; substituir input por identidade estável da composição é recomendável. |

## Limites do perímetro

- `Infrastructure/Documents/FileDocumentExportWriter.cs` grava no destino escolhido pelo utilizador. É uma exportação explícita fora das duas raízes e mantém tratamento de destino próprio.
- `PocketVault.Web.Infrastructure/Vault/DiskDocumentContentStore.cs` pertence ao storage de deployment do Web, separado da AppData Desktop.
- Fixtures e testes usam diretórios temporários sintéticos; devem ser reutilizados para validar o contrato, mas não são stores persistentes de produção.

## Evidência técnica disponível

O protótipo Windows `C:\Users\<user>\AppData\Local\Temp\PocketVault-ReparseSpike-Review-20261016` demonstra, num host Windows x64, abrir/criar relativo a um handle de diretório e que uma escrita permanece no diretório original após o path ser substituído por junction. A inspeção revelou que o protótipo não testa delete/rename, traversal por todos os ancestrais, ACL, SafeHandle concurrent lifetime ou rejeição de folha reparse; o código usa `NtCreateFile`, que requer avaliação de compatibilidade/suporte para as versões Windows alvo.

O protótipo SQLite `C:\Users\<user>\AppData\Local\Temp\PocketVault-SqliteVfsSpike-20261016` confirma registro/seleção de VFS com Microsoft.Data.Sqlite 10.0.11 + SQLitePCLRaw 2.1.12, interceção `xOpen` e falha `SQLITE_CANTOPEN` quando recusado. Os outros callbacks/I/O methods continuam delegados ao VFS padrão; isto não valida confinamento, locks, WAL/SHM, sync, rename/delete ou recuperação.

As provas são apenas de viabilidade parcial. Não autorizam tratar a proteção como implementada ou iniciar a migração de stores.
