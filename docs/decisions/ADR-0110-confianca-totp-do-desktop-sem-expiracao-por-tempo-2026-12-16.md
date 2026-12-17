# ADR-0110 — Confiança TOTP do Desktop sem expiração por tempo

**Estado:** aceite pelo proprietário (2026-12-16), implementado localmente. **Substitui** a janela de cinco horas da ADR-0011 (o TOTP continua um controlo da aplicação, não proteção do cofre).

## Contexto
Depois de confirmar o código do telemóvel, o Desktop confiava na confirmação durante cinco horas e, ao fim desse tempo, bloqueava o cofre aberto e pedia o código outra vez. O proprietário considerou-o desnecessário: o cofre já se bloqueia por inatividade, ao minimizar e (desde 2026-12-16) ao bloquear/suspender o Windows, e o TOTP local não protege os dados cifrados.

## Decisão
A confirmação do segundo fator vive **apenas em memória do processo** e deixa de expirar por tempo:
- bloquear com a palavra-passe **não** a perde (como antes);
- continua a perder-se ao **fechar a aplicação**, ao **desativar o TOTP**, em `RevokeVerification()` (bloqueio interrompido a meio do segundo fator) e ao inscrever outro segredo;
- um processo novo nunca herda a confiança (nada é persistido).

Removidos: `HasVerificationExpired`, `TryExpireVerification`, o bloqueio forçado «Passaram 5 horas» e a janela monotónica/UTC do serviço. `InMemoryDeviceTrustStore` fica no código (não usado pelo serviço) com os seus testes.

## Consequências e riscos
- Menos fricção; o segundo fator volta a ser pedido em cada arranque da aplicação.
- Uma sessão confirmada e deixada aberta sem bloqueio mantém-se confirmada; a mitigação são os bloqueios automáticos existentes (inatividade, minimizar, sessão/suspensão do Windows).
- **Âmbito:** só o TOTP local do Desktop. O MFA da Web/Cloud, o do login administrativo (5 minutos de «MFA recente», ADR-0049) e a extensão não mudam.

## Validação
Teste de integração com relógio simulado (30 h sem exigir código; novo serviço pede código; revogar/desativar) e testes de apresentação do shell. Ver `docs/current-status.md`.
