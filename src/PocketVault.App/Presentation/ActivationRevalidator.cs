// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Diagnostics;
using PocketVault.Application.Accounts;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// Revalidação periódica da ativação (ADR-0062, adendas de 2026-11-17 e de 2026-11-18). Falhas de rede, servidor em baixo e
/// ligação expirada nunca bloqueiam. Só uma <b>recusa explícita</b> do servidor (ou outra conta) bloqueia o cofre, esconde a
/// janela e volta a pedir ativação; se o utilizador desistir, a aplicação sai. O mesmo vale para uma ativação
/// <b>perdida</b> (ficheiro apagado ou ilegível) que não se consiga readotar com a conta ligada e o servidor a confirmar:
/// sem Internet bloqueia até reativar (decisão do proprietário de 2026-11-18). Separada de <c>App</c> para ser testável.
/// </summary>
/// <remarks>
/// Nenhuma exceção não fatal sai de <see cref="RunAsync"/> nem de <see cref="HandleRevokedAsync"/>: são chamadas a partir de
/// temporizadores e eventos <c>async void</c>, onde uma exceção derrubaria a aplicação. As falhas vão para o log só com o
/// <b>tipo</b> da exceção (nunca a mensagem, que pode conter caminhos ou identificadores).
/// </remarks>
public sealed class ActivationRevalidator(DesktopActivationService activation, Func<Task> lockVault, Action hideWindow,
    Func<bool> showActivation, Action showWindow, Func<Task> exit, Func<Task>? afterRevalidation = null, Func<bool>? isExiting = null,
    Func<bool>? showActivationAfterLoss = null, Action<string>? log = null, TimeSpan? lossConfirmationDelay = null)
{
    private static readonly TimeSpan DefaultLossConfirmationDelay = TimeSpan.FromMilliseconds(500);
    private bool _running;

    public async Task RunAsync()
    {
        if (_running || (isExiting?.Invoke() ?? false)) return;
        _running = true;
        try
        {
            DesktopRevalidationOutcome outcome;
            try { outcome = await activation.RevalidateAsync(force: false, CancellationToken.None).ConfigureAwait(true); }
            catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_Revalidar"), exception); return; }

            if (outcome == DesktopRevalidationOutcome.NotActivated)
            {
                await HandleMissingActivationAsync().ConfigureAwait(true);
                return;
            }
            await RefreshAfterRevalidationAsync().ConfigureAwait(true);
            if (outcome != DesktopRevalidationOutcome.Revoked) return;
            await HandleRevokedAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_Revalidar"), exception); }
        finally { _running = false; }
    }

    /// <summary>O servidor recusou esta instalação: bloqueia o cofre, esconde a janela e pede nova ativação.</summary>
    public Task HandleRevokedAsync() => BlockAndAskForActivationAsync(showActivation);

    /// <summary>
    /// A prova local desapareceu a meio da sessão. Uma segunda leitura (e a readoção silenciosa, se a conta continua
    /// ligada e o servidor a confirma) evita bloquear por uma falha de leitura passageira; se ainda assim não há
    /// ativação, bloqueia como uma recusa — sem apagar o cofre.
    /// </summary>
    private async Task HandleMissingActivationAsync()
    {
        var delay = lossConfirmationDelay ?? DefaultLossConfirmationDelay;
        if (delay > TimeSpan.Zero) await Task.Delay(delay).ConfigureAwait(true);
        if (await activation.IsActivatedAsync(CancellationToken.None).ConfigureAwait(true)) return;
        await BlockAndAskForActivationAsync(showActivationAfterLoss ?? showActivation).ConfigureAwait(true);
    }

    private async Task BlockAndAskForActivationAsync(Func<bool> ask)
    {
        if (isExiting?.Invoke() ?? false) return;
        try
        {
            await lockVault().ConfigureAwait(true);
        }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_Bloquear"), exception); }

        var activated = false;
        try
        {
            hideWindow();
            activated = ask();
        }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_PedirAtivacao"), exception); }

        try
        {
            if (!activated) { await exit().ConfigureAwait(true); return; }
            showWindow();
            await RefreshAfterRevalidationAsync().ConfigureAwait(true);
        }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_Concluir"), exception); }
    }

    private async Task RefreshAfterRevalidationAsync()
    {
        if (afterRevalidation is null) return;
        try { await afterRevalidation().ConfigureAwait(true); }
        catch (Exception exception) when (IsRecoverable(exception)) { Report(Loc.Get("ActivationRevalidator_AtualizarOAviso"), exception); }
    }

    /// <summary>Tudo menos o que a runtime considera fatal. Sem token de cancelamento do chamador, um cancelamento aqui é um tempo-limite de rede.</summary>
    private static bool IsRecoverable(Exception exception) =>
        exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException or AppDomainUnloadedException
            or BadImageFormatException or CannotUnloadAppDomainException or InvalidProgramException);

    private void Report(string step, Exception exception)
    {
        var message = Loc.Get("ActivationRevalidator_RevalidacaoDaAtivacaoFalhouAo", step, exception.GetType().Name);
        if (log is not null) log(message);
        else Trace.TraceWarning(message);
    }
}
