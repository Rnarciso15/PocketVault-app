// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Http;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class RequestEmailProofTests
{
    [Fact]
    public async Task Proof_is_evaluated_once_per_request_for_the_same_account()
    {
        var context = new DefaultHttpContext();
        var account = Guid.NewGuid();
        var calls = 0;
        Task<bool> Evaluate() { calls++; return Task.FromResult(true); }

        Assert.True(await RequestEmailProof.HasCurrentAsync(context, account, Evaluate));
        Assert.True(await RequestEmailProof.HasCurrentAsync(context, account, Evaluate));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_missing_proof_is_also_remembered_for_the_request()
    {
        var context = new DefaultHttpContext();
        var account = Guid.NewGuid();
        var calls = 0;
        Task<bool> Evaluate() { calls++; return Task.FromResult(false); }

        Assert.False(await RequestEmailProof.HasCurrentAsync(context, account, Evaluate));
        Assert.False(await RequestEmailProof.HasCurrentAsync(context, account, Evaluate));

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Other_accounts_and_other_requests_are_evaluated_again()
    {
        var first = new DefaultHttpContext();
        var second = new DefaultHttpContext();
        var accountA = Guid.NewGuid();
        var accountB = Guid.NewGuid();
        var calls = 0;
        Task<bool> Evaluate() { calls++; return Task.FromResult(true); }

        await RequestEmailProof.HasCurrentAsync(first, accountA, Evaluate);
        await RequestEmailProof.HasCurrentAsync(first, accountB, Evaluate);
        await RequestEmailProof.HasCurrentAsync(second, accountA, Evaluate);

        Assert.Equal(3, calls);
    }
}
