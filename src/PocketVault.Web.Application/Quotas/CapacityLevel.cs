// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Quotas;

/// <summary>Nível de ocupação de um recurso global do Cloud (contas, armazenamento): limiares 70/85/95 %.</summary>
public enum CapacityLevel { Normal = 0, Watch = 1, Warning = 2, Critical = 3 }

public static class CapacityThresholds
{
    public const double WatchPercent = 70, WarningPercent = 85, CriticalPercent = 95;

    /// <summary>Percentagem de ocupação; um limite não positivo é tratado como cheio (falha segura).</summary>
    public static double Percent(long used, long limit) => limit <= 0 ? 100 : Math.Max(0, used) * 100.0 / limit;

    public static CapacityLevel Evaluate(long used, long limit)
    {
        var percent = Percent(used, limit);
        return percent >= CriticalPercent ? CapacityLevel.Critical
            : percent >= WarningPercent ? CapacityLevel.Warning
            : percent >= WatchPercent ? CapacityLevel.Watch : CapacityLevel.Normal;
    }
}
