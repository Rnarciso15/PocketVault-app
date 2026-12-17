# ADR-0044 — Dados reais e distribuição pública

> **Adenda — distribuição gratuita do instalador Windows, 2026-10-21:** para o instalador PocketVault Windows distribuído pelo site, Authenticode comercial deixa de ser um gate técnico obrigatório. O instalador será unsigned; o SmartScreen poderá avisar. Não usar certificados autoassinados nem contornar avisos. O gate de integridade exige SHA-256, metadados de build e testes de ciclo de vida em ambiente descartável. Esta adenda não declara o Desktop pronto para dados reais nem remove os restantes gates de segurança/produção desta ADR. A distribuição pública permanece manual e depende de autorização do proprietário. O estado de preparação, limitações e evidência runtime ficam registados em [desktop-installation.md](../desktop-installation.md).

> **Exceção limitada — beta para teste do proprietário, 2026-10-22:** por pedido explícito do proprietário, o instalador `0.5.3` foi publicado como prerelease público `v0.5.3-beta.1` em `Rnarciso15/PocketVault-Downloads`, com SHA-256 e metadados. A autorização abrange apenas esta versão beta para teste; não a declara release estável, não aprova dados reais nem substitui os ensaios de ciclo de vida em VM descartável. O proprietário testará no seu computador. A landing source foi atualizada, mas não foi possível publicar o site estático: o domínio oficial não resolve e o host MonsterASP disponível é a aplicação Web.

> **Exceção limitada — beta para teste do proprietário, 2026-10-22:** por pedido explícito do proprietário, o setup x64 `0.5.3` unsigned foi disponibilizado como prerelease público `v0.5.3-beta.1` em `Rnarciso15/PocketVault-Downloads`, acompanhado por SHA-256 e metadados. Isto autoriza somente esta beta de teste; não a declara release estável, não aprova utilização com passwords reais nem substitui os testes de instalação/atualização/desinstalação numa VM. O proprietário testará a instalação no seu computador. O source do CTA foi atualizado, mas a publicação do site continua pendente de DNS e host confirmados.

**Estado:** aceite · **Data:** 2026-10-04 · **Relacionadas:** ADR-0037, ADR-0038, ADR-0041, ADR-0042, ADR-0043

## Decisão

O PocketVault permanece **Alpha, para dados sintéticos e avaliação académica**. Esta decisão não autoriza dados reais,
escritas Production nem distribuição pública. A pasta portátil pode ser demonstrada com cofres de teste; não deve ser
tratada como produto pronto para guardar segredos de terceiros.

Uma autorização futura requer evidência registada de todos os gates seguintes:

   cifrada off-host; só depois pode ser avaliado `Vault:WritesEnabled=true`;
2. validação do sync no deployment real, incluindo lock, restart, perda de rede, documentos e recuperação;
3. matriz explícita de conflitos de documentos implementada e coberta por testes HTTP com dados sintéticos. Este
   subgate está provado localmente; o comportamento no deployment fica no gate 2. A password principal continua a ser
   local conforme ADR-0043; se uma versão futura oferecer alteração partilhada, exige protocolo de header próprio;
4. fluxos e política revistos para exportação/eliminação de conta, retenção de backups/tombstones, privacidade,
   incidentes e suporte;
5. release com integridade verificável por SHA-256, manifesto verificável, revisão de dependências e procedimentos de atualização/rollback testados. A assinatura Authenticode é recomendada, mas não obrigatória, salvo exigência externa específica.

Até essa evidência, a documentação usa “implementado e testado com dados sintéticos”, nunca “pronto para produção” ou
“conforme RGPD”. Testes verdes e uma cópia de backup criada não substituem o restauro operacional real.

## Consequências

- Não se liga escrita Production para demonstrar o produto.
- O endpoint configurável Desktop e o Server de teste não constituem convite para configurar um servidor público.
- Uma futura decisão de levantar este bloqueio deve referenciar a evidência datada de cada gate, não apenas esta ADR.
