// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;

namespace PocketVault.App.Presentation;

/// <summary>
/// As janelas de diálogo (confirmar, exportar, kit de recuperação, palavra-passe principal...) abrem como uma folha que sobe de
/// baixo: o conteúdo desliza de <see cref="MotionPolicy.SheetDistance"/> para a posição final com fade. Regista-se uma única vez,
/// para todas as janelas com dono que vivem em <c>PocketVault.App.Views</c>, em vez de tocar em cada diálogo.
/// </summary>
/// <remarks>
/// Só a abertura: o fecho de uma janela modal não pode esperar por um storyboard (<c>DialogResult</c> fecha logo e o chamador segue).
/// A janela do sistema aparece de imediato; a animação mexe só no conteúdo, por isso o foco, o título e a árvore de automação
/// (leitores de ecrã) não esperam por nada. O tutorial e a janela principal ficam de fora.
/// </remarks>
public static class DialogSheetMotion
{
    private static bool _registered;

    private static readonly DependencyProperty AnimatedProperty = DependencyProperty.RegisterAttached(
        "Animated", typeof(bool), typeof(DialogSheetMotion), new PropertyMetadata(false));

    /// <summary>Regista o comportamento (idempotente).</summary>
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
    }

    /// <summary>Decide se uma janela é um diálogo que sobe como folha. Público para os testes.</summary>
    public static bool IsDialog(Window window) =>
        window.Owner is not null
        && window is not MainWindow
        && window is not Views.OnboardingWindow
        && window.GetType().Namespace == typeof(Views.ConfirmDialog).Namespace;

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window || !ReferenceEquals(e.OriginalSource, window)) return;
        if ((bool)window.GetValue(AnimatedProperty) || !IsDialog(window)) return;
        window.SetValue(AnimatedProperty, true);
        if (window.Content is FrameworkElement content) Choreography.SheetIn(content, content);
    }
}
