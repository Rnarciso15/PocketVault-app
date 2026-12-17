# ADR-0049 — Identidade administrativa independente e API comercial

Estado: aceite para a implementação local da Fase 2D, 2026-10-11.

## Contexto

Fases 2A–2C separam direitos, preços e persistência. A autenticação existente do proprietário do cofre não é uma autoridade administrativa. O pedido da Fase 2D exige vários administradores, MFA obrigatório e API segura sem dashboard.

## Decisão

- Primeiro fator PasswordHasher IdentityV3 do framework, PBKDF2 SHA512 com 310 000 iterações e salt aleatório; TOTP obrigatório via verificador existente, segredo protegido pelo adaptador DPAPI. Nunca alterar algoritmos/formato do cofre.
- Tabelas próprias `admin_principals`, `admin_sessions`, `admin_auth_audit`; nenhum FK de pertença a cliente/cofre. O cookie administrativo não aceita bearer Desktop/extensão nem cookie de cliente como autoridade. Pedidos com credenciais de cliente são recusados, mesmo misturados com cookie admin.
- Tokens aleatórios de 256 bits, apenas SHA256 na base. Idle 15 minutos, absoluto 8 horas; permissões lidas na base por pedido. Clock injetável UTC; recuo temporal falha de forma segura. MFA recente estritamente inferior a cinco minutos para publish/revert.
- Locks por principal serializam replay TOTP/falhas/recuperação. Cinco falhas bloqueiam 15 minutos, estado SQL partilhado. Hash fictício para login desconhecido/bloqueado reduz enumeração temporal. Rate limiting por IP antes de SQL: auth 10/minuto, comercial 120/minuto, sem fila; é local à instância, complementado pelo lockout persistente.
- Todas as mutações de sessão/comércio requerem antiforgery, login incluído. Cookie `__Host-PocketVault-Admin`: Secure/HttpOnly/SameSite Strict/Path /. HTTPS obrigatório; exceção Development exige Host e RemoteIpAddress loopback. API no-store, CSP específica sem Wasm/eval/inline.
- Limites reais inclusive chunked: 4 KiB em auth, 1 MiB no comércio, até 100 pacotes. Buffer apenas em memória para nunca gravar credenciais em ficheiros temporários.
- Publicação/reversão POST exigem CommercialPublish, MFA recente, confirmação explícita, motivo, revisões e UUID Idempotency-Key; ator e correlação são do servidor. Serviços 2C mantêm transação única e histórico imutável.
- Auditoria auth persistente append-only para login/step-up/revogação/provisionamento e recusas HTTP. Sucessos/falhas de autenticação são transacionais. Se auditoria de recusa indisponível, log sanitizado 4402 preserva recusa; erro HTTP inesperado usa evento 4401 sem exception/input. Auditoria comercial mantém garantias 2C e fallback 4301.
- Provisionamento/recuperação por comando local autorizado, sem endpoints públicos, passwords/contas predefinidas ou promoção automática. Recuperação substitui os dois fatores e revoga todas as sessões.

## Contratos e consequências

`/api/admin/auth`: antiforgery, login, session, step-up, logout. `/api/admin/commercial`: active, history, versions/{version}, drafts (POST), drafts/{id} (GET/PUT), validate, preview, publish, revert e audit. Permissões independentes; suporte só enumerações reservadas. Não criar API pública comercial, overview, gestão de clientes ou interface fora do pedido aprovado.

DTOs explícitos projetam valores permitidos; auditoria comercial não expõe JSONB/colunas internas. Preview Lifetime é um cenário administrativo de cálculo, não elegibilidade de cliente ou autorização de cobrança. Histórico/motivos só acessíveis com a respetiva permissão, sem conteúdos dos cofres.

Configuração de runtime, migrações/roles operacionais, HTTPS/proxy confiável, proteção DPAPI entre hosts, retenção e sink de logs exigem validação antes da produção. Não houve migração em produção, provisionamento real, push ou deploy. Fase 2E exige nova autorização.


> **Atualização operacional — 2026-10-17:** desenho de eventos HTTP sanitizados, append-only e monitorização externa de capacidade está detalhado em docs/admin-http-denial-audit-spec-2026-10-17.md e docs/admin-http-denial-audit-operations.md. A ligação à pipeline está localmente em validação; não há monitorização configurada nem confirmação de ambiente de produção. Não interpretar a decisão como aprovação para executar migração ou deploy.


