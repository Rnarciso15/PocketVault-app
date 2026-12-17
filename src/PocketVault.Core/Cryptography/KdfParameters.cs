// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
namespace PocketVault.Core.Cryptography;

public sealed record KdfParameters(int MemoryKiB, int Iterations, int Parallelism)
{
    public const int MinimumMemoryKiB = 64 * 1024;
    public const int MaximumMemoryKiB = 1024 * 1024;
    public const int MinimumIterations = 1;
    public const int MaximumIterations = 10;
    public const int MinimumParallelism = 1;
    public const int MaximumParallelism = 16;

    public static KdfParameters Recommended { get; } = new(256 * 1024, 3, 4);

    public void Validate()
    {
        if (MemoryKiB is < MinimumMemoryKiB or > MaximumMemoryKiB)
            throw new ArgumentOutOfRangeException(nameof(MemoryKiB), "KDF memory cost is outside the supported safety bounds.");
        if (Iterations is < MinimumIterations or > MaximumIterations)
            throw new ArgumentOutOfRangeException(nameof(Iterations), "KDF iteration count is outside the supported safety bounds.");
        if (Parallelism is < MinimumParallelism or > MaximumParallelism)
            throw new ArgumentOutOfRangeException(nameof(Parallelism), "KDF parallelism is outside the supported safety bounds.");
        if (MemoryKiB < 8 * Parallelism)
            throw new ArgumentOutOfRangeException(nameof(MemoryKiB), "Argon2 requires at least 8 KiB per lane.");
    }
}

