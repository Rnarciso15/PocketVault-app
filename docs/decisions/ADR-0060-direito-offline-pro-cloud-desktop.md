# ADR-0060 — Direito offline Pro Cloud no Desktop

**Estado:** aceite quanto à política de produto; implementação técnica pendente.
**Data:** 2026-10-24 · **Relacionadas:** ADR-0046, ADR-0047, ADR-0051, ADR-0056, ADR-0061.

## Contexto

O Desktop tem de continuar a abrir o cofre local sem conta ou servidor. Pro Cloud inclui funcionalidades Premium locais durante a subscrição, mas uma sessão offline não pode consultar o estado atual da subscrição. A licença Lifetime Local já tem um formato próprio, permanente e offline, PVLL/v1 (ADR-0051); não pode ser usada como prova de uma subscrição Cloud nem alterada para esse fim.

Em 2026-10-24, o proprietário escolheu uma janela fixa de sete dias após a última validação online bem-sucedida. Esta escolha define a política do produto, não demonstra que a autoridade, assinatura ou integração Desktop estejam implementadas.

## Decisão de produto

- O servidor é a autoridade da subscrição Pro Cloud. Depois de uma validação online bem-sucedida, o Desktop pode usar os direitos Premium locais com uma prova assinada cuja validade não ultrapassa sete dias desde essa validação.
- Se o prazo terminar sem nova validação, o Desktop continua a desbloquear o cofre local. Notas e Documentos locais existentes continuam disponíveis para consulta e exportação; criação e edição Premium ficam bloqueadas. Nenhum dado local é apagado.
- Sync Cloud também fica suspenso sem um direito Cloud válido. A fila local e conflitos cifrados são preservados; não são enviados até nova autorização.
- Ao restabelecer a ligação, uma subscrição ativa pode receber uma prova renovada e retomar os direitos/sync. Se a subscrição estiver expirada, cancelada no termo pago ou não puder ser validada, mantém-se o comportamento local de leitura/exportação e a negação de sync. Uma licença Lifetime Local válida continua a conceder o seu direito local independentemente da subscrição Cloud.
- A password mestra, a chave do cofre e plaintext nunca são enviados para validar ou renovar o entitlement. O desbloqueio local não chama a rede.
- O cliente não concede direitos através de uma flag ou dado não assinado. A chave privada de assinatura permanece na autoridade Cloud; o Desktop recebe apenas uma chave pública confiável por uma release/configuração aprovada.

## Direção técnica e limites

A prova de subscrição deverá ter formato/versionamento próprio e separação de domínio em relação a PVLL/v1. Incluirá a identidade do produto, direito Pro Cloud, instante de emissão/última validação e expiração, e será assinada pela autoridade. O Desktop verifica assinatura, limites e validade no limite de autorização de Application; a validade do token não deve ser consultada durante `VaultSessionManager.UnlockAsync`. O detalhe do formato, algoritmo/key ID, endpoint, armazenamento/rotação de chaves, associação à conta/dispositivo e tratamento de respostas repetidas requer especificação técnica e revisão de segurança antes de implementação.

**Limite de relógio:** uma assinatura autentica o prazo contido na prova, mas o computador offline controla o relógio usado pelo cliente para comparar com a expiração. Sem uma fonte de tempo confiável ou mecanismo anti-rollback revisto, alterar o relógio pode prolongar a janela. A implementação não pode prometer resistência absoluta a essa manipulação. Qualquer mitigação deve ser analisada sem introduzir dependência de rede no unlock, proteção machine-bound do cofre ou verificações permanentes intrusivas.

O prazo de sete dias começa na última validação online bem-sucedida, não em cada arranque. O cliente não deve renovar localmente o token nem deslocar a data de validade. Uma renovação requer resposta válida do servidor. Indisponibilidade de assinatura/chave não converte a prova em direito.

## Não abrangido

Esta ADR não define preço, renovação, período de recuperação Web, retenção de dados Cloud, faturação, transferência de licença, recuperação de conta, algoritmo/serialização final do novo token ou chaves de produção. Não altera o formato do cofre, a política Lifetime, o MFA, o protocolo de autenticação da conta nem as rotas de sync. Não autoriza emissão de chaves/licenças reais, alteração de produção ou publicação.

## Estado de implementação

À data desta decisão, o Desktop compõe um keyring Lifetime vazio; `LocalLicenseService` só concede Lifetime Local e não recebe entitlement Cloud. O fluxo de conta/subscrição não está ligado aos comandos WPF de escrita. Por isso, este comportamento permanece por implementar e validar com provas/chaves sintéticas antes de qualquer integração operacional. A limitação de relógio e o desenho técnico são gates de segurança para a fase de implementação.

## Revisão técnica — 2026-10-24

Foi criada a [especificação proposta PVCE/v1](../licensing-pvce-v1-spec-2026-10-24.md), sem congelar contrato nem autorizar emissão. Recomenda ECDSA P-256/SHA-256/P1363 com chave Cloud distinta, codificação binária canónica, account binding e estado temporal best-effort com pedido de revalidação perante recuo observável. A especificação documenta replay/cópia e os limites de snapshot/admin.

Uma revisão independente read-only do checkout principal encontrou gate de subscrição ausente nas rotas Cloud sync/records e autoridade de subscrição/emissão não estabelecida. Em decisões posteriores de 2026-10-24, o proprietário aprovou explicitamente anti-rollback best-effort e account binding sem device binding/limites; cópia entre instalações da mesma conta é aceite. A auditoria documental da [consolidação](../pro-cloud-consolidation-2026-10-24.md) verificou que uma worktree B1 posterior contém guards centralizados por operação, mas a composição usa `NoCloudEntitlementSource` e o WIP não está integrado. Portanto, não afirmar ausência universal de guards nem disponibilidade operacional: no checkout principal o gate permanece ausente; na B1 WIP os guards fail-closed existem sem autoridade real. Billing, emissão PVCE, rotação de chaves, autenticação inicial Desktop e recuperação multidispositivo continuam pendentes.
