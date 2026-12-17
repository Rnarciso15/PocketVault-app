# Especificação do protocolo (versão da PoC, 2026-12-05)

Notação: `‖` concatenação; inteiros big-endian; GUIDs em 16 bytes big-endian (RFC 4122 *network order*); `H` = SHA-256.

## 1. Atores e confiança
- **Cliente (browser)**: único local onde existem password, código do kit, VEK e chaves. Confiável durante a sessão do utilizador.
- **Servidor**: autentica a conta (sessão), valida estrutura pública, guarda cifrados. **Não confiável para confidencialidade**; semi-confiável para integridade/disponibilidade (pode ser comprometido: ver §6 de `03`).
- **Sessão**: `{AccountId, StepUp}`. `StepUp` = reautenticação recente (MFA/passkey). Um cookie roubado **não** o tem.

## 2. Algoritmos e parâmetros
| Item | Valor |
|---|---|
| KDF da password | Argon2id, produção 256 MiB, t=3, p=4, salt 16 B (mínimos mais baixos só em testes) |
| Embrulho da VEK / registos | AES-256-GCM, nonce 12 B, tag 16 B, envelope PVLT v2 (66 B de cabeçalho como AAD) |
| Código do kit | 256 bit de entropia (CSPRNG), 52 símbolos base32 + 4 bits de enchimento a zero; texto `PVKR1-XXXX-…` |
| Chave do kit (`kitKey`) | os 32 bytes do código; embrulha a VEK no descriptor PVKR v1 (AES-GCM) |
| Semente de prova | `seed = HKDF-SHA256(ikm=kitKey, salt=∅, info="PocketVault/web-kit/proof-seed/v1" ‖ vaultId ‖ recoveryId, L=32)` |
| Escalar ECDSA | para `c=0..255`: `d = HKDF-Expand(seed, info="PocketVault/web-kit/proof-scalar/v1" ‖ c, 32)`; aceita se `0 < d < n` (n = ordem de P-256) — rejeição ao estilo RFC 9180 §7.1.3 |
| Assinatura | ECDSA P-256 / SHA-256, formato P1363 (r‖s, 64 B) |
| Chave pública | 65 B não comprimida (`04‖X‖Y`); é o **único** material de prova guardado no servidor |
| Desafio | 32 B de CSPRNG + id GUID, TTL 120 s, uso único, ligado a (conta, cofre) |
| Janela de maturação | 86 400 s (configurável) |
| Máx. desafios ativos | 8 por (conta, cofre) |

## 3. Formatos binários
- **PVKR v1 descriptor (191 B)**: `aad(61) ‖ len=126 (u32) ‖ envelope PVLT`. `aad = "PVKR"(4) ‖ versão(1) ‖ geração(u64) ‖ vaultId(16) ‖ vaultKeyId(16) ‖ recoveryId(16)`. O comprimento **não** está no AAD. Finalidade de envelope 13 (`VaultRecoveryKitWrappedKey`). Congelado (formato Desktop).
- **PVHC (55 B)**: contexto do cabeçalho Web usado como AAD do embrulho da VEK pela chave-mestra.
- **Mensagem assinada (comprimento fixo, 177 B)**:
  `"PocketVault/web-kit/proof-message/v1"(36) ‖ action(1) ‖ nonce(32) ‖ vaultId(16) ‖ headerGeneration(i32) ‖ activeRecoveryId(16) ‖ activeKitGeneration(i64) ‖ newHeaderHash(32) ‖ newKitHash(32)`.
  `action`: 1 = ReplaceKit, 2 = RecoverHeader, 3 = ActivateKit. Em ReplaceKit/ActivateKit o `newHeaderHash` é 32 zeros (e em ActivateKit também o `newKitHash`).
