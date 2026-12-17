// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using PocketVault.Web.Application.Commercial;
using PocketVault.Web.Auth;

namespace PocketVault.Web.IntegrationTests;

public sealed class QuotaLockUnavailableFilterTests
{
    [Fact]
    public async Task A_busy_account_lock_becomes_a_retryable_503_instead_of_a_business_answer()
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider() };
        var context = EndpointFilterInvocationContext.Create(http);

        var result = await new QuotaLockUnavailableFilter().InvokeAsync(context,
            _ => throw new CloudQuotaLockUnavailableException());

        await ((IResult)result!).ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, http.Response.StatusCode);
    }

    [Fact]
    public async Task Normal_results_and_other_failures_pass_through_untouched()
    {
        var context = EndpointFilterInvocationContext.Create(new DefaultHttpContext());
        var expected = Results.Conflict(new { error = "revision" });

        Assert.Same(expected, await new QuotaLockUnavailableFilter().InvokeAsync(context, _ => ValueTask.FromResult<object?>(expected)));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await new QuotaLockUnavailableFilter().InvokeAsync(context, _ => throw new InvalidOperationException("synthetic")));
    }
}
