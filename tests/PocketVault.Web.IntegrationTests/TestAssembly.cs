// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Xunit;

// A suite não deve competir consigo própria pelo limite de derivações KDF.
// Os casos que testam concorrência criam os fluxos concorrentes internamente.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
