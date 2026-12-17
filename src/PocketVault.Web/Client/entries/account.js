// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Entry point for /account. As with the vault page, the module itself has no side effects.
// A página é só grafite (decisão do proprietário): não há preferência de tema para ligar aqui.
import { createAccountPageCoordinator } from "../security/account-page.js";
import { registerOfflinePage } from "../ui/pwa.js";
import { initializeAccountPasswordRecovery } from "../security/account-password-recovery.js";
import { mountAcademicOnboarding } from "../account/academic-onboarding.js";
import { mountProfileName } from "../account/profile-name.js";

const root = document.querySelector("[data-account-page]");
if (root) void createAccountPageCoordinator(root).refresh();
const profileNameRoot = root?.querySelector("[data-account-profile-name]");
if (profileNameRoot) mountProfileName(profileNameRoot);
// Página própria de recuperação de password (sem sessão); partilha este módulo de entrada.
const recoveryRoot = document.querySelector("[data-account-password-recovery]");
if (recoveryRoot) initializeAccountPasswordRecovery(recoveryRoot);
const onboardingRoot = document.querySelector("[data-academic-onboarding]");
if (onboardingRoot) mountAcademicOnboarding(onboardingRoot);
void registerOfflinePage();
