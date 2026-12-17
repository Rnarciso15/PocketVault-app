// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;

namespace PocketVault.Core.Vaults;

/// <summary>
/// Uma inscrição por confirmar: o segredo já existe, mas ainda não foi guardado.
/// </summary>
/// <remarks>
/// Nada é escrito antes de o utilizador provar que o telemóvel produz o código certo. Guardar
/// primeiro e confirmar depois é como se tranca alguém fora do próprio cofre por ter copiado
/// mal um segredo.
/// </remarks>
public sealed record TotpEnrolment(byte[] Secret, string SecretText, string Uri, TotpParameters Parameters)
{
    public byte[] Secret { get; init; } = (Secret ?? throw new ArgumentNullException(nameof(Secret))).ToArray();
}

public interface IVaultTotpService
{
    /// <summary>Esquece a confirmação do segundo fator (bloqueio forçado, desativação, fim da aplicação). Não há expiração por tempo.</summary>
    void RevokeVerification();
    Task<bool> IsVerificationRequiredAsync(IVaultSession session, CancellationToken cancellationToken = default);

    Task<bool> IsEnrolledAsync(IVaultSession session, CancellationToken cancellationToken = default);

    /// <summary>Gera um segredo e devolve-o para ser mostrado. Não escreve nada.</summary>
    Task<TotpEnrolment> BeginEnrolmentAsync(IVaultSession session, CancellationToken cancellationToken = default);

    /// <summary>Guarda a inscrição, e só se o código provar que o telemóvel já a tem.</summary>
    Task<bool> ConfirmEnrolmentAsync(IVaultSession session, TotpEnrolment enrolment, string? code, CancellationToken cancellationToken = default);

    Task<bool> VerifyAsync(IVaultSession session, string? code, CancellationToken cancellationToken = default);

    Task DisableAsync(IVaultSession session, CancellationToken cancellationToken = default);
}
