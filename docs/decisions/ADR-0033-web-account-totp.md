# ADR-0033 — Autenticação de conta Web por TOTP, no lugar da passkey

> **Supersedida para autenticação de conta pela ADR-0053 (2026-10-19).** A decisão e o código abaixo ficam como história. A direção atual é email/password da conta + TOTP obrigatório na inscrição, passkey opcional e login password+TOTP/passkey; o bootstrap por segredo já não é a interface normal.

**Estado:** aceite, **implementada nas duas fases** · **Data:** 2026-09-25 · **Relacionadas:** ADR-0011, ADR-0025, ADR-0027, ADR-0032
**Fase 2 (a passkey sai):** 2026-09-25. Retirados as rotas e o serviço WebAuthn, o `Fido2` e o JavaScript de passkey; as tabelas ficam, sem uso.
**Nota de 2026-10-01:** este ADR assume **uma** conta. O [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md) (aceite) passa a ter uma conta por utilizador: o bloqueio por tentativas passa a ser por conta e o modelo de contas é a fase M1.
**Altera:** o factor de autenticação de conta da ADR-0027. A separação entre conta e cofre não muda.

## Contexto

A ADR-0027 escolheu uma passkey (WebAuthn) para autenticar a conta que autoriza ler o ciphertext do
cofre. O dono do sistema decidiu, sabendo o que perde, usar o Google Authenticator (TOTP) e a
password principal "como hoje", em vez da passkey.

A passkey também não chegou a funcionar bem no ambiente em uso: um defeito no registo (o `userId` era
zerado antes de chegar ao browser) fez com que uma passkey registada nunca pudesse entrar, corrigido
em `99ab859`. Isto não é o motivo da troca, é só a razão de não a esconder.

## Decisão

1. **A conta passa a autenticar-se com um código TOTP** (RFC 6238, SHA-1, 6 dígitos, 30 s, o que o
   Google Authenticator aceita). O código autoriza uma sessão HTTP; a password principal continua a
   abrir o cofre só no browser (ADR-0025) e o servidor nunca a vê.
2. **A separação da ADR-0027 mantém-se.** O TOTP autentica a conta; não substitui nem deriva a
   password principal, e nenhum código entra em derivação de chaves, em AAD ou no envelope.
3. **O segredo TOTP é guardado cifrado** com DPAPI `LocalMachine` e entropia própria, como os segredos
   da ADR-0032. Nunca em claro, nunca em logs, nunca no `appsettings`.
4. **Um código vale uma vez.** O servidor guarda o último passo de tempo aceite e recusa qualquer
   código de um passo igual ou anterior, atomicamente, na base.
5. **Tentativas limitadas.** Cinco falhas seguidas bloqueiam a conta 15 minutos; um sucesso repõe o
   contador. Além disso o limitador `auth` das rotas mantém-se.
6. **O registo exige o segredo de arranque** quando não há conta, ou quando a conta do dono não tem
   TOTP confirmado; ou uma sessão já autenticada. Confirmar o registo exige um código válido.
7. **A implementação vem do Core**: `Totp` e `Base32`, já provados com os vetores publicados. Não se
   inventa criptografia.
8. **Duas fases.** A primeira acrescenta o TOTP ao lado da passkey (só uma tabela nova, a versão
   anterior ignora-a e o rollback pelo IIS continua a servir). A segunda remove a passkey, e só depois
   de o dono confirmar que o Authenticator entra no G4. As tabelas da passkey ficam, sem uso.

## O que isto protege, e o que não protege

**Protege:** o descarregamento do cofre cifrado por quem não tenha o código. É uma segunda barreira
por cima da rede (Tailscale) e por baixo da password principal.

**Não protege:**

- **Contra um site falso.** Uma passkey está presa ao domínio e um código de 6 dígitos escreve-se em
  qualquer página. Quem levar o dono a um site igual apanha um código válido por 30 segundos.
- **Contra o comprometimento do servidor.** O TOTP obriga o servidor a guardar um segredo partilhado,
  ao contrário da passkey, que só guardava uma chave pública. Quem controle a máquina (que também
  guarda a chave DPAPI) gera códigos. Já podia, neste caso, descarregar o cifrado, e o servidor
  continua a não ter a password principal.
- **Contra tentativas online lentas e distribuídas**, além do bloqueio. Seis dígitos são um milhão de
  hipóteses. O bloqueio e o uso único tornam isto impraticável a partir de uma rede fechada, mas não
  impossível para quem tenha muito tempo.
- **O bloqueio é por conta, e a conta é uma só.** Quem estiver na tailnet consegue bloquear o dono por
  15 minutos com cinco códigos errados. Aceite: é um incómodo, não uma quebra de confidencialidade.

O conteúdo do cofre continua protegido pela password principal (Argon2id) e pelo AES-256-GCM. Quem
descarregue o cifrado sem o código não o abre, mas ganha material para tentar offline. É essa a
razão do bloqueio.

## Recuperação

Um telemóvel perdido não deve exigir apagar contas ou cofres. `scripts/web-reset-totp.sql` apaga só a
linha do TOTP; a regra 6 deixa então registar outro Authenticator com o segredo de arranque, que está
no documento DPAPI da ADR-0032. Não toca em contas, cofres, passkeys nem na réplica.

## Consequências

- O registo mostra um QR code, desenhado no browser a partir da matriz gerada no servidor com
  `QRCoder`. A biblioteca vê o segredo TOTP, tal como na ADR-0011, e só corre no servidor.
- A fase 2 retira `Fido2` e `Fido2.AspNet`, o JavaScript de passkey e a exigência de `RpId` e
  `Origins` em Produção. A origem continua a ser a identidade de uma futura PWA.
- `threat-model.md` regista o TOTP da conta Web como controlo de acesso ao ciphertext, fora do
  âmbito de um servidor comprometido.
