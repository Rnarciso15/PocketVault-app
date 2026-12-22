// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.Core.Cryptography;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Windows.Input;
using PocketVault.Core.Security;
using PocketVault.App.Localization;

namespace PocketVault.App.Presentation;

/// <summary>O Gerador: uma password à vista, o comprimento e os tipos de carácter.</summary>
/// <remarks>
/// A password vive num sítio só: a cadeia mostrada é a que se copia e a que «Usar numa entrada» entrega, sem segunda cópia.
/// O <c>char[]</c> do gerador é apagado assim que a cadeia existe, e trocar de página ou bloquear larga-a. Mudar uma opção
/// gera outra em silêncio; sem grupos escolhidos não há password e os botões que a usariam ficam desligados.
/// </remarks>
public sealed class GeneratorViewModel : ObservableViewModel
{
    /// <summary>Quanto tempo o botão fica a dizer «Copiado».</summary>
    private static readonly TimeSpan CopiedFeedback = TimeSpan.FromSeconds(2);

    private readonly IClipboardService _clipboard;
    private readonly Func<bool> _unlocked;
    private readonly Func<string, Task<bool>> _use;
    private readonly Action<string> _status;
    private int _length = 20;
    private bool _upper = true, _lower = true, _digits = true, _symbols = true, _exclude = true;
    private bool _showMoreOptions, _isCopied;
    private long _copiedGeneration;
    private string _password = "";

    /// <summary>Read per copy, so a change in Segurança applies to the very next one.</summary>
    private readonly Func<TimeSpan> _clipboardLifetime;

    public GeneratorViewModel(IClipboardService clipboard, Func<bool> unlocked, Func<string, Task<bool>> use, Action<string> status, Func<TimeSpan>? clipboardLifetime = null)
    {
        _clipboard = clipboard; _unlocked = unlocked; _use = use; _status = status;
        _clipboardLifetime = clipboardLifetime ?? (() => new PocketVault.Core.Security.AutoLockSettings().ClipboardLifetime);
        GenerateCommand = new RelayCommand(_ => GenerateAndAnnounce(), _ => CanGenerate);
        CopyCommand = new AsyncRelayCommand(async _ =>
        {
            if (!_unlocked() || !HasPassword) return;
            var lifetime = _clipboardLifetime();
            try
            {
                await _clipboard.CopyAsync(Password.AsMemory(), lifetime);
                _status(Loc.Get("Generator_PalavraPasseCopiadaPor0", lifetime.TotalSeconds));
                var generation = ++_copiedGeneration;
                IsCopied = true;
                _ = ResetCopiedLaterAsync(generation);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ExternalException) { _status(Loc.Get("Favorites_NaoFoiPossivelCopiarA")); }
        });
        UseCommand = new AsyncRelayCommand(async _ =>
        {
            if (!_unlocked() || !HasPassword) return;
            var value = Password;
            if (await _use(value)) Clear();
        }, _ => HasPassword);
    }

    public const int MinimumLength = 4;
    public const int MaximumLength = 256;

    /// <summary>
    /// O que o deslizador cobre: 8 a 64, como no desenho. Um comprimento exato fora disso estica-o
    /// em vez de o cortar — senão o deslizador reescrevia o número que a pessoa acabou de escrever.
    /// </summary>
    public const int SliderMinimum = 8;
    public int SliderMinimumValue => Math.Min(SliderMinimum, Math.Max(MinimumLength, Length));
    public int SliderMaximum => Math.Max(64, Math.Min(MaximumLength, Length));

    public int Length
    {
        get => _length;
        set
        {
            if (!Set(ref _length, value)) return;
            foreach (var name in new[] { nameof(IsLengthValid), nameof(LengthWarning), nameof(SliderMinimumValue), nameof(SliderMaximum), nameof(CanGenerate) }) Changed(name);
            GenerateCommand.NotifyCanExecuteChanged();
            Regenerate();
        }
    }

    /// <summary>Mirrors the generator bounds so an out-of-range value blocks the action instead of failing after the click.</summary>
    public bool IsLengthValid => _length is >= MinimumLength and <= MaximumLength;
    public string LengthWarning => IsLengthValid ? "" : Loc.Get("Generator_EscolheUmComprimentoEntre0", MinimumLength, MaximumLength);

    public bool Uppercase { get => _upper; set { if (Set(ref _upper, value)) GroupsChanged(); } }
    public bool Lowercase { get => _lower; set { if (Set(ref _lower, value)) GroupsChanged(); } }
    public bool Digits { get => _digits; set { if (Set(ref _digits, value)) GroupsChanged(); } }
    public bool Symbols { get => _symbols; set { if (Set(ref _symbols, value)) GroupsChanged(); } }
    public bool ExcludeAmbiguous { get => _exclude; set { if (Set(ref _exclude, value)) Regenerate(); } }

    /// <summary>«Mais opções» aberto. Estado da página, não do cofre.</summary>
    public bool ShowMoreOptions { get => _showMoreOptions; set => Set(ref _showMoreOptions, value); }

    public bool HasGroups => Uppercase || Lowercase || Digits || Symbols;
    public bool CanGenerate => IsLengthValid && HasGroups;

    public string Password { get => _password; private set { if (Set(ref _password, value)) NotifyPassword(); } }
    public bool HasPassword => Password.Length > 0;
    public string CharacterCount => HasPassword ? Loc.Plural(Password.Length, "Generator_CharOne", "Generator_CharMany") : "";

    public bool IsCopied { get => _isCopied; private set => Set(ref _isCopied, value); }

    public RelayCommand GenerateCommand { get; }
    public ICommand CopyCommand { get; }
    public AsyncRelayCommand UseCommand { get; }

    /// <summary>
    /// A página abre com uma password à vista, como no desenho. Uma que já esteja gerada fica:
    /// voltar à página não deita fora aquela que a pessoa ainda não copiou.
    /// </summary>
    public void EnsurePassword()
    {
        if (!HasPassword) Generate();
    }

    public void Generate()
    {
        if (!_unlocked()) return;
        if (!HasGroups) { Password = ""; return; }
        try
        {
            var chars = PasswordGenerator.Generate(new PasswordGeneratorOptions(Length, Uppercase, Lowercase, Digits, Symbols, ExcludeAmbiguous));
            try { Password = new string(chars); }
            finally { CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(chars.AsSpan())); }
        }
        catch (ArgumentException) { _status(Loc.Get("Generator_Escolhe4256CaracteresE")); }
    }

    public void Clear() => Password = "";

    private void GenerateAndAnnounce()
    {
        Generate();
        if (HasPassword) _status(Loc.Get("Generator_PalavraPasseGeradaLocalmenteNao"));
    }

    private void Regenerate()
    {
        if (!_unlocked()) return;
        if (!HasGroups) { Password = ""; return; }
        if (IsLengthValid) Generate();
    }

    private void GroupsChanged()
    {
        Changed(nameof(HasGroups));
        Changed(nameof(CanGenerate));
        GenerateCommand.NotifyCanExecuteChanged();
        Regenerate();
    }

    private void NotifyPassword()
    {
        ++_copiedGeneration;
        IsCopied = false;
        Changed(nameof(HasPassword));
        Changed(nameof(CharacterCount));
        UseCommand.NotifyCanExecuteChanged();
    }

    private async Task ResetCopiedLaterAsync(long generation)
    {
        await Task.Delay(CopiedFeedback);
        if (generation == _copiedGeneration) IsCopied = false;
    }
}
