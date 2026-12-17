# ADR-0097 — Direito Cloud real derivado do estado persistido da conta (G-WIRE) (2026-11-18)

Estado: **aceite** pelo proprietário em 2026-11-18 (decisão direta); implementada localmente em 2026-11-24, sem push, deploy, migração nem alteração a Production. Fecha o gate G-WIRE dos documentos [commercial-stripe-lifecycle](../commercial-stripe-lifecycle-2026-11-05.md) e [auth-fase1-5-homologacao](../auth-fase1-5-homologacao-2026-11-06.md). Não altera criptografia, formato do cofre, KDF, envelopes nem esquema SQL.

## Contexto

O `Program.cs` registava `NoCloudEntitlementSource` incondicionalmente. Todas as rotas `/api/vault*` passam por `CloudAccessAuthorization`, que negava Cloud (403) a qualquer conta, por isso nem Pro Cloud, nem Família, nem Lifetime Local abriam o cofre Web ou a sincronização, mesmo com subscrição Stripe Sandbox válida. O estado correto já existia: `AccountEntitlementResolver` (Web.Application) deriva Pro Cloud, Família e as janelas de recuperação do estado persistido (subscrição reconciliada, suspensões por disputa, pertença à Família), mas não estava ligado ao gate.

## Decisão

1. **Fonte real: `AccountCloudEntitlementSource`** (`ICloudEntitlementSource`, Web.Application/Commercial) sobre o `AccountEntitlementResolver`. A conta chega sempre validada do cookie ou do bearer (nunca do corpo, de flag, de catálogo ou de plano apresentado). O catálogo só fornece a quota base; nunca concede direitos.
2. **Condição de ligação** (`CloudEntitlementComposition.UsesAccountRights`): SQL (`ConnectionStrings:PocketVaultAuth`) **e** Stripe Sandbox ativos, exatamente a condição que já protege o registo académico (`AcademicRegistrationSetting.PrerequisitesPresent`, ADR-0092 adenda de 2026-11-17). Em qualquer outra configuração mantém-se `NoCloudEntitlementSource`. Se o resolvedor não estiver registado, a fonte cai para `NoCloudEntitlementSource` (fecha em vez de abrir).
3. **Regras de acesso** (ADR-0083, ADR-0086):
   - Período Pro Cloud pago e não suspenso (ou pool Família ativa para titular e membros): leitura, escrita e sync (Web, Desktop e extensão conforme as regras de credencial existentes). O direito segue o **período efetivamente pago**, não o estado Stripe (cancelamento agendado, pagamento em atraso e `unpaid` mantêm o período já pago).
   - Disputa aberta ou perdida: tudo fechado, inclusive leituras e exportação (ADR-0083 ruling 1); ganha repõe. Reembolso só abre revisão e não retira nada; «Terminar direito» (Pro ou Família) revoga e não deixa janela ao titular.
   - **Janela de recuperação de 30 dias** (novo estado `CloudEntitlementStatus.ReadOnlyRecovery`): depois do fim do período pago, ou do fim da pertença à Família (saída, remoção, dissolução, «Terminar direito» da Família, ADR-0086 R-20), a **Web (cookie)** pode ler e exportar; sync, escrita, Desktop e extensão ficam fechados. Antes só existia como indicador na vista de direitos; passa a ser aplicada no gate.
   - Lifetime Local nunca concede Cloud (nem sozinho nem a seguir a outro estado).
   - Falha de leitura (SQL, catálogo em falta) falha fechada (`Unavailable`/sem quota); o `CloudEntitlementService` continua a avaliar o período no seu relógio.
4. **Gate de escrita de Production intacto.** `Vault:WritesEnabled` (e, a montante, o gate de backup) continua a decidir o mapeamento das rotas de escrita. Descoberta e correção desta fase: `POST /api/vault(s)/…/initialize` (criação do cabeçalho do cofre) está sempre mapeado e antes só era inalcançável por o direito estar fechado; passa a consultar `VaultWritesGate` (a mesma comporta, calculada no arranque) e devolve 503 com a comporta fechada. Sem este passo, uma subscrição ativa criaria cabeçalhos em Production sem o gate de backup.
5. Produção real continua fora de âmbito: o Sandbox só se ativa em Production com `PocketVault:Deployment:Mode=Academic` explícito (ADR-0092); sem chaves live, sem faturação real.

## Alternativas

- Ligar sempre o resolvedor quando há SQL: recusado; sem Stripe Sandbox o estado comercial não é alimentado e abrir por «existe SQL» seria abrir sem autoridade.
- Estado novo só para a janela (nova coluna, migração): desnecessário; o resolvedor já calcula a janela. Acrescentou-se só um valor de enumeração em memória.
- Deixar o `initialize` como estava: recusado (ponto 4).

## Consequências e limites

- Cada pedido autorizado custa as leituras do resolvedor (subscrição, concessão Lifetime, catálogo, Família, fim de pertença); sem cache, por não aceitar estado desatualizado perante disputas. Medição de desempenho não feita.
- A janela de recuperação da Web depende de os endpoints de leitura não terem efeitos laterais (verificado: listagens, leitura de registos, réplica, documentos, `GET initialize`).
- Sem Stripe real, sem SQL alojado, sem validação em Production (o `Program` em Production exige artefactos publicados: cliente Vite e site; os testes cobrem Production por configuração, não por arranque).
- Contas em integração (plano escolhido, pagamento por confirmar) continuam retidas pela barreira de onboarding do middleware (403 fora de `/api/auth`, checkout e onboarding), anterior e independente deste ADR; o direito Cloud só existe depois de o pagamento o ativar.
- Evidência: `RealCloudEntitlementHttpTests`, `RealCloudEntitlementProductionGateTests`, `RealCloudEntitlementKestrelEndToEndTests` (Web.IntegrationTests) e `AccountCloudEntitlementSourceTests` (UnitTests); ver `docs/current-status.md`.
