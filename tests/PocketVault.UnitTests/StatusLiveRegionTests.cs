// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.ComponentModel;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace PocketVault.UnitTests;

public sealed class StatusLiveRegionTests
{
    [Fact]
    public void ItAnnouncesChangedNonEmptyStatusButIgnoresInitialAndEmptyValues()
    {
        WpfTestHost.Run(() =>
        {
            var viewModel = new SyntheticStatusViewModel { Status = "Estado inicial" };
            var announced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var secondAnnouncement = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var eventCount = 0;
            AutomationEventHandler handler = (_, args) =>
            {
                if (args.EventId != AutomationElementIdentifiers.LiveRegionChangedEvent) return;

                var count = Interlocked.Increment(ref eventCount);
                if (count == 1) announced.TrySetResult();
                if (count == 2) secondAnnouncement.TrySetResult();
            };

            var window = new PocketVault.App.MainWindow
            {
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
                Width = 1180,
                Height = 720,
                ShowActivated = false,
                ShowInTaskbar = false
            };
            AutomationElement? statusElement = null;

            try
            {
                window.Show();
                WpfTestHost.Settle();
                var windowElement = AutomationElement.FromHandle(new WindowInteropHelper(window).Handle);
                statusElement = windowElement.FindFirst(
                    TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, "PocketVault.StatusLiveRegion"));
                Assert.NotNull(statusElement);
                Automation.AddAutomationEventHandler(
                    AutomationElementIdentifiers.LiveRegionChangedEvent,
                    statusElement,
                    TreeScope.Element,
                    handler);

                window.DataContext = viewModel;
                WpfTestHost.Settle();
                Assert.Equal("Estado inicial", ((TextBlock)window.FindName("StatusLiveRegion")!).Text);

                WpfTestHost.Pump(Task.Delay(150));
                Assert.Equal(0, Volatile.Read(ref eventCount));

                viewModel.Status = string.Empty;
                WpfTestHost.Settle();
                WpfTestHost.Pump(Task.Delay(150));
                Assert.Equal(0, Volatile.Read(ref eventCount));

                viewModel.Status = "Mensagem de estado atualizada";
                WpfTestHost.Pump(announced.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                WpfTestHost.Pump(Task.Delay(150));
                Assert.Equal(1, Volatile.Read(ref eventCount));

                var replacement = new SyntheticStatusViewModel { Status = "Estado inicial da nova sessão" };
                window.DataContext = replacement;
                WpfTestHost.Settle();
                WpfTestHost.Pump(Task.Delay(150));
                Assert.Equal(1, Volatile.Read(ref eventCount));

                replacement.Status = "Mensagem da nova sessão";
                WpfTestHost.Pump(secondAnnouncement.Task.WaitAsync(TimeSpan.FromSeconds(5)));
                WpfTestHost.Pump(Task.Delay(150));
                Assert.Equal(2, Volatile.Read(ref eventCount));
            }
            finally
            {
                if (statusElement is not null)
                {
                    Automation.RemoveAutomationEventHandler(
                        AutomationElementIdentifiers.LiveRegionChangedEvent,
                        statusElement,
                        handler);
                }
                window.Close();
            }
        });
    }

    private sealed class SyntheticStatusViewModel : INotifyPropertyChanged
    {
        private string _status = string.Empty;

        public string Status
        {
            get => _status;
            set
            {
                if (_status == value) return;
                _status = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
