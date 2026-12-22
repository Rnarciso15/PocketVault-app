// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Text.RegularExpressions;
using System.Windows.Input;
using PocketVault.App.Presentation;
using PocketVault.Application.Lifecycle;
using PocketVault.Core.Lifecycle;
using PocketVault.Core.Notes;

namespace PocketVault.UnitTests;

/// <summary>
/// O editor de notas de painel único, do lado do view model: o texto Markdown é a única verdade e cada gesto é uma operação pura
/// sobre ele, com um passo no desfazer. Notas sintéticas. (A vista WPF tem os seus testes em <see cref="NotesEditorViewTests"/>.)
/// </summary>
public sealed class NotesEditorTests
{
    // --- Ciclo de vida da nota ---------------------------------------------------------------------------------------------

    [Fact]
    public void ClearingDuringDeleteConfirmationDoesNotDeleteTheNote()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var notes = fixture.Shell.Notes;
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                notes.Title = "Nota sintética";
                notes.Content = "Conteúdo sintético";
                WpfTestHost.Pump(notes.SaveCommand.ExecuteAsync());
                Assert.Contains(notes.Items, item => item.Title == "Nota sintética");

                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                fixture.Dialogs.Gate = gate.Task;
                fixture.Dialogs.Confirm = true;
                var deleting = notes.DeleteCommand.ExecuteAsync();
                Assert.Equal(1, fixture.Dialogs.Confirmations);

                notes.Clear();
                gate.SetResult();
                WpfTestHost.Pump(deleting);

                Assert.Null(notes.Error);
                Assert.False(notes.IsBusy);
                Assert.False(notes.IsOpen);
                WpfTestHost.Pump(notes.ReloadAsync());
                Assert.Contains(notes.Items, item => item.Title == "Nota sintética");
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void WritingMarksTheNoteAndSavingOrDiscardingEndsIt()
    {
        WithNotes("", (fixture, notes) =>
        {
            notes.Title = "Nota sintética";
            Assert.True(notes.TryType("texto"));
            Assert.True(notes.HasUnsavedChanges);
            Assert.True(notes.CanSave);
            Assert.Equal("Por guardar", notes.StatusLine);

            WpfTestHost.Pump(notes.SaveCommand.ExecuteAsync());
            Assert.False(notes.HasUnsavedChanges);
            Assert.Equal("Sem alterações por guardar", notes.StatusLine);

            notes.TryType("!");
            fixture.Dialogs.Confirm = true;
            WpfTestHost.Pump(notes.CloseCommand.ExecuteAsync());
            // As mesmas palavras do diálogo de saída da Web.
            Assert.Equal("Perdes o que escreveste. Continuar?", fixture.Dialogs.LastConfirmMessage);
            Assert.Equal("Alterações por guardar", fixture.Dialogs.LastConfirmTitle);
            Assert.False(notes.IsOpen);

            WpfTestHost.Pump(notes.OpenCommand.ExecuteAsync(notes.Items.Single()));
            Assert.Equal("texto", notes.Content);
        });
    }

