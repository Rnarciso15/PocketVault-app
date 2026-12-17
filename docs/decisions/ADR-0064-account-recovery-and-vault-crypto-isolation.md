# ADR-0064 — Recuperação da conta e isolamento criptográfico do cofre

- **Estado:** aceite por instrução explícita do proprietário, 2026-11-05.
- **Âmbito:** Desktop, Web, Data Protection, Cloud, Sync, dispositivos e futura partilha Family.
- **Preserva:** formatos existentes do cofre, envelopes, catálogo SQL e dados persistidos.
- **Clarifica:** ADR-0025, ADR-0037, ADR-0053, ADR-0055, ADR-0056, ADR-0057 (kit offline) e ADR-0061.

## Contexto

Autenticação identifica uma conta e autoriza o transporte de ciphertext. A recuperação criptográfica do conteúdo exige uma credencial legítima do próprio cofre. Misturar as duas fronteiras transforma recuperação de conta num mecanismo de custódia da chave e contradiz o modelo local-first.

## Decisão

1. **A recuperação da conta nunca recupera o cofre.** Password de conta, email verificado, códigos de recuperação de MFA, passkeys, sessões e autorização de dispositivos só podem recuperar ou provar controlo da identidade da conta.
2. Repor a password da conta ou recuperar/reinscrever MFA pode criar uma sessão de conta e permitir obter ciphertext autorizado. Não pode obter, substituir, derivar ou reconstruir a chave do cofre existente. O desbloqueio continua a exigir a password principal ou um método criptográfico de recuperação legítimo já previsto para aquele formato.
3. Email só é elegível para recuperação da conta com prova duradoura atual do endereço. A flag histórica `email_verified` nunca basta por si só. Tokens de recuperação são curtos, de uso único e armazenados como hash.
4. ASP.NET Core Data Protection é exclusivamente uma proteção interna do host: cookies/sessões e antiforgery do framework, segredos TOTP de conta e payloads da outbox. O key ring não é backup, escrow nem mecanismo de recuperação de qualquer chave ou conteúdo do cofre.
5. Web não envia um campo dedicado para a password principal; MK/VEK utilizáveis e plaintext do cofre não são enviados pelo protocolo, registados ou persistidos pelo servidor. Identity recebe a password da conta por HTTPS; por reutilização, esse texto pode coincidir com a password principal e ser observado pelo servidor. Cloud e Sync transportam cabeçalho/registos cifrados; dispositivos autorizados recebem autorização de transporte, não uma chave de decifragem.
6. Desktop mantém a recuperação criptográfica local do ADR-0057. O kit do cofre é credencial de conteúdo independente dos códigos MFA da conta; não é enviado ao servidor.
7. Não criar escrow, backdoor, chave administrativa, recuperação silenciosa ou equivalência entre membership e acesso criptográfico. Family continua sem convites/partilha criptográfica implementados; qualquer partilha futura exige desenho aprovado de envelopes por destinatário.
8. Perder a password principal e todos os meios criptográficos legítimos de acesso pode resultar na perda definitiva dos dados cifrados. Recuperação de conta, suporte e administração não conseguem reverter essa perda.

## Estado observado e limites

- O início de sessão com código de recuperação exige um desafio de password e concede sessão da conta/MFA. A passkey também autentica a conta; o browser continua a pedir a password principal para abrir o cofre.
- A associação Desktop usa authorization code com PKCE e escopo `account.profile account.device`; o consentimento e o bearer não dão acesso a cofres, ciphertext, sync ou licenças.
- Existe na worktree uma rota e interface PT-PT/EN de pedido/reposição, local e ainda não publicada. O pedido exige antiforgery, prova duradoura atual e limites; responde `202` sem distinguir endereço inexistente, sem prova ou elegível. O token é curto, de uso único, guardado como hash, enviado no fragmento e removido do histórico pelo browser. O consumo revalida a prova; o reset não cria sessão e revoga acessos existentes segundo o contrato Auth.
- A escrita SQL altera o hash da password da conta e revoga acessos de conta; não escreve `vault_headers` nem envelopes cifrados. Regressões SQL comparam cabeçalho, envelopes, registos, snapshots e fatores MFA/passkey antes/depois. A alteração confirmada de email também preserva o estado cifrado do cofre.
- O endpoint não possui um campo dedicado `masterPassword` nem pede a password principal. A password nova da conta, porém, é enviada ao Identity; se o utilizador a reutilizar como password principal, o mesmo texto chega ao servidor. O requisito absoluto de não transmissão **não está demonstrado**. A revisão independente identificou ainda possível enumeração por latência entre o caminho elegível e inelegível; a distribuição não foi medida. Status/corpo neutros não provam resistência temporal. Não anunciar nenhuma destas garantias absolutas. OPAQUE permanece sujeito ao gate próprio da ADR-0054.
- A implementação local tem regressões automatizadas de endpoints, prova, token, revogação, estado do cofre, MFA/passkey, UI, CSP e WebCryptoProof. Ainda falta validação visual manual, monitorização temporal, SMTP real e deployment; o host/produção não foi alterado.
- Não se altera o formato do cofre, migrações, chaves, TOTP, passkeys, grants ou configurações de produção nesta decisão.

