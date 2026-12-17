// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Application.Accounts;
using PocketVault.Core.Vaults;

namespace PocketVault.App;

/// <summary>Conta do Desktop, endereço do servidor e ativação, compostos uma única vez por processo (ver <see cref="CompositionRoot.ComposeAccount"/>).</summary>
internal sealed record AccountComposition(DesktopAccountService Account, IDesktopServerEndpointStore Endpoints, DesktopActivationService Activation);
