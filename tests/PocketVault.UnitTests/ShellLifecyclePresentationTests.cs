// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.UnitTests;
public sealed class ShellLifecyclePresentationTests
{
 [Fact]
 public async Task LateEntryReadCannotRepopulateLockedWorkspace()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  fixture.Vault.PendingRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
  var read = fixture.Shell.Workspace.ReloadEntriesSafeAsync();
  var locking = fixture.Shell.LockAsync();
  fixture.Vault.PendingRead.SetResult(fixture.Vault.Items.ToArray());
  await Task.WhenAll(read, locking);
  Assert.True(fixture.Shell.IsLocked); Assert.Empty(fixture.Shell.Workspace.Entries);
 }
 [Fact]
 public async Task AutoLockClearsGlobalVisualStateAndDraft()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  fixture.Shell.Workspace.Draft.Password = "synthetic-only"; fixture.Shell.Generator.Generate();
  fixture.Clock.UtcNow += TimeSpan.FromMinutes(2);
  await fixture.Shell.EvaluateAutoLockAsync();
  Assert.True(fixture.Shell.IsLocked); Assert.Empty(fixture.Shell.Workspace.Entries);
  Assert.True(string.IsNullOrEmpty(fixture.Shell.Workspace.Draft.Password));
  Assert.False(fixture.Shell.Generator.HasPassword);
 }
 [Fact]
 public async Task FavoritesAndCategoriesFilterRealProjection()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  await fixture.Shell.NavigateAsync("Favoritos");
  Assert.Single(fixture.Shell.Favorites.Items);
  await fixture.Shell.NavigateAsync("Categorias");
  fixture.Shell.Workspace.CategoryFilter = "Trabalho";
  await fixture.Shell.Workspace.ReloadEntriesAsync();
  Assert.Single(fixture.Shell.Workspace.Entries);
  Assert.Equal(2, fixture.Shell.Workspace.CategorySummaries.Single(x => x.Name == "Todas").Count);
 }
 [Fact]
 public async Task FailedSavePreservesDraft()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  await fixture.Shell.Workspace.SelectEntryAsync(fixture.Shell.Workspace.Entries[0]);
  fixture.Shell.Workspace.Draft.Name = "Changed synthetic";
  fixture.Vault.FailSave = true;
  await fixture.Shell.Workspace.SaveEntryCommand.ExecuteAsync();
  Assert.False(fixture.Shell.Workspace.SaveEntryCommand.IsExecuting);
  Assert.True(fixture.Shell.Workspace.SaveEntryCommand.CanExecute(null));
  Assert.True(fixture.Shell.Workspace.Draft.IsDirty);
  Assert.Equal("Changed synthetic", fixture.Shell.Workspace.Draft.Name);
 }
 [Fact]
 public async Task CancelNavigationKeepsPageAndDraft()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  fixture.Shell.Workspace.Draft.Name = "Synthetic draft";
  await fixture.Shell.NavigateAsync("Segurança");
  Assert.Equal("Acesso rápido", fixture.Shell.Section);
  Assert.True(fixture.Shell.Workspace.Draft.IsDirty);
 }
 [Fact]
 public async Task GeneratorRoundTripPreservesEditorAndDoesNotSave()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  fixture.Shell.Workspace.Draft.Name = "Synthetic draft";
  await fixture.Shell.NavigateAsync("Gerador");
  fixture.Shell.Generator.Generate(); await fixture.Shell.Generator.UseCommand.ExecuteAsync();
  Assert.Equal("Gerador", fixture.Shell.Section);
  Assert.Equal("Synthetic draft", fixture.Shell.Workspace.Draft.Name);
  Assert.True(fixture.Shell.Workspace.Draft.Password.Length == 20);
  Assert.Equal(2, fixture.Vault.Items.Count);
 }
 [Fact]
 public async Task LockedWorkspaceRejectsCreateAndGeneratedTransfer()
 {
  await using var fixture = new PresentationFixture();
  await fixture.Shell.Workspace.NewEntryAsync();
  await fixture.Shell.Workspace.UseGeneratedPasswordAsync("synthetic-only");
  Assert.True(string.IsNullOrEmpty(fixture.Shell.Workspace.Draft.Password));
  Assert.True(fixture.Shell.IsLocked);
 }

 private sealed class PwnedSource(string? body) : PocketVault.Application.Security.IPwnedRangeSource
 {
  public List<string> Prefixes { get; } = [];
  public Task<string> GetRangeAsync(string prefix, CancellationToken cancellationToken)
  { Prefixes.Add(prefix); return body is null ? throw new System.Net.Http.HttpRequestException("rede") : Task.FromResult(body); }
 }

 [Fact]
 public async Task ThePwnedCheckAsksOnceSendsOnlyThePrefixAndNeverReportsAFailureAsSafe()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  var workspace = fixture.Shell.Workspace;
  await workspace.NewEntryAsync();
  workspace.Draft.Password = "password";                       // SHA-1 5BAA6...: sintética e conhecida
  var source = new PwnedSource("1E4C9B93F3F0682250B6CF8331B7EE68FD8:9001\r\n");
  workspace.PwnedChecker = new PocketVault.Application.Security.PwnedPasswordChecker(source);

  fixture.Dialogs.Confirm = false;                              // sem consentimento nada sai
  await workspace.CheckPwnedAsync();
  Assert.Empty(source.Prefixes);

  fixture.Dialogs.Confirm = true;
  await workspace.CheckPwnedAsync();
  Assert.Equal(["5BAA6"], source.Prefixes);
  Assert.Contains("9", fixture.Shell.Status); Assert.Contains("fugas", fixture.Shell.Status);

  var confirmations = fixture.Dialogs.Confirmations;
  await workspace.CheckPwnedAsync();                            // já consentido nesta sessão: não volta a perguntar
  Assert.Equal(confirmations, fixture.Dialogs.Confirmations);

  workspace.PwnedChecker = new PocketVault.Application.Security.PwnedPasswordChecker(new PwnedSource(null));
  await workspace.CheckPwnedAsync();
  Assert.Contains("Não foi possível verificar", fixture.Shell.Status);
  Assert.DoesNotContain("Não foi encontrada", fixture.Shell.Status);
 }

 [Fact]
 public async Task QuickGeneratorFillsOnlyTheActiveDraft()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  await fixture.Shell.Workspace.NewEntryAsync();
  fixture.Shell.Workspace.GenerateQuickPassword();
  Assert.Equal(20, fixture.Shell.Workspace.Draft.Password.Length);
  Assert.Contains(fixture.Shell.Workspace.Draft.Password, char.IsUpper);
  Assert.Contains(fixture.Shell.Workspace.Draft.Password, char.IsLower);
  Assert.Contains(fixture.Shell.Workspace.Draft.Password, char.IsDigit);
  Assert.Contains(fixture.Shell.Workspace.Draft.Password, c => !char.IsLetterOrDigit(c));
  Assert.Equal(2, fixture.Vault.Items.Count);
 }

 [Fact]
 public async Task VisibleNavigationUsesPlainLanguageWithoutChangingInternalRoutes()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  Assert.Equal("Acesso rápido", fixture.Shell.Section);
  Assert.Equal("Acesso rápido", fixture.Shell.SectionTitle);
  Assert.Equal("Todas as tuas contas e palavras-passe num só lugar.", fixture.Shell.SectionSubtitle);
  await fixture.Shell.NavigateAsync("Categorias");
  Assert.Equal("Categorias", fixture.Shell.Section);
  Assert.Equal("Pastas", fixture.Shell.SectionTitle);
 }

 [Fact]
 public async Task PasswordWorkspaceDistinguishesEditorEmptyVaultAndNoResults()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  Assert.True(fixture.Shell.Workspace.ShowEditorPlaceholder);
  Assert.False(fixture.Shell.Workspace.ShowEditor);
  Assert.Equal(2, fixture.Shell.Workspace.TotalEntryCount);
  Assert.Equal("2 palavras-passe no cofre.", fixture.Shell.Workspace.CountSummary);
  await fixture.Shell.Workspace.NewEntryAsync();
  Assert.True(fixture.Shell.Workspace.ShowEditor);
  Assert.Equal("Cancelar", fixture.Shell.Workspace.DiscardLabel);
  fixture.Shell.Workspace.DiscardEntry();
  Assert.True(fixture.Shell.Workspace.ShowEditorPlaceholder);
  fixture.Shell.Workspace.Search = "sem-correspondência";
  await fixture.Shell.Workspace.ReloadEntriesAsync();
  Assert.True(fixture.Shell.Workspace.HasNoResults);
  Assert.False(fixture.Shell.Workspace.IsVaultEmpty);
 }

 [Fact]
 public async Task SecurityPresentationUsesTheActualFixedTimeouts()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  Assert.Equal(15, fixture.Shell.Security.RevealDurationSeconds);
  Assert.Equal(30, fixture.Shell.Security.ClipboardClearAfterSeconds);
  Assert.Equal("As palavras-passe copiadas são removidas da área de transferência após 30 segundos.", fixture.Shell.Security.ClipboardDescription);
 }

 [Fact]
 public async Task GeneratedPasswordRequiresConfirmationBeforeReplacingDraftPassword()
 {
  await using var fixture = new PresentationFixture(); await fixture.UnlockAsync();
  fixture.Shell.Workspace.Draft.Password = "synthetic-existing";
  fixture.Shell.Generator.Generate();
  var generated = fixture.Shell.Generator.Password;
  await fixture.Shell.Generator.UseCommand.ExecuteAsync();
  Assert.Equal("synthetic-existing", fixture.Shell.Workspace.Draft.Password);
  Assert.True(fixture.Shell.Generator.HasPassword);
  fixture.Dialogs.Confirm = true;
  await fixture.Shell.Generator.UseCommand.ExecuteAsync();
  Assert.Equal(generated, fixture.Shell.Workspace.Draft.Password);
  Assert.False(fixture.Shell.Generator.HasPassword);
 }
}
