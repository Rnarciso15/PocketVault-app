// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// A fixture SQL dos testes implementa a interface do xUnit. O host de carga não depende do xUnit: esta interface local
/// com a mesma forma permite ligar o ficheiro original sem o alterar nem duplicar a lógica de isolamento da base.
/// </summary>
public interface IAsyncLifetime
{
    Task InitializeAsync();
    Task DisposeAsync();
}
