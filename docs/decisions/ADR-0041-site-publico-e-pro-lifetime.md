# ADR-0041 — Site público e licença Pro Lifetime

> **Histórico comercial revisto em 2026-10-11:** o novo pedido separa Lifetime Local sem Web de Pro Cloud com Web/sync. Ver [produto atual](../product.md) e [auditoria](../commercial-model-audit-2026-10-11.md). O corpo abaixo preserva a decisão anterior; não o usar como oferta comercial atual. Implementação nova aguarda aprovação do plano.

**Estado:** aceite pelo dono como modelo de produto em 2026-10-10. Site de apresentação criado; licença, bloqueios e pagamentos por implementar.

**Relacionadas:** ADR-0037, ADR-0038, ADR-0039 e ADR-0040.

## Contexto

O dono tem o domínio `pocketvault.org` e escolheu a MonsterASP para o site de apresentação da aplicação Windows local. Pretende rendimento pela venda de uma licença lifetime que desbloqueia funcionalidades. Aceitou um cofre básico grátis e que algumas funções atuais passem a Pro.

## Decisão

1. A página pública apresenta o Desktop local. O instalador e a compra ficam anunciados como «brevemente» até estarem prontos. O ZIP Alpha não é distribuído pela página.
2. O site é estático e separado de `PocketVault.Web`, com conteúdo PT-PT e inglês, modos claro/escuro e identidade azul/branca com o novo logótipo P oficial de `branding/`. A escolha deste alojamento não decide nem migra o alojamento do cofre Web.
3. **Grátis:** passwords, pesquisa, pastas, favoritos, gerador, importação CSV, segurança do cofre, clipboard, cópias de segurança/restauro e campo de notas de cada password.
4. **Pro Lifetime:** tudo de Grátis, mais a área própria de notas cifradas em Markdown e o cofre de documentos/ficheiros cifrados. Estas funções já existem no código, mas ainda não são condicionadas a uma licença.
5. O modelo é compra única. Preço, dispositivos, ativação, transferência, atualizações incluídas, emissão de licenças, reembolsos e pagamentos continuam por definir. Não se anuncia uma oferta definitiva antes dessas decisões.
6. Um problema de licença não pode impedir acesso às passwords, backups ou leitura/recuperação de conteúdo Pro já guardado. O modo de recuperação ainda precisa do seu desenho e verificação.
7. Mantêm-se os requisitos de lançamento do ADR-0038: achados críticos da revisão de segurança resolvidos, distribuição assinada, termos, privacidade e suporte antes de vender. `SECURITY.md` continua a restringir a Alpha a dados sintéticos.
8. Os bloqueios Pro serão introduzidos por casos de uso e numa decisão própria de licenciamento. Esta fase não muda a criptografia, o formato do cofre, o processo de desbloqueio nem a fronteira offline do Desktop.

## Consequências

A comparação no site descreve as versões previstas para o lançamento, não uma licença funcional hoje. Notas e Documentos permanecem acessíveis na Alpha atual.

A política de ativação tem de respeitar o propósito de usar o cofre localmente. Qualquer componente de rede de licenciamento requer desenho e revisão da fronteira já aceite; não se adiciona rede à aplicação por conveniência.

**Revisto pelo [ADR-0047](ADR-0047-acesso-web-exclusivo-pro.md), 2026-10-10:** acesso ao cofre Web e sincronização Desktop–Web passam a funcionalidades futuras exclusivas do Pro Lifetime. O enforcement de licença no servidor ainda precisa de implementação; a comparação pública continua a descrever o lançamento previsto.
