// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Vaults;

public enum VaultKeyEnvelopeKind : byte
{
    Password = 1,
    Fido = 2,
    Device = 3,
    Recovery = 4,
    Totp = 5,
    Private = 6
}

public sealed record FidoFactorRecord(
    byte[] CredentialId,
    string Provider,
    string DisplayName,
    DateTimeOffset CreatedUtc,
    bool Revoked = false)
{
    public byte[] CredentialId { get; init; } = (CredentialId ?? throw new ArgumentNullException(nameof(CredentialId))).ToArray();
    public string Provider { get; init; } = string.IsNullOrWhiteSpace(Provider) ? throw new ArgumentException("A FIDO provider is required.", nameof(Provider)) : Provider;
    public string DisplayName { get; init; } = string.IsNullOrWhiteSpace(DisplayName) ? throw new ArgumentException("A FIDO display name is required.", nameof(DisplayName)) : DisplayName;
}

public sealed record VaultKeyEnvelope(
    Guid EnvelopeId,
    VaultKeyEnvelopeKind Kind,
    Guid VaultId,
    byte[] Payload)
{
    public byte[] Payload { get; init; } = (Payload ?? throw new ArgumentNullException(nameof(Payload))).ToArray();
    public byte[] CredentialId { get; init; } = [];
}

public sealed record VaultSecurityMetadata(
    Guid VaultId,
    uint Generation,
    IReadOnlyList<VaultKeyEnvelope> FidoEnvelopes,
    VaultKeyEnvelope? DeviceEnvelope,
    VaultKeyEnvelope? RecoveryEnvelope,
    IReadOnlyList<FidoFactorRecord> FidoFactors,
    byte[] RecoverySalt,
    byte[] RecoveryKeyCheck,
    // Aditivos e anuláveis: um cofre gravado antes destes campos lê-os como ausentes, e um
    // leitor antigo ignora-os. O segredo em si nunca está aqui — está cifrado no envelope.
    VaultKeyEnvelope? TotpEnvelope = null,
    // ADR-0014: o que só é lido depois do desbloqueio mudou-se para aqui, cifrado com a VEK.
    VaultKeyEnvelope? PrivateEnvelope = null,
    TotpParameters? TotpSettings = null)
{
    public Guid VaultId { get; init; } = VaultId == Guid.Empty ? throw new ArgumentException("A vault identifier is required.", nameof(VaultId)) : VaultId;
    public IReadOnlyList<VaultKeyEnvelope> FidoEnvelopes { get; init; } = FidoEnvelopes ?? throw new ArgumentNullException(nameof(FidoEnvelopes));
    public IReadOnlyList<FidoFactorRecord> FidoFactors { get; init; } = FidoFactors ?? throw new ArgumentNullException(nameof(FidoFactors));
    public byte[] RecoverySalt { get; init; } = (RecoverySalt ?? throw new ArgumentNullException(nameof(RecoverySalt))).ToArray();
    public byte[] RecoveryKeyCheck { get; init; } = (RecoveryKeyCheck ?? throw new ArgumentNullException(nameof(RecoveryKeyCheck))).ToArray();
}

public sealed record DeviceSecretRecord(Guid VaultId, string LocalIdentity, byte[] ProtectedSecret)
{
    public string LocalIdentity { get; init; } = string.IsNullOrWhiteSpace(LocalIdentity) ? throw new ArgumentException("A local identity is required.", nameof(LocalIdentity)) : LocalIdentity;
    public byte[] ProtectedSecret { get; init; } = (ProtectedSecret ?? throw new ArgumentNullException(nameof(ProtectedSecret))).ToArray();
}

public sealed record DeviceTrustGrant(Guid VaultId, DateTimeOffset IssuedUtc, DateTimeOffset ExpiresUtc, Guid ProcessNonce)
{
    public bool IsValid(Guid vaultId, Guid processNonce, DateTimeOffset now) => VaultId == vaultId && ProcessNonce == processNonce && now >= IssuedUtc && now < ExpiresUtc;
}

public interface IExternalKeyFactorProvider
{
    string ProviderId { get; }
    Task<IReadOnlyList<FidoFactorRecord>> ListFactorsAsync(Guid vaultId, CancellationToken cancellationToken = default);
    Task<byte[]> GetSecretAsync(Guid vaultId, FidoFactorRecord factor, ReadOnlyMemory<byte> salt, CancellationToken cancellationToken = default);
}

public interface IProtectedDeviceSecretStore
{
    Task<byte[]> GetOrCreateAsync(Guid vaultId, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid vaultId, CancellationToken cancellationToken = default);
}

public interface IRecoveryKeyService
{
    byte[] Generate();
    byte[] DeriveKey(ReadOnlySpan<byte> recoveryKey, ReadOnlySpan<byte> salt, Guid vaultId);
    string Format(ReadOnlySpan<byte> recoveryKey);
}

public sealed class MfaNotSupportedException(string message) : NotSupportedException(message);
