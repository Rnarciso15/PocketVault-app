// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using PocketVault.Core.Cryptography;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

public sealed partial class DocumentsViewModel
{
    public AsyncRelayCommand OpenOutsideCommand { get; }

    public AsyncRelayCommand CleanTemporaryCommand { get; }

    /// <summary>Tenta apagar as cópias temporárias agora. Um ficheiro ainda em uso não é erro.</summary>
    private Task CleanTemporaryAsync()
    {
        var sweep = _gateway.SweepTemporaryOpenings();
        NotifyOpenings();
        _status(sweep.IsClean
            ? Loc.Get("DocumentsOpenings_NaoHaCopiasTemporariasPor")
            : Loc.Get("DocumentsOpenings_AindaHa0CopiaS", sweep.StillInUse));
        return Task.CompletedTask;
    }

    /// <summary>Corre ao desbloquear, ao bloquear e antes de cada abertura nova.</summary>
    public void SweepTemporaryOpenings()
    {
        try { _gateway.SweepTemporaryOpenings(); }
        catch (VaultLockedException) { }
        catch (Exception exception) when (IsExpected(exception)) { }
        NotifyOpenings();
    }

    public int PendingOpeningCount => _gateway.PendingOpenings.Count;

    public bool HasPendingOpenings => PendingOpeningCount > 0;

    public string PendingOpeningNames => string.Join(", ", _gateway.PendingOpenings.Select(opening => opening.DocumentName));

    private void NotifyOpenings()
    {
        Changed(nameof(PendingOpeningCount));
        Changed(nameof(HasPendingOpenings));
        Changed(nameof(PendingOpeningNames));
    }
}
