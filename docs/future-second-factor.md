# Segundo fator para uma pen roubada — proposta futura

Pedido do utilizador em 2026-09-07: exigir um segundo fator, idealmente através do Google
Authenticator, para que a posse da pen não permita desbloquear o cofre.

Objetivo aceite para desenho futuro; não implementado nesta fase. O cofre atual é cifrado
e protegido pela password principal e pelo KDF. Um simples teste TOTP na interface pode
ser contornado num ataque offline se todo o material necessário estiver na pen.

O desenho futuro deve definir um fator que participe realmente no desbloqueio criptográfico,
proteção contra cópia offline, recuperação após perda do telemóvel, migração versionada com
backup cifrado e compatibilidade. Não afirmar que Google Authenticator, isoladamente,
resolve esses requisitos. Não alterar agora o formato, a autenticação ou as chaves do cofre.

## Análise do pedido detalhado recebido na mesma fase

O pedido acrescenta RFC 6238 (SHA1/SHA256/SHA512, 6/8 dígitos), QR otpauth, DeviceSecret
local de 256 bits protegido por DPAPI CurrentUser, sessão autenticada de cinco horas,
invalidação em logout/saída/reinício/remoção, recovery code e fronteiras multiplataforma.

Inspeção: VaultService.OpenAsync lê o cabeçalho, deriva MK via Argon2id e desembrulha a
VEK com AES-GCM; VaultSessionManager publica uma sessão com acesso a essa VEK. Hoje não
há estado local de dispositivo nem TOTP. LocalApplicationData/DPAPI exigem uma exceção
explícita documentada aos invariantes de portabilidade; o pedido autoriza avaliar essa
exceção, mas não resolve a independência criptográfica do segundo fator.

Bloqueio conceptual: o verificador TOTP precisa do segredo partilhado (RFC 6238 §3 R2).
Num PC novo offline, se esse segredo está recuperável com a Master Password e os ficheiros
da pen, um atacante que obtenha a password consegue também produzir códigos. HMAC com
DeviceSecret autentica o estado local, mas não torna TOTP uma chave independente da VEK.
Um código curto também não deve ser usado diretamente como chave para cifrar a VEK.

DPAPI CurrentUser restringe acesso ao contexto do utilizador; não é prova absoluta de hardware
único perante roaming/perfis copiados/admin. Como o pedido prefere invalidar ao sair/reiniciar,
a confiança de cinco horas deve ainda estar ligada a um nonce apenas em memória do processo
e a tempo monotónico. Um token persistido não pode sobreviver a esse nonce. Administrador,
malware no utilizador legítimo e acesso ao processo permanecem fora da proteção.

Plano condicionado à escolha do utilizador, antes de qualquer alteração criptográfica:

1. ADR-0010 e revisão de threat-model/security-invariants/vault-format para distinguir
   controlo TOTP da aplicação de segundo fator criptográfico independente.
2. Fronteiras Core/Security: autenticação em duas fases e interfaces IDeviceSecretProtector,
   ITrustedDeviceStore, IMfaSessionStore e ITotpService; recovery só após fechar o formato.
3. Infraestrutura Windows: DPAPI CurrentUser e armazenamento local fora da pen, sem master
   password guardada. Token autenticado associado a VaultId, DeviceId, nonce de processo,
   instante/expiração e versão; duração máxima 5h, relógio monotónico e revogação explícita.
4. Se o objetivo continua a ser resistência criptográfica offline, escolher primeiro um fator
   externo que participe no desembrulho da VEK, usando protocolo existente/auditado. Isto
   altera formato e recuperação e exige backup cifrado pré-migração e testes de compatibilidade.
5. Só então alterar VaultService/VaultSessionManager, ShellViewModel, LockedView e SecurityView;
   implementar setup com confirmação, recovery e vetores oficiais RFC, adulteração, contexto
   diferente, expiração, encerramento e ausência de segredos nos logs.

Quando isto foi escrito, nenhum código MFA existia. **Deixou de ser verdade no mesmo dia.**
O utilizador foi consultado sobre fator externo versus TOTP com limites explícitos.

## O que existe mesmo — corrigido em 2026-09-07

A fundação foi escrita e está na árvore: a tabela `vault_security`, os envelopes
`Password/Fido/Device/Recovery`, `FidoFactorRecord`, o envelope de recuperação, o
`MfaKeyDerivationService`. O `YubicoFido2FactorProvider` que aqui esteve descrito **foi
removido em 2026-09-08** (ADR-0015): a costura `IExternalKeyFactorProvider` ficou, o
fornecedor não.
O `VaultSecurityService` sabe inscrever um fator, abrir com FIDO e abrir com a chave de
recuperação, e todos esses caminhos exigem também a password.

**Nada disto está ligado.** O `App.xaml.cs` não regista nenhum `IExternalKeyFactorProvider`,
o `IMfaVaultService` expõe apenas `CreateWithRecoveryAsync`, e não há uma única vista de
inscrição ou de desbloqueio por fator. O desbloqueio continua a ser só password. Na prática,
a única coisa que o utilizador vê é a chave de recuperação mostrada ao criar o cofre.

A regularização desse desvio — e a razão pela qual incrementar o `schema_version` seria um
erro — está em
[ADR-0010](decisions/ADR-0010-additive-vault-security-metadata.md).

**O bloqueio conceptual acima continua de pé.** Ter o provider escrito não resolve nenhuma
das perguntas por responder: recuperação após perda do dispositivo, resistência a cópia
offline, migração versionada e o que acontece num PC novo sem rede. Ligar o FIDO2 ao
desbloqueio exige a sua própria decisão registada; o ADR-0010 não a autoriza.

Fontes: https://www.rfc-editor.org/rfc/rfc6238 ;
https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.dataprotectionscope
