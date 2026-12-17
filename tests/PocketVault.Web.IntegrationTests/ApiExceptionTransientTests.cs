// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Net.Sockets;
using PocketVault.Web.Hosting;

namespace PocketVault.Web.IntegrationTests;

/// <summary>Classificação de falhas da base de dados em 503 + Retry-After (ensaio de falha da base, 2026-12-16).</summary>
public sealed class ApiExceptionTransientTests
{
    private sealed class FromSqlClient(string message) : InvalidOperationException(message)
    {
        public override string? Source { get => "Microsoft.Data.SqlClient"; set { } }
    }

    [Fact]
    public void A_refused_or_cut_connection_is_transient_at_any_depth()
    {
        Assert.True(ApiExceptionResponses.IsTransientDatabaseFailure(new SocketException(10061)));
        Assert.True(ApiExceptionResponses.IsTransientDatabaseFailure(new IOException("x", new SocketException(10054))));
        Assert.True(ApiExceptionResponses.IsTransientDatabaseFailure(new InvalidOperationException("wrapper", new IOException("x", new SocketException(10054)))));
    }

    [Fact]
    public void An_exhausted_sqlclient_pool_and_timeouts_are_transient()
    {
        Assert.True(ApiExceptionResponses.IsTransientDatabaseFailure(new FromSqlClient("Timeout expired. The timeout period elapsed prior to obtaining a connection from the pool.")));
        Assert.True(ApiExceptionResponses.IsTransientDatabaseFailure(new TimeoutException()));
    }

    [Fact]
    public void Ordinary_failures_stay_a_500()
    {
        Assert.False(ApiExceptionResponses.IsTransientDatabaseFailure(new InvalidOperationException("pool of tasks is empty")));   // não vem do SqlClient
        Assert.False(ApiExceptionResponses.IsTransientDatabaseFailure(new FromSqlClient("Invalid operation. Something else.")));
        Assert.False(ApiExceptionResponses.IsTransientDatabaseFailure(new IOException("disk full")));
        Assert.False(ApiExceptionResponses.IsTransientDatabaseFailure(new ArgumentException("x")));
        Assert.False(ApiExceptionResponses.IsTransientDatabaseFailure(new NullReferenceException()));
    }
}
