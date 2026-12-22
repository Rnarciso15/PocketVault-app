// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PocketVault.App.Presentation;

/// <summary>
/// O pacote de movimento: deslize lateral entre páginas, folha (sheet) que sobe de baixo nas modais, entrada em cascata dos itens
/// de uma lista e pulso de confirmação. Durações, distâncias e curvas vivem em <see cref="MotionPolicy"/>; aqui só se montam
/// storyboards. Todas as animações usam <see cref="FillBehavior.Stop"/> e o storyboard é retirado no fim (o valor final é o
/// valor de base: nada fica a animar), passam por <see cref="MotionPolicy.Run"/> (sem «mostrar animações» do Windows o estado
/// final aplica-se de imediato) e nenhuma é esperada por quem a pede nem toca em foco, hit-testing ou árvore de automação.
/// </summary>
public static class Choreography
{
    // ----- Página: deslize lateral -----

    /// <summary>A página nova entra pelo lado do sentido da navegação (+1 direita, -1 esquerda) com um fade leve.</summary>
    public static void SlideIn(FrameworkElement page, int direction)
    {
        ArgumentNullException.ThrowIfNull(page);
        Begin(page, BuildSlideIn(page, direction));
    }

    public static Storyboard BuildSlideIn(FrameworkElement page, int direction)
    {
        ArgumentNullException.ThrowIfNull(page);
        var duration = Ms(MotionPolicy.PageSlideMs);
        var board = new Storyboard();
        Add(board, page, UIElement.OpacityProperty, 0, 1, duration, MotionPolicy.EaseOut);
        var offset = Math.Sign(direction) * MotionPolicy.PageSlideDistance;
        if (offset != 0)
            Add(board, Transitions.TransformsOf(page).Translate, TranslateTransform.XProperty, offset, 0, duration, MotionPolicy.EaseOut);
        return board;
    }

    /// <summary>O passo novo de um assistente entra pelo lado do sentido (avançar: direita; recuar: esquerda), na mesma coreografia das páginas (220 ms). Sem mudança de passo, ou sem movimento, não faz nada.</summary>
    public static void StepIn(FrameworkElement step, int fromStep, int toStep)
    {
        ArgumentNullException.ThrowIfNull(step);
        var direction = MotionPolicy.StepDirection(fromStep, toStep);
        if (direction != 0) SlideIn(step, direction);
    }

    // ----- Modal: sheet que sobe de baixo -----

    /// <summary>O scrim aparece e a folha sobe da sua posição final mais <see cref="MotionPolicy.SheetDistance"/>. <paramref name="sheet"/> pode ser nulo (só o scrim).</summary>
    public static void SheetIn(FrameworkElement scrim, FrameworkElement? sheet) =>
        Begin(scrim, BuildSheetIn(scrim, sheet));

    public static Storyboard BuildSheetIn(FrameworkElement scrim, FrameworkElement? sheet)
    {
        ArgumentNullException.ThrowIfNull(scrim);
        var duration = Ms(MotionPolicy.SheetOpenMs);
        var board = new Storyboard();
        Add(board, scrim, UIElement.OpacityProperty, 0, 1, duration, MotionPolicy.EaseOut);
        if (sheet is not null)
            Add(board, Transitions.TransformsOf(sheet).Translate, TranslateTransform.YProperty, MotionPolicy.SheetDistance, 0, duration, MotionPolicy.EaseOut);
        return board;
    }

    /// <summary>
    /// A folha desce e o scrim desaparece em <see cref="MotionPolicy.SheetCloseMs"/>. <paramref name="then"/> corre no fim, antes de o
    /// storyboard largar os elementos: é aí que se escondem. Durante a saída a camada deixa de receber cliques.
    /// </summary>
    public static void SheetOut(FrameworkElement scrim, FrameworkElement? sheet, Action then)
    {
        ArgumentNullException.ThrowIfNull(scrim);
        ArgumentNullException.ThrowIfNull(then);
        var board = BuildSheetOut(scrim, sheet);
        var wasHitTestable = scrim.IsHitTestVisible;
        scrim.IsHitTestVisible = false;
        MotionPolicy.Run(board, scrim, () =>
        {
            try { then(); }
            finally
            {
                scrim.IsHitTestVisible = wasHitTestable;
                board.Stop(scrim);
                board.Remove(scrim);
            }
        });
    }

