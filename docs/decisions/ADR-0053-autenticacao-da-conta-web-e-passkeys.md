# ADR-0053 — Identidade Web, MFA TOTP e passkeys

> **Correção vigente — ADR-0056, 2026-10-21:** a password da conta não deve ser reutilizada como password mestra. A regra anterior deste documento está substituída. A password Identity continua a chegar ao servidor por HTTPS; a mestra é fornecida separadamente ao browser e não segue nos pedidos de autenticação.

**Estado:** aceite e implementado localmente, com validação de integração SQL pendente · **Data:** 2026-10-19
**Altera:** o método de autenticação da conta definido pela ADR-0033. A password principal e o formato cifrado do cofre não mudam.

## Decisão

1. Uma conta Web moderna usa email normalizado e password da conta; o hash é criado e verificado por `PasswordHasher<AccountIdentity>` do ASP.NET Core Identity. A password principal continua separada, introduzida apenas no browser e nunca enviada aos endpoints de autenticação.
2. O primeiro Owner só é criado depois de confirmar TOTP. O registo inicial é curto, de uso único e ainda não autoriza sessão, membership ou leitura do ciphertext. O claim/consumo do bootstrap, a conta, o cofre, a membership Owner e a credencial TOTP são persistidos atomicamente.
3. O TOTP é o MFA obrigatório de inscrição e o segundo fator do login por password. A validação continua a usar os componentes e a fronteira de proteção existentes. Desafios de login são opacos e curtos; um código incorreto não consome o desafio, que só é consumido depois de um TOTP válido. A sessão só é emitida após esse consumo. O bloqueio por tentativas continua ativo e é devolvido como HTTP 429.
4. Uma passkey pode ser inscrita depois do TOTP confirmado e é um método alternativo de entrada. Usa o handler WebAuthn nativo do ASP.NET Core Identity .NET 10 com store SQL Server próprio e mantém a sessão Web opaca existente. User Verification é `required`; a chave privada nunca sai do autenticador. Não foi adicionada dependência NuGet.
5. Passkeys ficam desativadas até a composição receber `PocketVault:WebAuthn:RpId` e `PocketVault:WebAuthn:AllowedOrigin` válidos. O RP ID tem de corresponder ao origin ou ser o seu domínio pai; o origin é exato, HTTPS é obrigatório exceto `http://localhost`, e pedidos cross-origin são recusados. Não confiar no `Host` arbitrário do pedido.
6. O proprietário TOTP-only pré-existente pode usar temporariamente `/api/auth/legacy/login/totp` e, após receber uma sessão, atualizar email/password sem mudar `AccountId`, membership, cofre ou TOTP. O endpoint legacy recusa contas com password moderna. O fluxo antigo com segredo de bootstrap deixa de ser uma via de registo.
7. Não há verificação de email, recuperação autónoma de MFA, convites, gestão de vários Owners ou emissão de licenças neste âmbito.

## Persistência e migrações

- `20261019_account_credentials` acrescenta email/hash nullable às contas antigas, índice único filtrado, inscrições pendentes e desafios de login. Campos nulos representam exclusivamente contas anteriores ainda por atualizar.
- `20261019_passkey_identity_data` acrescenta dados serializados da credencial Identity à tabela de passkeys já existente. `webauthn_challenges` guarda estado de cerimónia, finalidade, conta quando aplicável, expiração e consumo.
- As migrações são explícitas; a aplicação não altera o schema durante o arranque. Não foi executada migração em Produção nem numa base com dados reais.
- Sem réplica nem `InitialVaultId` configurados, o ambiente Development usa um identificador local fixo para permitir o bootstrap numa base de desenvolvimento vazia. Testing não recebe este fallback e Production continua a exigir o identificador explícito ou o que deriva da réplica.

## Segurança e compatibilidade

Passwords, códigos TOTP, segredo TOTP e corpos de cerimónia não são registados. O challenge WebAuthn é validado pelo handler nativo, associado à finalidade e consumido uma vez. A asserção atualiza o contador/metadados do passkey antes de criar sessão. Origin, RP ID, user verification, antiforgery, cookies HttpOnly e rate limit são requisitos.

A CSP não foi enfraquecida nem foram adicionados scripts remotos. O JavaScript converte opções/credenciais WebAuthn no browser e usa apenas chamadas same-origin com antiforgery. O desbloqueio local continua fora dos endpoints de conta.

## Verificação e limites observados

O build Release sequencial passou sem avisos. Passaram 26 testes Web focados de antiforgery, CSP/assets e configuração RP, bem como os 34 testes Node do cliente. Os cinco testes SQL novos de identidade não puderam arrancar: a instância sintética `(localdb)\\MSSQLLocalDB` falhou ao iniciar o processo SQL Server (`0x89c5010a`). O fluxo de cerimónia WebAuthn não foi executado num autenticador real/sintético de browser; deve ser validado antes de anunciar passkeys disponíveis. Nenhuma migração, publicação ou operação de Produção foi executada.

