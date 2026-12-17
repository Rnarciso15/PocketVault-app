// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

/// <summary>
/// A versão que os envelopes do cofre levam no seu contexto autenticado.
/// </summary>
/// <remarks>
/// Distinta de <c>VaultHeader.SchemaVersion</c> (estrutura da base de dados, autenticada no AAD do
/// cabeçalho, sobe com cada tabela nova e implica reembrulhar a VEK). Esta constante é a ligação
/// criptográfica do envelope ao seu propósito, chave, registo e cofre: está no contexto de
/// <b>todos</b> os envelopes, pelo que alterá-la invalida o cofre. É estável (1, como nos cofres já
/// escritos); só muda com uma migração que recifre tudo.
/// </remarks>
public static class VaultEnvelopeBinding
{
    public const uint Version = 1;
}
