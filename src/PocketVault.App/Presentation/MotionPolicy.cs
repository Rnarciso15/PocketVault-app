// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PocketVault.App.Presentation;

/// <summary>
/// Decides whether the interface animates, and runs storyboards without ever being in the way. Motion is off when Windows'
/// "show animations" setting is off (<see cref="SystemParameters.ClientAreaAnimation"/>, WPF's `prefers-reduced-motion`),
/// when the user turned on the app's own «Reduzir animações» option (independent of Windows, kept in <c>config\motion.json</c>)
/// or under software rendering. Everything here is decoration: no storyboard is awaited, gates input or runs on a path that
/// protects a secret (the shell zeroes the vault key before the lock storyboard starts).
/// </summary>
public static class MotionPolicy
{
    private static bool? _override;

    /// <summary>Lets a test pin the decision; production never sets it.</summary>
    public static void OverrideForTests(bool? enabled) => _override = enabled;

    public static bool IsEnabled => _override ?? Decide(_userReduces, SystemParameters.ClientAreaAnimation, RenderCapability.Tier);

    /// <summary>A regra única: qualquer um dos três desliga o movimento (opção própria, definição do Windows, renderização por software).</summary>
    public static bool Decide(bool userReduces, bool systemAnimations, int renderTier) => !userReduces && systemAnimations && renderTier > 0;

    private static bool _userReduces;
    private static IMotionPreferenceStore? _store;

    /// <summary>A opção própria «Reduzir animações» (Definições › Geral), independente da do Windows.</summary>
    public static bool UserReducesMotion => _userReduces;

    /// <summary>Carrega a preferência guardada (arranque). Sem arquivo ou ilegível fica desligada (animações ativas).</summary>
    public static void Initialize(IMotionPreferenceStore? store)
    {
        _store = store;
        _userReduces = store?.Load() ?? false;
    }

