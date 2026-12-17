// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Reflection;
using Microsoft.Data.SqlClient;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// Fábrica de <see cref="SqlException"/> sintéticas (o tipo não tem construtor público). Usa reflexão sobre membros internos
/// do SqlClient: se uma atualização do pacote os mudar, os testes que a usam falham de forma explícita.
/// </summary>
internal static class SyntheticSqlException
{
    public static SqlException Create(int number, byte errorClass = 11, string message = "Synthetic SQL failure")
    {
        const BindingFlags Internal = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static;
        var errorType = typeof(SqlError);
        var errorConstructor = errorType.GetConstructors(Internal)
            .Where(c => c.GetParameters().Length >= 7 && c.GetParameters()[0].ParameterType == typeof(int))
            .OrderBy(c => c.GetParameters().Length).First();
        var arguments = errorConstructor.GetParameters().Select(p => p.Position switch
        {
            0 => (object?)number,
            1 => (byte)1,
            2 => errorClass,
            3 => "synthetic-server",
            4 => message,
            5 => "synthetic-procedure",
            6 => 1,
            _ => p.HasDefaultValue ? p.DefaultValue : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null
        }).ToArray();
        var error = errorConstructor.Invoke(arguments);

        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), true)!;
        typeof(SqlErrorCollection).GetMethod("Add", Internal)!.Invoke(collection, [error]);

        var create = typeof(SqlException).GetMethods(Internal)
            .First(m => m.Name == "CreateException" && m.GetParameters()[0].ParameterType == typeof(SqlErrorCollection));
        var parameters = create.GetParameters().Select(p => p.Position switch
        {
            0 => (object?)collection,
            1 => "16.0.0",
            2 => Guid.NewGuid(),
            _ => p.HasDefaultValue ? p.DefaultValue : null
        }).ToArray();
        return (SqlException)create.Invoke(null, parameters)!;
    }
}