    public static Storyboard BuildSheetOut(FrameworkElement scrim, FrameworkElement? sheet)
    {
        ArgumentNullException.ThrowIfNull(scrim);
        var duration = Ms(MotionPolicy.SheetCloseMs);
        var board = new Storyboard();
        Add(board, scrim, UIElement.OpacityProperty, 1, 0, duration, MotionPolicy.EaseIn);
        if (sheet is not null)
            Add(board, Transitions.TransformsOf(sheet).Translate, TranslateTransform.YProperty, 0, MotionPolicy.SheetDistance, duration, MotionPolicy.EaseIn);
        return board;
    }

    // ----- Lista: entrada em cascata -----

    /// <summary>
    /// O item <paramref name="index"/> da lista aparece com um atraso de <see cref="MotionPolicy.CascadeStaggerMs"/> por posição; do
    /// décimo em diante (ou com movimento reduzido) não anima e fica logo visível.
    /// </summary>
    public static void CascadeIn(FrameworkElement item, int index)
    {
        ArgumentNullException.ThrowIfNull(item);
        var board = BuildCascadeIn(item, index);
        if (board is not null) Begin(item, board);
    }

    /// <summary>
    /// O atraso vai dentro da própria animação (um primeiro key frame que segura o valor inicial), e não em <c>BeginTime</c>: assim o
    /// item já começa invisível no primeiro desenho e, se o storyboard for retirado antes do fim, o valor de base (visível) volta.
    /// Nulo quando o item não deve animar.
    /// </summary>
    public static Storyboard? BuildCascadeIn(FrameworkElement item, int index)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (MotionPolicy.CascadeDelay(index) is not { } delay) return null;

