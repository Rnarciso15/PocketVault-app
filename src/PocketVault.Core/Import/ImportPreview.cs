// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Import;

/// <summary>Como uma linha do ficheiro seria tratada pela importação.</summary>
public enum ImportPreviewStatus
{
    /// <summary>Seria importada.</summary>
    New,

    /// <summary>Mesmo site e utilizador de uma entrada do cofre ou de uma linha anterior do ficheiro: a importação salta-a.</summary>
    Duplicate,

    /// <summary>Recusada pelo mapeamento (sem nome, não é um início de sessão, campo demasiado longo).</summary>
    Invalid
}

/// <summary>
/// Uma linha da pré-visualização. Só tem o que se mostra (nome, utilizador, site) e, nas inválidas, o motivo;
/// nunca a password, as notas nem o segredo TOTP.
/// </summary>
public sealed record ImportPreviewRow(int RecordNumber, ImportPreviewStatus Status, string Name, string Username, string Host, ImportRowRejection? Rejection);

/// <summary>
/// O que uma importação faria, sem escrever nada. As contagens são exatas; a lista tem um limite por estado
/// (<see cref="Truncated"/> diz se alguma ficou de fora) para que um CSV enorme não ocupe memória.
/// </summary>
public sealed record ImportPreview(
    ImportFormat Format,
    int NewCount,
    int DuplicateCount,
    int InvalidCount,
    int CarriedTotp,
    IReadOnlyList<ImportPreviewRow> Rows,
    bool Truncated)
{
    public int TotalCount => NewCount + DuplicateCount + InvalidCount;
}
