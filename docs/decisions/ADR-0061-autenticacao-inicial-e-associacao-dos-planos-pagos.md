# ADR-0061 — Autenticação inicial e associação dos planos pagos

**Estado:** decisão de produto aceite; desenho de integração/migração e implementação pendentes.
**Data:** 2026-10-24 · **Relacionadas:** ADR-0040, ADR-0046, ADR-0047, ADR-0051, ADR-0053, ADR-0055 (ambos os ficheiros), ADR-0056 e ADR-0060.

> **Precedência atual — 2026-11-14:** a ADR-0062 substitui o ponto 1 apenas para a primeira utilização de instalações novas, incluindo Free. As restantes decisões desta ADR permanecem em vigor; utilizadores de versões anteriores podem adiar a associação à conta.

## Contexto

Os direitos comerciais precisam de uma identidade para compra, recuperação de conta, associação de licenças e isolamento Cloud. O cofre Desktop, por outro lado, tem de continuar a abrir localmente e offline. A aplicação já possui PVLL/v1 para Lifetime Local; a política Pro Cloud está em ADR-0060/PVCE; a infraestrutura de contas e direitos Cloud está distribuída por fases/worktrees ainda não integradas. A decisão separa autenticação da conta, associação comercial e desbloqueio criptográfico do cofre.

## Decisão de produto

1. **Free:** pode ser usado sem criar conta e sem autenticação online.
2. **Lifetime Local, Pro Cloud e Family:** exigem conta PocketVault e autenticação online inicial para ativar/associar o direito comercial. Essa autenticação não torna a rede necessária para desbloquear o cofre.
3. **Lifetime Local:** depois da ativação inicial, concede direitos permanentes locais por prova PVLL/v1 assinada válida, offline. Preservar o formato PVLL/v1 e a compatibilidade; não alterar contrato ou introduzir migração até avaliar provas já emitidas, importação/restauro, mudança de conta e reativação em nova instalação. O estado atual não demonstra licenças comerciais reais nem chave pública de release.
4. **Pro Cloud:** direitos Premium locais offline até `min(validatedAtUtc + 7 dias, paidThroughUtc)`, usando prova separada PVCE/v1. Só validação autenticada e criptograficamente válida renova o prazo. A autorização de sync continua a ser reavaliada pelo servidor em cada operação. Após expirar, unlock, leitura/exportação locais e Lifetime permanecem; escrita Premium Cloud e sync suspendem, sem eliminar conteúdo/fila/conflitos.
5. **Conta e dispositivos:** os direitos pagos são associados a um `accountId` estável, derivado pela autoridade da sessão autenticada, nunca fornecido pelo cliente na emissão. Não existe limite comercial inicial de dispositivos/instalações/sessões nem device binding obrigatório. Cópia de prova PVCE entre instalações da mesma conta é limitação aceite nesta versão. PVCE não é credencial bearer, de conta ou de sync. Revogação de credenciais de autenticação continua possível por segurança, sem criar quotas comerciais de dispositivos.
6. **Family:** cada membro usa conta individual e recebe autorização através de membership explícita. Family não implica partilha automática de cofres, chaves, documentos ou acesso cruzado. Quota familiar é um direito agregado distinto da membership e ainda requer ledger/reservas autoritativos; partilha criptográfica continua sujeita a ADR próprio, revisão, backup/migração versionada e testes de compatibilidade.
7. **Novo dispositivo Cloud:** após autenticação da conta e autorização/membership, o cliente pode recuperar para armazenamento local o ciphertext autorizado (incluindo snapshot/header e documentos cifrados), mantendo a chave e a decifragem no cliente. Password mestra, chave privada do cofre e plaintext nunca são enviados ao servidor. A autenticação da conta é distinta do unlock local.
8. **Pagamentos:** direitos vêm do estado persistido e reconciliado da autoridade Cloud, nunca do catálogo, redirect de sucesso, claim, flag ou pedido do cliente. Falha/desconhecimento da fonte não concede operações Cloud.

## Consequências e limites

- A password da conta/MFA/passkey prova a identidade da conta; não é a password mestra e não abre nem deriva o cofre.
- A ativação online é requisito de negócio para associar um plano pago. Depois disso, PVLL mantém uso Lifetime offline e PVCE tem janela limitada. Não introduzir chamada de rede em `VaultSessionManager.UnlockAsync`.
- Conta no payload assinado não prova, por si, que o utilizador autenticado controla a conta. O endpoint de ativação/renovação deriva o account ID da sessão validada. A cópia local aprovada não é tratada como autenticação Cloud.
- O protocolo existente de registo de Desktop usa atualmente TOTP e `vaultId`; precisa de ser integrado/revisto para cumprir o fluxo de conta, membership, entitlement e recuperação multidispositivo. Credenciais de sessão/token e sua expiração são controles de segurança, não limites comerciais de dispositivos.
- A recuperação de ciphertext no novo dispositivo tem de preservar a identidade/ownership do vault, CAS, idempotência, tombstones e conflitos. O cliente grava o estado local através de `AppDataVaultPaths`; o modelo criptográfico do cofre não muda nesta ADR.
- A janela offline best-effort de relógio está aceite conforme ADR-0060: UTC e monotónico durante o processo, watermark persistente, deteção de recuo observável e pedido de revalidação, sem alegar resistência a administrador/restauro/modificação do executável. Cofre e Lifetime não são bloqueados por suspeita temporal Cloud.

## Dependências e políticas ainda pendentes

Não ligar planos pagos operacionalmente até haver: fonte persistente e autoritativa de subscrição/membership; eventos de pagamento autenticados, idempotentes e reconciliados; política explícita para pagamento pendente/falhado, cancelamento, reembolso, disputa e revogação (incluindo até quando uma PVCE emitida continua válida offline); emissão de prova e custódia/rotação de chaves Cloud; integração de autenticação/ativação Desktop; recuperação de ciphertext testada num dispositivo novo; Family membership/quota; autorização server-side em todas as rotas e suites de integração; validação operacional e plano de migração aprovado. `active` do fornecedor isoladamente não basta para calcular `paidThroughUtc`.

Preservar PVLL/v1 e dados existentes. Antes de qualquer alteração a contrato, criar inventário de estados/licenças existentes, estratégia de compatibilidade/reativação e migração reversível se necessária; não inventar migração quando nenhuma prova real existir. Nenhuma chave de produção, cobrança, webhook live, migração de produção, publicação ou deploy é autorizado por esta ADR.

## Implementação observada em 2026-10-24

Ver [consolidação e auditoria read-only](../pro-cloud-consolidation-2026-10-24.md). No checkout principal a UI local PVLL só importa e verifica uma prova e o keyring de release está vazio; não existe autenticação de conta paga Desktop. A worktree `cloud-rights-quota` contém guards centralizados de entitlement nos seus ficheiros modificados, mas a composição usa `NoCloudEntitlementSource`, que nega acesso por omissão; a fase permanece WIP e não integrada. Existe apenas checkout Stripe test-only de pagamento único, sem subscrição/webhook/autoridade comercial. A decisão não declara disponibilidade, validação operacional ou compatibilidade de migração.
