// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Entry point for /account. As with the vault page, the module itself has no side effects.
// A página é só grafite (decisão do proprietário): não há preferência de tema para ligar aqui.
import { createAccountPageCoordinator } from "../security/account-page.js";
import { createMotion } from "../ui/motion.js";
import { registerOfflinePage } from "../ui/pwa.js";
import { initializeAccountPasswordRecovery } from "../security/account-password-recovery.js";
import { mountAcademicOnboarding } from "../account/academic-onboarding.js";
import { mountProfileName } from "../account/profile-name.js";
import { bindLanguageButtons, bindLanguageLinks, bootLanguage } from "../i18n/boot.js";
import { hydrateIcons } from "../ui/icons.js";
import { bindPasswordVisibility } from "../ui/password-visibility.js";

bootLanguage();
const root = document.querySelector("[data-account-page]");
if (root) bindLanguageButtons(root, "data-account-lang");
const profileNameRoot = root?.querySelector("[data-account-profile-name]");
const profileName = profileNameRoot ? mountProfileName(profileNameRoot) : null;
// «/account» (ou #settings) com sessão iniciada abre as Definições dentro do cofre. #conta (ligação «sem abrir o cofre»),
// a confirmação de email e o regresso do Google ficam nesta página.
const openInVault = location.pathname.replace(/\/$/, "") === "/account" && ["", "#settings"].includes(location.hash);
if (root) void createAccountPageCoordinator(root, { motion: createMotion(), onEmailConfirmed: () => void profileName?.reload() }).refresh()
    .then(() => { if (openInVault && root.dataset.accountState === "authenticated") location.replace("/vault#definicoes"); });
// Página própria de recuperação de password (sem sessão); partilha este módulo de entrada.
const recoveryRoot = document.querySelector("[data-account-password-recovery]");
if (recoveryRoot) {
    initializeAccountPasswordRecovery(recoveryRoot);
    hydrateIcons(recoveryRoot);
    bindPasswordVisibility(recoveryRoot);
    bindLanguageLinks(recoveryRoot);
}
const onboardingRoot = document.querySelector("[data-academic-onboarding]");
if (onboardingRoot) {
    mountAcademicOnboarding(onboardingRoot);
    bindLanguageButtons(onboardingRoot, "data-account-lang");
}
void registerOfflinePage();
