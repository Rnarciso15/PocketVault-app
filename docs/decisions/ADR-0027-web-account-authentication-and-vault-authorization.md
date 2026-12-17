# ADR-0027 — Autenticação de conta Web e autorização por cofre

**Estado:** aceite; **o factor passkey foi substituído pelo TOTP na [ADR-0033](ADR-0033-web-account-totp.md)** · **Data:** 2026-09-20 · **Relacionadas:** ADR-0025, ADR-0026
A separação entre autenticação de conta e password principal, e a autorização por cofre, mantêm-se; só o factor mudou.

> **Nota de 2026-10-01:** a credencial de dispositivo para um cliente que não é o browser, que este ADR reservava para uma decisão posterior, está decidida no [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md) (aceite). A autorização por cofre passa a servir **várias contas isoladas** ([ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md), aceite): o isolamento entre contas é uma invariante testada.

## Contexto

O unlock do cofre é exclusivamente local ao browser e não identifica nem autoriza um pedido
HTTP. O Web atual não possui contas, sessões, autorização ou rotas de escrita. Tailscale e HTTPS
limitam o perímetro de rede, mas não provam que o originador de uma mutation pode alterar um
cofre. A futura store cifrada precisa desta fronteira antes de aceitar qualquer write.

## Decisão

### Separar conta de cofre

Há duas credenciais sem equivalência entre si:

```text
autenticação de conta -> autoriza ler/escrever ciphertext de um VaultId
password principal    -> desbloqueia localmente a VEK e o conteúdo desse cofre
```

A password principal, MK, VEK, `CryptoKey` e conhecimento de ciphertext nunca são credenciais de
API. O servidor pode conhecer a conta autorizada e o `VaultId`, mas nunca material de unlock nem
plaintext.

O modelo mínimo é:

```text
Account(AccountId)
Vault(VaultId)
VaultMembership(AccountId, VaultId, Role)
WebSession(SessionId, AccountId, ...)
```

`VaultId` é os mesmos 16 bytes big-endian que entram no PVHC/PVLT/AAD. O servidor verifica a
membership pelo `VaultId` canónico em cada operação; nunca autoriza um cofre apenas porque o ID
veio no URL, body ou envelope. O único role agora é `Owner`; o enum reserva `Member` para partilha
futura, sem permissões granulares/RBAC nesta fase. Uma conta pode possuir vários cofres.

### Autenticação Web escolhida

O método primário de conta será **WebAuthn/passkey**, seguido de uma sessão opaca do servidor num
cookie. Não há password de conta nem bearer access token guardado em JavaScript, `localStorage`,
`sessionStorage` ou IndexedDB.

* Uma passkey autentica a conta por WebAuthn; a bootstrap inicial do servidor é uma operação local
  explícita do operador, sem auto-registo público. Inscrição posterior exige uma sessão já
  autenticada.
* O servidor cria uma `WebSession` revogável e guarda no browser apenas um identificador opaco em
  cookie host-only `__Host-`, `Secure`, `HttpOnly`, `Path=/`, sem `Domain`, e `SameSite=Strict`.
* A sessão tem prazo absoluto e de inatividade configurados no servidor. Logout revoga a sessão;
  revogar uma sessão corta o acesso de API subsequente; revogar todas invalida todas
  as sessões da conta. Nenhuma dessas ações tenta revogar uma cópia de ciphertext já obtida nem a
  VEK de uma sessão browser já desbloqueada.
* Não é criado fingerprint implícito. Uma futura tabela `Device` só nasce quando houver registo
  explícito de dispositivo e auth para Desktop sync. Nesta fase a unidade revogável é a sessão.

Passkeys dão UX forte em browser/PWA, resistência a phishing por origin e uma base multi-dispositivo.
Cookies opacos permitem revogação server-side e evitam expor bearer tokens ao JavaScript. Para um
futuro Desktop/mobile não-browser haverá uma credencial de dispositivo própria, aprovada numa ADR
posterior; não se reutiliza nem exporta a sessão cookie do browser.

### Provisionamento da identidade canónica do primeiro Owner

O `VaultId` criptográfico do `VaultHeader` é a identidade canónica do cofre, incluindo os 16 bytes
big-endian autenticados por PVHC/PVLT/AAD. O primeiro bootstrap não cria uma segunda identidade:
o deployment fornece `PocketVault:WebAuthn:InitialVaultId`, validado como GUID não vazio antes de
um host Production arrancar. O cliente não envia nem escolhe `VaultId`, `AccountId`, membership ou
role.

Na transação one-time, após bloquear `bootstrap_state`, validar elegibilidade e consumir a
challenge, o servidor cria Account, passkey, `Vault(InitialVaultId)` e a membership `Owner` para o
mesmo ID, e fecha o bootstrap. Se esse Vault já existir, a operação falha fechada e a transação é
desfeita; não há claim/enrollment genérico. Conhecer o GUID não concede ownership: a confiança
inicial continua no operador/deployment, bootstrap secret e WebAuthn. Não há prova VEK→servidor,
nem novo protocolo criptográfico.

Em Development, quando `VaultReplica:Path` aponta para a fixture local, o host lê o header da
réplica cifrada estritamente e exige que um `InitialVaultId` explícito, se fornecido, coincida; se
não for fornecido, usa somente esse ID canónico local. Production nunca lê a réplica. Isto não cria
membership, sessão ou bypass automático e não altera PVHC, PVLT ou AAD.

### CSRF, XSS e transporte

Mutations autenticadas por cookie exigem simultaneamente:

* antiforgery ASP.NET Core com token por sessão enviado em header nas operações unsafe;
* validação strict de `Origin` para o origin HTTPS esperado; `Referer` apenas como defesa auxiliar;
* `SameSite=Strict`, sem CORS permissivo e métodos unsafe apenas same-origin;
* CSP restritiva, proteção contra framing e nenhum script/analytics de terceiros.

CSRF não resolve XSS: código que execute no origin pode usar uma sessão válida e pedir cifragem
enquanto o cofre estiver aberto. A fronteira de entrega de código, CSP e revisão de supply chain
continuam requisitos de segurança distintos.

HTTPS real é obrigatório para auth ou mutations. Tailscale é defesa em profundidade e controlo de
alcance; não substitui WebAuthn, membership ou revogação.

## Consequências

A fundação server-side de passkeys, contas, cookie de sessão, CSRF, `VaultMembership` e bootstrap
one-time está implementada e testada. A UI browser de WebAuthn continua fora de scope. As rotas de
records cifrados exigem Owner e nunca aceitam material de unlock como credencial.
