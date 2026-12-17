# ADR-0102 — Cofre fora do armazenamento virtualizado do pacote MSIX

- Estado: **Aceite e implementado** · Data: 2026-12-05 · Complementa o [ADR-0101](ADR-0101-distribuicao-desktop-pela-microsoft-store-2026-12-05.md); abre uma exceção controlada à regra «caminhos persistentes sob `%LOCALAPPDATA%\PocketVault`» só quando há identidade de pacote.

## Contexto
Um pacote MSIX *full trust* tem as escritas em `%LOCALAPPDATA%` (Local, Roaming e Menu Iniciar) redirecionadas para um armazenamento privado do pacote, apagado ao desinstalar ([documentação](https://learn.microsoft.com/en-us/windows/msix/desktop/desktop-to-uwp-behind-the-scenes)). Ficheiros novos num cofre SQLite (WAL, journal, documentos, backups) ficariam no armazenamento privado e o resto no caminho real: perda de dados ao desinstalar e estados inconsistentes. A alternativa documentada, desligar a virtualização ou excluir pastas ([virtualização flexível](https://learn.microsoft.com/en-us/windows/msix/desktop/flexible-virtualization)), exige a capability restrita `unvirtualizedResources`, que a Microsoft descreve para casos estreitos e pode impedir a certificação.

Prova empírica (2026-12-05, pacote registado em modo de programador, dados sintéticos; `docs/evidence/msix-store/`): uma escrita sintética em `%LOCALAPPDATA%` ficou invisível fora do pacote e foi apagada ao desinstalar; uma escrita em `%USERPROFILE%` ficou real e sobreviveu à desinstalação e à reinstalação.

## Decisão
1. Com identidade de pacote (`PackageIdentity.IsPackaged`), `AppDataVaultPaths.Root` passa a `%USERPROFILE%\PocketVault` (fora do âmbito virtualizado); sem pacote (MSI, Inno, portátil, testes) nada muda. `LegacyRoot` continua a ser `%LOCALAPPDATA%\PocketVault`.
2. Sem capabilities restritas além de `runFullTrust`.
3. Migração `LegacyDataMigration`: só com consentimento (Sim/Não/Cancelar), por cópia para pasta de preparação, verificação SHA-256 de cada ficheiro, promoção por rename, ACL só utilizador e SYSTEM, marcador `migration.json` sem segredos. **Nunca** altera nem apaga a origem; exclui `data\.open` (texto em claro temporário), `tmp` e `logs`; recusa substituir uma pasta de destino com conteúdo; «Não» começa um cofre novo e regista a decisão; «Cancelar» fecha sem criar nada.
4. Formato do cofre, criptografia, KDF e DPAPI não mudam. O nome do mutex de instância única deriva do caminho: MSI/Inno e MSIX não se excluem mutuamente; depois de migrar, a instalação anterior deve ser desinstalada ou deixada de usar.

## Consequências e limites
- O cofre MSIX fica visível no perfil do utilizador (não oculto em AppData); a desinstalação do pacote não apaga o cofre (intencional) e não há remoção automática.
- Cópia em duas localizações até o utilizador remover a antiga; divergências depois da cópia são do utilizador (documentado no diálogo).
- Não protege contra outro processo do mesmo utilizador (modelo de ameaça inalterado, ADR-0037).
