// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.Application.Notes;

/// <summary>Onde ficam as preferências locais do editor (zoom, tipografia). Fronteira de persistência.</summary>
public interface INoteEditorPreferencesStore
{
    /// <summary>As preferências guardadas, ou as de omissão se não houver ficheiro ou ele estiver estragado.</summary>
    NoteEditorPreferences Load();

    void Save(NoteEditorPreferences preferences);
}
