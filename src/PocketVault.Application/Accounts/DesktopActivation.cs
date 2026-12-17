// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Accounts;

/// <summary>
/// Prova local de que esta instalação foi ativada com uma conta (ADR-0062, adenda de 2026-11-17).
/// Guarda apenas identificadores e datas: nunca tokens, passwords, códigos MFA nem dados do cofre.
/// </summary>
public sealed record DesktopActivationRecord(Guid AccountId, Guid DeviceId, DateTimeOffset ActivatedUtc, DateTimeOffset LastValidatedUtc, Uri? IssuerOrigin = null);

public interface IDesktopActivationStore
{
    Task<DesktopActivationRecord?> LoadAsync(CancellationToken cancellationToken);
    Task SaveAsync(DesktopActivationRecord record, CancellationToken cancellationToken);
    Task ClearAsync(CancellationToken cancellationToken);
}

public enum DesktopActivationAttempt { Activated, NoNetwork, Cancelled, ServerNotConfigured, Failed }

public enum DesktopRevalidationOutcome
{
    /// <summary>Não há ativação para revalidar.</summary>
    NotActivated,
    /// <summary>Revalidada agora pelo servidor.</summary>
    Valid,
    /// <summary>Ainda dentro do intervalo; o servidor não foi contactado.</summary>
    NotDue,
    /// <summary>Sem rede ou servidor indisponível: a ativação mantém-se e o uso offline continua.</summary>
    Unreachable,
    /// <summary>A ligação à conta expirou ou desapareceu: convém renovar, mas nada bloqueia.</summary>
    RenewalSuggested,
    /// <summary>O servidor recusou esta instalação (ou outra conta): a ativação foi apagada.</summary>
    Revoked,
}

public enum DesktopConnectionRenewalKind
{
    /// <summary>Nada a mostrar: não está ativado ou a ligação à conta ainda vale bastante tempo.</summary>
    None,
    /// <summary>A ligação expira dentro da janela de aviso; ainda é válida.</summary>
    ExpiringSoon,
    /// <summary>A ligação expirou (ou já não existe). O uso offline continua; só uma recusa explícita do servidor bloqueia.</summary>
    Expired,
}

/// <summary>Estado local (sem rede) da ligação à conta, para o aviso de renovação. <see cref="DaysLeft"/> arredonda para cima.</summary>
public sealed record DesktopConnectionRenewal(DesktopConnectionRenewalKind Kind, DateTimeOffset? ExpiresUtc, int DaysLeft);

public enum DesktopRenewalAttempt { Renewed, NoNetwork, Cancelled, ServerNotConfigured, Failed, DifferentAccount }

