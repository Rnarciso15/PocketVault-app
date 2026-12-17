// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Import;

/// <summary>
/// Abre o ficheiro que o utilizador escolheu para importar. O caminho é uma entrada efémera e só de
/// leitura (ADR-0008), e a porta existe porque abrir um ficheiro é a única coisa do importador que
/// depende do sistema de ficheiros.
/// </summary>
public interface IImportFileOpener
{
    /// <summary>Abre o ficheiro só para leitura, sequencial, sem o partilhar para escrita.</summary>
    Stream OpenRead(string path);
}