## Evidência e validação local

Ver [auditoria e regressões](../account-recovery-vault-isolation-2026-11-05.md). Testes usam identidades, passwords, códigos e ciphertext sintéticos. A regressão SQL compara cabeçalho e envelopes cifrados antes/depois da reposição e alteração de email; o teste cliente valida que o pedido de login contém apenas a credencial da conta; WebCryptoProof valida que recuperação MFA não desbloqueia o cofre. Nenhuma migração, publicação, operação de produção ou envio foi executado.

## Emenda de implementação — key ring interno validado no arranque — 2026-11-06

O key ring persistente da aplicação é validado antes do serviço: localização física fora de `wwwroot`, acesso à pasta e round-trip do provider. As finalidades continuam limitadas a mecanismos internos do host, incluindo cookies, TOTP de conta e outbox. A validação de restart local não altera a fronteira definida nesta ADR: Data Protection não recebe nem recupera password principal, chave do cofre, envelope ou plaintext. Ver [relatório Fase 5.1](../phase5-1-auth-email-hardening-2026-11-06.md).

## Emenda de validação — isolamento mantido — 2026-11-06

A Fase 5.2 validou continuidade e restauro de um payload sintético interno de Data Protection em processos separados. Um key ring vazio não recupera o payload. Nenhum teste, componente ou finalidade passa a incluir dados do cofre; a política desta ADR e os formatos existentes mantêm-se. Ver [relatório Fase 5.2](../phase5-2-data-protection-homologation-2026-11-06.md).

## Emenda — kit de recuperação Web (ADR-0103, proposta) — 2026-12-05

Sem alterar nenhuma decisão acima. O [ADR-0103](ADR-0103-kit-de-recuperacao-obrigatorio-na-web-proposta-2026-12-05.md) (estado **Proposto**; aceite em princípio pelo proprietário com prova de posse, condicionado à validação técnica) acrescenta um meio criptográfico legítimo de recuperação do cofre na Web **sem** criar escrow. Compatibilização com os pontos 1–8:

- **Ponto 1/2 (recuperação da conta ≠ recuperação do cofre):** mantém-se. Autenticar a conta, repor a password da conta, recuperar MFA ou obter sessão não bastam para substituir o cabeçalho do cofre nem o kit; a única operação que o faz exige **sessão membro + assinatura do kit + CAS da geração** (as três).
- **Ponto 5 (o que o servidor vê):** a password principal e o **código do kit nunca são enviados**; a VEK nunca chega ao servidor em claro (só embrulhada por password e por kit). A chave de prova derivada do kit **nunca sai do cliente**: o servidor guarda apenas a **chave pública** e recebe, por pedido, uma **assinatura de uso único** ligada ao desafio, cofre, geração e conteúdo do pedido. Não há segredo reutilizável derivado do kit em trânsito nem em repouso (a versão do esboço inicial com «token» estático foi substituída por desafio-resposta; ver §Revisão do ADR-0103). A autorização transmitida é a estritamente necessária.
- **Ponto 6 (kit independente dos códigos MFA, não enviado ao servidor):** cumprido literalmente também na Web.
- **Ponto 7 (sem escrow/backdoor):** mantém-se. O servidor não consegue recuperar autonomamente (testado na PoC com a base completa e sessão válida); administração e suporte não ganham rota.
- **Ponto 8 (perda definitiva):** mantém-se para cofres sem kit e sem password. Cofres existentes sem kit continuam irrecuperáveis se a password se perder.
- Nenhuma tabela, rota ou formato foi alterado por esta emenda; só a documentação.

## Nota de emenda — 2026-12-08 (ADR-0105, aceite)

Nenhuma regra desta decisão muda. Esclarecimentos: o MFA da conta passa a ser opcional; a reposição da password por e-mail **não** remove um 2.º fator ativo (a sua recuperação por e-mail tem espera de 24 h, avisos e cancelamento); a ligação de e-mail «repõe a conta, não o cofre», que continua a exigir a password principal ou o kit. Em contas sem 2.º fator, credencial da conta = acesso ao texto cifrado (ataque offline à password principal): a interface tem de o dizer (ADR-0105 §4.2/§4.5). Texto de emenda apenas.
