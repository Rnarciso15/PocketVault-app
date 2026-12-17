# Escrita estreita da extensão — implementação, 2026-11-15

Estado: desenvolvimento local ao abrigo do ADR-0090. O gate externo de segurança não foi aprovado nem ativado nesta fase.

## Contrato

A leitura mantém `vault.read`. A capacidade de guardar entradas pede a cadeia canónica `vault.read vault.entries.write`; não concede sync, DELETE, escrita de notas ou documentos. A identidade da conta e a propriedade do cofre são resolvidas no servidor. Mantêm-se prova de email, ativação académica, direito Cloud ativo, quota, revisão CAS, idempotência e o gate global de escrita/backup.

A autorização da extensão continua a exigir código TOTP novo, PKCE e consentimento. A página de consentimento distingue explicitamente a escrita. Com a capacidade ativa, os tokens têm no máximo cinco minutos. A remoção do scope da configuração ou desativação dos gates impede a sua utilização. A extensão tem uma partição própria de 30 escritas/minuto por conta e origem, sob o teto global existente; não consome o balde de escrita Web/Desktop da mesma conta.

O scope é conservado no armazenamento de sessão restrito a contextos confiáveis e apagado no logout/downgrade. O uploader envia somente ID, revisão e envelope cifrado, sem cookies e sem seguir redirects. Usa decimais canónicos de 64 bits e a mesma chave idempotente para repetir o mesmo pedido cifrado após falha ambígua. O popup não recebe chaves nem o corpo cifrado. Não existe formato criptográfico novo.

## Configuração dormente

Por omissão, `PocketVault:ExtensionAuth:EntryWritesEnabled` e `EntryWriteSecurityReviewApproved` são falsos. O build usa `POCKETVAULT_SAVE_PROMPT=off`; `ENTRY_WRITES_CONFIGURED` é falso. Um build `on` exige confirmação explícita por `POCKETVAULT_ENTRY_WRITE_SECURITY_REVIEW_APPROVED=true`, a usar apenas depois da revisão externa exigida. O modo `test` ensaia a barra em browser e não liga o uploader.

A lista `PocketVault:ExtensionAuth:Scopes` continua uma lista de cadeias autorizadas: índice 0 `vault.read`; o índice 1, quando autorizado, é a cadeia completa `vault.read vault.entries.write`, não dois novos valores soltos. A seleção do modo de build não substitui os gates do servidor.

A migration EF `20261114000300_ExtensionEntryWrites` substitui os três CHECK originais de scope em grants/transações/códigos por CHECK nomeados, BIN2 e DATALENGTH exato; preserva os valores existentes e recusa variantes com espaços finais ou capitalização diferente. A migração operacional exige os gates existentes de backup/restauro e não foi executada em produção. A reversão recusa linhas incompatíveis em vez de as eliminar.

## Evidência e limites

- Antes do último hardening, `ExtensionVaultEntryHttpTests` passou 11/11; isto não valida os testes acrescentados posteriormente.
- Node focado de upload, sessão/PKCE, serviço e wiring passou 58/58 depois da correção que conserva a revisão na proposta de atualização.
- O teste composto usa offscreen e servidor CAS sintéticos: sucesso de PUT, conflito 409 e descarte de candidato sem duplicação. Não é uma prova de cifragem ou persistência SQL nem de Chrome composto.
- Acrescentadas regressões HTTP de create/replay/update/conflito, limitação independente e regressão SQL do scope nas três tabelas; os resultados finais devem ser registados pelo agente principal depois do runner em curso.
- A verificação Chrome/Edge da barra e da oclusão pertence ao relatório funcional anterior; não valida guardar no cofre, sync Desktop/Web, funcionamento offline, serviço alojado ou revisão externa.

Não há ativação de produção, alteração de dados reais, mudança de CSP ou escritas no Registry nesta implementação. A CSP da extensão conserva a origem HTTPS exata configurada em `connect-src`; o novo transporte usa essa mesma origem.

## Revalidação final da fatia — 2026-11-15

- `npm test`: 330/330 aprovados.
- `dotnet test tests/PocketVault.UnitTests/PocketVault.UnitTests.csproj --configuration Release --filter FullyQualifiedName~ExtensionEntryWritePolicyTests -m:1`: 3/3 aprovados.
- `dotnet test tests/PocketVault.Web.IntegrationTests/PocketVault.Web.IntegrationTests.csproj --configuration Release --filter FullyQualifiedName~ExtensionVaultEntryHttpTests -m:1`: 13/13 aprovados, sem SQL externo; os stores desta suite são sintéticos. Uma passagem intermédia falhou por configuração nula no fixture que não mapeava as rotas de leitura; o fixture foi corrigido sem alterar os gates de segurança.
- Chrome real, `browser-save-prompt-smoke.mjs --browser=chrome`: nove verificações aprovadas nesta árvore.
- Edge, `browser-save-prompt-smoke.mjs --browser=edge`: bloqueado no arranque CDP (`Browser.getVersion` timeout), exit 1; sem retry e sem alegação de validação neste run. O finally do harness executou limpeza dos recursos criados.
- Regressão SQL do scope: acrescentada, mas não executada por este agente; a execução/resultado no Docker descartável pertence ao relatório integrado.
- `git diff --check` da fatia passou. Não foram executados Stripe/SMTP/SQL alojado, migrações de produção nem fluxo composto guardar→Desktop/Web. A escrita continua desativada por omissão e dependente da revisão externa.
