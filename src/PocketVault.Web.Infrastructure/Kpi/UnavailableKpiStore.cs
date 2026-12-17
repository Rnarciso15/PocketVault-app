// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Kpi;

namespace PocketVault.Web.Infrastructure.Kpi;

/// <summary>Falha fechada quando a ligação SQL não foi configurada, sem tentar destinos implícitos.</summary>
public sealed class UnavailableKpiStore : IKpiStore
{
    public Task<PlatformKpis> ReadAsync(int days, DateTimeOffset now, CancellationToken ct) => Task.FromException<PlatformKpis>(new KpiUnavailableException());
}
