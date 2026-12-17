# ADR-0046 — Desktop local, Web sincronizada e alojamento por escolher

**Estado:** aceite pelo proprietário em 2026-10-10, nesta sessão. Esta é a direção atual; não afirma que a sincronização consolidada esteja validada.


> **Emenda de destino — 2026-10-17:** o ponto 3 sobre alojamento por escolher foi substituído pela decisão específica [ADR-0052](ADR-0052-monsterasp-sqlserver-target.md): MonsterASP.NET + SQL Server é o destino futuro; implementação atual segue PostgreSQL/Npgsql e não houve migração. As restantes decisões deste ADR mantêm-se. Esta emenda não autoriza deployment nem escrita em produção.

## Decisão

1. Desktop Windows simples, com cofre cifrado localmente e uso local sem dependência da disponibilidade do alojamento.
2. Versão Web alojada e sincronizada com o Desktop. Ambas fazem parte do produto; sincronização passa a ser a próxima prioridade de desenvolvimento.
3. **Histórico, substituído em 2026-10-17 pelo ADR-0052:** Cloudflare ou MonsterASP aguardavam escolha. A direção atual é MonsterASP.NET + SQL Server, sujeita a compatibilidade e migração próprias antes de deployment.
4. G4, Tailscale e VPN deixam de ser requisitos do produto. Os runbooks existentes descrevem uma instalação anterior e não obrigam a reutilizá-la. Esta fase não desliga nem migra serviços ou dados existentes.
5. Preservam-se cifragem, fronteiras de chaves, isolamento por conta, backups, CAS/idempotência/tombstones e os gates de escrita Production. O transporte de sync continua separado das regras e da criptografia do cofre.
6. Política de conflitos, ligação da conta ao cofre local, protocolo de sync, autenticação e comportamento de recuperação precisam de uma implementação e validação explícitas. Não tratar o código preparatório como sincronização concluída.
7. Site público com marca P azul, PT/EN, claro/escuro e «brevemente». Mantém-se a divisão Grátis/Pro Lifetime do ADR-0041; esta decisão não adiciona sync ao plano pago nem decide preço.
8. Master é o ponto de entrada de desenvolvimento. Integrar o trabalho pendente compatível, preservar história e remover branches já consolidadas. Não usar a existência de uma branch antiga como direção de produto.

## Precedência

Substitui pressupostos de alojamento obrigatório no G4/VPN dos ADR-0036, ADR-0039 e ADR-0040, a direção exclusivamente cloud-first do documento `ADR-0037-clientes-de-primeira-classe-do-servidor.md` e a classificação de sync como trabalho sem prioridade nos resumos anteriores. Não revoga invariantes técnicas de segurança nem gates operacionais desses documentos. Os dois documentos históricos numerados ADR-0037 mantêm os nomes para preservar ligações; consultar títulos e esta emenda ao interpretar a história.

## Consequências

Não é necessário escolher o fornecedor para continuar o desenvolvimento do produto. A aplicação local e a Web já existem; a ligação entre ambas ainda é trabalho a executar. Integração em master não equivale a release, publicação, migração ou autorização para usar dados reais na Alpha.
