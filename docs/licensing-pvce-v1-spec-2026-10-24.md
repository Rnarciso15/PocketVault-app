  # Especificação proposta — PVCE/v1

  **Estado:** formato/protocolo ainda propostos; decisões de conta, dispositivos e anti-rollback aprovadas em 2026-10-24; integração operacional não aprovada.
  **Data:** 2026-10-24 · **Base de produto:** ADR-0060.
  **Revisão independente:** `pvce_security_review`, read-only, 2026-10-24.

  ## Política confirmada

  O direito local Pro Cloud dura até `min(validatedAt + 7 dias, paidThroughUtc)`. Só uma resposta validada pela autoridade Cloud pode renovar o prazo. Depois da expiração, o Desktop continua a desbloquear o cofre e permite ler/exportar notas e documentos já existentes; escrita Premium e sync ficam suspensas. Filas e conflitos cifrados são preservados. Lifetime Local mantém direitos próprios. Uma falha de rede não equivale a subscrição expirada.

  A nova [ADR-0061](decisions/ADR-0061-autenticacao-inicial-e-associacao-dos-planos-pagos.md) aprova autenticação online inicial para planos pagos, sem requisito de rede no unlock. Free continua sem conta. PVCE usa somente `accountId` estável derivado da sessão autenticada; não há device binding nem limite comercial de dispositivos. Cópia entre instalações da mesma conta é limitação aceite. Autenticação inicial, prova de direito e credencial de sync continuam contratos separados.

  ## Desenho criptográfico proposto

  PVCE é um formato autónomo; não reutiliza envelope, chave ou parser PVLL/v1 nem chaves de Auto-Update.

  - Assinatura proposta: ECDSA P-256, SHA-256, assinatura IEEE P1363 de 64 bytes, através das APIs .NET existentes. O algoritmo não é selecionável pelo payload.
  - Codificação proposta: binário canónico de comprimento limitado, sem campos opcionais nem extensões ignoradas. Ordem e tipos: magic `PVCE` (4 bytes), versão (uint8 `1`), comprimento total (uint16 big-endian), comprimento do issuer ID (uint8) e bytes ASCII, comprimento do key ID (uint8) e bytes ASCII, product ID constante `PocketVault` e audience constante `PocketVault.Desktop` (UTF-8 com comprimentos uint8; valores exatos), account ID UUID em 16 bytes RFC 4122, rights bitmask (uint32 big-endian) exato para `ProCloudLocalPremium`, `issuedAtUtc`, `validatedAtUtc`, `paidThroughUtc`, `expiresAtUtc` (cada um int64 big-endian de segundos Unix UTC), assinatura de 64 bytes no fim. Comprimento total máximo proposto: 512 bytes; issuer/key ID limitados a 64 bytes cada, caracteres ASCII `[A-Za-z0-9._-]`; recusar campos duplicados, trailing bytes, bitmask desconhecido, UUID vazio, datas fora do intervalo representável e codificação não canónica.
  - A assinatura cobre todos os bytes canónicos anteriores à assinatura, precedidos pelo contexto `PocketVault.CloudEntitlement.v1\0`. O contexto separa este uso de PVLL e de outras assinaturas.
  - O verificador confia apenas num keyring público provisionado pela composição/release, indexado por `(issuerId,keyId)` e limitado em tamanho. O ficheiro da prova nunca fornece chaves. Chave desconhecida, emissor/audience/produto errados, direitos extras ou assinatura inválida negam somente direitos Cloud.
  - O servidor calcula account, direitos, instante de validação, paid-through e expiração a partir de estado de subscrição autoritativo; nenhum desses campos vem do pedido do cliente. `expiresAtUtc` tem de ser exatamente `min(validatedAtUtc + 7 dias, paidThroughUtc)`. `issuedAtUtc` não pode anteceder a validação; tolerâncias só podem acomodar latência de transporte, não aumentar a validade.
  - A resposta online precisa de estar autenticada na sessão da conta e ligada ao account ID já autenticado. O cliente só persiste a prova depois de verificar toda a resposta. HTTP 5xx, timeout, cancelamento, resposta parcial, assinatura desconhecida ou inconsistência não atualizam `validatedAtUtc` nem renovam o direito.

  O desenho binário evita uma dependência nova para canonicalização JSON. Antes de implementação, um ADR deve congelar os bytes exatos, intervalos temporais, limites, códigos de erro não sensíveis e vetores de interoperabilidade. Não gerar chave de produção nesta fase.

  ## Repetição, estado local e rotação

  Provas assinadas são copiáveis e repetíveis enquanto válidas. O servidor deve autenticar cada refresh, aplicar subscrição paga e autorização Cloud em cada operação, e nunca tratar PVCE como credencial de sync. O cliente deve associar a prova à conta autenticada e impedir que uma prova de outra conta seja usada no contexto selecionado. Uma prova antiga recebida após uma renovação não substitui uma prova mais recente conhecida; comparação usa `validatedAtUtc` e, se houver emissão concorrente, uma revisão monotónica fornecida pela autoridade terá de ser acrescentada ao formato antes do congelamento. Sem essa revisão, respostas concorrentes exigem serialização de refresh no cliente.

  Proposta de armazenamento: um único snapshot atómico por conta, sob `AppDataVaultPaths`, com os bytes assinados e um estado temporal auxiliar. O store revalida a assinatura em cada leitura. O auxiliar guarda o maior UTC observado, a identidade/hash da prova e estado de confiança; proteção DPAPI CurrentUser pode restringir adulteração casual/por outros utilizadores, mas não torna o estado inviolável perante o dono/admin nem protege contra cópia de snapshot antigo. Nada disto protege nem altera o cofre.

  Proposta de rotação: IDs de chave distintos por ambiente/autoridade, sobreposição limitada durante rollout e retenção pública para verificar provas já emitidas até expirarem. Compromisso exige remoção da chave comprometida em nova release e eventual revogação online; cliente offline não pode receber revogação imediata. Keyring confiável permanece fora do payload e das preferências do utilizador.

  ## Conta e dispositivo — decisão aprovada; integração pendente

  O servidor deriva `accountId` da sessão autenticada e ignora qualquer Account ID que o cliente tente escolher. O cliente compara a conta da prova com a conta autenticada/contexto local selecionado. O proprietário aprovou account binding sem device binding, limite comercial de dispositivos ou sessões simultâneas; copiar PVCE entre instalações da mesma conta é aceite. Essa cópia nunca autentica a conta nem substitui Desktop bearer, cookie, membership ou autorização por operação. Nenhuma impressão digital de hardware, segredo de instalação, ativação individual ou revogação por contagem é introduzida.

  ## Relógio e anti-rollback — garantias e limites

  Durante um processo, comparar UTC com a âncora UTC guardada no início e tempo monotónico decorrido; salto para trás superior à tolerância configurada marca relógio suspeito. Persistir o maior UTC observado e comparar no arranque; recuo material força revalidação online para direitos Cloud, sem impedir unlock nem direitos Lifetime. Fusos horários não importam porque o cálculo é UTC; tolerância pequena cobre correções normais.

  Essa política deteta mudanças comuns de relógio, incluindo algumas entre reinícios, mas **não garante** os sete dias contra o proprietário/admin: restauração conjunta de prova e estado antigos, snapshot da máquina, rollback do perfil, modificação do executável ou manipulação do relógio podem contorná-la. Stopwatch/TickCount só ajudam durante uma execução. DPAPI/ACL protegem contra alguns atacantes locais, não contra o titular do mesmo perfil/admin nem contra restauração de estado. Sem relógio confiável de hardware/rede não existe uma contagem inviolável entre reinícios offline.

  Alternativas consideradas: (A) aceitar sete dias como janela comercial best-effort contra alterações casuais; (B) bloquear direitos Premium locais assim que houver sinal de rollback e pedir rede, mantendo dados acessíveis; (C) exigir fonte externa confiável sempre disponível ou equipamento confiável. O proprietário aprovou A+B: detetar recuos observáveis e pedir revalidação, sem serviço permanente, driver ou hardware; documentar que restaurar snapshot pode contornar. Não se anuncia resistência absoluta.

  ## Lacunas bloqueadoras observadas

  1. **Autorização Cloud do checkout principal:** as rotas de records, content e sync nesta base ainda usam autenticação/ownership sem entitlement comercial. A worktree B1 contém guards centralizados por credencial/operação em records, documentos/blocos, snapshots/réplica, inicialização e extensão; esta alteração está em WIP, não integrada. A composição B1 usa `NoCloudEntitlementSource`, que nega todos os acessos por omissão. Assim, há desenho/guards fail-closed em worktree, não direito Cloud operacional.
  2. **Autoridade de subscrição:** o catálogo comercial calcula ofertas/preços, mas não existe fonte runtime persistente de status/paid-through ligada a eventos de pagamento confirmados. A worktree `stripe-checkout-test` tem checkout de teste de pagamento único, sem subscrição/webhook/ledger. Sem autoridade e emissão server-side não há PVCE legítima.
  3. **Integração e ownership:** `cloud-rights-quota` e `customer-accounts` têm 31 caminhos alterados em comum e ambas estão sujas; nenhum owner explícito foi associado pela ferramenta de threads à worktree B1. `sync-recovery-license` está limpa e contém apenas enforcement Lifetime de snapshot recovery. `stripe-checkout-test` está limpa e isolada. Não foram anexadas nem modificadas worktrees alheias.
  4. **Replay:** a reutilização da prova copiada entre instalações da mesma conta foi expressamente aceite. Prova não autentica a conta e não pode ser usada como bearer de sync; o servidor continua a autorizar cada pedido.
  5. **Relógio:** best-effort foi aceite; a política pode detectar recuos observáveis e solicitar rede, mas snapshots/admin/modificação do executável podem contorná-la. É risco residual, não requisito de segurança absoluta.
  6. **Ativação paga/novo Desktop:** login Web existe, mas não há cliente de conta/ativação paga no Desktop. Registo sync atual usa TOTP + `vaultId`, sem demonstrar o fluxo integral de conta/membership e recuperação de ciphertext num novo dispositivo.

  ## Revisão independente

  A revisão independente anterior, feita sobre o checkout principal, encontrou ausência de gate server-side. Esta auditoria documental posterior distingue essa base dos guards em B1 WIP: estes cobrem rotas e negam quando a fonte falta, mas usam `NoCloudEntitlementSource`; não estão integrados com billing. O formato/emissão PVCE, rotação/custódia, política de pagamentos e onboarding Desktop continuam pendentes. A decisão de cópia same-account e anti-rollback best-effort foi aprovada pelo proprietário. Nenhuma nova revisão independente de código foi executada nesta consolidação.

  ## Critério para retomar implementação

  Seguir a ordem de integração, testes, riscos e dependências em [consolidação 2026-10-24](pro-cloud-consolidation-2026-10-24.md). Decisões de dispositivo e anti-rollback estão fechadas; continuam gates: integrar account foundation e B1 com os owners, criar autoridade persistente/reconciliada de pagamentos, aprovar refund/dispute/revocation, congelar vetores/rotação PVCE, ligar auth Desktop/ativação, testar recuperação cifrada num novo dispositivo e validar as rotas directas. Unlock permanece offline. Não ligar live billing, chaves de produção, migration ou deployment nesta fase.