/// <summary>
/// Ativação online obrigatória (incluindo o plano grátis) com continuidade offline depois de ativada.
/// A identificação (email, password e segundo fator TOTP) acontece na conta Web, no browser, através do fluxo
/// de autorização do Desktop já existente; este serviço nunca vê a password nem o código MFA e não envia
/// nada do cofre. A ativação é uma decisão de produto, não uma fronteira criptográfica: não desbloqueia o
/// cofre, não deriva chaves e não concede direitos comerciais.
/// </summary>
public sealed class DesktopActivationService(DesktopAccountService account, IDesktopActivationStore store, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Quanto tempo uma validação pelo servidor vale antes de ser tentada outra vez (sem nunca bloquear offline).</summary>
    public static TimeSpan RevalidationInterval { get; } = TimeSpan.FromHours(24);

    /// <summary>Quantos dias antes de expirar a ligação à conta (token de dispositivo, 30 dias) o aviso de renovação aparece.</summary>
    public static TimeSpan RenewalWarningWindow { get; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Decisão local, sem rede quando já existe ativação. Se não existe mas a conta já estava ligada e o servidor a
    /// confirma agora, adota essa ligação sem novo login; offline, essa adoção não acontece.
    /// </summary>
    public async Task<bool> IsActivatedAsync(CancellationToken cancellationToken)
    {
        if (await store.LoadAsync(cancellationToken).ConfigureAwait(false) is not null) return true;
        var status = await account.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (status is not { State: DesktopAccountState.Online, Profile: { } profile }) return false;
        var now = _time.GetUtcNow();
        await store.SaveAsync(new DesktopActivationRecord(profile.AccountId, profile.DeviceId, now, now), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Abre a autorização no browser (login com email, password e MFA da conta Web) e só ativa com o servidor a confirmar.</summary>
    public async Task<DesktopActivationAttempt> ActivateAsync(string deviceName, CancellationToken cancellationToken)
    {
        DesktopAccountStatus status;
        try { status = await account.LinkAsync(deviceName, cancellationToken).ConfigureAwait(false); }
        catch (AccountGatewayUnavailableException) { return DesktopActivationAttempt.NoNetwork; }
        catch (AccountAuthorizationCancelledException) { return DesktopActivationAttempt.Cancelled; }
        catch (ArgumentException) { return DesktopActivationAttempt.Failed; }

        switch (status)
        {
            case { State: DesktopAccountState.Online, Profile: { } profile }:
                var now = _time.GetUtcNow();
                await store.SaveAsync(new DesktopActivationRecord(profile.AccountId, profile.DeviceId, now, now), cancellationToken).ConfigureAwait(false);
                return DesktopActivationAttempt.Activated;
            case { State: DesktopAccountState.Error }: return DesktopActivationAttempt.ServerNotConfigured;
            case { State: DesktopAccountState.Offline }: return DesktopActivationAttempt.NoNetwork;
            default: return DesktopActivationAttempt.Failed;
        }
    }

    /// <summary>
    /// Revalida junto do servidor quando já passou o intervalo (ou com <paramref name="force"/>). Só uma recusa explícita
    /// do servidor retira a ativação; falta de rede, servidor em baixo ou ligação expirada nunca bloqueiam o uso.
    /// </summary>
    public async Task<DesktopRevalidationOutcome> RevalidateAsync(bool force, CancellationToken cancellationToken)
    {
        var record = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (record is null) return DesktopRevalidationOutcome.NotActivated;
        var now = _time.GetUtcNow();
        if (!force && now >= record.LastValidatedUtc && now - record.LastValidatedUtc < RevalidationInterval)
            return DesktopRevalidationOutcome.NotDue;

        var status = await account.LoadAsync(cancellationToken).ConfigureAwait(false);
        switch (status.State)
        {
            case DesktopAccountState.Online when status.Profile is { } profile:
                if (profile.AccountId != record.AccountId)
                {
                    await store.ClearAsync(cancellationToken).ConfigureAwait(false);
                    return DesktopRevalidationOutcome.Revoked;
                }
                await store.SaveAsync(record with { LastValidatedUtc = now }, cancellationToken).ConfigureAwait(false);
                return DesktopRevalidationOutcome.Valid;
            case DesktopAccountState.Revoked:
                await store.ClearAsync(cancellationToken).ConfigureAwait(false);
                return DesktopRevalidationOutcome.Revoked;
            case DesktopAccountState.Expired or DesktopAccountState.NotLinked:
                return DesktopRevalidationOutcome.RenewalSuggested;
            default:
                return DesktopRevalidationOutcome.Unreachable;
        }
    }

    /// <summary>
    /// Lê só o que está guardado neste computador (sem rede, sem apagar nada) para decidir se há que avisar da renovação.
    /// Sem ativação não há aviso: quem trata disso é o ecrã de ativação.
    /// </summary>
    public async Task<DesktopConnectionRenewal> GetRenewalStatusAsync(CancellationToken cancellationToken)
    {
        if (await store.LoadAsync(cancellationToken).ConfigureAwait(false) is null)
            return new(DesktopConnectionRenewalKind.None, null, 0);
        var expires = await account.ReadConnectionExpiryAsync(cancellationToken).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        if (expires is not { } at || at <= now) return new(DesktopConnectionRenewalKind.Expired, expires, 0);
        var left = at - now;
        if (left > RenewalWarningWindow) return new(DesktopConnectionRenewalKind.None, at, (int)Math.Ceiling(left.TotalDays));
        return new(DesktopConnectionRenewalKind.ExpiringSoon, at, (int)Math.Ceiling(left.TotalDays));
    }

    /// <summary>
    /// Renova a ligação reutilizando o mesmo fluxo «Ligar conta» (autorização no browser; email, password e MFA nunca passam
    /// por aqui). Só aceita a mesma conta da ativação; outra conta desfaz a ligação nova e retira a ativação.
    /// </summary>
    public async Task<DesktopRenewalAttempt> RenewAsync(string deviceName, CancellationToken cancellationToken)
    {
        var record = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
        if (record is null) return DesktopRenewalAttempt.Failed;
        DesktopAccountStatus status;
        try { status = await account.LinkAsync(deviceName, cancellationToken).ConfigureAwait(false); }
        catch (AccountGatewayUnavailableException) { return DesktopRenewalAttempt.NoNetwork; }
        catch (AccountAuthorizationCancelledException) { return DesktopRenewalAttempt.Cancelled; }
        catch (ArgumentException) { return DesktopRenewalAttempt.Failed; }

        switch (status)
        {
            case { State: DesktopAccountState.Online, Profile: { } profile }:
                if (profile.AccountId != record.AccountId)
                {
                    await account.RevokeAsync(cancellationToken).ConfigureAwait(false);
                    await store.ClearAsync(cancellationToken).ConfigureAwait(false);
                    return DesktopRenewalAttempt.DifferentAccount;
                }
                await store.SaveAsync(record with { DeviceId = profile.DeviceId, LastValidatedUtc = _time.GetUtcNow() }, cancellationToken).ConfigureAwait(false);
                return DesktopRenewalAttempt.Renewed;
            case { State: DesktopAccountState.Error }: return DesktopRenewalAttempt.ServerNotConfigured;
            case { State: DesktopAccountState.Offline }: return DesktopRenewalAttempt.NoNetwork;
            default: return DesktopRenewalAttempt.Failed;
        }
    }
}
