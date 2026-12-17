// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { mountConsent } from "../../../../design-system/components/consent/consent-banner.js";
import { mountLegalDialog } from "../../../../design-system/components/legal/legal-dialog.js";

// Termos, Cookies e Privacidade abrem na própria página (rodapé e ligação do aviso de cookies).
export function startLegalDialog() {
    return mountLegalDialog();
}

export function startConsent() {
    return mountConsent({
        necessary: {
            "pt-PT": "A sessão e a proteção dos formulários (cookies), as preferências de visualização e do editor, a cache da página sem ligação e o registo desta escolha. Na utilização do cofre local no navegador, o cofre, já cifrado, permanece neste perfil.",
            en: "The session and form protection (cookies), the view and editor preferences, the offline page cache and the memory of this choice. If you use the local vault in the browser, your already-encrypted vault stays in this profile."
        },
        policyHref: { "pt-PT": "/cookies/", en: "/en/cookies/" }
    });
}
