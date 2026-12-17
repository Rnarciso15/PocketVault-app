# Serviço mínimo de assinatura de licenças Lifetime Local — desenho (2026-11-11)

Estado: **desenho em revisão, sem código.** Suporta o [ADR-0073](decisions/ADR-0073-custodia-da-chave-das-licencas-lifetime-local.md) (proposta). Nada aqui gera chaves, emite licenças ou altera produção. O formato PVLL/v1 e o `EcdsaLifetimeLicenseSigner` existentes ([ADR-0051](decisions/ADR-0051-licenca-lifetime-local-assinada-offline.md)) **não mudam**.

## 1. Propósito e fronteira

Um programa **só de assinatura**, executado pelo proprietário numa máquina **offline**, que transforma um ficheiro de pedidos aprovados em licenças PVLL/v1 assinadas. Não é um serviço de rede: «serviço» é o papel, não um daemon. Não decide direitos (a decisão é do host + Stripe, conferida pelo proprietário); só assina o que passa nas validações abaixo.

Fora de âmbito: geração de chave (cerimónia, ADR‑0073 §3), PVCE/v1 (Pro Cloud, outra chave), chave das atualizações, qualquer HTTP, qualquer acesso à base de dados do host.

```
Host web (sem chave)           Estafeta (PC online)            Assinador (PC offline)
 grant Active ──pedido──► exporta lote.pvreq ──USB──►  valida + aprova + assina ──► lote.pvlic
 tabela de emissão ◄──────────── importa lote.pvlic ◄──USB──────────┘
```

## 2. Entrada

Ficheiro de pedidos (nome sugerido `lote-AAAAMMDD-N.pvreq`), UTF‑8, JSON com conjunto **fechado** de propriedades (rejeita desconhecidas e duplicadas, como o manifesto do ADR‑0057):

| Campo | Tipo | Regra |
|---|---|---|
| `schema` | inteiro | exatamente 1 |
| `batchId` | GUID | novo por lote; único no ledger |
| `createdUtc` | UTC | informativo; o assinador não confia nele para decisões |
| `requests[]` | lista | 1 a `MaxPerBatch` itens (limite do §5) |
| `requests[].operationId` | GUID | o `grant_id` interno da concessão (nunca do cliente) |
| `requests[].licenseId` | GUID | `LicenseId` da concessão |
| `requests[].accountId` | GUID | conta titular |
| `requests[].providerSessionId` | texto ≤ 255 | sessão Stripe, **só para conferência humana**; **não** entra na licença |

Mínimo pedido pelo desenho: `operationId`, `licenseId`, `accountId` (mais `providerSessionId` para o passo humano). Revisão: fixa em 1 até decisão do ADR‑0073 §14.7. Sem email, nome, preços ou direitos no pedido: o direito é sempre `LifetimeLocal` e o produto `pocketvault`.

O ficheiro leva um SHA‑256 de transporte (mostrado nos dois lados) para detetar corrupção no USB. Não é autenticação (o host pode ser comprometido); a autenticação do pedido é a conferência humana (§4 passo 5).

## 3. Saída

Ficheiro de licenças (`lote-AAAAMMDD-N.pvlic`), JSON fechado:

| Campo | Regra |
|---|---|
| `schema` | 1 |
| `batchId` | igual ao do pedido |
| `keyId` | `KeyId` usado |
| `results[]` | um item por pedido, pela mesma ordem |
| `results[].operationId` | eco |
| `results[].status` | `Signed` ou `Rejected` |
| `results[].license` | Base64 do PVLL/v1 (≤ 256 bytes) quando `Signed` |
| `results[].reason` | código fixo (ex. `duplicate-license`, `account-has-license`, `ledger-mismatch`, `rejected-by-operator`) quando `Rejected`; nunca texto livre com dados |

O `IssuedAt` de cada licença é o instante UTC da assinatura, lido do relógio do assinador e **arredondado a segundos** (PVLL guarda segundos). A licença é exatamente a produzida por `LicenseEnvelopeCodec.EncodeSigningData(grant, keyId)` + assinatura P1363 de 64 bytes; o ficheiro de saída não acrescenta nada de assinável.

## 4. Fluxo e validações

1. **Arranque:** mostra versão da ferramenta e o seu SHA‑256 (conferido contra o registo da cerimónia); recusa correr se detetar rede ativa (opcional, só aviso — decisão de implementação).
2. **Carregar pedido:** valida formato e limites (§2); confere o SHA‑256 de transporte com o valor que o proprietário confirma.
3. **Validações por item (todas obrigatórias):**
   - GUIDs válidos e não vazios; `operationId`, `licenseId` e `accountId` distintos entre si e únicos no lote;
   - **ledger:** `operationId`/`licenseId` ainda não assinados; se já constam com os **mesmos** `accountId`/revisão, devolve `Signed` com a licença **já registada** (idempotência por reexecução) em vez de assinar de novo; se constam com dados diferentes, `Rejected: ledger-mismatch` e alerta;
   - **uma licença por conta:** um `accountId` já com `licenseId` diferente → `Rejected: account-has-license` (exige autorização expressa de reemissão, ADR‑0073 §7.4);
   - direitos/produto fixos (LifetimeLocal, `pocketvault`), revisão = 1;
   - limites de lote e de dia (§5).
