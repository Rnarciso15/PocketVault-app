# ADR-0025 — Fronteira zero-knowledge do PocketVault Web

**Estado:** Aceite — 2026-09-19
**Relacionadas:** ADR-0005 (envelope v2 e cabeçalho autenticado), ADR-0023 (HTTPS HomeCloud com Tailscale)

**Nota de evolução:** a frase histórica no fim deste ADR que mantém Desktop/USB como fonte da verdade foi
substituída pelo ADR-0036. A classificação do Windows como cliente oficial e a extensão directa à API
foram formalizadas pelo ADR-0037. A fronteira zero-knowledge deste ADR mantém-se: nenhum cliente envia
Master Password, chaves de desencriptação ou plaintext ao Server. O risco de código Web malicioso servido
pelo próprio G4 também se mantém explícito; ver `docs/threat-model.md` e ADR-0037.

## Contexto

O PocketVault passa a ter uma interface Web alojada no HomeCloud pessoal. O servidor é acessível apenas
através da tailnet e usa HTTPS, mas esta restrição de rede não transforma o servidor numa fronteira
segura para material criptográfico em claro.

O formato atual do PocketVault já separa a password principal da Vault Encryption Key (VEK):

`password principal -> Argon2id -> password key -> unwrap VEK -> VEK -> dados do cofre`

O cabeçalho persistido contém os parâmetros necessários para esta operação: identificador do cofre,
algoritmo e parâmetros KDF, salt, identificador da VEK e a VEK embrulhada.

A versão Web tem de continuar interoperável com este formato. Não é criado um segundo formato de cofre
nem uma variante criptográfica específica para Web.

O projeto `PocketVault.Web` criado inicialmente usa componentes Blazor Interactive Server. Esse modelo
é adequado para a shell inicial, mas não para operações que recebam a password principal ou mantenham
MK/VEK/plaintext, porque eventos e estado desses componentes podem atravessar a ligação ao servidor.

## Decisão

A fronteira criptográfica da versão Web fica no **browser**.

O servidor PocketVault Web:

- nunca recebe a password principal;
- nunca recebe a password key derivada;
- nunca recebe a VEK em claro;
- nunca recebe campos de entradas, notas ou metadados privados em claro;
- armazena e entrega apenas material cifrado e os metadados estritamente necessários ao protocolo;
- não executa o desbloqueio do cofre em nome do browser.

O browser:

1. recebe e valida o cabeçalho cifrado/autenticado necessário ao desbloqueio;
2. recebe a password principal diretamente numa superfície de execução local ao browser;
3. deriva a password key localmente com Argon2id e os parâmetros persistidos;
4. autentica e desembrulha a VEK localmente;
5. mantém a VEK apenas em memória durante a sessão desbloqueada;
6. decifra apenas os dados necessários à interação atual;
7. elimina, tanto quanto a plataforma permitir, referências e buffers sensíveis ao bloquear, terminar
   sessão ou perder a sessão do cofre.

Nenhum componente Interactive Server pode receber, fazer binding, registar ou processar a password
principal, password key, VEK ou plaintext do cofre.

## Sessão e bloqueio no browser

A VEK desembrulhada só existe como `Uint8Array` enquanto é importada para uma `CryptoKey` AES-GCM
não extractable. O array owned é zerado no fim desse import; a `CryptoKey` fica numa closure privada
de uma sessão por tab. A sessão não expõe getter, bytes raw, `CryptoKey` nem callback de acesso à
chave: só operações semânticas aprovadas, inicialmente decrypt on demand de uma entrada.

Lock é síncrono e idempotente: fecha admissão, avança uma generation monotónica, larga a referência
privada à `CryptoKey`, invalida deadline/timers e descarta referências plaintext controláveis. Toda
operação assíncrona verifica sessão/generation antes de começar, depois de Web Crypto e antes de
publicar o resultado. Assim, uma operação iniciada antes do lock pode ainda terminar internamente no
browser, mas não entrega plaintext nem instala/ressuscita uma sessão antiga; bytes plaintext owned
são zerados no caminho descartado. Não se afirma cancelamento ou destruição física de Web Crypto já
iniciado.

A política inicial é timeout de cinco minutos, com valores futuros limitados a 1/5/15/30; só eventos
reais de teclado, pointer e touch reiniciam o prazo. `visibilitychange` para hidden bloqueia logo;
`pagehide` chama lock best-effort; `beforeunload` não é uma garantia. Timers podem ser atrasados em
background, pelo que deadline é também verificado antes de cada operação e no regresso à página.
Não há coordenação cross-tab neste checkpoint: tabs têm sessões independentes e não se usam
BroadcastChannel ou storage para partilhar estado.

