// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;

namespace PocketVault.Web.IntegrationTests;

/// <summary>
/// A caixa de pesquisa tinha dois anéis de foco: o do contentor (arredondado) e, por dentro, um retângulo desenhado pelo
/// contorno genérico de <c>base.css</c>. O genérico tem especificidade 0,3,0 e ganhava ao <c>outline: 0</c> da pesquisa
/// (0,1,1). Isto garante que a regra que o desliga continua a existir e a ser tão específica como a que combate.
/// </summary>
public sealed partial class DesignTokenTests
{
    [Fact]
    public void The_Search_Box_Draws_One_Focus_Ring_And_Not_Two()
    {
        var shell = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "css", "shell.css"));
        var generic = File.ReadAllText(Path.Combine(WebRoot, "wwwroot", "css", "base.css"));

        // O anel que fica: o do contentor.
        Assert.Matches(FocusWithin(), shell);

        // O anel genérico continua a existir para tudo o resto...
        Assert.Contains(".pv-page :is(button, a, input, textarea, select, summary, [tabindex]):focus-visible", generic);

        // ...e a pesquisa desliga-o com uma regra que começa em `.pv-page`, para não perder para ele na especificidade.
        Assert.Matches(SearchInputOff(), shell);
    }

    [GeneratedRegex(@"\.pv-search:focus-within\s*\{[^}]*box-shadow", RegexOptions.Singleline)]
    private static partial Regex FocusWithin();

    [GeneratedRegex(@"\.pv-page\s+\.pv-search\s+input:focus-visible\s*\{[^}]*outline:\s*0\s*;", RegexOptions.Singleline)]
    private static partial Regex SearchInputOff();
}
