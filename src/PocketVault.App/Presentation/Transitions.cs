// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

using Point = System.Windows.Point;

namespace PocketVault.App.Presentation;

/// <summary>As transições do PocketVault: opacidade, uma deslocação de poucos pixels, uma escala quase impercetível nos diálogos e o abanão do código recusado.</summary>
/// <remarks>
/// Regras (verificadas por testes): nenhuma transição toca em <see cref="UIElement.Effect"/> nem em
/// <see cref="UIElement.CacheMode"/> (blur e <c>BitmapCache</c> ficavam comprometidos, ~55–64 MB); nada fica a animar
/// (<see cref="FillBehavior.Stop"/> e storyboard retirado no fim); tudo passa pelo <see cref="MotionPolicy"/>. Nenhuma
/// transição é esperada por quem a pede: ao bloquear, a chave já foi revogada. As constantes repetem os tokens
/// gerados (<c>PvDs.Motion.*</c>); um teste garante que coincidem.
/// </remarks>
public static class Transitions
{
    /// <summary>Mudar de página.</summary>
    public const int NavigationMs = 200;
    /// <summary>Abrir um diálogo ou camada.</summary>
    public const int DialogMs = 180;
    /// <summary>Um aviso breve a entrar.</summary>
    public const int NoticeMs = 160;
    /// <summary>O cofre a aparecer depois do desbloqueio.</summary>
    public const int LayerMs = 160;
    /// <summary>O ecrã bloqueado a aparecer depois de bloquear: o mais curto de todos.</summary>
    public const int LockMs = 120;
    /// <summary>Uma saída (token <c>PvDs.Motion.Duration.Exit</c>).</summary>
    public const int ExitMs = 120;
    /// <summary>O abanão do código recusado, cascata incluída (token <c>PvDs.Motion.Duration.Attention</c>).</summary>
    public const int AttentionMs = 200;
    /// <summary>Intervalo entre células no abanão: com seis células a cascata ocupa 30 ms.</summary>
    public const int ShakeStaggerMs = 6;
    /// <summary>Deslocação máxima do abanão, em pixels.</summary>
    public const double ShakeAmplitude = 6;
    public const double Shift = 4;
    public const double DialogScale = 0.98;

    // Entrar desacelera ao chegar; sair acelera ao partir.
    private static readonly IEasingFunction EaseOut = Freeze(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction EaseIn = Freeze(new CubicEase { EasingMode = EasingMode.EaseIn });

    // Fração da amplitude e posição relativa de cada passo do abanão (6, -4, 2, 0 px a 20 %, 45 %, 70 %, 100 %).
    private static readonly (double Fraction, double At)[] ShakeFrames = [(1.0, 0.2), (-2.0 / 3, 0.45), (1.0 / 3, 0.7), (0.0, 1.0)];

    /// <summary>Faz o elemento entrar: opacidade de 0 a 1, com deslocação e escala opcionais.</summary>
    public static void Enter(FrameworkElement element, int durationMs, double shiftY = Shift, double scaleFrom = 1.0)
    {
        ArgumentNullException.ThrowIfNull(element);
        var board = Build(element, durationMs, shiftY, scaleFrom);
        MotionPolicy.Run(board, element, () =>
        {
            board.Stop(element);
            board.Remove(element);
        });
    }

    /// <summary>
    /// O storyboard de uma entrada. Público para os testes poderem verificar duração, repetição e
    /// alvos sem depender de uma janela a desenhar.
    /// </summary>
    public static Storyboard Build(FrameworkElement element, int durationMs, double shiftY = Shift, double scaleFrom = 1.0)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (durationMs is <= 0 or > 200) throw new ArgumentOutOfRangeException(nameof(durationMs), "As transições ficam entre 1 e 200 ms.");

        var board = new Storyboard();
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        Add(board, element, UIElement.OpacityProperty, 0, 1, duration);

        if (shiftY != 0 || scaleFrom != 1.0)
        {
            var (scale, translate) = TransformsOf(element);
            if (shiftY != 0) Add(board, translate, TranslateTransform.YProperty, shiftY, 0, duration);
            if (scaleFrom != 1.0)
            {
                Add(board, scale, ScaleTransform.ScaleXProperty, scaleFrom, 1, duration);
                Add(board, scale, ScaleTransform.ScaleYProperty, scaleFrom, 1, duration);
            }
        }
        return board;
    }