        var total = delay + TimeSpan.FromMilliseconds(MotionPolicy.CascadeItemMs);
        var board = new Storyboard();
        board.Children.Add(Delayed(item, UIElement.OpacityProperty, 0, 1, delay, total));
        board.Children.Add(Delayed(Transitions.TransformsOf(item).Translate, TranslateTransform.YProperty, MotionPolicy.CascadeShift, 0, delay, total));
        return board;
    }

    private static DoubleAnimationUsingKeyFrames Delayed(DependencyObject target, DependencyProperty property, double from, double to, TimeSpan delay, TimeSpan total)
    {
        var animation = new DoubleAnimationUsingKeyFrames { Duration = new Duration(total), FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (delay > TimeSpan.Zero) animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(delay)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(total), MotionPolicy.EaseOut));
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        return animation;
    }

    // ----- Confirmação: pulso subtil -----

    /// <summary>Um pequeno pulso (escala 0,96 → 1,02 → 1 com fade) num elemento que acabou de aparecer, como o aviso de «copiado» ou «guardado».</summary>
    public static void Pulse(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        Begin(element, BuildPulse(element));
    }

    public static Storyboard BuildPulse(FrameworkElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        var total = TimeSpan.FromMilliseconds(MotionPolicy.PulseMs);
        var board = new Storyboard();
        Add(board, element, UIElement.OpacityProperty, 0, 1, Ms(MotionPolicy.PulseMs), MotionPolicy.EaseOut);

        var scale = Transitions.TransformsOf(element).Scale;
        foreach (var property in new[] { ScaleTransform.ScaleXProperty, ScaleTransform.ScaleYProperty })
        {
            var animation = new DoubleAnimationUsingKeyFrames { Duration = new Duration(total), FillBehavior = FillBehavior.Stop };
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(MotionPolicy.PulseFromScale, KeyTime.FromPercent(0)));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(MotionPolicy.PulsePeakScale, KeyTime.FromPercent(0.6), MotionPolicy.EaseOut));
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromPercent(1), MotionPolicy.EaseOut));
            Storyboard.SetTarget(animation, scale);
            Storyboard.SetTargetProperty(animation, new PropertyPath(property));
            board.Children.Add(animation);
        }
        return board;
    }

    // ----- Aviso breve: entra do canto inferior direito -----

    /// <summary>O aviso sobe <see cref="MotionPolicy.ToastRise"/> px com fade (entra do canto inferior direito). Sem movimento aparece já.</summary>
    public static void ToastIn(FrameworkElement toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        Begin(toast, BuildToastIn(toast));
    }

    public static Storyboard BuildToastIn(FrameworkElement toast)
    {
        ArgumentNullException.ThrowIfNull(toast);
        var duration = Ms(MotionPolicy.ToastMs);
        var board = new Storyboard();
        Add(board, toast, UIElement.OpacityProperty, 0, 1, duration, MotionPolicy.EaseOut);
        Add(board, Transitions.TransformsOf(toast).Translate, TranslateTransform.YProperty, MotionPolicy.ToastRise, 0, duration, MotionPolicy.EaseOut);
        return board;
    }

    // ----- Seletor de idioma: o cartão escolhido sobe e ganha contorno -----

    /// <summary>
    /// O cartão escolhido sobe <see cref="MotionPolicy.PickRise"/> px com mola leve; <paramref name="then"/> corre no fim (é aí que se
    /// avança). Sem movimento corre de imediato, sem subida.
    /// </summary>
    public static void PickCard(FrameworkElement card, Action then)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(then);
        if (!MotionPolicy.IsEnabled) { then(); return; }

        // O avanço é marcado por um temporizador e não pelo Completed do storyboard: a animação é só decoração e um passo da
        // aplicação nunca fica à espera dela.
        var board = BuildPickCard(card);
        board.Begin(card, isControllable: true);
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Normal, card.Dispatcher)
        { Interval = TimeSpan.FromMilliseconds(MotionPolicy.PickMs) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            // Fica na posição final enquanto se avança; quem chama repõe-na com ResetPick.
            Transitions.TransformsOf(card).Translate.Y = -MotionPolicy.PickRise;
            board.Stop(card);
            board.Remove(card);
            then();
        };
        timer.Start();
    }

    /// <summary>Volta o cartão à posição de repouso (depois de o passo avançar, para que um regresso ao ecrã o encontre assente).</summary>
    public static void ResetPick(FrameworkElement card)
    {
        ArgumentNullException.ThrowIfNull(card);
        Transitions.TransformsOf(card).Translate.Y = 0;
    }

    public static Storyboard BuildPickCard(FrameworkElement card)
    {
        ArgumentNullException.ThrowIfNull(card);
        var board = new Storyboard();
        Add(board, Transitions.TransformsOf(card).Translate, TranslateTransform.YProperty, 0, -MotionPolicy.PickRise, Ms(MotionPolicy.PickMs), MotionPolicy.Spring);
        return board;
    }

    // ----- Sucesso: visto que se desenha -----

    /// <summary>O visto desenha-se em ~300 ms, junto ao texto de estado. Sem movimento fica logo desenhado.</summary>
    public static void DrawCheck(PvIcon icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        Begin(icon, BuildDrawCheck(icon));
    }

    public static Storyboard BuildDrawCheck(PvIcon icon)
    {
        ArgumentNullException.ThrowIfNull(icon);
        var board = new Storyboard();
        Add(board, icon, PvIcon.DrawProperty, 0, 1, Ms(MotionPolicy.CheckDrawMs), MotionPolicy.EaseOut);
        return board;
    }

    // ----- Erro: o campo abana uma vez, a mensagem aparece com fade -----

    /// <summary>Abana o campo ~6 px uma só vez (a mesma curva do código recusado). Só mexe numa transformação: o foco e a automação não mudam.</summary>
    public static void ShakeOnce(FrameworkElement field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var translate = Transitions.TransformsOf(field).Translate;
        var board = Transitions.BuildShake([translate]);
        Begin(field, board);
    }

    /// <summary>A mensagem de erro aparece com fade (sem deslocação); com movimento reduzido aparece já, com a cor de perigo.</summary>
    public static void FadeIn(FrameworkElement message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var board = new Storyboard();
        Add(board, message, UIElement.OpacityProperty, 0, 1, Ms(MotionPolicy.ErrorFadeMs), MotionPolicy.EaseOut);
        Begin(message, board);
    }

    // ----- Ajudas -----

    private static Duration Ms(int milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds));

    /// <summary>Corre o storyboard e, no fim, larga os elementos: valor de base, relógio retirado.</summary>
    private static void Begin(FrameworkElement owner, Storyboard board) =>
        MotionPolicy.Run(board, owner, () =>
        {
            board.Stop(owner);
            board.Remove(owner);
        });

    private static void Add(Storyboard board, DependencyObject target, DependencyProperty property, double from, double to, Duration duration, IEasingFunction ease)
    {
        var animation = new DoubleAnimation(from, to, duration, FillBehavior.Stop) { EasingFunction = ease };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        board.Children.Add(animation);
    }
}