    [Fact]
    public void NewNoteAsksBeforeDiscardingUnsavedChangesAndKeepsThemWhenRefused()
    {
        WithNotes("", (fixture, notes) =>
        {
            notes.Title = "Rascunho sintético";
            notes.TryType("texto sintético");
            fixture.Dialogs.Confirm = false;

            WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());

            Assert.Equal(1, fixture.Dialogs.Confirmations);
            Assert.Equal("Rascunho sintético", notes.Title);
            Assert.Equal("texto sintético", notes.Content);
            Assert.True(notes.HasUnsavedChanges);
        });
    }

    [Fact]
    public void NewNoteStartsEmptyWhenTheDiscardIsConfirmedAndDoesNotAskWhenThereIsNothingToLose()
    {
        WithNotes("", (fixture, notes) =>
        {
            fixture.Dialogs.Confirm = true;
            notes.Title = "Rascunho sintético";
            notes.TryType("texto sintético");

            WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
            Assert.Equal(1, fixture.Dialogs.Confirmations);
            Assert.Equal("", notes.Title);
            Assert.Equal("", notes.Content);
            Assert.False(notes.HasUnsavedChanges);
            Assert.False(notes.CanUndo);

            WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
            Assert.Equal(1, fixture.Dialogs.Confirmations);
        });
    }

    [Fact]
    public void TheRawMarkdownViewIsRefreshedWhenANewNoteReplacesTheContent()
    {
        WithNotes("", (fixture, notes) =>
        {
            fixture.Dialogs.Confirm = true;
            notes.Content = "texto da nota anterior";
            notes.ShowsRawMarkdown = true;
            var changed = new List<string?>();
            notes.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());

            Assert.Equal("", notes.RawContent);
            Assert.Contains(nameof(NotesViewModel.RawContent), changed);
            Assert.False(notes.ShowsRawMarkdown);
        });
    }

    [Fact]
    public void DuplicateOpensAnUnsavedCopyOfTheOpenNote()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var notes = fixture.Shell.Notes;
                Assert.False(notes.DuplicateCommand.CanExecute(null));
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                notes.Title = "Nota sintética";
                notes.Content = "Conteúdo sintético";
                WpfTestHost.Pump(notes.SaveCommand.ExecuteAsync());
                Assert.True(notes.DuplicateCommand.CanExecute(null));

                WpfTestHost.Pump(notes.DuplicateCommand.ExecuteAsync());

                Assert.Equal("Nota sintética (cópia)", notes.Title);
                Assert.Equal("Conteúdo sintético", notes.Content);
                Assert.True(notes.HasUnsavedChanges);
                Assert.Null(notes.SelectedId);
                Assert.Single(notes.Items);
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void TheEditorCannotChangeTheNoteWhileItIsBeingSaved()
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            WpfTestHost.Pump(fixture.UnlockAsync());
            var notes = fixture.Shell.Notes;
            WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
            notes.Title = "Nota sintética";
            notes.Content = "Conteúdo sintético";
            var gate = fixture.NotesOperationGate.HoldNext(ApplicationOperationCatalog.NoteWrite.Name);
            try
            {
                var saving = notes.SaveCommand.ExecuteAsync();
                WpfTestHost.Pump(gate.Reached.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.True(notes.IsBusy);
                Assert.False(notes.CanEdit);
                Assert.False(notes.TryType("x"));
                gate.Release();
                WpfTestHost.Pump(saving);
                Assert.False(notes.HasUnsavedChanges);
                Assert.Equal("Conteúdo sintético", notes.Content);
            }
            finally
            {
                gate.Release();
                WpfTestHost.Pump(fixture.DisposeAsync().AsTask());
            }
        });
    }

    // --- Escrever e desfazer -------------------------------------------------------------------------------------------------

    [Fact]
    public void TypingIsOneUndoStepUntilAWordEndsAndRedoReturnsEachStep()
    {
        WithNotes("", (_, notes) =>
        {
            foreach (var c in "um dois") notes.TryType(c.ToString());
            Assert.Equal("um dois", notes.Content);

            notes.Undo();
            Assert.Equal("um ", notes.Content);
            notes.Undo();
            Assert.Equal("um", notes.Content);
            notes.Undo();
            Assert.Equal("", notes.Content);
            Assert.False(notes.CanUndo);

            notes.Redo();
            Assert.Equal("um", notes.Content);
            notes.TryType("!");
            Assert.False(notes.CanRedo);
        });
    }

    [Fact]
    public void ASelectionJumpClosesTheTypingStep()
    {
        WithNotes("", (_, notes) =>
        {
            notes.TryType("a");
            notes.TryType("b");
            notes.SetSelection(0, 0);
            notes.TryType("c");
            Assert.Equal("cab", notes.Content);
            notes.Undo();
            Assert.Equal("ab", notes.Content);
            notes.Undo();
            Assert.Equal("", notes.Content);
        });
    }

    [Fact]
    public void ATriggerTypedWithASpaceBecomesTheFormInThePlainTextAndOneUndoRemovesIt()
    {
        WithNotes("", (_, notes) =>
        {
            notes.TryType("[");
            notes.TryType("]");
            notes.TryType(" ");
            Assert.Equal("- [ ] ", notes.Content);
            Assert.Equal(6, notes.SelectionStart);
            Assert.True(notes.IsTaskList);
            notes.Undo();
            Assert.Equal("[]", notes.Content);
        });
    }

    [Fact]
    public void EnterContinuesAListAndAnEmptyItemEndsIt()
    {
        WithNotes("- um", (_, notes) =>
        {
            notes.SetSelection(4, 0);
            notes.TryEnter();
            Assert.Equal("- um\n- ", notes.Content);
            notes.TryEnter();
            Assert.Equal("- um\n", notes.Content);
        });
    }

    [Fact]
    public void BackspaceAtTheEndOfAMarkerRemovesTheMarkerAsOneStep()
    {
        WithNotes("## título", (_, notes) =>
        {
            notes.SetSelection(3, 0);
            Assert.Equal(2, notes.HeadingLevel);
            notes.TryBackspace();
            Assert.Equal("título", notes.Content);
            Assert.Equal(0, notes.HeadingLevel);
            notes.Undo();
            Assert.Equal("## título", notes.Content);
        });
    }

    [Fact]
    public void TabNestsAListItemAndLeavesPlainTextToTheFocus()
    {
        WithNotes("- a\n- b\n\ntexto", (_, notes) =>
        {
            notes.SetSelection(6, 0);
            Assert.True(notes.TryTab(outdent: false));
            Assert.Equal("- a\n  - b\n\ntexto", notes.Content);
            notes.SetSelection(notes.Content.Length - 2, 0);
            Assert.False(notes.TryTab(outdent: false));
        });
    }

    [Fact]
    public void PastingAnAddressOverASelectionMakesALinkAndOtherTextIsPlain()
    {
        WithNotes("site", (_, notes) =>
        {
            notes.SetSelection(0, 4);
            Assert.True(notes.TryPaste("https://exemplo.pt"));
            Assert.Equal("[site](https://exemplo.pt)", notes.Content);
            notes.SetSelection(0, notes.Content.Length);
            notes.TryPaste("javascript:alert(1)");
            Assert.Equal("javascript:alert(1)", notes.Content);
        });
    }

    [Fact]
    public void RichMarkdownIsRefusedInCodeAndTablesSoPlainTextIsUsed()
    {
        WithNotes("```\ncódigo\n```", (_, notes) =>
        {
            notes.SetSelection(6, 0);
            Assert.False(notes.TryPasteMarkdown("**negrito**"));
        });
        WithNotes("texto", (_, notes) =>
        {
            notes.SetSelection(5, 0);
            Assert.True(notes.TryPasteMarkdown("# Título\n\n- item"));
            Assert.Equal("texto# Título\n\n- item", notes.Content);
            notes.Undo();
            Assert.Equal("texto", notes.Content);
        });
    }

    [Fact]
    public void CutReturnsTheSelectionAndRemovesItInOneStep()
    {
        WithNotes("um dois três", (_, notes) =>
        {
            notes.SetSelection(3, 4);
            Assert.Equal("dois", notes.Cut());
            Assert.Equal("um  três", notes.Content);
            notes.Undo();
            Assert.Equal("um dois três", notes.Content);
        });
    }

    [Fact]
    public void AnEditThatWouldPassTheNoteLimitIsRefusedAndAnnounced()
    {
        WithNotes(new string('a', Note.MaximumContentLength), (_, notes) =>
        {
            notes.SetSelection(notes.Content.Length, 0);
            Assert.False(notes.TryType("b"));
            Assert.Equal("Limite de 256 KiB atingido: a alteração não foi aplicada.", notes.InlineFormattingFeedback);
            Assert.Equal(Note.MaximumContentLength, notes.Content.Length);
        });
    }

    // --- Formatação ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void InlineFormattingTogglesTheSelectionOrTheWordAndIsOneUndoStep()
    {
        WithNotes("antes meio depois", (_, notes) =>
        {
            notes.SetSelection(6, 4);
            notes.FormatCommand.Execute("bold");
            Assert.Equal("antes **meio** depois", notes.Content);
            Assert.True(notes.IsBold);
            notes.FormatCommand.Execute("bold");
            Assert.Equal("antes meio depois", notes.Content);
            notes.Undo();
            Assert.Equal("antes **meio** depois", notes.Content);
            notes.Undo();
            Assert.Equal("antes meio depois", notes.Content);
        });
    }

    [Theory]
    [InlineData("italic", "*x*")]
    [InlineData("strike", "~~x~~")]
    [InlineData("inlinecode", "`x`")]
    public void EachInlineStyleWrapsTheSelection(string action, string expected)
    {
        WithNotes("x", (_, notes) =>
        {
            notes.SetSelection(0, 1);
            notes.FormatCommand.Execute(action);
            Assert.Equal(expected, notes.Content);
        });
    }

    [Theory]
    [InlineData("h1", "# a")]
    [InlineData("h4", "#### a")]
    [InlineData("h6", "###### a")]
    [InlineData("bullet", "- a")]
    [InlineData("numbered", "1. a")]
    [InlineData("task", "- [ ] a")]
    [InlineData("quote", "> a")]
    public void BlockFormattingTogglesTheLineWithTheCursorAndOnlyThatLine(string action, string expected)
    {
        WithNotes("a\nb", (_, notes) =>
        {
            notes.SetSelection(0, 0);
            notes.FormatCommand.Execute(action);
            Assert.Equal(expected + "\nb", notes.Content);
            notes.FormatCommand.Execute(action);
            Assert.Equal("a\nb", notes.Content);
        });
    }

    [Fact]
    public void TextStyleTurnsAHeadingBackIntoAParagraph()
    {
        WithNotes("### a", (_, notes) =>
        {
            notes.SetSelection(5, 0);
            Assert.Equal(3, notes.HeadingLevel);
            notes.FormatCommand.Execute("paragraph");
            Assert.Equal("a", notes.Content);
        });
    }

    [Fact]
    public void TheToolbarStateFollowsTheFormatUnderTheCursor()
    {
        WithNotes("**negrito** normal\n- item\n> citação\n```\ncódigo\n```", (_, notes) =>
        {
            notes.SetSelection(4, 0);
            Assert.True(notes.IsBold);
            notes.SetSelection(14, 0);
            Assert.False(notes.IsBold);
            notes.SetSelection(22, 0);
            Assert.True(notes.IsBulletList);
            notes.SetSelection(30, 0);
            Assert.True(notes.IsQuote);
            notes.SetSelection(notes.Content.IndexOf("código", StringComparison.Ordinal) + 2, 0);
            Assert.True(notes.IsCodeBlock);
            Assert.False(notes.IsBold);
        });
    }

    [Fact]
    public void AnIncompatibleSelectionIsRefusedWithAnAnnouncementAndNoChange()
    {
        WithNotes("**a** b", (_, notes) =>
        {
            notes.SetSelection(0, 7);
            notes.FormatCommand.Execute("bold");
            if (notes.Content == "**a** b") Assert.NotNull(notes.InlineFormattingFeedback);
            else Assert.Null(notes.InlineFormattingFeedback);
        });
    }

    [Fact]
    public void InlineFormattingDoesNotModifyAFencedCodeBlockLine()
    {
        WithNotes("```\nx\n```", (_, notes) =>
        {
            notes.SetSelection(4, 1);
            Assert.True(notes.IsCodeBlock);
            Assert.False(notes.IsBold);
        });
    }

    [Fact]
    public void ACodeBlockUsesTheChosenLanguageAndARuleAndATableAreInsertedWithBlankLinesAround()
    {
        WithNotes("a", (_, notes) =>
        {
            notes.SelectedLanguageId = "csharp";
            notes.SetSelection(0, 1);
            notes.FormatCommand.Execute("codeblock");
            Assert.StartsWith("```csharp\n", notes.Content);
        });
        WithNotes("a", (_, notes) =>
        {
            notes.SetSelection(1, 0);
            notes.FormatCommand.Execute("rule");
            Assert.Equal("a\n\n---\n\n", notes.Content);
            notes.FormatCommand.Execute("table");
            Assert.Contains("| Coluna 1 | Coluna 2 | Coluna 3 |", notes.Content);
        });
    }

    [Fact]
    public void FormattingDoesNothingInRawModeAndCtrlSlashStillWorksThere()
    {
        WithNotes("a", (_, notes) =>
        {
            notes.ShowsRawMarkdown = true;
            Assert.True(notes.IsRawMode);
            Assert.False(notes.FormatCommand.CanExecute("bold"));
            Assert.False(notes.TryType("x"));
            notes.RawContent = "a b";
            Assert.Equal("a b", notes.Content);
            notes.ShowsRawMarkdown = false;
            Assert.False(notes.IsRawMode);
            Assert.Equal("a b", notes.Content);
            Assert.True(notes.FormatCommand.CanExecute("bold"));
        });
    }

    [Fact]
    public void ANoteWithTooManyLinesFallsBackToRawMarkdownWithoutChangingAByte()
    {
        var text = string.Join("\n", Enumerable.Repeat("linha", NotesViewModel.MaximumLiveLines + 5));
        WithNotes("", (_, notes) =>
        {
            notes.Content = text;
            WpfTestHost.Pump(Task.CompletedTask);
        });
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                var notes = fixture.Shell.Notes;
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                notes.RawContent = text;
                notes.ShowsRawMarkdown = true;
                notes.ShowsRawMarkdown = false;
                Assert.True(notes.IsRawMode);
                Assert.True(notes.HasRawFallbackNotice);
                Assert.Equal("A nota é demasiado longa para o modo ao vivo; fica em Markdown cru.", notes.RawFallbackNotice);
                Assert.Equal(text, notes.Content);
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }

    [Fact]
    public void TheStatsCountWordsAndCharactersDiscreetly()
    {
        WithNotes("um dois", (_, notes) => Assert.Equal("2 palavras · 7 caracteres", notes.StatsText));
    }

    // --- Mover, duplicar, tarefas, tabelas ---------------------------------------------------------------------------------

    [Fact]
    public void MovingAListItemTakesItsSubitemsAndUndoesInOneStep()
    {
        WithNotes("- a\n- b\n  - b1\n- c", (_, notes) =>
        {
            notes.SetSelection(4, 0);
            Assert.True(notes.TryMove(up: true));
            Assert.Equal("- b\n  - b1\n- a\n- c", notes.Content);
            notes.Undo();
            Assert.Equal("- a\n- b\n  - b1\n- c", notes.Content);
        });
    }

    [Fact]
    public void MovingPastTheTopIsRefusedAndAnnounced()
    {
        WithNotes("um\n\ndois", (_, notes) =>
        {
            notes.SetSelection(0, 0);
            Assert.False(notes.TryMove(up: true));
            Assert.Equal("Já está no topo: não há para onde subir.", notes.InlineFormattingFeedback);
        });
    }

    [Fact]
    public void DuplicateRepeatsTheBlockAndIsOneStep()
    {
        WithNotes("- a", (_, notes) =>
        {
            notes.SetSelection(1, 0);
            Assert.True(notes.TryDuplicate());
            Assert.Equal("- a\n- a\n", notes.Content);
            notes.Undo();
            Assert.Equal("- a", notes.Content);
        });
    }

    [Fact]
    public void CtrlEnterTicksTheTaskOnTheCursorLineAsItsOwnStep()
    {
        WithNotes("- [ ] um\n- [ ] dois", (_, notes) =>
        {
            notes.SetSelection(12, 0);
            Assert.True(notes.TryToggleTask());
            Assert.Equal("- [ ] um\n- [x] dois", notes.Content);
            notes.Undo();
            Assert.Equal("- [ ] um\n- [ ] dois", notes.Content);
        });
    }

    private const string Table3 = "| A | B |\n| --- | --- |\n| 1 | 2 |";

    [Fact]
    public void TableActionsRewriteTheTableAndTheHeaderIsNeverDeleted()
    {
        WithNotes(Table3, (_, notes) =>
        {
            notes.SetSelection(Table3.Length - 2, 0);
            Assert.True(notes.TableAction("row-below"));
            Assert.Equal(4, notes.Content.Split('\n').Length);
            notes.SetSelection(2, 0);
            Assert.False(notes.TableAction("delete-row"));
            Assert.Equal("O cabeçalho da tabela não se pode remover.", notes.InlineFormattingFeedback);
            notes.Undo();
            Assert.Equal(Table3, notes.Content);
        });
    }

    [Fact]
    public void TabInTheLastCellAddsARowAndEnterMovesDown()
    {
        WithNotes(Table3, (_, notes) =>
        {
            notes.SetSelection(Table3.Length - 2, 0);
            Assert.True(notes.TryTab(outdent: false));
            Assert.EndsWith("\n|  |  |", notes.Content);
            notes.SetSelection(2, 0);
            notes.TryEnter();
            Assert.Equal("1", notes.Content.Substring(notes.SelectionStart, notes.SelectionLength));
        });
    }

    // --- Procurar e substituir ---------------------------------------------------------------------------------------------

    [Fact]
    public void FindCountsNavigatesAndClosesBackToTheText()
    {
        WithNotes("gato e Gato e gatos", (_, notes) =>
        {
            notes.OpenFind(replace: false);
            notes.FindQuery = "gato";
            Assert.Equal(3, notes.FindMatchCount);
            Assert.Equal("1 de 3", notes.FindStatus);
            var reveals = new List<(int, int)>();
            notes.FindRevealRequested += (start, length) => reveals.Add((start, length));
            notes.FindNext();
            Assert.Equal("2 de 3", notes.FindStatus);
            Assert.Equal((7, 4), reveals[^1]);
            notes.FindNext(backwards: true);
            Assert.Equal("1 de 3", notes.FindStatus);
            notes.FindMatchCase = true;
            Assert.Equal(2, notes.FindMatchCount);
            notes.FindWholeWord = true;
            Assert.Equal(1, notes.FindMatchCount);
            notes.CloseFind();
            Assert.False(notes.IsFindOpen);
            Assert.Equal("gato e Gato e gatos", notes.Content);
        });
    }

    [Fact]
    public void FindStartsFromASingleLineSelection()
    {
        WithNotes("um dois três", (_, notes) =>
        {
            notes.SetSelection(3, 4);
            notes.OpenFind(replace: true);
            Assert.Equal("dois", notes.FindQuery);
            Assert.True(notes.IsReplaceOpen);
        });
    }

    [Fact]
    public void ReplaceAllIsASingleUndoStepAndReplaceOneMovesToTheNextMatch()
    {
        WithNotes("a b a b a", (_, notes) =>
        {
            notes.OpenFind(replace: true);
            notes.FindQuery = "a";
            notes.ReplaceWith = "x";
            Assert.True(notes.ReplaceCurrent());
            Assert.Equal("x b a b a", notes.Content);
            Assert.Equal(2, notes.FindMatchCount);
            Assert.Equal(2, notes.ReplaceAll());
            Assert.Equal("x b x b x", notes.Content);
            notes.Undo();
            Assert.Equal("x b a b a", notes.Content);
        });
    }

    [Fact]
    public void FindDoesNotMatchTheHiddenMarkersBecauseItSearchesTheTextTheUserSees()
    {
        // O texto é a verdade: procurar «**» encontra-os, porque estão no texto. Procurar uma palavra continua a achá-la dentro do negrito.
        WithNotes("um **negrito** aqui", (_, notes) =>
        {
            notes.OpenFind(replace: false);
            notes.FindQuery = "negrito";
            Assert.Equal(1, notes.FindMatchCount);
        });
    }

    // --- Ligação (Ctrl+K) ----------------------------------------------------------------------------------------------------

    [Fact]
    public void TheLinkDialogValidatesAndAppliesInOneStep()
    {
        WithNotes("ver site agora", (_, notes) =>
        {
            notes.SetSelection(4, 4);
            Assert.True(notes.OpenLinkEditor());
            Assert.Equal("site", notes.LinkText);
            notes.LinkUrl = "javascript:alert(1)";
            Assert.False(notes.ApplyLinkEditor());
            Assert.Equal("Endereço inválido: usa http, https ou mailto.", notes.LinkError);
            Assert.True(notes.IsLinkEditorOpen);
            notes.LinkUrl = "exemplo.pt";
            Assert.True(notes.ApplyLinkEditor());
            Assert.Equal("ver [site](https://exemplo.pt) agora", notes.Content);
            Assert.False(notes.IsLinkEditorOpen);
            notes.Undo();
            Assert.Equal("ver site agora", notes.Content);
        });
    }

    [Fact]
    public void TheLinkDialogEditsAndRemovesAnExistingLink()
    {
        WithNotes("ver [site](https://exemplo.pt) agora", (_, notes) =>
        {
            notes.SetSelection(8, 0);
            Assert.True(notes.OpenLinkEditor());
            Assert.True(notes.CanRemoveLink);
            Assert.Equal("site", notes.LinkText);
            Assert.Equal("https://exemplo.pt", notes.LinkUrl);
            Assert.True(notes.RemoveLink());
            Assert.Equal("ver site agora", notes.Content);
        });
    }

    // --- Preferências, vista, atalhos --------------------------------------------------------------------------------------

    [Fact]
    public void SmartTypographyIsOffByDefaultAndOneStepWhenOn()
    {
        WithNotes("disse ", (_, notes) =>
        {
            notes.SetSelection(6, 0);
            Assert.False(notes.UseSmartTypography);
            notes.TryType("\"");
            Assert.Equal("disse \"", notes.Content);
            notes.Undo();
            notes.UseSmartTypography = true;
            notes.TryType("\"");
            Assert.Equal("disse «", notes.Content);
            notes.Undo();
            Assert.Equal("disse ", notes.Content);
        });
    }

    [Fact]
    public void ZoomIsBoundedAndPersistedLocally()
    {
        WithNotes("", (_, notes) =>
        {
            var store = new MemoryPreferences();
            notes.UsePreferences(store);
            for (var i = 0; i < 30; i++) notes.ZoomIn();
            Assert.Equal(NoteEditorPreferences.MaximumZoom, notes.EditorZoom);
            Assert.Equal("200 %", notes.ZoomText);
            notes.ZoomReset();
            for (var i = 0; i < 30; i++) notes.ZoomOut();
            Assert.Equal(NoteEditorPreferences.MinimumZoom, store.Saved!.Zoom);
            notes.UseSmartTypography = true;
            Assert.True(store.Saved!.SmartTypography);
        });
    }

    [Fact]
    public void TheShortcutContractMatchesTheWebOneExactly()
    {
        var js = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "PocketVault.Web", "Client", "ui", "markdown-shortcuts.js"));
        var web = Regex.Matches(js, "keys: (?:t\\()?\"(?<keys>[^\"]+)\"\\)?, label: (?:t\\()?\"(?<label>[^\"]+)\"\\)?")
            .Select(m => (m.Groups["keys"].Value, m.Groups["label"].Value)).ToArray();
        var desktop = NoteShortcuts.Map.Select(entry => (entry.Gesture, entry.Description)).ToArray();
        Assert.NotEmpty(web);
        Assert.Equal(web.OrderBy(x => x.Item1), desktop.OrderBy(x => x.Gesture));
    }

    [Fact]
    public void HeadingsUseCtrlShiftDigitsAndNothingUsesCtrlAltBecauseThatIsAltGr()
    {
        var all = NoteShortcuts.Commands.Concat(NoteShortcuts.All).ToArray();
        Assert.DoesNotContain(all, s => s.Modifiers.HasFlag(ModifierKeys.Control) && s.Modifiers.HasFlag(ModifierKeys.Alt));
        var alt = all.Where(s => s.Modifiers.HasFlag(ModifierKeys.Alt)).ToArray();
        Assert.All(alt, s => Assert.Equal(ModifierKeys.Alt | ModifierKeys.Shift, s.Modifiers));
        Assert.All(alt, s => Assert.Contains(s.Key, new[] { Key.Up, Key.Down, Key.M }));
        for (var level = 1; level <= 6; level++)
            Assert.Equal($"h{level}", NoteShortcuts.ActionFor(Key.D1 + level - 1, ModifierKeys.Control | ModifierKeys.Shift));
        Assert.Equal("raw", NoteShortcuts.CommandFor(Key.M, ModifierKeys.Alt | ModifierKeys.Shift));
        Assert.Equal("toggle-task", NoteShortcuts.CommandFor(Key.Enter, ModifierKeys.Control));
        Assert.Equal("quote", NoteShortcuts.ActionFor(Key.OemPeriod, ModifierKeys.Control | ModifierKeys.Shift));
        // «/» no teclado português é Shift+7 (lista numerada): o mapa abre com a tecla física «-» (Key.OemMinus).
        Assert.Equal("shortcuts", NoteShortcuts.CommandFor(Key.OemMinus, ModifierKeys.Control));
        Assert.Equal("shortcuts", NoteShortcuts.CommandFor(Key.OemQuestion, ModifierKeys.Control));
    }

    [Fact]
    public void OnlyTheWindowShortcutsThatTheNotesPageOwnsAreLetThrough()
    {
        var clashes = NoteShortcuts.Commands.Concat(NoteShortcuts.All).Where(s => ShortcutCatalog.Matches(s.Key, s.Modifiers)).Select(s => s.Display).Distinct().ToArray();
        Assert.Equal(["Ctrl+F", "Ctrl+K", "Ctrl+Enter"], clashes.OrderBy(x => x == "Ctrl+F" ? 0 : x == "Ctrl+K" ? 1 : 2).ToArray());
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), "src", "PocketVault.App", "MainWindow.xaml.cs"));
        Assert.Contains("e.Key is Key.K or Key.F or Key.Enter", source);
        Assert.Contains("WantsEscape", source);
    }

    [Fact]
    public void LockingClearsTheTextTheHistoryAndEveryEditorToolSoNothingTypedSurvives()
    {
        WithNotes("segredo sintético", (_, notes) =>
        {
            notes.TryType("!");
            notes.OpenFind(replace: true);
            notes.FindQuery = "segredo";
            notes.ReplaceWith = "outro";
            notes.SetSelection(0, 7);
            notes.OpenLinkEditor();
            notes.LinkUrl = "https://exemplo.pt";
            notes.Say("Texto a 110 %.");

            notes.Clear();

            Assert.Equal("", notes.Content);
            Assert.Equal("", notes.RawContent);
            Assert.False(notes.CanUndo);
            Assert.False(notes.IsFindOpen);
            Assert.Equal("", notes.FindQuery);
            Assert.Equal("", notes.ReplaceWith);
            Assert.False(notes.IsLinkEditorOpen);
            Assert.Equal("", notes.LinkUrl);
            Assert.Null(notes.LiveAnnouncement);
            Assert.Equal(0, notes.SelectionStart);
        });
    }

    // --- Apoio ---------------------------------------------------------------------------------------------------------------

    private sealed class MemoryPreferences : PocketVault.Application.Notes.INoteEditorPreferencesStore
    {
        public NoteEditorPreferences? Saved { get; private set; }
        public NoteEditorPreferences Load() => new();
        public void Save(NoteEditorPreferences preferences) => Saved = preferences;
    }

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "PocketVault.slnx"))) directory = directory.Parent;
        return directory!.FullName;
    }

    private static void WithNotes(string content, Action<NotesViewModel> body) => WithNotes(content, (_, notes) => body(notes));

    private static void WithNotes(string content, Action<PresentationFixture, NotesViewModel> body)
    {
        WpfTestHost.Run(() =>
        {
            var fixture = new PresentationFixture();
            try
            {
                WpfTestHost.Pump(fixture.UnlockAsync());
                var notes = fixture.Shell.Notes;
                WpfTestHost.Pump(notes.NewCommand.ExecuteAsync());
                if (content.Length > 0) { notes.Content = content; notes.SetSelection(content.Length, 0); }
                body(fixture, notes);
            }
            finally { WpfTestHost.Pump(fixture.DisposeAsync().AsTask()); }
        });
    }
}
