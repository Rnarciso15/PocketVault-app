// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Application.Privacy;

/// <summary>Onde fica a escolha «esconder a janela em partilhas de ecrã» (só a definição, por dispositivo, desligada por omissão).</summary>
public interface IScreenShareProtectionStore
{
    bool Load();
    void Save(bool enabled);
}
