# Pedido de revisão criptográfica independente — kit de recuperação Web (ADR-0103)

Estado: **preparado, não enviado**. A revisão feita até agora é por IA e **não** é auditoria profissional independente.

## Âmbito
1. Derivação da prova: HKDF-SHA256 (rótulos, rejeição de escalar) → ECDSA P-256 (P1363); chave de kit PVKR v1 usada também como IKM.
2. Protocolo desafio-resposta: mensagem canónica, uso único, TTL 120 s, ligação a conta/cofre/geração/kit ativo/hashes.
3. Ativação (passo-acima, prova da chave nova), maturação, revogação, rotação com herança de maturidade.
4. Modelo de gerações append-only, CAS, marca de geração no cliente, regressão por servidor malicioso.
5. Risco R1 (password antiga na linha imutável) e proposta P4 (rotação da VEK).
6. Derivação da chave pública no browser (`importKey pkcs8` + `exportKey jwk`) em Chromium, Firefox e Safari.

## Material
ADR-0103 (com emenda de 2026-12-05), ADR-0064, `docs/web-recovery-kit-review-2026-12-05.md`, `experiments/PocketVault.WebRecoveryKitPoc/` (36 testes C#, 6 JS, vetores em `interop/`).

## Perguntas
Propriedades de segurança do esquema; separação de domínios; ataques de repetição, *downgrade* e *brick*; adequação da maturação e do passo-acima; alternativas a P4.

## Restrições
Só dados sintéticos; sem acesso a cofres ou produção.
