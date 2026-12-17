// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Copiado para assets/ pelo build, ao lado de consent-banner.js (design-system/components/consent).
import { mountConsent } from './consent-banner.js';

mountConsent({
  necessary: {
    'pt-PT': 'Neste Centro de Ajuda é guardado apenas o registo desta escolha, no navegador.',
    en: 'In this Help Center we only store the memory of this choice, in this browser.'
  },
  policyHref: { 'pt-PT': 'https://www.pocketvault.pt/cookies/', en: 'https://www.pocketvault.pt/en/cookies/' }
});