    /// <summary>Muda a opção própria e guarda-a; uma falha ao guardar não impede o efeito imediato.</summary>
    public static void SetUserReducesMotion(bool value)
    {
        _userReduces = value;
        try { _store?.Save(value); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    // ===== Constantes do pacote de movimento (ponto único de verdade para durações, distâncias e curvas) =====
    // Com «reduzir movimento» (IsEnabled falso) nada disto corre: Run aplica o estado final de imediato, sem deslizes nem molas.

    /// <summary>Navegação entre páginas: a página nova desliza e aparece em 220 ms.</summary>
    public const int PageSlideMs = 220;
    /// <summary>Deslocação lateral da página nova, em pixels (curta: lê-se como deslize sem mover a janela toda).</summary>
    public const double PageSlideDistance = 40;

    /// <summary>Modal (sheet) a abrir: sobe de baixo e o scrim aparece.</summary>
    public const int SheetOpenMs = 240;
    /// <summary>Modal (sheet) a fechar: desce, mais depressa do que abriu.</summary>
    public const int SheetCloseMs = 160;
    /// <summary>Quanto a folha sobe/desce, em pixels.</summary>
    public const double SheetDistance = 48;

    /// <summary>Atraso entre itens consecutivos da cascata da lista.</summary>
    public const int CascadeStaggerMs = 20;
    /// <summary>Só os primeiros itens animam; os restantes aparecem logo.</summary>
    public const int CascadeMaxItems = 10;
    /// <summary>Duração da entrada de cada item (o atraso acresce).</summary>
    public const int CascadeItemMs = 160;
    /// <summary>Subida de cada item, em pixels.</summary>
    public const double CascadeShift = 8;

    /// <summary>Pulso subtil de confirmação (copiar, guardar).</summary>
    public const int PulseMs = 180;
    /// <summary>Escala inicial do pulso; sobe a 1 com um ligeiro excesso.</summary>
    public const double PulseFromScale = 0.96;
    public const double PulsePeakScale = 1.02;

    /// <summary>O visto de sucesso desenha-se em ~300 ms (única exceção ao teto de 250 ms, pedida pelo utilizador).</summary>
    public const int CheckDrawMs = 300;
    /// <summary>Erro: o campo abana uma só vez; a mensagem aparece com fade deste tempo.</summary>
    public const int ErrorFadeMs = 160;

    /// <summary>O indicador do menu desliza (e assenta) com mola: o teto de 350 ms só vale para molas.</summary>
    public const int IndicatorMs = 300;

    /// <summary>O aviso breve entra do canto inferior direito: sobe <see cref="ToastRise"/> px com fade em <see cref="ToastMs"/>.</summary>
    public const int ToastMs = 220;
    public const double ToastRise = 16;
    /// <summary>Tempo de um aviso de sucesso no ecrã (o de problema fica mais tempo, para se ler).</summary>
    public const int ToastVisibleMs = 2500;

    /// <summary>O logótipo do ecrã de bloqueio «respira»: um ciclo completo (sobe e desce) em ~4 s, em ciclo; subtil.</summary>
    public const int BreathCycleMs = 4000;
    public const double BreathPeakScale = 1.03;
    public const double BreathLowOpacity = 0.85;

    /// <summary>Botão principal premido: 98 % durante ~80 ms.</summary>
    public const double PressScale = 0.98;
    public const int PressMs = 80;

    /// <summary>Realce de cartões e linhas ao passar o rato: só o fundo, 120 ms, sem elevação.</summary>
    public const int HoverMs = 120;

    /// <summary>O cartão de idioma escolhido sobe 4 px, com mola leve, antes de avançar.</summary>
    public const double PickRise = 4;
    public const int PickMs = 240;

    /// <summary>Entre passos de um assistente: a mesma coreografia das páginas.</summary>
    public const int StepSlideMs = PageSlideMs;

    /// <summary>Véu escuro do editor de entradas (opacidade do preto).</summary>
    public const double EditorScrimOpacity = 0.4;

    /// <summary>Quanto a mola do interruptor ultrapassa o destino (fração do percurso).</summary>
    public const double SpringAmplitude = 0.35;

    /// <summary>A ordem do menu lateral, de cima para baixo: define para que lado desliza a página nova.</summary>
    public static readonly IReadOnlyList<string> NavigationOrder =
        ["Entradas", "Favoritos", "Categorias", "Notas", "Documentos", "Gerador", "Importar", "Backups", "Segurança", "Atalhos", "Conta", "Sobre"];

    /// <summary>+1 se a página nova está à frente da anterior no menu (entra pela direita), -1 se está atrás (entra pela esquerda), 0 se é a mesma. Uma página desconhecida conta como «à frente».</summary>
    public static int SlideDirection(string? from, string? to)
    {
        var fromIndex = IndexOfPage(from);
        var toIndex = IndexOfPage(to);
        if (fromIndex < 0 || toIndex < 0) return from == to ? 0 : 1;
        return Math.Sign(toIndex - fromIndex);
    }

    private static int IndexOfPage(string? page)
    {
        for (var i = 0; i < NavigationOrder.Count; i++)
            if (string.Equals(NavigationOrder[i], page, StringComparison.Ordinal)) return i;
        return -1;
    }

    /// <summary>Sentido do deslize entre passos de um assistente: +1 ao avançar (entra pela direita), -1 ao recuar, 0 se não mudou ou ainda não havia passo.</summary>
    public static int StepDirection(int fromStep, int toStep) => fromStep <= 0 || toStep <= 0 ? 0 : Math.Sign(toStep - fromStep);

    /// <summary>Deslocação inicial (X) da página nova: com sinal do sentido; zero sem movimento ou sem sentido.</summary>
    public static double PageSlideOffset(int direction) =>
        IsEnabled ? Math.Sign(direction) * PageSlideDistance : 0;

    /// <summary>Atraso do item <paramref name="index"/> na cascata; nulo se não deve animar (movimento reduzido, índice fora dos primeiros dez).</summary>
    public static TimeSpan? CascadeDelay(int index) =>
        IsEnabled && index >= 0 && index < CascadeMaxItems ? TimeSpan.FromMilliseconds(index * CascadeStaggerMs) : null;

    private static readonly IEasingFunction CubicOutEase = FreezeEase(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction CubicInEase = FreezeEase(new CubicEase { EasingMode = EasingMode.EaseIn });
    private static readonly IEasingFunction SpringOutEase = FreezeEase(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = SpringAmplitude });

    /// <summary>Desaceleração ao chegar (entradas, deslizes).</summary>
    public static IEasingFunction EaseOut => CubicOutEase;
    /// <summary>Aceleração ao partir (saídas).</summary>
    public static IEasingFunction EaseIn => CubicInEase;
    /// <summary>Mola dos seletores e interruptores; sem movimento fica a curva normal, sem excesso.</summary>
    public static IEasingFunction Spring => IsEnabled ? SpringOutEase : CubicOutEase;

    private static T FreezeEase<T>(T ease) where T : Freezable { ease.Freeze(); return ease; }

    /// <summary>Starts a storyboard, or applies its end state and completes immediately when motion is disabled.</summary>
    public static void Run(Storyboard? storyboard, FrameworkElement target, Action? onCompleted = null)
    {
        if (storyboard is null) { onCompleted?.Invoke(); return; }

        if (!IsEnabled)
        {
            storyboard.Begin(target, isControllable: true);
            storyboard.SkipToFill(target);
            if (onCompleted is null)
            {
                storyboard.Stop(target);
                storyboard.Remove(target);
            }
            else onCompleted();
            return;
        }

        if (onCompleted is not null)
        {
            void Handler(object? sender, EventArgs e)
            {
                storyboard.Completed -= Handler;
                onCompleted();
            }
            storyboard.Completed += Handler;
        }

        storyboard.Begin(target, isControllable: true);
    }
}
