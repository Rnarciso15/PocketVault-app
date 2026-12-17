// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Documents;

/// <summary>Uma cópia temporária em claro, à espera de que o programa externo a largue.</summary>
public sealed record TemporaryOpening(Guid Id, string DocumentName, string Path, DateTimeOffset CreatedUtc);

/// <summary>O que a limpeza conseguiu fazer desta vez.</summary>
public sealed record TemporaryOpenSweep(int Removed, int StillInUse)
{
    public bool IsClean => StillInUse == 0;
}

/// <summary>
/// Onde o conteúdo em claro de um documento espera que outro programa o abra. A porta existe
/// porque materializar plaintext em disco é exatamente o que a apresentação não pode fazer sozinha.
/// </summary>
public interface ITemporaryOpenStore
{
    /// <summary>As aberturas que ainda não se conseguiram limpar.</summary>
    IReadOnlyList<TemporaryOpening> Pending { get; }

    /// <summary>Escreve o conteúdo em claro e devolve o caminho para o abrir.</summary>
    Task<TemporaryOpening> MaterialiseAsync(string documentName, Func<Stream, CancellationToken, Task> write, CancellationToken cancellationToken = default);

    /// <summary>Tenta apagar as cópias temporárias. Um ficheiro em uso não é erro.</summary>
    TemporaryOpenSweep Sweep();
}
