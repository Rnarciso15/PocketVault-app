// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;
using PocketVault.App;
using PocketVault.Core.Documents;
using PocketVault.Core.Vaults;
using PocketVault.Application.Vaults;
using PocketVault.Application.Documents;
using PocketVault.Application.Lifecycle;
using PocketVault.Infrastructure.Cryptography;
using PocketVault.Infrastructure.Documents;
using PocketVault.Infrastructure.Persistence;

namespace PocketVault.UnitTests;

[Collection("Argon2id resource budget")]
public sealed class EntryAttachmentsPresentationTests
{
    [Fact]
    public async Task SelectingAnEntryListsOnlyItsAttachments()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var entry = fixture.Shell.Workspace.Entries[0];
        var linked = Item(entry.Id);
        fixture.Documents.Items = [linked, Item(Guid.NewGuid())];
        await fixture.Shell.Workspace.SelectEntryAsync(entry);

        Assert.Equal(linked.DocumentId, Assert.Single(fixture.Shell.Workspace.Attachments).DocumentId);
    }

    [Fact]
    public async Task UnsavedEntryRequiresSavingBeforeImportOrLink()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        await fixture.Shell.Workspace.NewEntryAsync();
        Assert.False(fixture.Shell.Workspace.CanManageAttachments);
        Assert.False(fixture.Shell.Workspace.ImportAttachmentCommand.CanExecute(null));
        Assert.Contains("Guarda", fixture.Shell.Workspace.AttachmentGuidance);
        await fixture.Shell.Workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Equal(0, fixture.Documents.Imports);
    }

    [Fact]
    public async Task ImportUsesTheSavedEntryAndShowsProgress()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var entry = fixture.Shell.Workspace.Entries[0];
        await fixture.Shell.Workspace.SelectEntryAsync(entry);
        fixture.DocumentPicker.ImportPath = "sintetico.txt";
        var statuses = new List<string>();
        fixture.Shell.PropertyChanged += (_, args) => { if (args.PropertyName == "Status") statuses.Add(fixture.Shell.Status); };
        await fixture.Shell.Workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Equal(entry.Id, fixture.Documents.LastEntryId);
        Assert.Single(fixture.Shell.Workspace.Attachments);
        Assert.Contains(statuses, value => value.Contains("KB"));
    }

    [Fact]
    public async Task LinkingAndUnlinkingPreservesOtherLinksAndDocumentContent()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var entry = fixture.Shell.Workspace.Entries[0];
        var other = Guid.NewGuid();
        var document = Item(other);
        fixture.Documents.Items = [document];
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(entry);
        await workspace.ChooseExistingAttachmentCommand.ExecuteAsync();
        workspace.ExistingAttachment = Assert.Single(workspace.AvailableAttachments);
        await workspace.LinkAttachmentCommand.ExecuteAsync();
        Assert.Contains(other, Assert.Single(workspace.Attachments).Document.Links);
        await workspace.UnlinkAttachmentCommand.ExecuteAsync(workspace.Attachments[0]);
        Assert.Empty(workspace.Attachments);
        var retained = Assert.Single(fixture.Documents.Items).Document;
        Assert.Equal(document.Document.ContentId, retained.ContentId);
        Assert.Equal(new[] { other }, retained.Links);
        Assert.Equal(0, fixture.Documents.Deletes);
    }

    [Theory]
    [InlineData(DocumentAvailability.Missing)]
    [InlineData(DocumentAvailability.Truncated)]
    public async Task MissingOrTruncatedAttachmentsCannotBeOpenedOrExported(DocumentAvailability availability)
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var entry = fixture.Shell.Workspace.Entries[0];
        fixture.Documents.Items = [Item(entry.Id) with { Availability = availability }];
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(entry);
        var attachment = Assert.Single(workspace.Attachments);
        await workspace.OpenAttachmentCommand.ExecuteAsync(attachment);
        await workspace.ExportAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(0, fixture.Documents.Opens);
        Assert.Equal(0, fixture.Documents.Exports);
        Assert.Contains(availability == DocumentAvailability.Missing ? "não está" : "incompleto", workspace.AttachmentStatus);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADelayedLoadCannotRestoreAttachmentsAfterSelectionChangeOrLock(bool lockVault)
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var first = workspace.Entries[0];
        var second = workspace.Entries[1];
        fixture.Documents.PendingList = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = workspace.SelectEntryAsync(first);
        await fixture.Documents.EntryListStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var pending = fixture.Documents.PendingList;
        fixture.Documents.PendingList = null;
        if (lockVault) await fixture.Shell.LockAsync();
        else await workspace.SelectEntryAsync(second);
        pending.SetResult([Item(first.Id)]);
        await delayed;
        Assert.Empty(workspace.Attachments);
        Assert.False(workspace.IsAttachmentLoading);
    }

    [Fact]
    public async Task MetadataConflictRefreshesTheCurrentRevisionWithoutRemovingContent()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var entry = workspace.Entries[0];
        var stale = Item(entry.Id);
        fixture.Documents.Items = [stale];
        await workspace.SelectEntryAsync(entry);
        fixture.Documents.Items = [stale with { Document = stale.Document with { Revision = 2, LinkedEntryIds = [entry.Id, Guid.NewGuid()] } }];
        await workspace.UnlinkAttachmentCommand.ExecuteAsync(stale);
        Assert.Equal(2, Assert.Single(workspace.Attachments).Document.Revision);
        Assert.Contains("mudou", workspace.AttachmentStatus);
        Assert.Equal(0, fixture.Documents.Deletes);
    }

    [Fact]
    public async Task ALinkConflictDiscardsTheStaleCandidateSoItCanBeChosenAgain()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var entry = workspace.Entries[0];
        var document = Item(Guid.NewGuid());
        fixture.Documents.Items = [document];
        await workspace.SelectEntryAsync(entry);
        await workspace.ChooseExistingAttachmentCommand.ExecuteAsync();
        workspace.ExistingAttachment = workspace.AvailableAttachments[0];
        fixture.Documents.Items = [document with { Document = document.Document with { Revision = 2 } }];
        await workspace.LinkAttachmentCommand.ExecuteAsync();
        Assert.Null(workspace.ExistingAttachment);
        Assert.Empty(workspace.AvailableAttachments);
        Assert.False(workspace.LinkAttachmentCommand.CanExecute(null));
        await workspace.ChooseExistingAttachmentCommand.ExecuteAsync();
        workspace.ExistingAttachment = workspace.AvailableAttachments[0];
        await workspace.LinkAttachmentCommand.ExecuteAsync();
        Assert.Single(workspace.Attachments);
    }

    [Fact]
    public async Task SwitchingEntriesDisablesImportWhileTheNewEntryIsStillBeingRead()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(workspace.Entries[0]);
        var next = workspace.Entries[1];
        fixture.Vault.PendingEntryRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var select = workspace.SelectEntryAsync(next);
        var couldManageDuringSelection = workspace.CanManageAttachments;
        fixture.DocumentPicker.ImportPath = "synthetic.txt";
        await workspace.ImportAttachmentCommand.ExecuteAsync();
        var importsDuringSelection = fixture.Documents.Imports;
        fixture.Vault.PendingEntryRead.SetResult(fixture.Vault.Items.Single(entry => entry.Id == next.Id));
        await select;
        Assert.False(couldManageDuringSelection);
        Assert.Equal(0, importsDuringSelection);
        Assert.True(workspace.CanManageAttachments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImportFailureOrCancellationLeavesAnHonestStatusAndNoEmptyDocument(bool cancel)
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(workspace.Entries[0]);
        fixture.DocumentPicker.ImportPath = "sintetico.txt";
        fixture.Documents.ImportFailure = cancel ? new OperationCanceledException() : new IOException("synthetic-sensitive-error");
        await workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Empty(workspace.Attachments);
        Assert.Contains(cancel ? "cancelada" : "Não foi possível", workspace.AttachmentStatus);
        Assert.DoesNotContain("synthetic-sensitive-error", workspace.AttachmentStatus);
        Assert.False(workspace.IsAttachmentBusy);
    }

    [Fact]
    public async Task OpeningAndExportingRequireTheExistingPlaintextWarnings()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var entry = workspace.Entries[0];
        fixture.Documents.Items = [Item(entry.Id)];
        await workspace.SelectEntryAsync(entry);
        var attachment = workspace.Attachments[0];
        await workspace.OpenAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(0, fixture.Documents.Opens);
        Assert.Equal(1, fixture.Dialogs.OpenOutsideQuestions);
        fixture.Dialogs.OpenOutsideAnswer = OpenOutsideDecision.Open;
        await workspace.OpenAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(1, fixture.Documents.Opens);
        fixture.DocumentPicker.ExportPath = "synthetic-copy.txt";
        await workspace.ExportAttachmentCommand.ExecuteAsync(attachment);
        Assert.Equal(0, fixture.Documents.Exports);
        fixture.Dialogs.Confirm = true;
        fixture.Documents.ConflictOnce = true;
        await workspace.ExportAttachmentCommand.ExecuteAsync(attachment);
        Assert.True(fixture.Documents.LastOverwrite);
        Assert.Equal("synthetic-copy.txt", fixture.Documents.LastDestination);
        Assert.Equal(2, fixture.Documents.Exports);
    }

    [Fact]
    public async Task OpeningAnExecutableIsRefusedBeforeThePlaintextOpeningDialog()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        var entry = workspace.Entries[0];
        var attachment = Item(entry.Id);
        fixture.Documents.Items = [attachment with { Document = attachment.Document with { FileName = "synthetic.exe" } }];
        await workspace.SelectEntryAsync(entry);
        await workspace.OpenAttachmentCommand.ExecuteAsync(workspace.Attachments[0]);
        Assert.Equal(0, fixture.Dialogs.OpenOutsideQuestions);
        Assert.Equal(0, fixture.Documents.Opens);
    }

    [Fact]
    public async Task ActivationAsksForConsentAndAbortsWhenLockOccursWhileAskingForThePassword()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(workspace.Entries[0]);
        fixture.DocumentPicker.ImportPath = "synthetic.txt";
        fixture.Documents.Activated = false;
        await workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Equal(0, fixture.Documents.Activations);
        Assert.Equal(0, fixture.Dialogs.PasswordPrompts);
        fixture.Dialogs.Confirm = true;
        fixture.Dialogs.WhileAskingForPassword = fixture.Shell.LockAsync;
        await workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Equal(1, fixture.Dialogs.PasswordPrompts);
        Assert.Equal(0, fixture.Documents.Activations);
        Assert.Equal(0, fixture.Documents.Imports);
        Assert.Empty(workspace.Attachments);
    }

    [Fact]
    public async Task CancelStopsTheImportAndAllowsAnotherAttempt()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        var workspace = fixture.Shell.Workspace;
        await workspace.SelectEntryAsync(workspace.Entries[0]);
        fixture.DocumentPicker.ImportPath = "synthetic.txt";
        fixture.Documents.PendingAttachmentImport = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var import = workspace.ImportAttachmentCommand.ExecuteAsync();
        await fixture.Documents.AttachmentImportStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(workspace.IsAttachmentBusy);
        workspace.CancelAttachmentCommand.Execute(null);
        await import;
        Assert.Contains("cancelada", workspace.AttachmentStatus);
        Assert.Empty(workspace.Attachments);
        Assert.False(workspace.IsAttachmentBusy);
        fixture.Documents.PendingAttachmentImport = null;
        await workspace.ImportAttachmentCommand.ExecuteAsync();
        Assert.Single(workspace.Attachments);
    }

    [Fact]
    public void TheAttachmentSectionExposesNamedActionsAndATextualMissingState()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var workspace = fixture.Shell.Workspace;
                var entry = workspace.Entries[0];
                fixture.Documents.Items = [Item(entry.Id) with { Availability = DocumentAvailability.Missing }];
                WpfTestHost.Pump(workspace.SelectEntryAsync(entry));
                var view = new PocketVault.App.Views.EntryEditorView { DataContext = workspace, Width = 700, Height = 600 };
                view.Measure(new System.Windows.Size(700, 600));
                view.Arrange(new System.Windows.Rect(0, 0, 700, 600));
                view.UpdateLayout();
                var controls = VisualChildren(view).ToArray();
                var actions = controls.OfType<System.Windows.Controls.Button>().ToArray();
                foreach (var label in new[] { "Adicionar ficheiro", "Abrir", "Guardar uma cópia", "Remover associação" })
                    Assert.False(string.IsNullOrEmpty(System.Windows.Automation.AutomationProperties.GetName(Assert.Single(actions, button => Equals(button.Content, label)))));
                Assert.Contains(controls.OfType<System.Windows.Controls.TextBlock>(), text => text.Text == "Ficheiro em falta");
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    private static IEnumerable<System.Windows.DependencyObject> VisualChildren(System.Windows.DependencyObject parent)
    {
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); ++index)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, index);
            yield return child;
            foreach (var descendant in VisualChildren(child)) yield return descendant;
        }
    }

    internal static DocumentListItem Item(params Guid[] links) => new(new DocumentMetadata(
        Guid.NewGuid(), Guid.NewGuid(), "sintetico.txt", null, "text/plain", 16,
        new byte[32], 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, links, 1), DocumentAvailability.Available);

    [Fact]
    public async Task TheRealGatewayFiltersLinksAndUpdatesOnlyMetadataWithTheExpectedRevision()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        using var operations = new ApplicationOperationCoordinator();
        var service = new DocumentServiceProbe();
        var gateway = new VaultDocumentGateway(new SessionDocumentService(service, new ActiveDocuments(), operations), new NoTemporaryFiles(), new NoFileLaunch(), () => fixture.Sessions.Current);
        var selected = fixture.Shell.Workspace.Entries[0].Id;
        var other = Guid.NewGuid();
        var original = Item(other).Document;
        service.Items = [new(original, DocumentAvailability.Available), Item(Guid.NewGuid())];

        var linked = await gateway.LinkToEntryAsync(original, selected);
        Assert.Equal(original.Revision, service.LastUpdate!.Revision);
        Assert.Equal(new[] { other, selected }, service.LastUpdate.Links);
        Assert.Equal(original.ContentId, linked.ContentId);
        Assert.Equal(original.DocumentId, Assert.Single(await gateway.ListForEntryAsync(selected)).DocumentId);
        var unlinked = await gateway.UnlinkFromEntryAsync(linked, selected);
        Assert.Equal(new[] { other }, unlinked.Links);
        Assert.Equal(original.ContentId, unlinked.ContentId);
        Assert.Equal(original.ContentSha256, unlinked.ContentSha256);
        Assert.Empty(await gateway.ListForEntryAsync(selected));
        await Assert.ThrowsAsync<VaultConcurrencyException>(() => gateway.LinkToEntryAsync(original, selected));
        Assert.Equal(new[] { other }, Assert.Single(service.Items, item => item.DocumentId == original.DocumentId).Document.Links);
    }

    [Fact]
    public async Task TheRealGatewayImportsWithTheExplicitEntryInTheApplicationRequest()
    {
        await using var fixture = new PresentationFixture();
        await fixture.UnlockAsync();
        using var operations = new ApplicationOperationCoordinator();
        var service = new DocumentServiceProbe();
        var gateway = new VaultDocumentGateway(new SessionDocumentService(service, new ActiveDocuments(), operations), new NoTemporaryFiles(), new NoFileLaunch(), () => fixture.Sessions.Current);
        var entry = fixture.Shell.Workspace.Entries[0].Id;
        var directory = Path.Combine(AppContext.BaseDirectory, "tmp", "attachment-input", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "synthetic.txt");
        try
        {
            await File.WriteAllTextAsync(path, "synthetic attachment");
            var imported = await gateway.ImportForEntryAsync(entry, path, null);
            Assert.Equal(new[] { entry }, service.LastImport!.LinkedEntryIds);
            Assert.Equal("synthetic.txt", service.LastImport.FileName);
            Assert.Equal("text/plain", service.LastImport.MediaType);
            Assert.Equal(new[] { entry }, imported.Links);
            Assert.Equal("synthetic attachment"u8.ToArray(), service.ImportedBytes);
            await Assert.ThrowsAsync<ArgumentException>(() => gateway.ImportForEntryAsync(Guid.Empty, path, null));
        }
        finally { TestDirectory.Delete(directory); }
    }

    private sealed class ActiveDocuments : IVaultDocumentActivation
    {
        public bool IsActive(VaultAccess access) => true;
        public Task<DocumentActivationOutcome> ActivateAsync(VaultAccess access, ReadOnlyMemory<byte> password, CancellationToken token = default) => Task.FromResult(DocumentActivationOutcome.AlreadyActive);
    }
    private sealed class NoFileLaunch : IExternalFileLauncher
    {
        public void Open(string path) => throw new NotSupportedException();
    }
    private sealed class NoTemporaryFiles : ITemporaryOpenStore
    {
        public IReadOnlyList<TemporaryOpening> Pending => [];
        public TemporaryOpenSweep Sweep() => new(0, 0);
        public Task<TemporaryOpening> MaterialiseAsync(string name, Func<Stream, CancellationToken, Task> write, CancellationToken token = default) => throw new NotSupportedException();
    }
    // A porta de persistência recebe pedidos reais da gateway e da sessão. Nenhum conteúdo é gravado em disco.
    private sealed class DocumentServiceProbe : IVaultDocumentService
    {
        public IReadOnlyList<DocumentListItem> Items = [];
        public DocumentMetadata? LastUpdate;
        public DocumentImportRequest? LastImport;
        public byte[]? ImportedBytes;
        public Task<IReadOnlyList<DocumentListItem>> ListAsync(VaultAccess access, CancellationToken cancellationToken = default) => Task.FromResult(Items);
        public Task<DocumentMetadata> UpdateAsync(VaultAccess access, DocumentMetadata document, CancellationToken cancellationToken = default)
        {
            if (Items.Single(item => item.DocumentId == document.DocumentId).Document.Revision != document.Revision) throw new VaultConcurrencyException();
            LastUpdate = document;
            var updated = document with { Revision = document.Revision + 1 };
            Items = Items.Select(item => item.DocumentId == document.DocumentId ? item with { Document = updated } : item).ToArray();
            return Task.FromResult(updated);
        }
        public async Task<DocumentMetadata> ImportAsync(VaultAccess access, DocumentImportRequest request, Stream content, long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
        {
            LastImport = request;
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes, cancellationToken);
            ImportedBytes = bytes.ToArray();
            return Item().Document with { FileName = request.FileName, LinkedEntryIds = request.LinkedEntryIds! };
        }
        public Task<IReadOnlyList<DocumentMetadata>> ReadAllAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentMetadata?> ReadAsync(VaultAccess access, Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentMetadata> ReplaceContentAsync(VaultAccess access, DocumentMetadata document, Stream content, long totalBytes, IProgress<long>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ExportAsync(VaultAccess access, DocumentMetadata document, string path, bool overwrite = false, IProgress<long>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentDeletion> DeleteAsync(VaultAccess access, Guid id, long revision, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<int> UnlinkEntryAsync(VaultAccess access, Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task ReadContentAsync(VaultAccess access, DocumentMetadata document, Stream destination, IProgress<long>? progress = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentLinkIndex> BuildLinkIndexAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentReferenceSnapshot> SnapshotReferencesAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<DocumentSweepReport> SweepOrphansAsync(VaultAccess access, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