- **HeaderHash** = `H("PocketVault/web-kit/header-hash/v1" ‖ formatVersion(1) ‖ schemaVersion(u32) ‖ vaultId ‖ kdfAlgorithm(i16) ‖ memKiB(i32) ‖ iterations(i32) ‖ parallelism(i32) ‖ salt ‖ vaultKeyId ‖ len(wrappedVek)(i32) ‖ wrappedVek)`. **Não** inclui a geração; o servidor calcula-a (`geração atual + 1`) ao verificar.
- **KitHash** = `H("PocketVault/web-kit/kit-hash/v1" ‖ descriptor ‖ proofPublicKey)`.
Vetores: `interop/web-kit-interop-v1.json` (C#) e `interop/web-kit-interop-js-v1.json` (JS).

## 4. Dados do servidor (esquema aditivo)
- `vault_headers` (legado): linha única por cofre, **imutável** (trigger).
- `vault_header_generations`: append-only (trigger); `(vault_id, generation)`; mesmos campos do cabeçalho + `reason`. Cabeçalho ativo = maior geração; sem gerações = linha legada.
- `vault_recovery_kits`: `(vault_id, kit_generation, recovery_id, descriptor, proof_public_key binary(65), state, chain_trusted, maturity_start_utc, …)`; estados Pendente(1)/Ativo(2)/Substituído(3)/Retirado(4); **nunca apagado** (trigger).
- `vault_kit_challenges`: `(challenge_id, vault_id, account_id, nonce, expires_utc, consumed)`.
Interruptor `KitWritesEnabled` (desligado por omissão). Revertê-lo nunca remove gerações já existentes.

## 5. Mensagens (por operação)
Todas exigem sessão membro do cofre. `Out` = resultado.
1. **IssueChallenge(vault)** → `(challengeId, nonce32)`; recusa acima de 8 ativos.
2. **StageKit(vault, kit{geração, recoveryId, descriptor, pubKey}, currentKitProof?)** → valida descriptor (vaultId, vaultKeyId, recoveryId, geração = próxima), exige prova `ReplaceKit` do kit ativo se existir; fica Pendente (o Pendente anterior passa a Retirado).
3. **ActivateKit(vault, geração, prova)** → prova `ActivateKit` assinada com a chave **nova**; sem kit ativo exige `StepUp`; o anterior passa a Substituído; `maturity_start = agora` (ou herdada se `chain_trusted`).
4. **RecoverHeader(vault, geraçãoEsperada, novoCabeçalho, prova, novoKit)** → ver sequência.
5. **RevokeImmatureKit(vault)** (exige `StepUp`) → retira o kit ativo ainda dentro da janela de maturação.
6. **WithdrawPendingKit(vault)**.
Resultados: `Ok, AlreadyPresent, Conflict, Forbidden, ProofRejected, Invalid, NotFound, Disabled, StepUpRequired, TooEarly`.

## 6. Diagramas de sequência
### 6.1 Criação / ativação do kit
```mermaid
sequenceDiagram
  participant U as Utilizador
  participant C as Browser
  participant S as Servidor
  C->>C: gerar código (256 bit), kitKey, descriptor PVKR (embrulha VEK), (d,Q) derivados
  C->>S: StageKit(descriptor, Q)
  S-->>C: Ok (Pendente)
  C->>U: mostrar código; pedir reintrodução
  U->>C: código reintroduzido
  C->>C: derivar Q'; exigir Q' == Q guardada
  C->>S: IssueChallenge
  S-->>C: id, nonce
  C->>S: ActivateKit(geração, assinatura_d(msg ActivateKit))   [StepUp se 1.º kit]
  S->>S: consumir desafio; verificar com Q do Pendente
  S-->>C: Ok (Ativo; maturação a correr)
```
### 6.2 Recuperação
```mermaid
sequenceDiagram
  participant C as Browser
  participant S as Servidor
  C->>S: GetHeader, GetKits (descriptor ativo)
  C->>C: código → kitKey → VEK; nova password → novo salt/KDF → novo wrappedVek; novo kit (nova geração)
  C->>S: IssueChallenge
  S-->>C: id, nonce
  C->>C: msg = RecoverHeader‖nonce‖vault‖geração‖kitAtivo‖H(novoCabeçalho)‖H(novoKit); sig = ECDSA(d, msg)
  C->>S: RecoverHeader(geraçãoEsperada, novoCabeçalho, sig, novoKit)
  S->>S: sessão membro? geração == esperada? consumir desafio; verificar sig com Q ativo
  S->>S: maduro? campos do novo cabeçalho válidos (mesmo vaultId/vaultKeyId/formato/KDF, salt novo)? descriptor novo ligado ao cofre?
  S->>S: INSERT geração+1; kit usado → Substituído; novo kit → Pendente (chain_trusted)
  S-->>C: Ok
```
## 7. Comportamento perante falhas
- Tentativa com assinatura inválida/desafio expirado/outra conta: **o desafio é consumido** (`ProofRejected`); transação confirma o consumo.
- Falha a meio (injeção de falha antes do *commit* em stage/activate/recover): transação revertida; cabeçalho ativo e registos intactos; migração retomável.
- Dois pedidos com a mesma geração base: um vence; o outro `Conflict`. *Deadlock* (1205) → `Conflict`.
- Interruptor desligado: `Disabled` para escritas; leituras de gerações continuam.
- Cliente recebe geração menor que a marca máxima persistida: recusa (anti-regressão).
- Cliente anterior à funcionalidade lê só a linha legada: não é afetado, mas **não** vê gerações (ver R1 e clientes antigos em `03`).
