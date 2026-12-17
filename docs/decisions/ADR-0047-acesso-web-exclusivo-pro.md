# ADR-0047 — Acesso ao cofre Web exclusivo do Pro

> **Emenda de âmbito, 2026-10-22:** o serviço Web/sync e o modo Cloud da extensão continuam reservados a Pro Cloud ativo. Foi aprovada a direção de extensão local básica para Free/Lifetime, ligada ao Desktop e independente da Internet; não concede acesso remoto nem enfraquece a autorização alojada. [Decisão atual](../commercial-and-extension-decisions-2026-10-22.md). A ponte ainda não existe; transporte/IPC/instalação precisam de revisão própria, sem exceção implícita ao Registry.

> **Histórico comercial revisto em 2026-10-11:** o novo pedido separa Lifetime Local sem Web de Pro Cloud com Web/sync. Ver [produto atual](../product.md) e [auditoria](../commercial-model-audit-2026-10-11.md). O corpo abaixo preserva a decisão anterior; não o usar como oferta comercial atual. Implementação nova aguarda aprovação do plano.

> **Implementação parcial B1, 2026-10-24:** a autorização Cloud agora avalia direitos server-side por pedido, fail-closed, com quota lógica e janela Web provisória de leitura/exportação após expiração; a fonte de direitos real continua ausente, portanto nenhuma conta recebe acesso Pro na composição atual. Catálogo/preço não concedem entitlement. Extensão Cloud requer direito ativo/membership autorizada, mas a validação autenticada Chrome/Edge continua pendente. Ver [relatório B1](../cloud-rights-quota-phase-b1-2026-10-24.md).

**Estado:** aceite como decisão de produto; enforcement pendente. **Data:** 2026-10-10.

Complementa ADR-0041 e ADR-0046. Substitui a exclusão anterior do serviço Web/sync da oferta Pro no ADR-0041, por pedido explícito do proprietário.

## Decisão

- Grátis: cofre Desktop local com as funcionalidades já definidas, sem acesso ao cofre Web ou sincronização com o serviço alojado.
- Pro Lifetime: funcionalidades Grátis, área de notas Markdown, documentos cifrados e acesso ao cofre Web com sincronização Desktop–Web.
- O site de apresentação, comparação e futuro download do Desktop Grátis continuam públicos. «Web exclusivo Pro» refere-se ao serviço do cofre.
- Pro não elimina os requisitos de conta, autenticação, autorização por cofre/dispositivo, backup/restauro ou revisão de segurança.

## Implementação necessária

A autoridade do direito Pro tem de estar no servidor. Uma flag no browser/Desktop, esconder o link ou um token de sessão válido não provam licença. Quando o licenciamento existir, o servidor exige autenticação e direito Pro válido para a interface do cofre Web e APIs do serviço, incluindo sync Desktop e acesso da extensão ao serviço alojado. Conta autenticada sem direito Pro não recebe acesso aos dados do cofre. Rotas públicas de apresentação/autenticação e futuro licenciamento têm contratos próprios.

Desktop Grátis continua funcional offline. Negação de acesso remoto não apaga o cofre local, backups ou a fila de alterações ainda não enviadas. Leitura e recuperação locais de dados existentes continuam possíveis. Recuperação de dados que só existam no serviço alojado exige um fluxo próprio a definir, sem conceder automaticamente acesso normal ao cofre Web sem Pro.

O mecanismo de emissão, ativação, revogação e validação da licença ainda não existe. Esta decisão não simula um direito Pro nem altera bases de dados/deployments para bloquear utilizadores existentes. O enforcement é requisito de lançamento do serviço Pro e está no backlog de licenciamento.

## Comunicação e pendentes

Site PT/EN e matriz de funcionalidades apresentam o acesso Web/sync como funcionalidade futura Pro. Mantém-se «brevemente», sem cobrança ou download público da Alpha. Preço, dispositivos, atualizações e condições do serviço alojado (disponibilidade, retenção e limites) continuam por definir; não prometer alojamento ilimitado/perpétuo a partir da expressão Lifetime.

Criptografia, formatos do cofre e escolha Cloudflare/MonsterASP não mudam. O MSI atual continua pré-lançamento, sem enforcement Pro e sem aprovação para dados reais.
