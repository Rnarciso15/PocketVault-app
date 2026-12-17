// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows.Controls;
using PocketVault.App.Views;

namespace PocketVault.UnitTests;

/// <summary>
/// The six-cell code entry. Nothing cryptographic is touched here: what these pin is that the
/// control still presents one string to the view model, and that the string is exactly what a
/// single text box used to hold.
/// </summary>
/// <remarks>
/// Each test runs its body on its own STA thread (no extra STA-attribute dependency). Real keyboard
/// routing (auto-advance, Backspace, paste) needs a message loop and focus, and stays a manual check.
/// </remarks>
public sealed class DigitCodeBoxTests
{
    /// <summary>Runs the test body on an STA thread and rethrows whatever it threw.</summary>
    private static void Sta(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception exception) { failure = exception; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void SettingTheCodeDistributesOneDigitPerCell()
    {
        Sta(() =>
        {
        var box = new DigitCodeBox { Code = "123456" };

        Assert.Equal(["1", "2", "3", "4", "5", "6"], Cells(box).Select(c => c.Text));
        });
    }

    [Fact]
    public void APartialCodeLeavesTheRemainingCellsEmpty()
    {
        Sta(() =>
        {
        var box = new DigitCodeBox { Code = "12" };

        Assert.Equal(["1", "2", "", "", "", ""], Cells(box).Select(c => c.Text));
        Assert.Equal("12", box.Code);
        });
    }

    [Fact]
    public void NonDigitsAreStrippedRatherThanShown()
    {
        Sta(() =>
        {
        // Several authenticators display the code as "123 456"; pasting that must still work.
        var box = new DigitCodeBox { Code = "12 34-56" };

        Assert.Equal("123456", box.Code);
        Assert.Equal(["1", "2", "3", "4", "5", "6"], Cells(box).Select(c => c.Text));
        });
    }

    [Fact]
    public void ExtraDigitsBeyondSixAreIgnored()
    {
        Sta(() =>
        {
        var box = new DigitCodeBox { Code = "1234567890" };

        Assert.Equal("123456", box.Code);
        Assert.Equal(DigitCodeBox.Digits, Cells(box).Length);
        });
    }

    [Fact]
    public void ClearingTheCodeEmptiesEveryCell()
    {
        Sta(() =>
        {
        // The view model clears the code after a rejected attempt; the cells have to follow,
        // or the next code is typed on top of the last one.
        var box = new DigitCodeBox { Code = "123456" };

        box.Code = "";

        Assert.All(Cells(box), cell => Assert.Equal("", cell.Text));
        Assert.Equal("", box.Code);
        });
    }

    [Fact]
    public void TypingInACellPublishesTheWholeCode()
    {
        Sta(() =>
        {
        var box = new DigitCodeBox();
        var cells = Cells(box);

        cells[0].Text = "9";
        cells[1].Text = "8";

        Assert.Equal("98", box.Code);
        });
    }

    [Fact]
    public void EveryCellIsNamedForAScreenReader()
    {
        Sta(() =>
        {
        var box = new DigitCodeBox();
        var names = Cells(box)
            .Select(c => System.Windows.Automation.AutomationProperties.GetName(c))
            .ToArray();

        Assert.Equal(DigitCodeBox.Digits, names.Length);
        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Assert.Equal(names.Length, names.Distinct().Count());
        });
    }

    [Fact]
    public void CellsAreReachableInOrderByKeyboard()
    {
        Sta(() =>
        {
        var cells = Cells(new DigitCodeBox());
        Assert.Equal([0, 1, 2, 3, 4, 5], cells.Select(c => c.TabIndex));
        Assert.All(cells, cell => Assert.Equal(1, cell.MaxLength));
        });
    }

    /// <summary>«Mostrar animações» desligado: o abanão não corre, mas o resultado final (código limpo, sem transformações) é o mesmo.</summary>
    [Fact]
    public void WithAnimationsOffTheRejectionClearsTheCodeWithoutShaking()
    {
        WpfTestHost.Run(() =>
        {
            PocketVault.App.Presentation.MotionPolicy.OverrideForTests(false);
            try
            {
                var box = new DigitCodeBox { Code = "123456" };
                var window = new System.Windows.Window { Content = box, Left = -20000, Top = -20000, Width = 400, Height = 200, ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = System.Windows.WindowStartupLocation.Manual };
                window.Show();
                try
                {
                    box.PlayRejection();
                    Assert.Equal("", box.Code);
                    Assert.All(Cells(box), cell =>
                    {
                        Assert.False(cell.HasAnimatedProperties);
                        Assert.False(cell.RenderTransform.HasAnimatedProperties);
                        Assert.Null(cell.Effect);
                        Assert.Null(cell.CacheMode);
                    });
                }
                finally { window.Close(); }
            }
            finally { PocketVault.App.Presentation.MotionPolicy.OverrideForTests(null); }
        });
    }

    private static TextBox[] Cells(DigitCodeBox box) =>
        [.. LogicalChildren(box).OfType<TextBox>()];

    private static IEnumerable<System.Windows.DependencyObject> LogicalChildren(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalChildren(child)) yield return descendant;
        }
    }
}