> **Development — 2026-10-20:** acrescentados aos perfis locais `http` e `https` o RP ID `localhost` e os origins exatos `http://localhost:5276` e `https://localhost:7083`. A configuração ausente fazia o endpoint de início da inscrição responder 503. Teste estático dos perfis passou 2/2; não prova a cerimónia no browser. O servidor tem de ser reiniciado com o perfil pretendido. A política de Production continua a exigir configuração explícita e não foi alterada.

> **Limite de teste — 2026-10-20:** a tentativa de executar o teste HTTP CSP arrancou o readiness checker SQL via `WebApplicationFactory` e falhou por incompatibilidade de schema. A configuração de teste não garante isolamento face à ligação da aplicação; é possível que tenha ocorrido uma tentativa de leitura. Nenhuma migração/escrita foi intencional. Não repetir testes de host até corrigir o isolamento.


## Emenda de produto — abertura automática simples (2026-10-20)

O proprietário rejeitou OPAQUE/sidecar e escolheu o fluxo simples: a password da conta é a mesma password principal do cofre. Após TOTP, o browser mantém a password apenas na memória do fluxo, deriva a chave com o Argon2id existente e abre o cabeçalho localmente. No registo, depois do MFA e da opção de passkey, se ainda não existir cabeçalho, o browser cria-o e envia apenas ciphertext para uma rota autenticada, antiforgery e limitada ao Owner. A rota é idempotente para o mesmo cabeçalho, nunca substitui outro e recusa inicialização se já existirem dados cifrados.

Esta decisão significa que a password de conta/cofre chega ao servidor de autenticação por HTTPS no pedido Identity; o servidor conserva apenas o hash Identity, mas pode observar a password durante o pedido. Não equivale a OPAQUE nem a uma autenticação de conhecimento-zero. Passkeys autenticam a conta mas ainda requerem a password para abrir o cofre (PRF/envelope de passkey não faz parte desta implementação). Contas já existentes com password principal diferente mantêm o cofre e usam o desbloqueio manual; não há reinscrição nem reembrulho automático nesta fase.

## Emenda de produto — autenticação inicial para planos pagos — 2026-10-24

Pela ADR-0061, Lifetime Local, Pro Cloud e Family exigem uma conta e uma sessão online autenticada para ativar/associar direitos. Free continua utilizável sem conta. A autenticação pode seguir os métodos válidos da conta (password+TOTP ou passkey conforme a política existente); nunca pede nem transmite a password mestra como credencial de conta. Esta sessão inicial não torna a rede requisito para desbloquear o cofre. O cliente Desktop ainda não implementa a ligação de conta descrita; o registo sync atual por TOTP não equivale a integração completa de plano/membership.

Verificação desta emenda: build Release de `PocketVault.Web` passou com zero avisos/erros; 42 testes Node de cliente passaram. Não foi iniciada a aplicação nem acedida/migrada uma base de dados.

## Emenda — prova de email e consolidação SMTP — 2026-11-05

A capacidade de confirmar e recuperar a identidade da conta foi implementada localmente. A prova duradoura do endereço confirmado é guardada separadamente; `accounts.email_verified` permanece um campo compatível/derivado, com contrato final default `0`, e nunca constitui por si só prova de controlo do endereço. A sequência canónica de migrações 1–19 foi preservada, sem reescrever histórico nem criar backfill de prova. Migrações continuam explícitas e não foram aplicadas em Produção.

Email confirma o endereço e existe um serviço interno de reset da password da conta, sujeito a prova duradoura atual. O serviço ainda não tem rota nem interface pública, portanto não há recuperação self-service da password disponível. Se vier a ser exposto, não pode alterar nem recuperar password principal, chaves, MFA ou conteúdo cifrado. TOTP mantém-se obrigatório no registo/login por password e passkeys mantêm a política existente. Nenhuma regra de autorização é inferida da flag histórica.

A implementação continua local: nenhum SMTP real, segredo de mailbox, publicação ou alteração do host foi usado. O desenho do envio usa `PocketVault:Email`, STARTTLS obrigatório, remetente `notifications@pocketvault.pt`, `support@pocketvault.pt` como Reply-To e a outbox SQL protegida pela Data Protection persistente definida na ADR-0056.

## Clarificação — limite de receção da password principal — 2026-11-05

Na inscrição moderna, a interface recusa igualdade entre password de conta e password principal. A atualização de conta legada não faz essa comparação local. Como Identity recebe a password de conta por HTTPS, uma reutilização do mesmo texto pode enviar o valor da password principal ao servidor. Não existe um campo `masterPassword` no endpoint, mas a garantia absoluta de não receção não está demonstrada para esse percurso. A política e o gate de recuperação constam da [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md).

## Nota de emenda — 2026-12-08 (ADR-0105, aceite)

- §3: o TOTP deixa de ser obrigatório na inscrição **das contas novas**: TOTP e passkeys são 2.º fator **opcional e recomendado**. Contas que já o têm continuam a exigi-lo no login; só o desativam com password + fator atual (aviso por e-mail).
- §7 («sem recuperação autónoma de MFA»): passa a existir recuperação do 2.º fator por e-mail **com espera de 24 h**, avisos e cancelamento (ADR-0105 §7).
- Texto de emenda apenas: nenhum código foi alterado. A implementação das Fases 2 a 4 do plano depende de revisão de segurança independente.
