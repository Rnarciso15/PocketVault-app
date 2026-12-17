// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using DataObject = System.Windows.DataObject;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace PocketVault.App.Views;

/// <summary>Six cells for a six-digit code, exposed to the view model as one <see cref="Code"/> string.</summary>
/// <remarks>Presentation only: verification and the TOTP window stay where they were. Typing advances, Backspace steps back, arrows move and pasting fills every cell.</remarks>
public partial class DigitCodeBox : UserControl
{
    public const int Digits = 6;

    /// <summary>Guards the two-way sync so updating cells from <see cref="Code"/> does not re-enter.</summary>
    private bool _syncing;

    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(
        nameof(Code), typeof(string), typeof(DigitCodeBox),
        new FrameworkPropertyMetadata(string.Empty, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnCodeChanged));

    /// <summary>Contorno de erro nas seis células: o código foi recusado.</summary>
    public static readonly DependencyProperty IsErrorProperty = DependencyProperty.Register(
        nameof(IsError), typeof(bool), typeof(DigitCodeBox), new PropertyMetadata(false));

    /// <summary>Contorno de sucesso nas seis células: o código passou e o cofre está a abrir.</summary>
    public static readonly DependencyProperty IsAcceptedProperty = DependencyProperty.Register(
        nameof(IsAccepted), typeof(bool), typeof(DigitCodeBox), new PropertyMetadata(false));

    public bool IsError { get => (bool)GetValue(IsErrorProperty); set => SetValue(IsErrorProperty, value); }
    public bool IsAccepted { get => (bool)GetValue(IsAcceptedProperty); set => SetValue(IsAcceptedProperty, value); }

    /// <summary>
    /// A pessoa acabou de completar os seis dígitos (escritos ou colados). Um código posto pelo view model, ou repetido
    /// seguidamente, não o levanta.
    /// </summary>
    public event EventHandler? CodeCompleted;

    private string? _announced;

    public DigitCodeBox()
    {
        InitializeComponent();
        foreach (var cell in Boxes())
        {
            cell.PreviewTextInput += OnPreviewTextInput;
            cell.PreviewKeyDown += OnPreviewKeyDown;
            cell.TextChanged += OnTextChanged;
            cell.GotKeyboardFocus += (sender, _) => ((TextBox)sender).SelectAll();
            // A click lands the caret mid-cell otherwise, so the next keystroke appends rather
            // than replaces and the cell silently refuses it for exceeding MaxLength.
            cell.PreviewMouseLeftButtonDown += OnPreviewMouseDown;
            DataObject.AddPastingHandler(cell, OnPaste);
        }

        // The prompt appears in place rather than in a new window, so nothing else would move
        // the caret into it. Dispatched because the cells are not yet focusable at the moment
        // visibility flips.
        IsVisibleChanged += (_, _) => { if (IsVisible) Dispatcher.BeginInvoke(new Action(FocusFirstEmpty)); };
    }

    public string Code
    {
        get => (string)GetValue(CodeProperty);
        set => SetValue(CodeProperty, value);
    }

    /// <summary>Puts the caret in the first empty cell. Called when the code prompt appears.</summary>
    public void FocusFirstEmpty()
    {
        foreach (var cell in Boxes())
            if (cell.Text.Length == 0) { cell.Focus(); return; }
        Boxes()[^1].Focus();
    }

    private TextBox[] Boxes() => [.. Cells.Children.OfType<TextBox>()];

    /// <summary>
    /// A rejected code: the row shakes once, damped, and the cells clear. Firm rather than frantic — the person did nothing
    /// wrong, the code simply expired. The motion is <see cref="Presentation.Transitions.BuildShake"/>; with "show animations"
    /// off the cells clear at once, without shaking.
    /// </summary>
    public void PlayRejection()
    {
        var cells = Boxes();
        var shifts = new System.Windows.Media.TranslateTransform[cells.Length];
        for (var i = 0; i < cells.Length; i++)
        {
            shifts[i] = new System.Windows.Media.TranslateTransform();
            cells[i].RenderTransform = shifts[i];
        }

        var board = Presentation.Transitions.BuildShake(shifts);
        Presentation.MotionPolicy.Run(board, this, () =>
        {
            board.Stop(this);
            board.Remove(this);
            foreach (var cell in Boxes()) cell.RenderTransform = System.Windows.Media.Transform.Identity;
            Code = "";
            FocusFirstEmpty();
        });
    }

    /// <summary>A verified code: the cells already turn green. Kept as the one place that reacts to acceptance; <paramref name="then"/> runs immediately.</summary>
    public void PlayAcceptance(Action then) => then();

