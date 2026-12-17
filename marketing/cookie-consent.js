// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { mountConsent } from '../design-system/components/consent/consent-banner.js';
import '../design-system/components/consent/consent.css';

mountConsent({
  necessary: {
    'pt-PT': 'Um cookie de segurança dos formulários de feedback e de suporte, que protege contra pedidos forjados, e o registo desta escolha no navegador.',
    en: 'Security for the feedback and support forms (a cookie that protects against forged requests) and the memory of this choice in this browser.'
  },
  policyHref: { 'pt-PT': '/cookies/', en: '/en/cookies/' }
});
