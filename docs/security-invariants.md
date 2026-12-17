> **Emenda de produto, 2026-10-10:** [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# Invariantes de segurança

1. Passwords principais, VEKs, MKs, campos decifrados, dados de recuperação e valores do clipboard nunca são persistidos ou registados em logs.
2. Cada payload sensível persistido é protegido por uma construção AEAD revista; uma falha de autenticação não devolve plaintext.
3. Cada cifra gera um nonce novo por CSPRNG. Um par nonce/chave nunca é reutilizado.
4. Os parâmetros KDF são versionados, limitados antes da alocação e autenticados pelo contexto da chave embrulhada.
5. Algoritmos, versões de envelope ou de base de dados desconhecidos, e downgrades inseguros, falham fechados.
6. Os caminhos persistentes da aplicação Windows são filhos de `%LOCALAPPDATA%\PocketVault` e são resolvidos exclusivamente por `AppDataVaultPaths` (ADR-0037); os caminhos de deployment do Server são configurados separadamente. Nada de dados persistentes junto do executável nem numa drive fixa. Um ficheiro escolhido num diálogo do sistema operativo e lido uma única vez, sem escrita, cópia, reabertura, registo ou logging, é input efémero; ver ADR-0008. **Exceção explícita (ADR-0093, 2026-11-17):** a *pasta de destino* de cópias de segurança externas `.pvbak-full` v2 é escolhida pelo utilizador num diálogo do sistema e pode estar fora de `%LOCALAPPDATA%` (disco externo, pasta OneDrive); o cofre, o estado do agendador e o ponteiro `external-backup-destination.json` continuam sob `AppDataVaultPaths`, só se escreve esse formato (nunca v1) e o ponteiro guarda apenas o caminho da pasta. Não relocaliza o cofre nem autoriza dados persistentes junto do executável.
7. O lock é idempotente e revoga o acesso antes de a navegação da UI terminar.
8. A limpeza do clipboard ocorre apenas se o PocketVault ainda possuir a respetiva sequência.
9. As migrações exigem backup cifrado validado e transação.
10. Nenhuma decisão de segurança pode depender de o host estar livre de malware; a UI e a documentação declaram este risco residual.
11. Os logs de Production só contêm IDs de evento permitidos e resultados genéricos, estando desativados por omissão.
12. Credenciais e cofres reais são proibidos em controlo de versão, testes, fixtures, capturas de ecrã, relatórios de issues e artefactos de crash.
13. *(Retirada.)* A garantia do Creator (atualização/reparação autenticada, ADR-0009) deixou de se aplicar quando o Creator foi removido na Fase 1 do ADR-0037.
14. *(Retirada.)* O lock de emergência por perda de volume removível (ADR-0016) deixou de se aplicar quando o Desktop deixou de ser portátil no ADR-0037. O Desktop usa os caminhos persistentes definidos na invariante 6; não existe monitor de remoção de volume.
15. Qualquer array copiado de `VaultAccess.VaultKey` é zerado num `finally`, tanto no sucesso como na falha. A revogação limpa o buffer que possui mas não alcança uma cópia; uma cópia que sobreviva à operação é uma cópia da VEK que nenhum caminho de emergência consegue apagar.
16. Nenhum valor derivado da chave do cofre chega à persistência por `VaultService` ou `VaultNoteService` após revogação. Zerar o buffer não alcança um chamador que já detenha um span sobre ele; por isso cada escrita de `VaultService` chama `VaultAccess.ThrowIfRevoked()` imediatamente antes de persistir — incluindo a importação em lote, que faz commit com `CancellationToken.None` e não pode depender do cancelamento (ADR-0016).
17. Escritas de metadata de segurança iniciadas por sessões (`TOTP` e definições de bloqueio) passam `VaultAccess` até ao provider SQLite, que chama `ThrowIfRevoked()` imediatamente antes de `CommitAsync` (ADR-0016). Uma revogação anterior à barreira impede a confirmação; um commit síncrono já iniciado não é interrompido. Criação, recuperação e FIDO sem sessão continuam no overload legado, sem esta barreira. A regressão é sintética e cobre o provider/caminho testado; não generalizar para todos os writers.
18. A memória de trabalho da derivação de chave não sobrevive à derivação. Konscious não limpa os seus arrays `ulong[]` por lane, e os blocos finais ficam a um hash da chave derivada (RFC 9106 §3.2). `Argon2idKeyDerivationService` escreve por isso a chave num array pinned — nenhuma compactação pode deixar uma cópia movida — zera o output da biblioteca e as suas cópias de input e, quando as lanes ficam inalcançáveis, pede uma recolha agressiva que as descomite. Isto remove o resíduo do processo; não limpa páginas que o sistema operativo já possa ter escrito no page file.
19. O kit de recuperação é uma credencial separada e só pode existir em memória durante apresentação/entrada. A base guarda exclusivamente o descriptor PVKR cifrado da VEK; o schema 4 exige descriptor íntegro e correspondente ao Vault ID/Vault Key ID. A migração exige backup profundo e commit CAS atómico, recusa cofres com estrutura local de sync e bloqueia restauros pré-kit sobre um cofre ativo schema 4. Não prometer que a rotação revoga backups antigos.
20. O servidor Web limita globalmente cada corpo HTTP a 2 MiB em Kestrel e IIS, preservando limites inferiores por endpoint; o caminho Kestrel foi exercitado localmente com 413. Este teto não limita concorrência, tráfego agregado nem DDoS, e a configuração efetiva de IIS/proxy continua gate de deployment.
21. A fotografia de perfil é dado da conta fora do cofre: só uma imagem recodificada até 256 × 256/50 000 bytes por conta, sem original ou metadata. A conta vem da sessão Web ou do bearer Desktop validado; escrita Desktop exige scope OAuth consentido, a Web mantém antiforgery e os bytes só são devolvidos à própria conta com `private, no-store`, MIME fixo e `nosniff`. O serviço e administradores SQL podem ver a foto; backups seguem a retenção existente. Ver [ADR-0094](decisions/ADR-0094-fotografia-de-perfil-partilhada.md).
22. `admin_auth_audit` permanece append-only. O comando local de arquivo lê um snapshot e usa cifragem/assinatura existentes, mas não autoriza alteração/purge nem prova autenticidade anterior à captura. Não apagar linhas até decisão de retenção e validação externa de imutabilidade/leitura de volta; arquivo local não fecha os gates de capacidade, alertas ou limite agregado de entrada.

## Server e clientes oficiais (ADR-0036/0037)

O Server é a fonte da verdade do estado cifrado. Web, Windows/Desktop e Browser Extension são clientes
oficiais; as invariantes abaixo aplicam-se a todos e somam-se às invariantes de sessão do Desktop acima.
O Web escreve e guarda o seu próprio cofre (ADR-0036); desde o ADR-0038 é mantido como companheiro do Desktop, que é o
produto. Estas invariantes valem para o servidor e para o cliente do Web e não substituem as do Desktop acima, que
continuam a valer por inteiro. O browser não garante limpar a área de transferência: a interface do Web tem de o dizer.

- Os clientes fazem KDF, unwrap, cifra e decifra localmente; o Server não recebe MK/VEK utilizável nem
  plaintext do vault. A password de conta é enviada ao Identity; se o utilizador reutilizar exatamente
  a Master Password como password de conta, o servidor recebe esse mesmo texto. Não declarar não
  transmissão absoluta enquanto a identidade Web usar esta credencial. O Server guarda/devolve
  ciphertext e metadata necessária, sem índices plaintext de nome, utilizador, URL, etiqueta ou conteúdo.
- O Desktop usa o rótulo genérico `PocketVault Desktop` por omissão ao registar o dispositivo; o nome
  do computador não é enviado automaticamente. Um rótulo escolhido pelo utilizador continua a ser
  metadata de conta transmitida ao Identity.
- Account authentication autoriza pedidos à API; vault unlock deriva e usa chaves no cliente. A
  sessão da conta não pode derivar, recuperar nem substituir chaves do vault.
- A Browser Extension usa authorization code PKCE S256, TOTP da conta e consentimento revogável.
  Os codes e tokens são aleatórios e só os seus hashes ficam na base; o token é curto, não tem
  refresh e autoriza `vault.read`; só com os dois gates de configuração (`EntryWritesEnabled` e
  `EntryWriteSecurityReviewApproved`) pode também autorizar `vault.read vault.entries.write` (token de
  5 minutos, POST/PUT de `entries` do próprio cofre, revisão 1 na criação e `esperada + 1` na
  atualização; nunca DELETE, notas ou documentos — [ADR-0108](decisions/ADR-0108-revisao-de-seguranca-da-escrita-da-extensao-2026-12-13.md)).
  Cada leitura valida token activo, grant, conta activa e ownership. As rotas Web continuam a exigir cookie e antiforgery.
  O autofill, já implementado, exige ação explícita no popup; injeta apenas no frame principal HTTPS,
  revalida origem/tab/documento/formulário antes de preencher e não submete o formulário. O matching
  é exact-host/porta por omissão; subdomínios exigem opção explícita. A página recebe o plaintext dos
  campos preenchidos e pode lê-lo; overlays e comportamento do browser comprometido não são mitigados.
- Comprometer apenas o armazenamento/API, sem controlar o código cliente confiável, não fornece
  plaintext. O Server ainda pode omitir, repetir, reordenar ou reverter ciphertext conforme o limite
  de confiança do ADR-0030; CAS e StoreVersion não são prova anti-rollback.
- Um cliente, browser, sistema operativo ou caminho de entrega de código comprometido pode observar secrets durante uma sessão desbloqueada. O cliente Web é entregue pelo deployment do Server; código Web substituído por um deployment comprometido pode tentar capturar secrets. A CSP reduz algumas classes de injeção, mas não autentica os bytes servidos pelo mesmo deployment. Este risco, registado em ADR-0025/0037 e `threat-model.md`, requer controlos operacionais do host a escolher antes da distribuição.
- A extensão usa `activeTab`/`scripting` sob ação do utilizador, sem `content_scripts` estáticos nem
  `host_permissions` obrigatórias no manifesto. Com o pedido «Guardar password?» ativo (opcional, permissão
  de host concedida pelo utilizador) regista dinamicamente um content script só em páginas HTTPS, fora do
  servidor PocketVault; a password capturada vive só na memória do service worker (2 minutos) e nunca vai à
  página nem à barra. A CSP fixa as páginas da extensão e limita `connect-src`
  ao endpoint HTTPS configurado no build (o diagnóstico loopback foi removido em 2026-12-13). Autofill é leitura
  de ciphertext, desbloqueio no contexto offscreen volátil e preenchimento explícito; validar a
  instalação e o runtime real em Chrome/Edge continua pendente.
- A persistência local no browser é autorizada apenas na rota isolada `/vault-local` e nos limites da
  [ADR-0057](decisions/ADR-0057-persistencia-cifrada-local-no-browser.md): IndexedDB contém header PVHC,
  envelopes cifrados, IDs opacos e revisões aleatórias; sem documentos, conta/API, Cloud, backup ou
  recuperação. `/vault` remoto e `/vault-demo` volátil mantêm fronteiras próprias. O perfil pode ser
  limpo/evicto, e código same-origin comprometido pode observar dados enquanto desbloqueados.
- A escrita em produção fica atrás de `Vault:WritesEnabled` (desligada por omissão) e só se liga depois de o backup completo
  (base, documentos e cópia externa ao host) estar provado a restaurar.
- Os blocos dos documentos ficam numa pasta **fora** da pasta do site (`Vault:DocumentsPath`); o servidor recusa arrancar
  com uma pasta dentro do site. Os componentes de caminho vêm só de GUIDs e de um índice validado, nunca de texto do cliente.
- Cada tipo de registo tem o seu limite de envelope (entrada 1 MiB+128, nota 512 KiB+128, metadados de documento 64 KiB+128)
  e um bloco cifrado tem no máximo 1 MiB + 94 bytes.
- Uma escrita repetida com a mesma `Idempotency-Key` e o mesmo pedido devolve a primeira resposta; com outro pedido é um erro.
  A resposta guardada nunca leva envelopes nem conteúdo.
- Apagar é um tombstone sem envelope (ADR-0030); o conteúdo de um documento só sai do disco passado o período de retenção.
- Nada de PVLT, AAD, KDF ou propósito de envelope novo ou alterado: o `PvDocFormat` e os testes de interoperabilidade com o
  cliente C# Windows são o oráculo de formato.
  C# do Desktop são o oráculo de formato.

## Desenho histórico G4/SyncAgent (ADR-0039)

> **Histórico:** esta secção regista o desenho de sincronização associado ao G4/SyncAgent. ADR-0046 retirou G4/VPN dos requisitos do produto e adotou Desktop local + Web alojada sincronizada. Não tratar estes runbooks como requisitos de alojamento atuais; validar o código de sync existente conforme o ADR-0046. As invariantes de segurança que também se aplicam ao sync continuam em vigor.

- O transporte de sync vive no adaptador `PocketVault.Sync` e na sua fábrica da raiz de composição Desktop. A app não envia dados do cofre pela rede através do atualizador. A exceção estritamente limitada é `PocketVault.Infrastructure.Updates`: consulta apenas manifesto/assinatura/instalador público, valida a assinatura offline fixada no cliente e nunca lê o cofre. Core e Application não referenciam tipos de rede; `NetworkBoundaryTests` verifica que as referências App/Infrastructure ficam limitadas às fábricas/adaptadores aprovados (ADR-0057).
- O agente **nunca** tem a chave do cofre, **nunca** abre o `vault.db` e só move ciphertext. Só a app desbloqueada valida o AEAD de um registo remoto e o aplica, pelos serviços de `Application`, com `ThrowIfRevoked` (invariante 16).
- A credencial de dispositivo é própria, revogável e limitada às rotas de sync e de backup; guarda-se com DPAPI do utilizador e **nunca** em claro num ficheiro, num log ou numa mensagem. Nunca se reutiliza o cookie nem o TOTP do browser.
- Nenhum registo, caixa de entrada ou de saída, nem mensagem de erro do agente contém texto em claro, chave, password ou a credencial.
- Conflitos nunca se resolvem por relógio do cliente nem em silêncio: guardam-se as duas versões cifradas.
- Emparelhar substitui o cofre local só depois de um `.pvbak` cifrado do cofre local estar feito e verificado, e com confirmação explícita.
- A rota de `.pvbak` do servidor só escreve, nunca lê, lista nem apaga; trata o ficheiro como opaco; guarda-o fora da pasta do site; e regista dispositivo, tamanho, SHA-256 e data (sem conteúdo).
- A mudança da password principal está bloqueada enquanto o sync estiver ligado.
- Qualquer escrita em Production continua sujeita aos gates de backup/restauro aprovados; não executar sem autorização operacional.

## Vários utilizadores (ADR-0040, decidido e por implementar)

Valem quando o serviço tiver mais de uma conta. Não substituem as do Web nem as do Desktop.

- **Isolamento entre contas.** Cada rota verifica no servidor que o cofre pedido pertence à conta autenticada; um identificador de cofre ou de registo conhecido nunca concede acesso. A conta A nunca lê, escreve, lista, apaga nem gasta a quota da conta B, nas rotas de registos, documentos, sync e backups.
- **Testes de isolamento entre contas** em todas as rotas que tocam num cofre, incluindo as de documentos e as de `.pvbak`.
- **O bloqueio por tentativas é por conta** e nunca bloqueia outra conta. Um pedido de início de sessão ou de registo responde da mesma forma para uma conta que existe e para uma que não existe (sem enumeração).
- **Quotas e limites por conta** (armazenamento, dispositivos, tamanho e número de backups), além dos limites de taxa por origem.
- Nenhum registo, métrica, mensagem de erro ou ficheiro mistura contas nem contém texto em claro, chaves, passwords ou credenciais; os registos operacionais não guardam conteúdo.
- Eliminar uma conta elimina os seus cofres, documentos, credenciais de dispositivo e backups dentro do prazo declarado, e isso é testado.
- **Nenhum utilizador externo antes** de o modelo de contas (M1), a exposição pública endurecida (M2) e as obrigações legais e operacionais (M3) do ADR-0040 estarem cumpridas, incluindo o backup gate do ADR-0036 para todos os cofres.
## Server e cliente Web (ADR-0037)

O PocketVault Server mantém o estado autoritativo partilhado do cofre cifrado. Web e Desktop são clientes oficiais.
Estas invariantes descrevem garantias implementadas no Server/cliente Web e não substituem as do Desktop acima.

- O Server não recebe MK/VEK utilizável nem campos do cofre em claro; valida forma, limites, autorização e
  revisão e guarda bytes opacos. A credencial de conta chega ao Identity por HTTPS. Como pode ser reutilizada
  como password principal, não afirmar que esse valor nunca chega ao servidor. Não criar índices plaintext.
- Esta é uma fronteira de confidencialidade do conteúdo, não ausência total de conhecimento: conta, Vault ID, IDs/tipos
  opacos, revisões, tamanhos, cursores, tombstones e tráfego são metadata visível.
- A escrita em Production fica atrás de `Vault:WritesEnabled`, desligada por omissão, e só se liga depois de o backup
  completo — base, documentos e cópia cifrada fora do host — estar provado a restaurar num local limpo.
- Os blocos dos documentos ficam fora da pasta do site (`Vault:DocumentsPath`); componentes de caminho vêm apenas de
  GUIDs e índice validado, nunca de texto do cliente.
- Cada tipo de registo tem limite próprio (entrada 1 MiB+128, nota 512 KiB+128, metadata de documento 64 KiB+128) e um
  bloco cifrado tem no máximo 1 MiB + 94 bytes.
- Uma escrita repetida com a mesma `Idempotency-Key` e o mesmo pedido devolve a primeira resposta; com outro pedido é
  conflito. A resposta retida não contém envelopes nem conteúdo.
- A credencial Desktop é aleatória, opaca, ligada a uma instalação e a um cofre e guardada no Server apenas como
  SHA-256. Expiração, revogação, conta ativa, membership Owner e binding ao `VaultId` são verificados em cada pedido.
- Cookie Web e bearer Desktop apresentados no mesmo pedido são recusados. Antiforgery continua obrigatório para
  cookies; só um bearer já resolvido dispensa antiforgery nas mutations partilhadas do cofre.
- Atualizar e apagar são CAS sobre `expectedRevision`; um conflito não escreve nem avança `StoreVersion`.
- Snapshots de ressincronização expiram após cinco minutos. A criação de um novo snapshot remove os já expirados e os respetivos registos em cascata; a limpeza é oportunista e não corre enquanto não houver nova criação.
- O transporte Desktop de mutações recebe a chave de idempotência da futura outbox, não a substitui nem repete o
  pedido por iniciativa própria, e só aceita uma confirmação com o mesmo `RecordId` e `Revision` enviados.
- Apagar cria tombstone sem envelope. A política final de retenção de tombstones e de conteúdo de documentos continua
  por fechar antes da distribuição pública.
- PVLT, PVHC, AAD, KDF e propósitos de envelope continuam definidos pelo formato partilhado e pelos testes de
  interoperabilidade Desktop/browser. O Server não inventa nem interpreta plaintext.
- Um servidor que controla o JavaScript servido pode atacar a sessão Web; CSP, HTTPS e dependências fixadas reduzem a
  superfície, mas não transformam esse cenário numa garantia de zero-knowledge contra servidor comprometido.

## Sincronização Desktop — implementada e exercitada com dados sintéticos

Os pontos seguintes são garantias do percurso Desktop/Server que têm implementação e testes locais/HTTP. Não são
evidência suficiente para ligar Production: TLS, permissões, backup/restauro e comportamento no deployment continuam
gates operacionais separados.

- alterações locais confirmam-se primeiro no cofre local e não dependem da rede;
- intenções pendentes e o cursor têm de sobreviver a reinício, lock e indisponibilidade;
- alterações remotas só avançam o cursor depois de aplicação local durável;
- conflitos preservam ambos os lados e nunca usam timestamps ou last-write-wins silencioso; a matriz de entradas,
- respostas tardias não podem publicar plaintext nem persistir material derivado da VEK depois de revogação;
- autenticação de conta/instalação usa um campo/credencial distinto do material de unlock; a pessoa pode escolher por
  reutilização o mesmo texto para a password de conta e a principal, pelo que a igualdade absoluta não é garantida
  pelo protocolo. A credencial Desktop fica no envelope privado protegido pelo VEK, saindo apenas como lease
  temporário para o handler bearer, sem cookies fornecidos pelo chamador.

O Desktop faz push/pull explícito quando a pessoa o inicia e conserva a utilidade offline quando não existe rede. A
prova atual é sintética/local; a confirmação equivalente no deployment real, incluindo lock, reinício, falha de rede e
restauro, continua obrigatória antes de promover o sistema ou aceitar dados reais.

## Invariantes de licenciamento — Fase 3A

A prova Lifetime é separada de passwords/chaves/formato do cofre. Assinatura confiável concede só Lifetime local, nunca cloud/Web/sync. Revalidar bytes guardados; não aceitar públicas do cliente. Sem expiração offline artificial. Privada exclusivamente no backend futuro, sem chave predefinida/composição real nesta fase. Conta assinada não substitui autenticação/elegibilidade backend. Cópia, rollback e revogação offline são limites explícitos no ADR-0051.

## Invariantes de enforcement — Fase 3B (2026-10-15)

- Só direitos Lifetime Local devolvidos por `LocalLicenseService` após revalidação da prova permitem mutações Premium locais. A UI nunca concede direitos; o keyring de release vem da composição confiável e permanece vazio até uma pública aprovada.
- Escritas de notas/documentos, importação/substituição, attachments e re-encriptação de conflito voltam a verificar a autorização na fronteira de persistência. Construção sem authorizer falha fechada.
- A negação não elimina dados existentes nem altera passwords. Leitura, exportação explícita, recuperação e eliminação explicitamente pedida mantêm-se disponíveis.
- Push não envia/não reconhece lote Premium negado. Pull rejeita a página sem aplicar conteúdo nem avançar cursor; rascunhos e conflitos continuam recuperáveis. A política reside em Application, sem dependência comercial no transporte `PocketVault.Sync`.
- Aplicam-se as regras de dados sintéticos, ausência de plaintext em logs e paths persistentes via `AppDataVaultPaths`. A licença não altera formato/criptografia do cofre. A decisão do ADR-0037 mantém USB/Portable Mode não suportado.

## Listagem Web de registos — limite operacional (2026-10-15)


> **Emenda de produto Web — 2026-10-20:** por decisão explícita do proprietário, a password usada para autenticar a conta Web é também reutilizada pelo browser para derivar localmente a chave do cofre. O endpoint Identity já recebe essa password no pedido HTTPS de início de sessão e persiste apenas o hash ASP.NET Identity; não a regista nem a persiste em claro. Esta escolha remove a separação/garantia de conhecimento-zero que OPAQUE pretendia oferecer: o servidor de autenticação pode observar a password durante o pedido. MK, VEK, conteúdo decifrado e ciphertext de cabeçalho continuam a não ser enviados em claro. Esta exceção prevalece sobre a frase anterior de que o Server nunca recebe a Master Password e deve ser revista antes de qualquer anúncio de segurança do produto.


> **Correção documental — 2026-10-24, clarificada pela ADR-0064:** no registo moderno, password da conta e password principal são campos distintos e a interface recusa igualdade; o campo principal fica no browser. Identity recebe a password de conta por HTTPS, não um campo de password principal. Esta observação não demonstra desigualdade em todos os fluxos: a atualização de conta legada ainda envia uma password de conta sem a comparar localmente com a do cofre. Como o servidor recebe a password de conta, reutilizar nela o mesmo texto da password principal faria esse valor chegar ao servidor. Não declarar a garantia absoluta até resolver o caso sem tornar a recuperação da conta dependente do cofre.

A listagem `GET /api/vaults/{vaultId}/records/{recordType}` usa `after` (GUID opcional) e `limit` de 1–100 (predefinição 100), com resposta `{records,nextAfter}`. O store usa keyset crescente por `record_id`; cada consulta PostgreSQL e resposta HTTP está limitada a 100 linhas. O consumidor percorre páginas sequencialmente e pode acumular a lista completa, pelo que a memória total continua proporcional ao número de registos. Não existe limite agregado em bytes: 100 envelopes de entrada máximos contêm 139 827 200 bytes de caracteres Base64; com os campos JSON da resposta, a estimativa é cerca de 139,84 MB (133,36 MiB), não 140 MiB. É uma estimativa do corpo, não uma medição de memória. O risco Minor mantém-se antes da exposição pública. Páginas lidas separadamente não garantem vista estável perante escritas concorrentes; não tratar a listagem como snapshot consistente.

**Correção de cursor — 2026-10-15:** `after` também é validado por identidade de cofre e tipo: cursor inexistente ou alheio recebe 400; um cursor tombstoned do mesmo conjunto continua válido. Testes de regressão: 2/2 novos e `EncryptedVaultRecordHttpTests` 18/18 com PostgreSQL descartável. A revisão final encontrou este caso após a suite integral; não foi repetida a suite completa depois da correção.

## Recuperação da conta nunca recupera o cofre — ADR-0064

Autenticação de conta, verificação de email, recuperação de MFA, passkey, sessão e autorização de dispositivo não são credenciais criptográficas do cofre. Repor a password da conta só pode alterar identidade/sessões; não pode obter, substituir ou reconstruir o cabeçalho/chave/conteúdo cifrado. Data Protection tem finalidades internas do host — framework, TOTP de conta e outbox — e não protege nem recupera MK/VEK ou plaintext do cofre.

Desktop mantém os meios criptográficos locais já existentes. Web, Cloud e Sync transportam ciphertext; a password enviada ao Identity é a credencial de conta e pode coincidir com a principal por reutilização, pelo que não há garantia de que o texto nunca seja observado pelo servidor. A reposição local da conta por email exige prova duradoura atual, token de uso único, antiforgery e limites; não cria sessão e não recupera nem altera o cofre. Pedidos usam a outbox assíncrona; com SMTP desativado não são admitidos para evitar acumulação na fila partilhada. Uma comparação local antes/depois mostrou distribuições mais próximas, sem provar equivalência temporal em rede/produção. Convites e envelopes Family não estão implementados; membership não concede chave de conteúdo. Não introduzir escrow, backdoor, chave mestra administrativa nem recuperação silenciosa. A perda da password principal e de todos os meios criptográficos legítimos pode resultar na perda definitiva dos dados do cofre. A auditoria e limites atuais estão em [ADR-0064](decisions/ADR-0064-account-recovery-and-vault-crypto-isolation.md) e [relatório](account-recovery-vault-isolation-2026-11-05.md).

22. Partilha entre contas (ADR-0100, desligada por omissão): o servidor nunca abre envolventes; a assinatura de formato 2 cobre expiração, versões de chave e etiqueta de domínio; sem downgrade para o formato 1; chaves privadas de identidade só existem cifradas (`wrapped_private`) com chave derivada por HKDF com rótulo próprio; a identidade do destinatário exige verificação explícita e a mudança de impressão digital bloqueia novas partilhas.

## Nota de emenda — 2026-12-08 (ADR-0105, aceite)

O TOTP deixa de ser invariante obrigatório das contas de cliente (continua obrigatório na administração, ADR-0049). Novos invariantes a manter na implementação: o e-mail nunca abre o cofre nem remove um 2.º fator ativo sem espera de 24 h, avisos e cancelamento; tokens de verificação/reposição só em hash, uso único e expiração; respostas neutras para e-mails existentes e inexistentes. Texto de emenda apenas.
