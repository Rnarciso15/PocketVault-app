// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Web.Application.Feedback;

namespace PocketVault.Web.Application.Kpi;

// Só contagens e percentagens agregadas calculadas no servidor (ADR-0096). Nada aqui identifica uma pessoa, uma conta,
// um dispositivo ou um cofre, e nenhum campo transporta conteúdo do cofre.

/// <summary>Contas a partir da tabela de contas: ativas = estado ativo e não eliminadas; verificadas = email confirmado.</summary>
public sealed record AccountKpis(int Active, int Verified, int Unverified, int CreatedInPeriod, int? Ceiling);

/// <summary>Ativações Desktop (ADR-0062) a partir dos dispositivos autorizados pela conta; clientes de sincronização registados à parte.</summary>
public sealed record DesktopKpis(int ActiveActivations, int AccountsWithActivation, int ActivatedInPeriod, int ActiveSyncClients);

/// <summary>Atividade de escrita cifrada. Não distingue o Desktop da Web: ambos escrevem os mesmos registos cifrados.</summary>
public sealed record SyncKpis(int VaultsWithEncryptedData, int VaultsWrittenInPeriod, int RecordsChangedInPeriod);

/// <summary>Armazenamento Cloud em uso face ao teto global do beta.</summary>
public sealed record StorageKpis(long UsedBytes, long? CeilingBytes, double? UsedPercent);

/// <summary>Instalações e contas vistas pelo servidor; o que o servidor não vê (instalações sem conta) não aparece.</summary>
public sealed record PlatformKpis(AccountKpis Accounts, DesktopKpis Desktop, SyncKpis Sync, StorageKpis Storage);

/// <summary>Feedback agregado do período; as submissões voluntárias não são pessoas únicas nem representam o mercado.</summary>
public sealed record FeedbackKpis(int Submissions, int Evaluations, double? AverageRating, int RecommendationResponses,
    double? RecommendationIndex, int SupportOpen, IReadOnlyList<CountMetric> Categories);

public sealed record KpiSnapshot(DateTimeOffset GeneratedUtc, int Days, PlatformKpis Platform, FeedbackKpis? Feedback,
    IReadOnlyList<string> Notices);

public interface IKpiStore
{
    Task<PlatformKpis> ReadAsync(int days, DateTimeOffset now, CancellationToken ct);
}

public sealed class KpiUnavailableException : Exception
{
    public KpiUnavailableException() : base("KPI sources are unavailable.") { }
}
