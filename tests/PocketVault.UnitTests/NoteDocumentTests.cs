// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// A invariante que permite editar uma nota sem a estragar.
/// </summary>
/// <remarks>
/// O que se grava tem de ser o texto original com só os pedaços mexidos substituídos, nunca uma reconstrução do desenhado.
/// </remarks>
public sealed class NoteDocumentTests
{
    [Theory]
    [InlineData("")]
    [InlineData("uma linha sem terminador")]
    [InlineData("# Título\n\ntexto\n")]
    [InlineData("- a\n* b\n    - indentado\n")]
    [InlineData("1. um\n2. dois\n")]
    [InlineData("- [ ] por fazer\n- [x] feito\n")]
    [InlineData("> citação\n>sem espaço\n")]
    [InlineData("```powershell\nWrite-Host 1\n```\n")]
    [InlineData("```\nsem linguagem\n```")]
    [InlineData("cerca aberta\n```\nnunca fecha\n")]
    [InlineData("texto\r\ncom\r\nCRLF\r\n")]
    [InlineData("\n\n\ntrês em branco antes\n\n\n")]
    [InlineData("| tabela | que |\n| --- | --- |\n| o leitor | ignora |\n")]
    [InlineData("<div>html que ninguém interpreta</div>\n")]
    [InlineData("texto com   espaços   a   mais\n")]
    public void SplittingAndJoiningReturnsTheInputByteForByte(string markdown)
    {
        Assert.Equal(markdown, NoteDocument.Join(NoteDocument.Split(markdown)));
    }

    /// <summary>
    /// A tabela que o leitor destruía sobrevive inteira, e continua a ser um bloco só.
    /// </summary>
    /// <remarks>
    /// `MarkdownDocument.Parse` junta estas três linhas num parágrafo e perde as quebras; gravar a partir desse modelo apagava a tabela.
    /// </remarks>
    [Fact]
    public void ATableSurvivesAsOneBlockWithItsLineBreaks()
    {
        const string table = "| a | b |\n| --- | --- |\n| 1 | 2 |\n";

        var block = Assert.Single(NoteDocument.Split(table));

        Assert.Equal(NoteBlockKind.Paragraph, block.Kind);
        Assert.Equal("| a | b |\n| --- | --- |\n| 1 | 2 |", block.Text);
        Assert.Equal(table, block.Source);
    }

    [Fact]
    public void EditingOneBlockLeavesEveryOtherByteAlone()
    {
        const string original = "# Título\n\n| a | b |\n| --- | --- |\n\n* item com asterisco\n\n```py\nx = 1\n```\n";
        var blocks = NoteDocument.Split(original).ToList();

        var heading = blocks.FindIndex(block => block.Kind == NoteBlockKind.Heading);
        blocks[heading] = NoteDocument.WithText(blocks[heading], "Outro título");

        var joined = NoteDocument.Join(blocks);

        Assert.Equal("# Outro título\n\n| a | b |\n| --- | --- |\n\n* item com asterisco\n\n```py\nx = 1\n```\n", joined);
        // O asterisco do item não virou hífen, a tabela ficou, e a cerca manteve a linguagem.
        Assert.Contains("* item com asterisco", joined, StringComparison.Ordinal);
    }

    [Fact]
    public void MarkingATaskDoneChangesTheMarkerAndNothingElse()
    {
        var blocks = NoteDocument.Split("- [ ] Aprender PowerShell\n- [ ] Criar projecto\n").ToList();

        blocks[0] = NoteDocument.WithText(blocks[0], blocks[0].Text, isChecked: true);

        Assert.Equal("- [x] Aprender PowerShell\n- [ ] Criar projecto\n", NoteDocument.Join(blocks));
    }

    [Fact]
    public void ACodeBlockKeepsItsLanguageAndItsBody()
    {
        var block = Assert.Single(NoteDocument.Split("```powershell\nping\n\nWrite-Host \"ola\"\n```"));

        Assert.Equal(NoteBlockKind.Code, block.Kind);
        Assert.Equal("powershell", block.Language);
        Assert.Equal("ping\n\nWrite-Host \"ola\"", block.Text);
    }

    [Fact]
    public void ChangingTheLanguageOfACodeBlockRewritesOnlyTheFence()
    {
        var blocks = NoteDocument.Split("```py\nx = 1\n```\n").ToList();

        blocks[0] = NoteDocument.WithText(blocks[0], blocks[0].Text, language: "csharp");

        Assert.Equal("```csharp\nx = 1\n```\n", NoteDocument.Join(blocks));
    }

    [Fact]
    public void CrlfIsNotQuietlyTurnedIntoLf()
    {
        var blocks = NoteDocument.Split("# Um\r\n\r\ntexto\r\n").ToList();
        var heading = blocks[0];

        blocks[0] = NoteDocument.WithText(heading, "Dois");

        Assert.Equal("# Dois\r\n\r\ntexto\r\n", NoteDocument.Join(blocks));
    }

    [Fact]
    public void TheKindsTheEditorNeedsAreAllRecognised()
    {
        var kinds = NoteDocument.Split("# T\n- a\n1. b\n- [ ] c\n- [x] d\n> e\n```\nf\n```\ntexto\n")
            .Where(block => block.IsEditable)
            .Select(block => block.Kind)
            .ToArray();

        Assert.Equal(
            [NoteBlockKind.Heading, NoteBlockKind.Bullet, NoteBlockKind.Numbered, NoteBlockKind.Task,
             NoteBlockKind.Task, NoteBlockKind.Quote, NoteBlockKind.Code, NoteBlockKind.Paragraph],
            kinds);
    }

    /// <summary>Um `- [?]` não é uma tarefa, e não se inventa que é.</summary>
    [Fact]
    public void AMalformedTaskMarkerStaysABullet()
    {
        var block = Assert.Single(NoteDocument.Split("- [?] isto não é uma tarefa\n"));

        Assert.Equal(NoteBlockKind.Bullet, block.Kind);
        Assert.Equal("[?] isto não é uma tarefa", block.Text);
    }

    [Fact]
    public void BlankLinesAreBlocksSoThatNoneOfThemDisappear()
    {
        var blocks = NoteDocument.Split("a\n\n\nb\n");

        Assert.Equal(2, blocks.Count(block => block.Kind == NoteBlockKind.Blank));
        Assert.Equal("a\n\n\nb\n", NoteDocument.Join(blocks));
    }

    /// <summary>
    /// Notas escritas pela versão anterior continuam a abrir e a gravar iguais.
    /// </summary>
    /// <remarks>
    /// O formato persistido não mudou (o mesmo Markdown); quebrá-lo faz o teste falhar.
    /// </remarks>
    [Fact]
    public void NotesWrittenByTheOlderEditorAreUnchangedByARoundTrip()
    {
        const string note = """
            # Reunião de 3/9

            Pontos a levar:

            - orçamento
            - prazos

            1. abrir o dossier
            2. rever os números

            `dotnet build` antes de commit, e **nunca** depois.

            ```csharp
            var x = 1;
            ```
            """;

        Assert.Equal(note, NoteDocument.Join(NoteDocument.Split(note)));
    }
}
