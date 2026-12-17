// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Commercial;

/// <summary>Reserva quota lógica sem conceder direitos; o limite vem da avaliação server-side ativa.</summary>
public interface ICloudQuotaReservationStore
{
    Task<bool> TryReserveAsync(Guid accountId, Guid vaultId, Guid reservationId, long bytes, long quotaBytes,
        TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewAsync(Guid accountId, Guid vaultId, Guid reservationId, long quotaBytes, TimeSpan lifetime, CancellationToken cancellationToken);

    Task ReleaseAsync(Guid accountId, Guid vaultId, Guid reservationId, CancellationToken cancellationToken);

    Task ReleaseUploadAsync(Guid vaultId, Guid reservationId, CancellationToken cancellationToken);

    /// <summary>Serializa a recuperação de uma reserva expirada com novas reservas e criação de metadata.</summary>
    Task<bool> CleanupExpiredUploadAsync(Guid accountId, Guid vaultId, Guid reservationId,
        Func<CancellationToken, Task<bool>> cleanupIfMissing, CancellationToken cancellationToken);

    /// <summary>Executa a criação da metadata apenas enquanto a reserva da conta continua ativa e bloqueada.</summary>
    Task<(bool HasActiveReservation, T? Result)> ExecuteWithActiveUploadReservationAsync<T>(Guid accountId, Guid vaultId,
        Guid reservationId, Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken) where T : struct;

    Task<IReadOnlyList<ExpiredCloudUploadReservation>> ListExpiredUploadsAsync(DateTimeOffset now, CancellationToken cancellationToken);
}

public sealed record ExpiredCloudUploadReservation(Guid AccountId, Guid VaultId, Guid ReservationId);

public static class CloudQuotaReservationPolicy
{
    public static readonly TimeSpan MutationLifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan UploadLifetime = TimeSpan.FromHours(24);
    public const int MaximumIncompleteUploadsPerAccount = 10;
}
