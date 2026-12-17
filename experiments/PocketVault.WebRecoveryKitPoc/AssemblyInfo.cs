// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Xunit;

// O limitador de capacidade do KDF (memória) recusa derivações simultâneas; os testes correm em série.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
