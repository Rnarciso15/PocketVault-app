// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
using PocketVault.App.Presentation;

namespace PocketVault.App;

public sealed partial class ShellViewModel
{
    /// <summary>
    /// A opção própria «Reduzir animações» (Definições › Geral): desliga deslizes, molas e pulsos, independente da definição do Windows.
    /// Guarda-se em <c>config\motion.json</c> (por <see cref="MotionPolicy"/>); não toca no cofre.
    /// </summary>
    public bool ReduceAnimations
    {
        get => MotionPolicy.UserReducesMotion;
        set
        {
            if (MotionPolicy.UserReducesMotion == value) return;
            MotionPolicy.SetUserReducesMotion(value);
            Changed(nameof(ReduceAnimations));
        }
    }
}