`CryptoKey` não extractable limita extração pelo JavaScript, mas não prova destruição física imediata:
Web Crypto pode manter cópias internas. Strings criadas por `TextDecoder`, `JSON.parse` ou DOM são
imutáveis e não podem ser explicitamente zeradas; pagehide/fechar uma tab/browser também não o
garantem. XSS ou código comprometido no mesmo realm continua fora desta proteção.

## Compatibilidade criptográfica

A implementação Web não define novas primitivas nem novos parâmetros.

Tem de reproduzir o formato existente:

- Argon2id com os parâmetros persistidos no `VaultHeader`;
- salt de 16 bytes;
- política recomendada atual de 256 MiB, 3 iterações e paralelismo 4;
- password key de 32 bytes para o fluxo normal de desbloqueio;
- AES-256-GCM;
- chave AES de 32 bytes;
- nonce de 12 bytes;
- authentication tag de 16 bytes;
- envelope v2;
- `EnvelopeContext` e AAD exatamente compatíveis com o Desktop;
- binding criptográfico estável definido por `VaultEnvelopeBinding.Version`.

A implementação Web não pode reduzir silenciosamente o custo Argon2id por limitações do browser. Um
browser/dispositivo incapaz de executar os parâmetros persistidos deve recusar o desbloqueio de forma
segura em vez de derivar uma chave com parâmetros diferentes.

Antes de existir desbloqueio Web com dados reais têm de existir vetores sintéticos de interoperabilidade
que provem, byte a byte:

1. derivação Argon2id compatível;
2. leitura e validação do envelope v2;
3. construção do AAD compatível;
4. unwrap da VEK produzida pelo Desktop;
5. decrypt de um payload sintético produzido pelo Desktop;
6. quando a escrita Web for introduzida, decrypt no Desktop de envelopes produzidos pelo browser.

Os vetores não contêm passwords, chaves ou dados reais de utilizador.

## Persistência e cache no browser

A password principal, password key, VEK e plaintext não são persistidos em:

- LocalStorage;
- SessionStorage;
- IndexedDB;
- Cache Storage;
- cookies;
- service-worker caches;
- logs, telemetria ou mensagens de erro.

Uma futura funcionalidade offline só pode persistir ciphertext e metadados aprovados explicitamente
para esse fim.

As respostas que transportem material do cofre usam política de cache compatível com `no-store`.

## Réplica cifrada de leitura no servidor

O servidor Web não abre, serve, descobre, copia ou usa como fallback o `vault.db` vivo do Desktop.
Quando a origem de dados Web for autorizada, será uma réplica **separada**, provisionada por um fluxo
que continua por decidir. A origem Desktop/USB permanece a fonte de verdade; esta decisão não autoriza
upload, sincronização, migração, alteração ao formato do cofre ou escrita no SQLite.

A fundação inicial da réplica é uma representação JSON versão `1`, lida por uma abstração sem mutações:
`IEncryptedVaultSnapshotReader.ReadSnapshotAsync`. A forma estrita é:

```text
{ version, header, entries }
header:  { formatVersion, schemaVersion, vaultId, kdfAlgorithm, kdfMemoryKiB,
           kdfIterations, kdfParallelism, salt, vaultKeyId, wrappedVaultKey }
entries: [ { entryId, envelope } ]
```

Não inclui `revision`, notas, documentos, dados de segurança/recuperação, paths, timestamps,
dispositivo, logs nem campos em claro. IDs e blobs são os bytes atuais sem transformação
criptográfica, codificados em Base64URL canónico sem padding. Implementações recusam propriedades
desconhecidas/duplicadas, versões incompatíveis, truncamento, dados vazios, IDs nulos, limites KDF ou
de tamanho inválidos e coleções excessivas. O leitor não cria nem modifica ficheiros; a localização é
configuração explícita, relativa à base portátil, e uma configuração/ficheiro inválido falha fechada.

Os únicos contratos HTTP desenhados nesta etapa são GET same-origin para `/api/vault/header` e
`/api/vault/entries`, com `Cache-Control: no-store` e erros públicos genéricos. Não aceitam password,
MK, VEK ou plaintext e não existem rotas de escrita. A API não é uma decisão de autenticação: identidade,
autorização e a forma segura de provisionar/substituir a réplica ficam deliberadamente pendentes.