    /// <summary>
    /// Faz o elemento sair: opacidade de 1 a 0 com uma deslocação mínima. <paramref name="then"/> corre no fim, antes de o
    /// storyboard largar o elemento: é aí que se esconde, para a opacidade de base não piscar.
    /// </summary>
    public static void Exit(FrameworkElement element, Action then, int durationMs = ExitMs, double shiftY = Shift)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(then);
        var board = BuildExit(element, durationMs, shiftY);
        MotionPolicy.Run(board, element, () =>
        {
            then();
            board.Stop(element);
            board.Remove(element);
        });
    }

    /// <summary>O storyboard de uma saída: no máximo <see cref="ExitMs"/> e com curva de aceleração. Público pelo mesmo motivo que <see cref="Build"/>.</summary>
    public static Storyboard BuildExit(FrameworkElement element, int durationMs = ExitMs, double shiftY = Shift)
    {
        ArgumentNullException.ThrowIfNull(element);
        if (durationMs is <= 0 or > ExitMs) throw new ArgumentOutOfRangeException(nameof(durationMs), $"As saídas ficam entre 1 e {ExitMs} ms.");

        var board = new Storyboard();
        var duration = new Duration(TimeSpan.FromMilliseconds(durationMs));
        Add(board, element, UIElement.OpacityProperty, 1, 0, duration, EaseIn);
        if (shiftY != 0)
        {
            var (_, translate) = TransformsOf(element);
            Add(board, translate, TranslateTransform.YProperty, 0, shiftY, duration, EaseIn);
        }
        return board;
    }

    /// <summary>
    /// O abanão de um código recusado: cada célula desloca-se uma vez, amortecida, com uma cascata de
    /// <see cref="ShakeStaggerMs"/> entre células. O total, cascata incluída, é sempre <see cref="AttentionMs"/>: a
    /// última célula começa mais tarde e dura o que sobra.
    /// </summary>
    public static Storyboard BuildShake(IReadOnlyList<TranslateTransform> shifts)
    {
        ArgumentNullException.ThrowIfNull(shifts);
        if (shifts.Count == 0) throw new ArgumentException("O abanão precisa de pelo menos uma célula.", nameof(shifts));

        // A cascata nunca passa de um quarto do total, qualquer que seja o número de células.
        var stagger = shifts.Count == 1 ? 0 : Math.Min(ShakeStaggerMs, AttentionMs / 4 / (shifts.Count - 1));
        var cellMs = AttentionMs - stagger * (shifts.Count - 1);

        var board = new Storyboard();
        for (var i = 0; i < shifts.Count; i++)
        {
            var shake = new DoubleAnimationUsingKeyFrames
            {
                BeginTime = TimeSpan.FromMilliseconds(i * stagger),
                Duration = new Duration(TimeSpan.FromMilliseconds(cellMs))
            };
            foreach (var (fraction, at) in ShakeFrames)
                shake.KeyFrames.Add(new EasingDoubleKeyFrame(fraction * ShakeAmplitude, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(cellMs * at))));

            Storyboard.SetTarget(shake, shifts[i]);
            Storyboard.SetTargetProperty(shake, new PropertyPath(TranslateTransform.XProperty));
            board.Children.Add(shake);
        }
        return board;
    }

    /// <summary>
    /// Um grupo escala + deslocação por elemento, criado uma vez e reutilizado. Os valores de base
    /// são sempre os neutros (1 e 0): a animação só existe enquanto corre.
    /// </summary>
    internal static (ScaleTransform Scale, TranslateTransform Translate) TransformsOf(FrameworkElement element)
    {
        if (element.RenderTransform is TransformGroup { Children: [ScaleTransform existingScale, TranslateTransform existingTranslate] })
            return (existingScale, existingTranslate);

        var scale = new ScaleTransform(1, 1);
        var translate = new TranslateTransform(0, 0);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { scale, translate } };
        return (scale, translate);
    }

    private static void Add(Storyboard board, DependencyObject target, DependencyProperty property, double from, double to, Duration duration, IEasingFunction? easing = null)
    {
        var animation = new DoubleAnimation(from, to, duration, FillBehavior.Stop) { EasingFunction = easing ?? EaseOut };
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, new PropertyPath(property));
        board.Children.Add(animation);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    /// <summary>
    /// Desfoca o conteúdo de uma janela enquanto um diálogo está aberto. Com movimento desligado, aplica o desfoque final de uma vez.
    /// </summary>
    public static System.Windows.Media.Effects.BlurEffect BlurIn(UIElement target, double radius)
    {
        var blur = new System.Windows.Media.Effects.BlurEffect { Radius = MotionPolicy.IsEnabled ? 0 : radius, KernelType = System.Windows.Media.Effects.KernelType.Gaussian };
        target.Effect = blur;
        if (MotionPolicy.IsEnabled)
        {
            var animation = new DoubleAnimation(0, radius, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            // No fim, o valor passa a ser fixo e o relógio sai: nada fica a animar enquanto o diálogo está aberto.
            animation.Completed += (_, _) => { blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, null); blur.Radius = radius; };
            blur.BeginAnimation(System.Windows.Media.Effects.BlurEffect.RadiusProperty, animation);
        }
        return blur;
    }
}
