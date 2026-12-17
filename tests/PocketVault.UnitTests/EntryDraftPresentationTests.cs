// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App;
using PocketVault.Core.Vaults;

namespace PocketVault.UnitTests;

public sealed class EntryDraftPresentationTests
{
    [Fact]
    public void LoadingEntryDoesNotCopyStoredPasswordIntoDraft()
    {
        var draft = new EntryDraft();
        draft.Load(new LoginEntry(Guid.NewGuid(), "Synthetic", "test", "synthetic-only", "", "", null, [], false, 1));
        Assert.True(string.IsNullOrEmpty(draft.Password));
        Assert.False(draft.IsDirty);
    }

    [Fact]
    public void DiscardClearsAllDraftFieldsAndDirtyState()
    {
        var store = new EntryDraftStore();
        store.Draft.Name = "Synthetic";
        store.Draft.Password = "synthetic-only";
        store.Draft.Notes = "Synthetic note";
        Assert.True(store.IsDirty);
        store.Discard();
        Assert.True(string.IsNullOrEmpty(store.Draft.Password));
        Assert.True(string.IsNullOrEmpty(store.Draft.Name));
        Assert.True(string.IsNullOrEmpty(store.Draft.Notes));
        Assert.False(store.IsDirty);
    }
}
