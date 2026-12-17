// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.App;

public sealed partial class ShellViewModel
{
    /// <summary>Ligação para o formulário de feedback da Web (ADR-0096); vive à parte do editor, do assistente, da ativação e da sincronização.</summary>
    public FeedbackLinkViewModel Feedback { get; private set; } = null!;

    /// <summary>Ligação para a página de suporte da Web (comunicar problemas, pedir ajuda); só abre o browser.</summary>
    public FeedbackLinkViewModel SupportContact { get; private set; } = null!;

    /// <summary>Ligação externa voluntária de apoio ao projeto (Buy Me a Coffee); sem pagamentos na aplicação.</summary>
    public SupportLinkViewModel Support { get; private set; } = null!;
}