    private static void OnCodeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (DigitCodeBox)d;
        if (control._syncing) return;
        var value = (string?)e.NewValue ?? "";
        // A rejected code is cleared by the view model. Sending the caret back to the first
        // cell is the difference between retyping and hunting for where to retype -- and the
        // next code is already ticking.
        control.Distribute(value, focusAfter: value.Length == 0 && control.IsKeyboardFocusWithin);
        // Um código posto por código conta como já anunciado: um TextChanged das células que chegue
        // depois vê o mesmo código e não o submete. Um código incompleto esquece o anterior.
        control._announced = control.Code.Length == Digits ? control.Code : null;
    }

    /// <summary>Only digits reach a cell; everything else is dropped before it is inserted.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (e.Text.Length != 1 || !char.IsAsciiDigit(e.Text[0])) { e.Handled = true; return; }

        // Typing into a full cell should move on and type there, rather than being swallowed
        // by MaxLength. That is what makes six cells feel like one field.
        var cell = (TextBox)sender;
        if (cell.Text.Length == 1 && cell.SelectionLength == 0)
        {
            var next = Neighbour(cell, +1);
            if (next is not null)
            {
                next.Text = e.Text;
                next.CaretIndex = 1;
                next.Focus();
                e.Handled = true;
            }
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var cell = (TextBox)sender;
        switch (e.Key)
        {
            case Key.Back when cell.Text.Length == 0:
                var previous = Neighbour(cell, -1);
                if (previous is not null) { previous.Text = ""; previous.Focus(); }
                e.Handled = true;
                break;
            case Key.Left:
                Neighbour(cell, -1)?.Focus();
                e.Handled = true;
                break;
            case Key.Right:
                Neighbour(cell, +1)?.Focus();
                e.Handled = true;
                break;
            case Key.Home:
                Boxes()[0].Focus();
                e.Handled = true;
                break;
            case Key.End:
                Boxes()[^1].Focus();
                e.Handled = true;
                break;
            case Key.Delete when cell.Text.Length > 0:
                cell.Text = "";
                e.Handled = true;
                break;
        }
        // Tab, Shift+Tab and Enter are deliberately left alone: Tab is how someone reaches the
        // buttons, and Enter is how the surrounding view submits.
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var cell = (TextBox)sender;
        if (cell.Text.Length == 1 && !_syncing) Neighbour(cell, +1)?.Focus();
        Publish();
        if (!_syncing) AnnounceIfComplete();
    }

    private void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        var cell = (TextBox)sender;
        if (cell.IsKeyboardFocusWithin) return;
        cell.Focus();
        e.Handled = true;
    }

    /// <summary>
    /// A pasted code fills the cells from the first one. Non-digits are stripped first, so a
    /// code copied with a space in the middle — which is how several authenticators show it —
    /// still lands correctly.
    /// </summary>
    private void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        e.CancelCommand();
        if (!e.DataObject.GetDataPresent(System.Windows.DataFormats.UnicodeText)) return;
        var pasted = e.DataObject.GetData(System.Windows.DataFormats.UnicodeText) as string;
        if (string.IsNullOrEmpty(pasted)) return;
        Distribute(new string([.. pasted.Where(char.IsAsciiDigit)]), focusAfter: true);
        AnnounceIfComplete();
    }

    private void AnnounceIfComplete()
    {
        var code = Code;
        if (code.Length < Digits) { _announced = null; return; }
        if (code == _announced) return;
        _announced = code;
        CodeCompleted?.Invoke(this, EventArgs.Empty);
    }

    private void Distribute(string value, bool focusAfter)
    {
        _syncing = true;
        try
        {
            var digits = new string([.. value.Where(char.IsAsciiDigit)]);
            var cells = Boxes();
            for (var i = 0; i < cells.Length; i++) cells[i].Text = i < digits.Length ? digits[i].ToString() : "";
        }
        finally { _syncing = false; }

        Publish();
        if (focusAfter) FocusFirstEmpty();
    }

    private void Publish()
    {
        var code = string.Concat(Boxes().Select(cell => cell.Text));
        if (Code == code) return;
        // Repõe o valor anterior em vez de o desligar: chamado a meio de Distribute, desligá-lo
        // fazia as células seguintes parecerem escrita da pessoa — com saltos de foco e, desde a
        // submissão ao sexto dígito, um código posto pelo view model anunciado como escrito.
        var wasSyncing = _syncing;
        _syncing = true;
        try { Code = code; }
        finally { _syncing = wasSyncing; }
    }

    private TextBox? Neighbour(TextBox cell, int offset)
    {
        var cells = Boxes();
        var index = Array.IndexOf(cells, cell) + offset;
        return index >= 0 && index < cells.Length ? cells[index] : null;
    }
}