4. **Resumo para aprovação:** o ecrã mostra n.º de pedidos, n.º aceites/rejeitados pela validação, `batchId` e, por item, `providerSessionId` e abreviatura de `accountId`. **Nada de emails ou nomes** (a ferramenta nem os tem).
5. **Conferência humana (obrigatória):** o proprietário confirma, no Dashboard Stripe, que cada `providerSessionId` é um pagamento Lifetime **concluído**, sem reembolso total nem disputa aberta (ADR‑0068 #5), e que o total de pedidos coincide com as vendas do período. Só então marca «aprovar lote» (por item ou todos). Itens não aprovados → `Rejected: rejected-by-operator`.
6. **Assinatura:** pede a passphrase (sem eco), decifra a privada **só em memória**, cria `ECDsa` P‑256 e assina cada licença aprovada com o mesmo algoritmo e codec existentes; confere cada assinatura com a pública correspondente ao `KeyId`; escreve o ledger e o ficheiro de saída **de forma atómica** (temporário + substituição); limpa memória e descarta o handle.
7. **Fim:** mostra contagens e o SHA‑256 do ficheiro de saída para o estafeta conferir.

Falhas (passphrase errada, ficheiro adulterado, ledger ilegível) terminam **sem gravar** saída nem ledger parcial.

## 5. Limites e proteções

| Limite | Valor de partida (a fixar pelo proprietário, ADR‑0073 §14.6) |
|---|---|
| Itens por lote | ≤ 100 (rejeita o lote inteiro acima disto, para travar uma exfiltração em massa por host comprometido) |
| Itens por dia (janela do ledger) | ≤ 200 |
| Tamanho do ficheiro de pedidos | ≤ 256 KiB |
| Tamanho de cada licença | ≤ 256 bytes (limite do PVLL) |
| Lotes de reemissão de emergência | Modo separado, ativado por flag explícita e confirmação dupla; sem o limite diário (ADR‑0073 §9) |

Outras proteções: um só `KeyId` ativo por execução; recusa chave que não seja P‑256 nomeada; sem rede, sem logs com dados sensíveis; a ferramenta não aceita chave em claro (só PKCS#8 cifrado); cópia do ledger na saída do lote para o proprietário arquivar.

## 6. Ledger (append‑only)

Ficheiro local, uma linha por licença assinada: `batchId, operationId, licenseId, accountId, revision, keyId, issuedAtUtc, sha256(licença), sessionDigest`. `sessionDigest` = SHA‑256 de `providerSessionId` (para ligar à conferência sem guardar o identificador cru). Cada linha leva o hash da linha anterior (cadeia simples) para detetar adulteração; **não** é prova forte contra quem controla a máquina. Fica no suporte offline com cópia no suporte de backup (ADR‑0073 §4.2). Não contém a licença completa, passphrase, chave ou dados de pagamento.

## 7. Importação no host (lado online)

Fora do assinador mas parte do desenho: o host valida cada licença de `results[]` antes de gravar — formato, produto/direitos, `KeyId` presente no **keyring do host**, assinatura válida, `LicenseId`/`AccountId` iguais aos da linha `Pending` — e só então passa a linha a `Signed`. Importa por rota administrativa autenticada (identidade de administrador separada, ADR‑0049), com auditoria; não existe rota pública. A entrega ao cliente é a rota autenticada existente, passando a devolver o blob guardado.

## 8. Dados e privacidade

Os GUIDs de conta são pseudónimos, não segredos, mas são dados pessoais para efeitos do RGPD se ligáveis à pessoa. A ferramenta só os vê para assinar e registar. Retenção do ledger: [ADR‑0073 §14.9](decisions/ADR-0073-custodia-da-chave-das-licencas-lifetime-local.md) e [Política de Privacidade](legal/politica-de-privacidade.md).

## 9. Reutilização do código existente

Reutilizar `LicenseEnvelopeCodec`, `LicenseGrant` e a lógica de `EcdsaLifetimeLicenseSigner` sem modificar o formato; novo projeto em `tools/` (precedente: `PocketVault.UpdateManifestSigner`), sem referência ao host Web nem a projetos de runtime Web. Nenhuma dependência nova prevista (System.Security.Cryptography do .NET). Se vier a ser necessária uma, regista‑se em `docs/dependencies.md` primeiro.

## 10. Trabalho que não está feito

Projeto `tools/PocketVault.LicenseSigner`, formato `.pvreq`/`.pvlic`, ledger, tabela de emissão e migração, rota de exportação de pedidos, rota de importação, alteração do endpoint de entrega para assíncrono, mensagens ao utilizador, testes do ADR‑0073 §12, cerimónia, composição da pública na release. Cada item exige a sua fase, backup e gates próprios.
