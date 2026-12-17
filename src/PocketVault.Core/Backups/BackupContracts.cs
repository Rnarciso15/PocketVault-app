// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Backups;

public sealed record BackupDescriptor(string FileName, DateTimeOffset CreatedUtc, long Length)
{
    /// <summary>A extensão do backup completo (base de dados e documentos).</summary>
    public const string FullExtension = ".pvbak-full";

    /// <summary>
    /// True para um <c>.pvbak-full</c>, que leva o conteúdo dos documentos; false para um
    /// <c>.pvbak</c> rápido, só com a base de dados. Deriva do nome: o tipo nunca é uma
    /// segunda fonte de verdade que possa divergir do ficheiro.
    /// </summary>
    public bool IsFull => FileName.EndsWith(FullExtension, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Não há espaço livre para o backup completo. Falha <b>antes</b> de escrever o contentor, e diz
/// quanto era preciso e quanto havia, para a interface o poder dizer ao utilizador.
/// </summary>
/// <remarks>Herda de <see cref="IOException"/>: para quem só sabe «a escrita falhou», continua a sê-lo.</remarks>
public sealed class InsufficientBackupSpaceException : IOException
{
    public InsufficientBackupSpaceException(long requiredBytes, long availableBytes)
        : base("There is not enough free space to create the backup.")
    {
        RequiredBytes = requiredBytes;
        AvailableBytes = availableBytes;
    }

    public long RequiredBytes { get; }
    public long AvailableBytes { get; }
}

public interface IBackupService
{
    Task<IReadOnlyList<BackupDescriptor>> ListAsync(CancellationToken cancellationToken = default);
    Task<BackupDescriptor> CreateAsync(CancellationToken cancellationToken = default);
    Task RestoreAsync(string fileName, bool confirmed, CancellationToken cancellationToken = default);

    /// <summary>Apaga um backup da pasta de backups do PocketVault. O cofre em uso não é tocado.</summary>
    Task DeleteAsync(string fileName, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

public interface IPreMigrationBackupService
{
    Task<BackupDescriptor> CreateAndValidateAsync(
        Func<BackupDescriptor, CancellationToken, Task> validateAsync,
        CancellationToken cancellationToken = default);
}
