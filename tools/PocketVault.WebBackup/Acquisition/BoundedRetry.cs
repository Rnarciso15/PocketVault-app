// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.WebBackup.Acquisition;

public static class BoundedRetry
{
    public static async Task<T> ExecuteAsync<T>(Func<int, CancellationToken, Task<T>> operation,
        int maxRetries, TimeSpan retryDelay, Func<Exception, bool> isTransient,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(isTransient);
        if (maxRetries is < 0 or > 5 || retryDelay < TimeSpan.Zero || retryDelay > TimeSpan.FromSeconds(10))
            throw new ArgumentOutOfRangeException(nameof(maxRetries));

        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return await operation(attempt, cancellationToken).ConfigureAwait(false); }
            catch (Exception exception) when (attempt < maxRetries && isTransient(exception))
            {
                var factor = 1 << Math.Min(attempt, 4);
                var delay = TimeSpan.FromMilliseconds(Math.Min(retryDelay.TotalMilliseconds * factor, 30_000));
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
