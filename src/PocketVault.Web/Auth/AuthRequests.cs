// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Auth;

// Nenhum destes pedidos tem um cofre: quem escolhe o cofre é o servidor, nunca o cliente.
public sealed record TotpConfirmRequest(Guid EnrollmentId, string? Code, string? CurrentTotpCode = null, string? RecoveryCode = null);
public sealed record TotpLoginRequest(string? Code);
