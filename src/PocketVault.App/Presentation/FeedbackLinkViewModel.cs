// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Vaults;

namespace PocketVault.App.Presentation;

/// <summary>
/// «Avaliar o PocketVault» e «Contactar o suporte» no Desktop: abre a página pública (feedback ou suporte) do servidor configurado no browser do sistema (ADR-0096).
/// Não envia nada a partir da aplicação, não lê o cofre e não usa a sessão da conta; o parâmetro <c>origem=desktop</c>
/// só pré-seleciona a plataforma no formulário. Sem servidor HTTPS configurado, explica o que falta.
/// </summary>
public sealed class FeedbackLinkViewModel
{
    internal const string FeedbackPath = "/feedback/index.html?origem=desktop";
    internal const string SupportPath = "/support/index.html?origem=desktop";
    private readonly string _path;
    private readonly string _unavailableMessage;
    internal const string DefaultUnavailableMessage = "Configura um endereço HTTPS válido do servidor nas definições para abrires o formulário de feedback.";
    private readonly IDesktopServerEndpointStore _endpoints;
    private readonly IExternalUriLauncher _launcher;
    private readonly Action<string> _status;

    public FeedbackLinkViewModel(IDesktopServerEndpointStore endpoints, IExternalUriLauncher launcher, Action<string> status,
        string path = FeedbackPath, string unavailableMessage = DefaultUnavailableMessage)
    {
        _path = path;
        _unavailableMessage = unavailableMessage;
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        _status = status ?? throw new ArgumentNullException(nameof(status));
        OpenCommand = new AsyncRelayCommand((_, token) => OpenAsync(token));
    }

    public AsyncRelayCommand OpenCommand { get; }

    private async Task OpenAsync(CancellationToken cancellationToken)
    {
        try
        {
            var endpoint = await _endpoints.LoadAsync(cancellationToken).ConfigureAwait(true);
            if (endpoint?.Address.Scheme != Uri.UriSchemeHttps) throw new InvalidOperationException();
            _launcher.Open(new Uri(endpoint.Address.GetLeftPart(UriPartial.Authority) + _path, UriKind.Absolute));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            _status(_unavailableMessage);
        }
    }
}
