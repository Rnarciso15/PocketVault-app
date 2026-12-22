// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.App.Views;

public partial class BackupsView : System.Windows.Controls.UserControl
{
    public BackupsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is BackupsViewModel old) old.BackupCreated -= OnBackupCreated;
            if (e.NewValue is BackupsViewModel current) current.BackupCreated += OnBackupCreated;
        };
    }

    /// <summary>Backup feito: o visto do resumo do último backup (o «cabeçalho» da página) desenha-se; sem movimento aparece já desenhado.</summary>
    private void OnBackupCreated(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() => Choreography.DrawCheck(LatestCheck)));
}
