// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso

using PocketVault.App;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>
/// «Apoiar o projeto» no ecrã Sobre: abre a página externa do Buy Me a Coffee no browser do sistema. Não processa pagamentos,
/// não guarda dados, não usa SDKs financeiros nem rastreio e não concede qualquer vantagem. A visibilidade vem por construção:
/// é discreta no ecrã Sobre das definições e pode ser ocultada por configuração (variável de ambiente
/// <c>POCKETVAULT_SUPPORT_LINK=hidden</c>), por exemplo numa distribuição cuja loja não admita ligações de donativos.
/// </summary>
public sealed class SupportLinkViewModel
{
    /// <summary>Endereço oficial confirmado a 2026-12-03; é fixo e nunca vem de configuração, de ficheiros nem do servidor.</summary>
    public static readonly Uri SupportUri = new(PocketVault.Core.Community.ProjectLinks.SupportUrl, UriKind.Absolute);

    /// <summary>Visível por omissão (o endereço oficial existe). A distribuição pela Store deve confirmar a política de donativos e, se necessário, ocultar a ligação por configuração.</summary>
    public const bool VisibleByDefault = true;

    /// <summary>Nome da variável de ambiente que oculta a ligação quando vale <c>hidden</c>; não escreve no Registry nem noutros ficheiros.</summary>
    public const string VisibilityVariable = "POCKETVAULT_SUPPORT_LINK";

    public static bool ResolveVisibility(Func<string, string?> readEnvironment)
    {
        ArgumentNullException.ThrowIfNull(readEnvironment);
        return !string.Equals(readEnvironment(VisibilityVariable)?.Trim(), "hidden", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Visibilidade por canal de distribuição. No pacote MSIX da Store a ligação fica oculta na primeira submissão
    /// (decisão do autor; a política 10.8.2 sobre donativos pode ser interpretada de forma mais ampla pela certificação).
    /// Nas restantes distribuições (instalador do site, GitHub Releases) aplica-se a configuração por variável de ambiente.
    /// O canal é decidido pela identidade do pacote, nunca por variáveis que o utilizador possa alterar.
    /// </summary>
    public static bool ResolveVisibility(Func<string, string?> readEnvironment, bool isPackaged) =>
        !isPackaged && ResolveVisibility(readEnvironment);

    private readonly IExternalUriLauncher _launcher;

    public SupportLinkViewModel(IExternalUriLauncher launcher, bool isVisible = VisibleByDefault)
    {
        _launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        IsVisible = isVisible;
        OpenCommand = new RelayCommand(_ => _launcher.Open(SupportUri));
    }

    public bool IsVisible { get; }

    public RelayCommand OpenCommand { get; }
}
