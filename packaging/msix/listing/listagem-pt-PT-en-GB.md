# Listagem da Microsoft Store — texto canónico (2026-12-16)

Fonte única dos textos da listagem pt-PT / en-GB e das notas de certificação. Estado: **por carregar/rever no Partner Center
(ação do autor); nada foi submetido nem alterado no Partner Center por este ficheiro.** Alinhado com a política de privacidade e os
termos (`marketing/privacidade`, `marketing/termos`) e com `docs/msix-store-submission-2026-12-05.md`.

Regras: sem planos, subscrições, Família nem licenças; sem donativos nem Buy Me a Coffee na listagem (política 10.8.2; a ligação está oculta no
MSIX); sem «código aberto» enquanto o repositório for privado (usar «licenciado ao abrigo da AGPL-3.0-only», que está em avaliação final);
sem auditoria independente; sem funcionalidades não ligadas (extensão do Chrome e «Guardar password?» não são prometidas; a extensão ainda não está
publicada na Chrome Web Store); a interface do Desktop está **só em pt-PT** (a listagem en-GB diz-o).

## pt-PT

**Descrição curta:** Gestor de palavras-passe gratuito, com cofre cifrado guardado só no teu computador.

**Descrição:** O PocketVault guarda as tuas palavras-passe, notas e documentos num cofre cifrado no teu computador. Funciona sem Internet e sem conta: abres com a palavra-passe principal e nada sai do teu computador. Inclui gerador de palavras-passe, importação, cópias de segurança cifradas, bloqueio automático e limpeza da área de transferência. Ligar uma conta Cloud (para sincronizar) é opcional. É um projeto académico de cibersegurança, gratuito e sem subscrições, licenciado ao abrigo da AGPL-3.0-only; não teve auditoria de segurança independente. Se perderes a palavra-passe principal e o kit de recuperação, ninguém — nem o autor — consegue recuperar o cofre.

**Novidades (1.ª publicação):** Cofre local cifrado, kit de recuperação, gerador de palavras-passe, importação e cópias de segurança cifradas.

## en-GB

**Short description:** Free password manager with an encrypted vault that stays on your computer.

**Description:** PocketVault keeps your passwords, notes and documents in an encrypted vault on your computer. It works offline and without an account: you unlock it with your master password and nothing leaves your computer. It includes a password generator, import, encrypted backups, automatic locking and clipboard clearing. Connecting a Cloud account (to sync) is optional. It is a free academic cybersecurity project with no subscriptions, licensed under the AGPL-3.0-only; it has not had an independent security audit. The app interface is currently available in Portuguese (pt-PT) only. If you lose both your master password and your recovery key, nobody — including the author — can recover the vault.

**What's new (first release):** Encrypted local vault, recovery kit, password generator, import and encrypted backups.

## Campos comuns

Categoria: Segurança → Segurança pessoal. Preço: gratuito. Site: `https://www.pocketvault.pt/`. Suporte: `https://www.pocketvault.pt/support/`.
Política de privacidade: `https://www.pocketvault.pt/privacidade/` (a versão revista de 2026-12-16 ainda não está publicada; confirmar HTTP 200 antes de a indicar).
Palavras-chave (máx. 7): gestor de palavras-passe; cofre; segurança; cifra; offline; password manager; privacidade.
Classificação etária: IARC 3+ / PEGI 3 / ESRB Todos / USK 0 (a guardar pelo autor). Capturas: `screenshots/` (apenas dados sintéticos).

## Notas para a certificação (inglês, campo «Notes for certification»)

PocketVault is a WPF desktop application (x64) that needs the `runFullTrust` capability. The package declares no other restricted capability
and no `unvirtualizedResources`. Why full trust is needed: (1) it opens the default browser for the optional Cloud sign-in (PKCE with a
loopback redirect on 127.0.0.1); (2) it opens vault files with the user's default program; (3) it stores the encrypted vault in
`%USERPROFILE%\PocketVault`, outside the package's virtualised storage, so the user's data survives uninstalling (the app never deletes
the user's data when migrating). The app does not write to the Registry, has no telemetry, needs no account and works offline. The built-in
updater is disabled in the packaged app; updates come through the Store. No in-app purchases, subscriptions or licence keys. There is no sign-in
required to test it: create a new local vault on first run with a synthetic master password. Synthetic test data is available on request.