/// <summary>
/// Feedback de erro por XAML: <c>p:FeedbackMotion.ShakeWhen="{Binding HasError}"</c> abana o campo uma vez quando passa a verdadeiro
/// e <c>p:FeedbackMotion.FadeInOnShow="True"</c> faz a mensagem aparecer com fade. Nenhum dos dois toca em foco nem em automação.
/// </summary>
public static class FeedbackMotion
{
    public static readonly DependencyProperty ShakeWhenProperty = DependencyProperty.RegisterAttached(
        "ShakeWhen", typeof(bool), typeof(FeedbackMotion), new PropertyMetadata(false, OnShakeWhenChanged));

    public static bool GetShakeWhen(DependencyObject element) => (bool)element.GetValue(ShakeWhenProperty);
    public static void SetShakeWhen(DependencyObject element, bool value) => element.SetValue(ShakeWhenProperty, value);

    private static void OnShakeWhenChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        // Só uma mudança para verdadeiro depois de a vista existir: o valor inicial não abana.
        if (e.NewValue is true && sender is FrameworkElement { IsLoaded: true } field) Choreography.ShakeOnce(field);
    }

    public static readonly DependencyProperty FadeInOnShowProperty = DependencyProperty.RegisterAttached(
        "FadeInOnShow", typeof(bool), typeof(FeedbackMotion), new PropertyMetadata(false, OnFadeInOnShowChanged));

    public static bool GetFadeInOnShow(DependencyObject element) => (bool)element.GetValue(FadeInOnShowProperty);
    public static void SetFadeInOnShow(DependencyObject element, bool value) => element.SetValue(FadeInOnShowProperty, value);

    private static void OnFadeInOnShowChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement element) return;
        element.IsVisibleChanged -= OnVisibleChanged;
        if (e.NewValue is true) element.IsVisibleChanged += OnVisibleChanged;
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true && sender is FrameworkElement { IsLoaded: true } element) Choreography.FadeIn(element);
    }
}

/// <summary>
/// Liga a cascata aos itens de uma lista: <c>p:ListCascade.IsEnabled="True"</c> no estilo do contentor (<c>ListBoxItem</c>). O índice
/// vem do gerador de contentores; só os primeiros itens animam (ver <see cref="MotionPolicy.CascadeMaxItems"/>).
/// </summary>
public static class ListCascade
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(ListCascade), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement item) return;
        item.Loaded -= OnLoaded;
        if (e.NewValue is true) item.Loaded += OnLoaded;
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement item) return;
        var owner = ItemsControl.ItemsControlFromItemContainer(item);
        if (owner is null) return;
        var index = owner.ItemContainerGenerator.IndexFromContainer(item);
        if (index >= 0) Choreography.CascadeIn(item, index);
    }
}
