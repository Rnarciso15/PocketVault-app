// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Security.Cryptography;

namespace PocketVault.Core.Vaults;

/// <summary>Obtém, para um único pedido, a credencial opaca de sincronização do cliente.</summary>
/// <remarks>
/// Esta fronteira não conhece HTTP, armazenamento nem a VEK. Quem fornece a credencial é
/// responsável por só a devolver enquanto a sessão que a protege estiver desbloqueada.
/// </remarks>
public interface ISyncCredentialProvider
{
    ValueTask<SyncCredentialLease?> AcquireAsync(CancellationToken cancellationToken = default);
}

/// <summary>Posse temporária dos bytes de uma credencial bearer.</summary>
/// <remarks>
/// O construtor recebe a posse do array. O consumidor tem de o descartar logo depois de enviar
/// o pedido; o descarte limpa a memória, incluindo se o transporte lançar uma exceção.
/// </remarks>
public sealed class SyncCredentialLease : IDisposable
{
    private byte[]? _token;

    public SyncCredentialLease(byte[] token)
    {
        ArgumentNullException.ThrowIfNull(token);
        if (token.Length is 0 or > VaultSyncCredential.MaxTokenBytes
            || token.Any(value => value is < 0x21 or > 0x7e))
            throw new ArgumentException("A credencial de sincronização tem um formato inválido.", nameof(token));
        _token = token;
    }

    public ReadOnlyMemory<byte> Token => _token ?? throw new ObjectDisposedException(nameof(SyncCredentialLease));

    public void Dispose()
    {
        var token = Interlocked.Exchange(ref _token, null);
        if (token is not null) CryptographicOperations.ZeroMemory(token);
    }
}

/// <summary>Pedido transitório de registo de uma instalação Desktop.</summary>
/// <remarks>
/// Leva duas provas, ambas só para este pedido HTTPS: o <b>token de dispositivo</b> da ligação da conta do Desktop
/// (<see cref="AccountAccessToken"/>, o que diz de que conta se trata; o servidor ignora qualquer outra indicação de conta) e o
/// <b>código TOTP</b> da conta como segundo fator. Nenhum dos dois pertence à configuração portátil, ao cofre nem a mensagens
/// de erro. O bearer de sincronização emitido na resposta é propriedade do resultado e tem de ser limpo pelo consumidor.
/// </remarks>
public sealed record DesktopSyncRegistrationRequest(Guid VaultId, Guid ClientId, string DisplayName, string Code,
    string AccountAccessToken)
{
    public const int MaximumDisplayNameLength = 128;
    public const int MaximumAccessTokenLength = 256;

    /// <summary>Nunca imprime o código nem o token (os membros automáticos de um <c>record</c> imprimiriam ambos).</summary>
    public override string ToString() => nameof(DesktopSyncRegistrationRequest);

    public void Validate()
    {
        if (VaultId == Guid.Empty || ClientId == Guid.Empty || string.IsNullOrWhiteSpace(DisplayName)
            || DisplayName.Length > MaximumDisplayNameLength || DisplayName.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(Code)
            || string.IsNullOrEmpty(AccountAccessToken) || AccountAccessToken.Length > MaximumAccessTokenLength
            || AccountAccessToken.Any(character => character is < '!' or > '~'))
            throw new ArgumentException("O pedido de registo Desktop é inválido.");
    }
}

/// <summary>Resultado transitório de um registo Desktop; possui e limpa o bearer recebido.</summary>
public sealed class DesktopSyncRegistration : IDisposable
{
    private byte[]? _token;

    public DesktopSyncRegistration(Guid clientId, byte[] token, DateTimeOffset expiresUtc)
    {
        if (clientId == Guid.Empty || expiresUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("A resposta de registo Desktop é inválida.");
        _token = token ?? throw new ArgumentNullException(nameof(token));
        new VaultSyncCredential(token, clientId, expiresUtc).Validate();
        ClientId = clientId;
        ExpiresUtc = expiresUtc;
    }

    public Guid ClientId { get; }
    public DateTimeOffset ExpiresUtc { get; }
    public ReadOnlyMemory<byte> Token => _token ?? throw new ObjectDisposedException(nameof(DesktopSyncRegistration));

    public void Dispose()
    {
        var token = Interlocked.Exchange(ref _token, null);
        if (token is not null) CryptographicOperations.ZeroMemory(token);
    }
}

/// <summary>Porta de registo Desktop; o adaptador é responsável por HTTPS e validação do contrato HTTP.</summary>
public interface IDesktopSyncRegistrationGateway
{
    Task<DesktopSyncRegistration> RegisterAsync(DesktopSyncRegistrationRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>O Server respondeu a um registo, mas não no contrato que o Desktop aceita.</summary>
public sealed class SyncRegistrationProtocolException : Exception
{
    public SyncRegistrationProtocolException() : base("The sync registration response is invalid.") { }
}

/// <summary>Esta instalação não tem uma ligação válida à conta (nunca ligada, expirada ou retirada neste computador).</summary>
public sealed class SyncAccountLinkRequiredException : Exception
{
    public SyncAccountLinkRequiredException() : base("The installation is not linked to an account.") { }
}

/// <summary>
/// Marca as exceções de um registo Desktop que o servidor recusou <b>de forma definitiva</b>: nenhuma instalação foi criada
/// (ligação, código/cofre, limite de instalações ou tentativas). Qualquer outra falha depois de o pedido sair é incerta:
/// o servidor pode ter criado a instalação e gasto o código TOTP (revisão .NET de 2026-11-18, M4).
/// </summary>
public interface ISyncRegistrationRefusal { }

/// <summary>
/// Limpeza, o melhor possível, de uma instalação deixada a meio pelo servidor (criada, mas nunca guardada neste computador).
/// Opcional no adaptador; nunca é motivo de erro nem de log com segredos.
/// </summary>
public interface IDesktopSyncClientCleanupGateway
{
    Task RevokeClientAsync(Guid clientId, string accountAccessToken, CancellationToken cancellationToken = default);
}

/// <summary>
/// O pedido de registo saiu, mas a resposta não chegou (rede, tempo-limite, resposta inválida): o servidor pode ter criado a
/// instalação e o código do autenticador pode já ter sido gasto. Sem dados do pedido nem da resposta.
/// </summary>
public sealed class SyncRegistrationOutcomeUnknownException : Exception
{
    public SyncRegistrationOutcomeUnknownException() : base("The sync registration outcome is unknown.") { }
}

/// <summary>O servidor criou a instalação, mas a ligação não ficou guardada neste computador (cofre bloqueado, disco).</summary>
public sealed class SyncRegistrationNotSavedException : Exception
{
    public SyncRegistrationNotSavedException() : base("The sync registration could not be saved on this computer.") { }
}

/// <summary>O servidor recusou a ligação desta instalação à conta (token de dispositivo desconhecido, expirado ou revogado).</summary>
public sealed class SyncAccountLinkRejectedException : Exception, ISyncRegistrationRefusal
{
    public SyncAccountLinkRejectedException() : base("The server rejected the account link of this installation.") { }
}
