// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.Core.Vaults;
using PocketVault.Sync;

namespace PocketVault.UnitTests;

/// <summary>
/// Mensagens do registo de sincronização (ADR-0062, adenda de 2026-11-18): cada erro tem um texto próprio em português de
/// Portugal, tratamento por «tu», «sincronização» (nunca «sync») e uma ação seguinte; nenhum depende do corpo da resposta
/// do servidor e nenhum fala em email ou password da conta (o Desktop nunca os pede).
/// </summary>
public sealed class SyncRegistrationMessagesTests
{
    public static TheoryData<Exception, string> Failures => new()
    {
        { new SyncAccountLinkRequiredException(), "ainda não está ligada à tua conta" },
        { new SyncAccountLinkRejectedException(), "já não aceita a ligação desta instalação" },
        { new SyncRegistrationRejectedException(), "O código não foi aceite ou este cofre não está na tua conta" },
        { new SyncRegistrationDeviceLimitException(), "máximo de instalações Desktop" },
        { new SyncRegistrationLockedException(), "Demasiadas tentativas" },
        { new SyncRegistrationOutcomeUnknownException(), "não sabemos se o servidor chegou a registar esta instalação" },
        { new SyncRegistrationNotSavedException(), "não foi possível guardar a ligação neste computador" },
        { new SyncTransportException("synthetic"), "Não foi possível ligar a sincronização" },
        { new SyncRegistrationProtocolException(), "Não foi possível ligar a sincronização" },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task EachFailureHasItsOwnClearMessageAndClearsTheCode(Exception failure, string expectedPart)
    {
        var viewModel = Create(failure);
        viewModel.TotpCode = "123456";

        await viewModel.RegisterCommand.ExecuteAsync();

        Assert.Contains(expectedPart, viewModel.Message, StringComparison.Ordinal);
        Assert.Equal("", viewModel.TotpCode);
        Assert.DoesNotContain("sync", viewModel.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", viewModel.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", viewModel.Message!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("synthetic", viewModel.Message!, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(typeof(SyncAccountLinkRequiredException))]
    [InlineData(typeof(SyncAccountLinkRejectedException))]
    public async Task ALinkProblemTellsTheUserWhereToRenewIt(Type failure)
    {
        var viewModel = Create((Exception)Activator.CreateInstance(failure)!);
        viewModel.TotpCode = "123456";

        await viewModel.RegisterCommand.ExecuteAsync();

        Assert.Contains("Renovar agora", viewModel.Message, StringComparison.Ordinal);
    }

    private static ServerEndpointViewModel Create(Exception failure) => new(new EndpointStore(), _ => { },
        (_, _, _) => Task.FromException(failure), new FeaturePresentationTests.TestDialogs(),
        _ => Task.FromResult<IReadOnlyList<SyncConflict>>([]),
        (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask,
        (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask, (_, _) => Task.CompletedTask);

    private sealed class EndpointStore : IDesktopServerEndpointStore
    {
        public Task<DesktopServerEndpoint?> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<DesktopServerEndpoint?>(null);
        public Task SaveAsync(DesktopServerEndpoint endpoint, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
