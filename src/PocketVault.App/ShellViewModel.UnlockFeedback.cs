// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Core.Backups;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Security;
using PocketVault.Core.Vaults;
using PocketVault.Core.Lifecycle;
using PocketVault.Application.Documents;
using PocketVault.Application.Import;
using PocketVault.Application.Security;
using PocketVault.Application.Vaults;
using PocketVault.App.Localization;
namespace PocketVault.App;

public sealed partial class ShellViewModel
{
    private LockNotice? _lockNotice;

    public string? UnlockError { get => _unlockError; private set { if (Set(ref _unlockError, value)) Changed(nameof(HasUnlockError)); } }

    public bool HasUnlockError => !string.IsNullOrEmpty(_unlockError);

    public string? ConfirmationError { get => _confirmationError; private set { if (Set(ref _confirmationError, value)) Changed(nameof(HasConfirmationError)); } }

    public bool HasConfirmationError => !string.IsNullOrEmpty(_confirmationError);

    /// <summary>Porque é que o cofre está bloqueado, quando isso não é óbvio: sessão expirada, versão mais recente.</summary>
    public LockNotice? LockNotice { get => _lockNotice; private set { if (Set(ref _lockNotice, value)) Changed(nameof(HasLockNotice)); } }

    public bool HasLockNotice => _lockNotice is not null;

    /// <summary>A pessoa voltou a escrever: as mensagens dos campos já não falam do que está lá.</summary>
    public void ClearUnlockFeedback() { UnlockError = null; ConfirmationError = null; }

    public string UnlockHeading => IsCreatingVault ? Loc.Get("ShellUnlockFeedback_CriarCofre") : Loc.Get("ShellUnlockFeedback_AbrirCofre");

    public string UnlockSubtitle => IsCreatingVault ? Loc.Get("ShellUnlockFeedback_EscolheUmaPalavraPassePrincipal") : Loc.Get("ShellUnlockFeedback_IntroduzAPalavraPassePrincipal");

    public string UnlockTitle => IsCreatingVault ? Loc.Get("ShellUnlockFeedback_CriarCofre") : Loc.Get("ShellUnlockFeedback_AbrirCofre");

    public string UnlockBusyText => IsCreatingVault ? Loc.Get("ShellUnlockFeedback_ACriarOCofre") : Loc.Get("ShellUnlockFeedback_AAbrirOCofre");
}