## Dependências Web

Não é escolhida nesta ADR uma implementação específica de Argon2id para WebAssembly ou JavaScript.

Antes de adicionar uma dependência criptográfica ao cliente Web é obrigatório verificar:

- implementação e versão de Argon2id suportadas;
- compatibilidade byte a byte com os vetores PocketVault;
- capacidade de executar os parâmetros persistidos sem os enfraquecer;
- origem, manutenção e superfície de supply-chain;
- comportamento de memória;
- ausência de chamadas de rede, analytics ou telemetria;
- política de atualização e pinning da dependência.

WebCrypto pode ser usado para primitivas suportadas apenas depois de os vetores demonstrarem
interoperabilidade com o formato PocketVault.

## XSS e servidor comprometido

Zero-knowledge neste desenho protege os segredos contra armazenamento ou processamento normal no
servidor. Não significa que um browser seja seguro contra código cliente malicioso.

Como o G4 serve o código JavaScript/WebAssembly, um servidor comprometido poderia tentar entregar uma
versão modificada do cliente capaz de capturar a password principal ou as chaves depois do carregamento.
Esta ADR não afirma proteção contra esse cenário.

Por isso a aplicação Web deve reduzir a superfície de execução:

- sem scripts de terceiros;
- sem analytics de terceiros;
- Content Security Policy restritiva;
- proteção contra framing;
- dependências mínimas e fixadas;
- nenhuma construção dinâmica de código sem decisão explícita;
- HTTPS obrigatório no deployment;
- revisão específica antes de qualquer mecanismo de atualização do cliente.

Acesso exclusivo por Tailscale e HTTPS são defesa em profundidade e controlo de transporte/acesso; não
substituem a fronteira criptográfica no browser.

## Estado inicial da versão Web

A primeira versão funcional desbloqueada é **read-only**:

- desbloquear;
- pesquisar;
- listar entradas;
- visualizar uma entrada;
- copiar um campo;
- bloquear.

Criar, editar, eliminar, sincronizar conflitos, MFA, recovery e documentos não fazem parte da primeira
prova de interoperabilidade.

Essas funcionalidades só avançam depois de o caminho de leitura ser interoperável e de as respetivas
fronteiras de segurança estarem definidas.

## Consequências

O `PocketVault.Web` pode continuar a alojar a aplicação e a API, mas o código que manipula segredos tem
de executar exclusivamente no cliente.

A implementação atual de `VaultService`, `VaultAccess` e `SensitiveBuffer` continua a ser a referência
do Desktop; não é movida cegamente para o browser porque as garantias de memória e runtime são
diferentes.

O browser terá uma implementação compatível do protocolo criptográfico, validada contra vetores
produzidos pela implementação .NET existente.

Nenhuma alteração ao envelope v2, ao `VaultHeader`, à política KDF ou ao formato persistido é autorizada
por esta ADR.

Se a interoperabilidade exigir uma mudança de formato, o trabalho para e essa mudança exige ADR
própria, migração versionada, backup cifrado pré-migração e testes de compatibilidade, conforme
ADR-0005.

## Limitações conhecidas

- JavaScript e WebAssembly não oferecem as mesmas garantias de controlo de memória do processo Desktop.
  A limpeza de buffers é best-effort e não prova ausência de cópias feitas pelo runtime.
- Um browser, extensão ou sistema operativo comprometido pode observar plaintext depois do
  desbloqueio.
- Um servidor que consiga substituir o cliente Web servido pode tentar exfiltrar segredos.
- Tailscale reduz a exposição de rede, mas não elimina estas classes de ataque.
- A implementação Argon2id do browser e o seu comportamento com 256 MiB ainda têm de ser medidos.
- MFA, recovery, escrita e sincronização ficam fora desta decisão inicial.


## Atualização de movimento — 2026-11-07

A modernização retira GSAP do cliente Web. As transições de contexto usam Web Animations API, com duração dos tokens, cancelamento da transição anterior do próprio módulo e sem estilos persistentes. As linhas deixam de ter cascata; as revelações de secções da landing são retiradas. Reduz-se uma dependência executada na página com plaintext, sem alterar o limite de confiança do JavaScript servido nem a criptografia. As fronteiras de importação e de leitura de campos continuam testadas; validação integrada ainda em curso no [registo de execução](../modernizacao-integral-execucao-2026-11-07.md).
