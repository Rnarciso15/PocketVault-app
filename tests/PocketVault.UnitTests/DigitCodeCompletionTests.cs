// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Controls;
using PocketVault.App.Views;

namespace PocketVault.UnitTests;

/// <summary>
/// A submissão ao sexto dígito. O controlo só avisa que o código está completo; o que se testa é
/// que avisa quando a pessoa o completa, uma vez por código, e nunca por um valor posto por código.
/// </summary>
public sealed class DigitCodeCompletionTests
{
    [Fact]
    public void ACodeSetByTheViewModelIsNeverAnnounced()
    {
        WpfTestHost.Run(() =>
        {
            var box = new DigitCodeBox();
            var announced = 0;
            box.CodeCompleted += (_, _) => announced++;

            box.Code = "482913";

            Assert.Equal(0, announced);
        });
    }

    [Fact]
    public void TypingTheSixthDigitAnnouncesOnceAndAgainOnlyForANewCode()
    {
        WpfTestHost.Run(() =>
        {
            var box = new DigitCodeBox();
            var announced = 0;
            box.CodeCompleted += (_, _) => announced++;
            var cells = Cells(box);

            foreach (var (cell, digit) in cells.Zip("48291"))
                cell.Text = digit.ToString();
            Assert.Equal(0, announced);

            cells[5].Text = "3";
            Assert.Equal(1, announced);
            Assert.Equal("482913", box.Code);

            // O mesmo código não volta a ser submetido só porque uma célula foi reescrita igual.
            cells[5].Text = "3";
            Assert.Equal(1, announced);

            // Recusado: o view model limpa, e o código seguinte é outro código.
            box.Code = "";
            foreach (var (cell, digit) in cells.Zip("123456"))
                cell.Text = digit.ToString();
            Assert.Equal(2, announced);
        });
    }

    private static TextBox[] Cells(DigitCodeBox box) =>
        [.. ((StackPanel)box.FindName("Cells")).Children.OfType<TextBox>()];
}
