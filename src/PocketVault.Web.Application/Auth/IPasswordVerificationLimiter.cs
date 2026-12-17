// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Auth;

/// <summary>
/// Limita as verificações de hash de password simultâneas (a parte que consome CPU). Só cobre o cálculo do hash: o atraso
/// crescente por email (<see cref="PasswordFailureDelay"/>) e as consultas à base de dados ficam fora, para que um atacante
/// não ocupe vagas só a «dormir» no atraso.
/// </summary>
public interface IPasswordVerificationLimiter
{
    /// <summary>Espera uma vaga (fila e tempo limitados). <c>false</c> = ocupado. Quem recebe <c>true</c> chama <see cref="Exit"/>.</summary>
    Task<bool> TryEnterAsync(CancellationToken cancellationToken);
    void Exit();
}

/// <summary>Todas as vagas estão ocupadas: o início de sessão deve ser repetido mais tarde (503 + Retry-After).</summary>
public sealed class PasswordVerificationBusyException() : Exception("Password verification is busy.");
