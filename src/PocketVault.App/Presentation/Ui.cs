// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace PocketVault.App.Presentation;

/// <summary>Os três tamanhos de controlo do design system: 32, 36 e 44 px.</summary>
public enum ControlSize { Md, Sm, Lg }

/// <summary>O tom de um aviso: a cor diz o que significa, nunca decora.</summary>
public enum NoticeKind { Info, Warning, Error, Success }

/// <summary>Propriedades anexadas que os estilos de <c>Components.xaml</c> leem: dizem a um template qual variante desenhar.</summary>
public static class Ui
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(ControlSize), typeof(Ui), new FrameworkPropertyMetadata(ControlSize.Md, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static ControlSize GetSize(DependencyObject element) => (ControlSize)element.GetValue(SizeProperty);
    public static void SetSize(DependencyObject element, ControlSize value) => element.SetValue(SizeProperty, value);

    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(Geometry), typeof(Ui), new FrameworkPropertyMetadata(null));
    public static Geometry? GetIcon(DependencyObject element) => (Geometry?)element.GetValue(IconProperty);
    public static void SetIcon(DependencyObject element, Geometry? value) => element.SetValue(IconProperty, value);

    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Ui), new FrameworkPropertyMetadata(""));
    public static string GetPlaceholder(DependencyObject element) => (string)element.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject element, string value) => element.SetValue(PlaceholderProperty, value);

    /// <summary>O contorno de erro do campo. A mensagem vive fora do campo, onde se lê.</summary>
    public static readonly DependencyProperty IsInvalidProperty = DependencyProperty.RegisterAttached(
        "IsInvalid", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));
    public static bool GetIsInvalid(DependencyObject element) => (bool)element.GetValue(IsInvalidProperty);
    public static void SetIsInvalid(DependencyObject element, bool value) => element.SetValue(IsInvalidProperty, value);

    public static readonly DependencyProperty IsSelectedProperty = DependencyProperty.RegisterAttached(
        "IsSelected", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));
    public static bool GetIsSelected(DependencyObject element) => (bool)element.GetValue(IsSelectedProperty);
    public static void SetIsSelected(DependencyObject element, bool value) => element.SetValue(IsSelectedProperty, value);

    public static readonly DependencyProperty IsSuccessProperty = DependencyProperty.RegisterAttached(
        "IsSuccess", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));
    public static bool GetIsSuccess(DependencyObject element) => (bool)element.GetValue(IsSuccessProperty);
    public static void SetIsSuccess(DependencyObject element, bool value) => element.SetValue(IsSuccessProperty, value);

    /// <summary>O botão está desativado porque a sua operação decorre; mantém a cor da ação para se ver que o clique foi aceite.</summary>
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.RegisterAttached(
        "IsBusy", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));
    public static bool GetIsBusy(DependencyObject element) => (bool)element.GetValue(IsBusyProperty);
    public static void SetIsBusy(DependencyObject element, bool value) => element.SetValue(IsBusyProperty, value);

    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(NoticeKind), typeof(Ui), new FrameworkPropertyMetadata(NoticeKind.Info));
    public static NoticeKind GetKind(DependencyObject element) => (NoticeKind)element.GetValue(KindProperty);
    public static void SetKind(DependencyObject element, NoticeKind value) => element.SetValue(KindProperty, value);

    /// <summary>
    /// Se o <see cref="PasswordBox"/> tem algo escrito (para o placeholder sair), mantido por <see cref="TracksPasswordProperty"/>.
    /// Lê o comprimento de <see cref="PasswordBox.SecurePassword"/>; ler <see cref="PasswordBox.Password"/> deixaria uma
    /// string com a password principal na memória gerida a cada tecla.
    /// </summary>
    public static readonly DependencyProperty HasTextProperty = DependencyProperty.RegisterAttached(
        "HasText", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false));
    public static bool GetHasText(DependencyObject element) => (bool)element.GetValue(HasTextProperty);
    public static void SetHasText(DependencyObject element, bool value) => element.SetValue(HasTextProperty, value);

    public static readonly DependencyProperty TracksPasswordProperty = DependencyProperty.RegisterAttached(
        "TracksPassword", typeof(bool), typeof(Ui), new FrameworkPropertyMetadata(false, OnTracksPasswordChanged));
    public static bool GetTracksPassword(DependencyObject element) => (bool)element.GetValue(TracksPasswordProperty);
    public static void SetTracksPassword(DependencyObject element, bool value) => element.SetValue(TracksPasswordProperty, value);

    private static void OnTracksPasswordChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not PasswordBox box) return;
        box.PasswordChanged -= RefreshHasText;
        if (e.NewValue is true) { box.PasswordChanged += RefreshHasText; Refresh(box); }
    }

    private static void RefreshHasText(object sender, RoutedEventArgs e) => Refresh((PasswordBox)sender);

    private static void Refresh(PasswordBox box)
    {
        using var copy = box.SecurePassword;
        SetHasText(box, copy.Length > 0);
    }
}

/// <summary>
/// As classes de tamanho da janela, herdadas por toda a árvore para que um estilo possa reagir
/// sem saber de quem é filho. Os limites são os do protótipo aprovado.
/// </summary>
public static class WindowLayout
{
    /// <summary>Largura abaixo da qual a janela é compacta (margens 28 px, lista 256 px).</summary>
    public const double CompactWidth = 1000;
    /// <summary>Altura abaixo da qual os espaçamentos verticais apertam e as linhas passam a 32 px.</summary>
    public const double ShortHeight = 640;
    /// <summary>Altura crítica: os títulos dos grupos saem e o logótipo da autenticação também.</summary>
    public const double TinyHeight = 540;

    private const FrameworkPropertyMetadataOptions Inherited = FrameworkPropertyMetadataOptions.Inherits;

    public static readonly DependencyProperty IsCompactProperty = DependencyProperty.RegisterAttached(
        "IsCompact", typeof(bool), typeof(WindowLayout), new FrameworkPropertyMetadata(false, Inherited));
    public static bool GetIsCompact(DependencyObject element) => (bool)element.GetValue(IsCompactProperty);
    public static void SetIsCompact(DependencyObject element, bool value) => element.SetValue(IsCompactProperty, value);

    public static readonly DependencyProperty IsShortProperty = DependencyProperty.RegisterAttached(
        "IsShort", typeof(bool), typeof(WindowLayout), new FrameworkPropertyMetadata(false, Inherited));
    public static bool GetIsShort(DependencyObject element) => (bool)element.GetValue(IsShortProperty);
    public static void SetIsShort(DependencyObject element, bool value) => element.SetValue(IsShortProperty, value);

    public static readonly DependencyProperty IsTinyProperty = DependencyProperty.RegisterAttached(
        "IsTiny", typeof(bool), typeof(WindowLayout), new FrameworkPropertyMetadata(false, Inherited));
    public static bool GetIsTiny(DependencyObject element) => (bool)element.GetValue(IsTinyProperty);
    public static void SetIsTiny(DependencyObject element, bool value) => element.SetValue(IsTinyProperty, value);

    /// <summary>Atualiza as três classes; só escreve quando mudam, para não invalidar a árvore a cada pixel.</summary>
    public static void Apply(DependencyObject root, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        Update(root, IsCompactProperty, width < CompactWidth);
        Update(root, IsShortProperty, height < ShortHeight);
        Update(root, IsTinyProperty, height < TinyHeight);
    }

    private static void Update(DependencyObject root, DependencyProperty property, bool value)
    {
        if ((bool)root.GetValue(property) != value) root.SetValue(property, value);
    }
}