> **Revalidação da recusa HTTP — 2026-10-17:** eventos pré-filtro, 429 e recusas auth/authz são centralizados por pedido. 400 semântico com ProblemDetails não é `malformed_request`; falhas de binding retornadas como 400 vazio são classificadas sem alterar o corpo/status. 14 testes de pipeline, um teste HTTP→PostgreSQL descartável e 63 testes Admin passaram localmente. Permanecem revisão final, suite Web completa e capacidade/alertas externos sem configuração; nenhuma mudança de produção.

> **Admin HTTP denial audit — local validation, 2026-10-18:** an oversized POST after exhausting `admin-api` now receives audited 429 before body buffering; HTTPS remains the earlier gate. The independent review found that repeated insecure HTTP denials still create unbounded append-only rows before rate limiting. Keep the approved HTTPS response order; require pre-application ingress limiting and block direct Kestrel exposure before public release. The solution test run had zero failed test cases (ClipboardGuard 12, Integration 393 + 4 native skips, Unit 1249, Web Integration 515) but exited 1 on PostgreSQL fixture cleanup (`pg_ctl stop`); do not record it as a green full suite. No production configuration or database was changed.

> **Reavaliação de capacidade da auditoria — local, 2026-11-16:** visitantes anónimos conseguem criar linhas por tentativas de login; cada 429 também é persistido e recusas HTTP são registadas antes do rate limiter. Os limites são por origem, sem teto agregado, retenção ou partição; a tabela/trigger continuam append-only e não foram alterados. Arquitetura recomendada: exportação verificável para arquivo imutável antes de qualquer eliminação SQL, com contagens, validação de integridade/restauro e procedimento de remoção auditado. Não se fixa prazo até analisar finalidade legal e janela de investigação; até existir essa decisão não apagar linhas nem expor `/admin` publicamente ou permitir acesso direto ao Kestrel. A existência e capacidade do arquivo, alertas e limite de ingresso agregado ainda não foram homologados. Ver [achado e opções](../security/audit-2026-11-16.md#achado-confirmado-pendente-de-decisao). Sem alteração de produção ou migração.

> **Seguimento — arquivo WORM, 2026-11-16:** o proprietário aprovou o desenho e a implementação local de `audit-export`/`verify --bundle`. A ferramenta lê `admin_auth_audit` por ligação separada, valida a PK e usa `TABLOCKX, HOLDLOCK`; o pacote usa cifra `age` e assinatura já existentes. Não altera trigger/schema/grants, não envia para fornecedor, não apaga linhas nem estabelece prazo. Testes do leitor 7/7 e builds dos projetos focados passaram; testes de integração SQL descartável e round-trip `age` ficaram por executar por falta dos respetivos alvos no ambiente. O WORM externo, leitura de volta, retenção legal, alertas/capacidade e controlo agregado do ingresso continuam gates de exposição. Detalhes: [desenho e estado](../security/admin-auth-audit-archive-design-2026-11-16.md), [procedimento](../admin-http-denial-audit-operations.md) e plano.
> **Atualização de validação — 2026-11-16:** restore/build Release da solução passaram e WebBackup passou 60 testes com 7 ignorados. Os testes SQL estão escritos e compilam, mas não foram executados sem o alvo LocalDB descartável; o teste round-trip do bundle está guardado por `POCKETVAULT_TEST_AGE_EXECUTABLE`, não definido nesta sessão. A implementação local não prova WORM nem leitura de volta externa. Nenhum dado foi apagado, nenhuma migração executada e a decisão de prazo continua aberta.

> **Avaliação de fornecedor WORM — 2026-11-16:** a documentação oficial de Cloudflare R2 confirma regra Bucket Lock por prefixo com retenção indefinida; a regra bloqueia overwrite/delete enquanto estiver ativa e pode ser removida por uma identidade com permissões de configuração. Token bucket-scoped de objetos e token de gestão têm âmbitos distintos. R2 fica recomendado apenas como candidato ao primeiro ensaio sintético, não como fornecedor aprovado. Custódia/configuração separada, read-back do ciphertext e `verify --bundle` são obrigatórios. Sem acesso a fornecedor ou conta nesta fase; ver [avaliação documental](../security/admin-auth-audit-worm-provider-evaluation-2026-11-16.md).

> **Estado da seleção — 2026-11-16:** o proprietário decidiu adiar a escolha do fornecedor WORM. A recomendação R2 não é decisão canónica nem autorização para provisionar conta ou fazer upload. Retomar apenas após o proprietário reabrir o gate.
