// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Quotas;

/// <summary>
/// Limites técnicos do PocketVault Cloud, iguais para todas as contas e independentes de qualquer plano comercial.
/// Os valores por omissão são hipóteses de trabalho (2026-12-02), a rever com a capacidade medida do alojamento;
/// protegem a infraestrutura e nunca concedem ou retiram direitos. 1 GB = 1 000 000 000 bytes.
/// </summary>
public sealed class CloudTechnicalQuotas
{
    public const string ConfigurationSection = "PocketVault:Quotas";

    public int MaxCredentialsPerAccount { get; init; } = 10_000;
    public long StorageBytesPerAccount { get; init; } = 50_000_000;
    public int MaxRegisteredDevices { get; init; } = 20;
    public int MaxConcurrentSessions { get; init; } = 10;
    public int SyncRequestsPerMinutePerAccount { get; init; } = 60;
    public int FailedAuthenticationAttempts { get; init; } = 5;
    public int FailedAuthenticationWindowMinutes { get; init; } = 15;
    public int CloudBackupVersions { get; init; } = 5;
    public int CloudBackupRetentionDays { get; init; } = 30;
    public int MaxActiveSharesSent { get; init; } = 100;
    public int MaxActiveSharesReceived { get; init; } = 100;
    /// <summary>Convites por aceitar de um mesmo remetente a um mesmo destinatário (impede encher a caixa de outra conta).</summary>
    public int MaxPendingSharesPerPair { get; init; } = 3;
    /// <summary>Tamanho máximo do conteúdo cifrado de uma partilha (credencial ou nota).</summary>
    public int MaxSharePayloadBytes { get; init; } = 65_536;

    /// <summary>Falha cedo perante configuração incoerente; evita quotas nulas ou desmedidas por engano.</summary>
    public CloudTechnicalQuotas Validate()
    {
        Require(MaxCredentialsPerAccount, 1, 1_000_000, nameof(MaxCredentialsPerAccount));
        Require(StorageBytesPerAccount, 1_000_000, 100_000_000_000, nameof(StorageBytesPerAccount));
        Require(MaxRegisteredDevices, 1, 1_000, nameof(MaxRegisteredDevices));
        Require(MaxConcurrentSessions, 1, 1_000, nameof(MaxConcurrentSessions));
        Require(SyncRequestsPerMinutePerAccount, 1, 100_000, nameof(SyncRequestsPerMinutePerAccount));
        Require(FailedAuthenticationAttempts, 3, 100, nameof(FailedAuthenticationAttempts));
        Require(FailedAuthenticationWindowMinutes, 1, 1_440, nameof(FailedAuthenticationWindowMinutes));
        Require(CloudBackupVersions, 1, 100, nameof(CloudBackupVersions));
        Require(CloudBackupRetentionDays, 1, 3_650, nameof(CloudBackupRetentionDays));
        Require(MaxActiveSharesSent, 1, 10_000, nameof(MaxActiveSharesSent));
        Require(MaxActiveSharesReceived, 1, 10_000, nameof(MaxActiveSharesReceived));
        Require(MaxPendingSharesPerPair, 1, 1_000, nameof(MaxPendingSharesPerPair));
        Require(MaxSharePayloadBytes, 1_024, 1_048_576, nameof(MaxSharePayloadBytes));
        return this;
    }

    private static void Require(long value, long min, long max, string name)
    {
        if (value < min || value > max)
            throw new InvalidOperationException($"{ConfigurationSection}:{name} must be between {min} and {max}.");
    }
}
