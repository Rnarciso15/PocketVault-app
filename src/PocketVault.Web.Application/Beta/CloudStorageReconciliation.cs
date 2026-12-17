// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Web.Application.Beta;

public enum CloudStorageReconciliationStatus { InSync, Drift, Unstable }

/// <summary>Contador global de armazenamento comparado com a soma dos dados que representa; nunca expõe contas nem cofres.</summary>
public sealed record CloudStorageReconciliation(CloudStorageReconciliationStatus Status, long? CounterBytes, long ActualBytes)
{
    public long DifferenceBytes => ActualBytes - (CounterBytes ?? 0);
}

/// <summary>Deteta divergência entre o contador global e a soma real; a reparação é o comando explícito <c>--recount-storage</c>.</summary>
public interface ICloudStorageReconciliation
{
    Task<CloudStorageReconciliation> CheckAsync(CancellationToken cancellationToken);
}
