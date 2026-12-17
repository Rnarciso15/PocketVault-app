// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Fonte única da Política de Privacidade (PT-PT e EN). O gerador `generate-legal.cjs` produz as páginas
// permanentes do site e os ficheiros de `docs/legal/`. Nada aqui é aconselhamento jurídico.
const CONTACT = 'support@pocketvault.pt';
const mail = `<a href="mailto:${CONTACT}">${CONTACT}</a>`;

module.exports = {
  pt: {
    title: 'Política de privacidade',
    lead: 'O que o PocketVault guarda no teu computador, o que chega ao serviço alojado, para quê, durante quanto tempo e como exerces os teus direitos.',
    sections: [
      { id: 'resumo', h: 'Resumo', html: `
<ul>
<li><strong>Uso local, sem conta:</strong> o cofre do Desktop fica cifrado no teu computador. Sem conta Cloud, o PocketVault não envia o conteúdo do cofre para nenhum servidor e não tem telemetria.</li>
<li><strong>Conta Cloud (opcional):</strong> se criares conta para sincronizar, tratamos o teu email, dados de autenticação, sessões, dispositivos e o cofre <em>já cifrado</em> no teu dispositivo, mais os metadados necessários ao funcionamento.</li>
<li><strong>O que não conseguimos ler:</strong> passwords, notas e documentos do cofre, nem os respetivos nomes e etiquetas. A password principal do cofre não é enviada ao servidor.</li>
<li><strong>O que não prometemos:</strong> que «não vemos nada». O servidor recebe a password da <em>conta</em> (guarda só um hash), vê metadados (a que conta pertence cada cofre, tipos, tamanhos, revisões e horários) e, se for comprometido, pode servir código malicioso ao browser. A cifragem reduz o risco; não elimina as obrigações do RGPD.</li>
<li><strong>Sem publicidade, sem análise e sem venda de dados.</strong> Não há planos pagos nem pagamentos no PocketVault.</li>
<li>Tens os direitos previstos no RGPD e podes reclamar à CNPD (secção 11).</li>
</ul>` },
      { id: 'responsavel', h: 'Quem é o responsável pelo tratamento', html: `
<p>O responsável pelo tratamento é <strong>Rodrigo Narciso</strong>, pessoa singular que mantém o PocketVault como projeto académico, gratuito e orientado para código aberto, em Portugal. Contacto para privacidade e exercício de direitos: ${mail}. Não foi designado encarregado de proteção de dados, por não ser obrigatório nestas circunstâncias.</p>
<p>Não publicamos morada postal: o contacto é o email acima.</p>
<p>Nunca envies passwords, códigos de autenticação, chaves de recuperação nem conteúdo do cofre para este contacto: ninguém do PocketVault os pede.</p>` },
      { id: 'local', h: 'O que fica apenas no teu dispositivo', html: `
<p>Quando usas o Desktop sem ligar uma conta, ficam <strong>apenas no teu computador</strong>: o cofre cifrado (entradas, notas, documentos, ficheiros de recuperação e cópias de segurança que gerares), as definições da aplicação e os registos locais sem conteúdo sensível. O Desktop <strong>não envia telemetria</strong>, não exige conta nem licença e abre sem Internet.</p>
<p>Localização dos dados: a instalação tradicional guarda-os em <code>%LOCALAPPDATA%\\PocketVault</code>; a versão distribuída pela Microsoft Store guarda-os em <code>%USERPROFILE%\\PocketVault</code>, fora do armazenamento privado do pacote, para sobreviverem à desinstalação. Quem os apaga és tu: o PocketVault nunca apaga os dados originais ao migrar entre locais.</p>
<p>A password principal, as chaves do cofre e os dados decifrados existem apenas na memória do teu dispositivo enquanto o cofre está aberto. A extensão do navegador, quando a usas, comunica com o Desktop apenas no teu computador (loopback).</p>
<p>Fora do PocketVault, a <strong>Microsoft Store</strong> trata os dados da tua conta Microsoft e da instalação (descarregamento, licença gratuita, atualizações) de acordo com a sua própria política; o PocketVault não recebe esses dados. Na versão da Store, as atualizações são geridas pela Store e o atualizador interno está desligado; na instalação tradicional, o atualizador consulta um servidor de atualizações e este pode ver o teu endereço IP nesse pedido.</p>` },
      { id: 'dados', h: 'Dados tratados quando usas a conta Cloud', html: `
<p>Só se aplica se criares conta e ligares o Desktop ou o cofre Web ao serviço alojado. Os fundamentos jurídicos referem os artigos do RGPD (Regulamento (UE) 2016/679).</p>
<table class="legal-table"><caption>Dados do serviço alojado</caption>
<thead><tr><th scope="col">Categoria</th><th scope="col">Exemplos</th><th scope="col">Para quê</th><th scope="col">Fundamento</th></tr></thead>
<tbody>
<tr><th scope="row">Conta</th><td>Endereço de email; hash da password da conta (nunca a password em claro); estado da conta; nome de apresentação indicado no registo; fotografia de perfil, se a adicionares</td><td>Criar, proteger e identificar a conta</td><td>Execução do serviço pedido (art. 6.º, n.º 1, al. b); consentimento para a fotografia (al. a)</td></tr>
<tr><th scope="row">Autenticação e MFA</th><td>Segundo fator TOTP e códigos de recuperação (guardados cifrados ou em hash); credenciais públicas de passkey (a chave privada fica no teu autenticador)</td><td>Iniciar sessão com segurança e recuperar o acesso à conta</td><td>Execução do serviço; interesse legítimo na segurança (al. f)</td></tr>
<tr><th scope="row">Sessões e dispositivos</th><td>Token de sessão (guardado só como hash, duração de 8 horas); dispositivos Desktop e extensão associados (nome, validade, hash do token); datas de utilização</td><td>Manter a sessão, listar e revogar acessos, travar abuso</td><td>Execução do serviço; interesse legítimo (al. f)</td></tr>
<tr><th scope="row">Cofre cifrado e sincronização</th><td>Cabeçalho do cofre, registos e blocos de documentos <strong>cifrados no teu dispositivo</strong>; identificadores opacos, tipo, tamanho, revisão, apagamentos e horários</td><td>Armazenar e sincronizar o cofre entre os teus dispositivos</td><td>Execução do serviço (al. b)</td></tr>
<tr><th scope="row">Partilha segura entre contas</th><td>Chaves públicas de identidade; envelopes cifrados para o destinatário; conta de origem e de destino, tipo de elemento, permissões, estado e datas</td><td>Entregar um elemento a outra conta individual sem o servidor o poder ler</td><td>Execução do serviço (al. b)</td></tr>
<tr><th scope="row">Dados técnicos</th><td>Endereço IP, data e hora, recurso pedido e user-agent, em registos do servidor e para limitar pedidos abusivos</td><td>Entregar o serviço, deteção e prevenção de abuso e incidentes</td><td>Interesse legítimo (al. f)</td></tr>
<tr><th scope="row">Emails do serviço</th><td>Endereço, assunto e corpo de mensagens de verificação, reposição, avisos de segurança e confirmação de eliminação; estado de entrega</td><td>Comunicar contigo sobre a conta</td><td>Execução do serviço; interesse legítimo na segurança</td></tr>
<tr><th scope="row">Suporte pedido por ti</th><td>O que escreveres ao contactar o suporte (por email ou formulário), o teu endereço de email e as respostas que enviarmos</td><td>Responder ao teu pedido</td><td>Execução do serviço pedido, se tens conta (art. 6.º, n.º 1, al. b); caso contrário, interesse legítimo em responder a quem nos contacta (al. f)</td></tr>
<tr><th scope="row">Feedback privado</th><td>Mensagem, categoria, classificação e respostas opcionais; sem ligação à conta; email só se o deixares</td><td>Melhorar o produto e apoiar a avaliação do projeto académico</td><td>Interesse legítimo (al. f), com as salvaguardas descritas abaixo</td></tr>
<tr><th scope="row">Testemunho público</th><td>O texto e, só se o autorizares, o nome de apresentação</td><td>Mostrar a tua opinião no site</td><td>Consentimento (al. a), que podes retirar em qualquer momento</td></tr>
</tbody></table>
<p>O conteúdo do cofre pode incluir qualquer informação que escrevas, incluindo dados sensíveis. Como é cifrado no teu dispositivo, o servidor não o consegue ler e não o trata para nenhuma finalidade além de o armazenar e sincronizar.</p>
<p>Não tomamos decisões automatizadas com efeitos jurídicos nem criamos perfis de marketing.</p>
<h3>Interesses legítimos (art. 6.º, n.º 1, al. f)</h3>
<ul>
<li><strong>Segurança e prevenção de abuso</strong> (endereço IP, registos, limites de pedidos, sessões): é necessário para proteger contas e serviço e não há alternativa menos intrusiva que o dispense; limitamo-nos ao necessário e aos prazos da secção 9.</li>
<li><strong>Feedback privado</strong> (melhoria do produto e avaliação académica): tratamento de baixo impacto, sem ligação à conta, sem pedir dados desnecessários, conservado no máximo 365 dias; podes opor-te ou pedir o apagamento a qualquer momento (secção 11).</li>
<li><strong>Resposta a quem nos contacta sem ter conta:</strong> usamos apenas a mensagem e o email para responder.</li>
</ul>
<p>Em todos os casos ponderámos o nosso interesse face aos teus direitos e liberdades, e tens direito de oposição.</p>` },
      { id: 'limites', h: 'O que o servidor vê e o que não vê', html: `
<ul>
<li><strong>Não recebemos</strong> a password principal do cofre nem as chaves de cifragem, e não vemos entradas, notas, documentos, nomes, descrições ou etiquetas decifrados.</li>
<li><strong>Recebemos</strong> a password da <em>conta</em> quando a escreves (por HTTPS; guardamos apenas um hash). Se reutilizares o mesmo texto como password principal, ele chega ao servidor: não o faças.</li>
<li><strong>Vemos metadados</strong>: conta, identificador do cofre, tipo e identificadores opacos dos registos, tamanhos, revisões, apagamentos, horários e tráfego.</li>
<li><strong>Limites do desenho:</strong> um servidor comprometido poderia omitir ou reverter dados cifrados ou servir código malicioso ao browser. Recuperar o acesso à conta nunca recupera o cofre; sem a password principal e sem o kit de recuperação, ninguém, nem o autor, consegue recuperar o cofre.</li>
</ul>` },
      { id: 'sincronizacao-partilha', h: 'Sincronização e partilha segura entre contas', html: `
<p>Com a sincronização, o servidor guarda e entrega aos teus dispositivos os mesmos registos cifrados, com os metadados da secção anterior.</p>
<p>A <strong>partilha segura entre contas</strong> é uma funcionalidade opcional e pode estar desativada no serviço. Quando ativa, o elemento é cifrado com uma chave própria, e essa chave é encapsulada para a chave pública do destinatário; o servidor só guarda o envelope e os metadados. Só existem contas individuais: não há grupos, famílias, organizações nem equipas. <strong>Revogar uma partilha impede o acesso futuro, mas não apaga cópias que o destinatário já tenha obtido.</strong> Eliminar uma conta apaga as partilhas enviadas e recebidas por ela, sem apagar dados da outra conta.</p>` },
      { id: 'estado', h: 'Estado atual do serviço alojado', html: `
<p>À data desta versão (6 de dezembro de 2026), o serviço alojado está em <strong>fase beta fechada</strong>: a criação pública de contas está desligada, a escrita de cofres no serviço (e, por isso, a sincronização) ainda não está aberta ao público e a <strong>partilha segura entre contas está desativada</strong>. Estão ativos o envio de emails do serviço (verificação, reposição de password e avisos de segurança), a partir de <code>notifications@pocketvault.pt</code>, pelo servidor de correio do prestador, e a caixa de suporte. O formulário público de feedback e testemunhos não está a receber submissões; o suporte faz-se por email. Esta política descreve também o que acontece quando cada funcionalidade for ativada; avisaremos nesta página.</p>` },
      { id: 'backups', h: 'Cópias de segurança', html: `
<p><strong>No teu computador:</strong> as cópias de segurança (<code>.pvbak</code>) que gerares são tuas, ficam onde as guardares e mantêm o cofre cifrado; tu decides onde as guardar e quando as apagar.</p>
<p><strong>No serviço alojado:</strong> o prestador de alojamento faz cópias de segurança periódicas da infraestrutura. Por isso, dados que apagues ou elimines podem permanecer nessas cópias até ao fim do respetivo prazo de retenção (ver secção 9), sem serem usados para outra finalidade.</p>` },
      { id: 'conservacao', h: 'Quanto tempo conservamos os dados', html: `
<table class="legal-table"><caption>Prazos de conservação</caption>
<thead><tr><th scope="col">Dados</th><th scope="col">Prazo</th></tr></thead>
<tbody>
<tr><th scope="row">Conta, cofre cifrado, dispositivos e partilhas</th><td>Enquanto a conta existir. A eliminação da conta (secção 12) apaga estes dados.</td></tr>
<tr><th scope="row">Sessões Web</th><td>8 horas por sessão; o token é guardado só como hash.</td></tr>
<tr><th scope="row">Códigos e desafios de segurança</th><td>Curta duração e uso único (por exemplo, reposição de password: 30 minutos por omissão).</td></tr>
<tr><th scope="row">Feedback e suporte</th><td>Até 365 dias; depois são eliminados pela administração, ou antes se o pedires. Um testemunho publicado fica até retirares o consentimento.</td></tr>
<tr><th scope="row">Mensagens recebidas na caixa de suporte</th><td>Apagamos as mensagens com mais de 365 dias desde a última troca de mensagens, por revisão manual da caixa feita pelo menos de três em três meses; por isso uma mensagem pode permanecer até cerca de 15 meses. Pedir o apagamento antes é possível a qualquer momento.</td></tr>
<tr><th scope="row">Registos técnicos do servidor (IP, data e hora, pedido, user-agent)</th><td>O PocketVault não mantém um arquivo próprio de registos técnicos. Os registos do alojamento são do prestador: registos de eventos da aplicação visíveis durante 7 dias no painel, e registos de acesso (IP, data e hora, pedido, user-agent) conservados pelo prestador até 6 meses, segundo a política dele; esse prazo é o do prestador e não o definimos nós. Não os usamos para outra finalidade nem os exportamos.</td></tr>
<tr><th scope="row">Cópias de segurança do alojamento (do prestador)</th><td>Cópias diárias automáticas da base de dados, mantidas pelo prestador por cerca de três semanas (21 dias, segundo os termos do prestador, sem garantia); dados apagados podem permanecer nelas até expirarem. Fora delas, o autor faz por vezes cópias manuais pontuais antes de operações de manutenção: apaga-as quando deixam de ser necessárias e, como regra, em 30 dias.</td></tr>
<tr><th scope="row">Tombstone técnico da conta eliminada</th><td>Registo mínimo sem email, hash de password nem nome (apenas identificadores internos e a data de eliminação) para manter a integridade da base de dados.</td></tr>
</tbody></table>` },
      { id: 'destinatarios', h: 'Quem recebe os dados e transferências internacionais', html: `
<ul>
<li><strong>MonsterASP.NET</strong> (MonsterASP.NET s.r.o., Praga, República Checa): alojamento, base de dados SQL Server, armazenamento de ficheiros cifrados e envio de email transacional. Trata os dados do serviço como subcontratante, ao abrigo do acordo de tratamento de dados (artigo 28.º do RGPD) que o prestador aceita nos seus termos para serviços pagos. O serviço está contratado na região «UE»: o painel do prestador indica servidores da União Europeia para o alojamento, a base de dados e o correio, e a política do prestador identifica a Hetzner Online GmbH (Alemanha e Finlândia) como operadora dos centros de dados.</li>
<li><strong>Microsoft</strong> (Microsoft Store): distribui a aplicação e trata os dados da tua conta Microsoft e da instalação como responsável independente.</li>
<li><strong>Buy Me a Coffee</strong>: só se escolheres apoiar voluntariamente o projeto através da ligação externa; é um serviço independente com a sua política (secção 15).</li>
<li><strong>Autoridades</strong>, quando a lei o exigir, e apenas com o mínimo necessário.</li>
</ul>
<p>Não vendemos nem cedemos dados para publicidade. Escolhemos a região da União Europeia e não configuramos transferências de dados pessoais para fora do Espaço Económico Europeu. O prestador de alojamento declara que alguns dos seus próprios subcontratantes (por exemplo, para pagamentos e proteção de formulários do prestador) são sediados nos Estados Unidos, com base no Quadro de Privacidade de Dados UE-EUA ou em cláusulas contratuais-tipo; isso respeita aos dados da conta de cliente do prestador e não ao conteúdo do serviço PocketVault. Se algum prestador independente (por exemplo a Microsoft) tratar dados fora do EEE, fá-lo sob a sua política e com os mecanismos do Capítulo V do RGPD.</p>` },
      { id: 'direitos', h: 'Os teus direitos', html: `
<p>Tens direito de <strong>acesso, retificação, apagamento, limitação, portabilidade e oposição</strong> (artigos 15.º a 21.º do RGPD) e podes <strong>retirar o consentimento</strong> a qualquer momento, sem afetar o tratamento anterior.</p>
<p>Para os exercer, escreve para ${mail} a partir do email da conta. Podemos pedir uma prova razoável de identidade. Respondemos no prazo de um mês, prorrogável nos termos da lei. O conteúdo do cofre exporta-se no Desktop; os dados da conta fornecemo-los em formato estruturado, a pedido.</p>
<p><strong>Reclamação:</strong> podes apresentar queixa à <a href="https://www.cnpd.pt/" rel="noopener noreferrer">Comissão Nacional de Proteção de Dados (CNPD)</a> ou à autoridade de controlo do teu país de residência.</p>` },
      { id: 'eliminacao', h: 'Eliminar a conta', html: `
<p>Podes eliminar a conta na página da conta, com confirmação forte (password da conta, código de autenticação ou de recuperação e a frase de confirmação). A eliminação <strong>apaga sem recuperação</strong> o cofre cifrado e os documentos do serviço, sessões, dispositivos, passkeys, MFA, partilhas enviadas e recebidas e a fotografia, e revoga todos os acessos. Fica apenas um registo técnico mínimo da conta eliminada, sem email, nome nem password, e com a data de eliminação. Enviamos um email de confirmação, quando o envio de email estiver ativo. Os dados que exportaste no teu computador e as cópias de segurança que geraste não são afetados.</p>
<p>O feedback e as mensagens de suporte não estão ligados à conta e seguem o prazo próprio da secção 9, ou o pedido de apagamento. As cópias de segurança do alojamento expiram no prazo da secção 9.</p>` },
      { id: 'seguranca', h: 'Segurança', html: `
<p>Medidas atuais: cifragem do cofre no cliente (AES-256-GCM), HTTPS com HSTS, cookies de sessão <code>HttpOnly</code>, <code>Secure</code> e <code>SameSite=Strict</code>, tokens guardados em hash, autenticação em dois passos e passkeys, limites de pedidos, política de segurança de conteúdos (CSP) restritiva e privilégios mínimos na base de dados.</p>
<p>Não houve auditoria de segurança profissional independente. Existem apenas, e não devem ser confundidos com uma auditoria: <strong>testes automatizados</strong> do código; <strong>revisões internas</strong> feitas pelo autor; e <strong>revisões assistidas por inteligência artificial</strong> durante o desenvolvimento, que podem falhar e não substituem uma auditoria profissional.</p>
<p>O PocketVault é um projeto académico em fase beta, <strong>sem auditoria externa independente</strong>. Estas medidas não eliminam o risco: não guardes aqui informação cuja perda ou divulgação seja crítica sem manteres cópias de segurança tuas. Em caso de violação de dados pessoais, notificaremos a CNPD e, quando exigido, os titulares, nos prazos legais.</p>` },
      { id: 'cookies', h: 'Cookies e armazenamento local', html: `
<p>Só usamos cookies e armazenamento local estritamente necessários e preferências de interface. Não há cookies de publicidade nem de análise. Detalhes na <a href="/cookies/">Política de cookies</a>.</p>` },
      { id: 'donativos', h: 'Apoio voluntário (Buy Me a Coffee)', html: `
<p>O PocketVault é gratuito e nada se desbloqueia com um donativo. Se existir uma ligação de apoio, ela abre o site da Buy Me a Coffee, uma plataforma independente. O PocketVault não usa a sua API nem SDK, não coloca rastreadores, não recebe nem guarda dados de pagamento e não regista quem apoia. O tratamento dos dados do apoio é da responsabilidade da Buy Me a Coffee, segundo a sua política.</p>` },
      { id: 'criancas', h: 'Crianças', html: `
<p>A conta Cloud destina-se a maiores de 16 anos. No registo pedimos uma declaração de que tens 16 anos ou mais; é apenas uma declaração: não verificamos a idade nem guardamos a tua data de nascimento. Se tomares conhecimento de que um menor criou conta, contacta-nos para a eliminarmos. O uso local do Desktop não exige conta.</p>` },
      { id: 'alteracoes', h: 'Alterações a esta política', html: `
<p>Se alterarmos esta política de forma relevante, indicamos a nova data e avisamos na aplicação ou por email antes de entrar em vigor.</p>` },
      { id: 'contactos', h: 'Contactos', html: `
<p>Privacidade, suporte e exercício de direitos: ${mail}. Mais contactos na <a href="/support/index.html">página de suporte</a>.</p>` }
    ]
  },
  en: {
    title: 'Privacy policy',
    lead: 'What PocketVault keeps on your computer, what reaches the hosted service, why, for how long, and how to exercise your rights.',
    sections: [
      { id: 'summary', h: 'Summary', html: `
<ul>
<li><strong>Local use, no account:</strong> the Desktop vault stays encrypted on your computer. Without a Cloud account, PocketVault sends nothing from your vault to any server and has no telemetry.</li>
<li><strong>Cloud account (optional):</strong> if you create an account to sync, we process your email, authentication data, sessions, devices and the vault <em>already encrypted</em> on your device, plus the metadata needed to run the service.</li>
<li><strong>What we cannot read:</strong> vault passwords, notes and documents, or their names and labels. The vault master password is never sent to the server.</li>
<li><strong>What we do not promise:</strong> that «we see nothing». The server receives the <em>account</em> password (it stores only a hash), sees metadata (which account owns each vault, types, sizes, revisions and times) and, if compromised, could serve malicious code to the browser. Encryption lowers risk; it does not remove GDPR duties.</li>
<li><strong>No advertising, no analytics, no sale of data.</strong> PocketVault has no paid plans or payments.</li>
<li>You have the rights set out in the GDPR and can complain to the data protection authority (section 11).</li>
</ul>` },
      { id: 'controller', h: 'Who is the data controller', html: `
<p>The controller is <strong>Rodrigo Narciso</strong>, an individual who maintains PocketVault as a free academic project oriented towards open source in Portugal. Contact for privacy and rights requests: ${mail}. No data protection officer has been appointed because none is required in these circumstances.</p>
<p>We do not publish a postal address: the contact is the email above.</p>
<p>Never send passwords, authentication codes, recovery keys or vault content to this contact: nobody at PocketVault will ask for them.</p>` },
      { id: 'local', h: 'What stays only on your device', html: `
<p>When you use the Desktop without connecting an account, the following stay <strong>only on your computer</strong>: the encrypted vault (entries, notes, documents, recovery files and backups you create), app settings and local logs without sensitive content. The Desktop <strong>sends no telemetry</strong>, needs no account or licence and opens without Internet.</p>
<p>Data location: the traditional installation stores it in <code>%LOCALAPPDATA%\\PocketVault</code>; the Microsoft Store version stores it in <code>%USERPROFILE%\\PocketVault</code>, outside the package's private storage, so it survives uninstalling. You decide when to delete it: PocketVault never deletes your original data when moving between locations.</p>
<p>The master password, vault keys and decrypted data exist only in your device's memory while the vault is open. The browser extension, when you use it, talks to the Desktop only on your computer (loopback).</p>
<p>Outside PocketVault, the <strong>Microsoft Store</strong> processes your Microsoft account and installation data (download, free licence, updates) under its own policy; PocketVault does not receive that data. In the Store version, updates are managed by the Store and the built-in updater is off; in the traditional installation, the updater queries an update server, which can see your IP address in that request.</p>` },
      { id: 'data', h: 'Data processed when you use a Cloud account', html: `
<p>This applies only if you create an account and connect the Desktop or the Web vault to the hosted service. Legal bases refer to articles of the GDPR (Regulation (EU) 2016/679).</p>
<table class="legal-table"><caption>Hosted service data</caption>
<thead><tr><th scope="col">Category</th><th scope="col">Examples</th><th scope="col">Purpose</th><th scope="col">Legal basis</th></tr></thead>
<tbody>
<tr><th scope="row">Account</th><td>Email address; account password hash (never the plain password); account status; display name given at sign-up; profile photo, if you add one</td><td>Create, protect and identify the account</td><td>Performance of the requested service (Art. 6(1)(b)); consent for the photo (a)</td></tr>
<tr><th scope="row">Authentication and MFA</th><td>TOTP second factor and recovery codes (stored encrypted or hashed); public passkey credentials (the private key stays on your authenticator)</td><td>Sign in securely and recover account access</td><td>Performance of the service; legitimate interest in security (f)</td></tr>
<tr><th scope="row">Sessions and devices</th><td>Session token (stored only as a hash, 8-hour lifetime); linked Desktop and extension devices (name, validity, token hash); usage dates</td><td>Keep the session, list and revoke access, curb abuse</td><td>Performance of the service; legitimate interest (f)</td></tr>
<tr><th scope="row">Encrypted vault and sync</th><td>Vault header, records and document blocks <strong>encrypted on your device</strong>; opaque identifiers, type, size, revision, deletions and times</td><td>Store and sync the vault between your devices</td><td>Performance of the service (b)</td></tr>
<tr><th scope="row">Secure sharing between accounts</th><td>Public identity keys; encrypted envelopes for the recipient; sender and recipient accounts, item type, permissions, state and dates</td><td>Deliver an item to another individual account without the server being able to read it</td><td>Performance of the service (b)</td></tr>
<tr><th scope="row">Technical data</th><td>IP address, date and time, requested resource and user agent, in server logs and to rate-limit abusive requests</td><td>Deliver the service, detect and prevent abuse and incidents</td><td>Legitimate interest (f)</td></tr>
<tr><th scope="row">Service emails</th><td>Address, subject and body of verification, reset, security notices and deletion confirmation; delivery status</td><td>Communicate with you about the account</td><td>Performance of the service; legitimate interest in security</td></tr>
<tr><th scope="row">Support you request</th><td>What you write when you contact support (by email or form), your email address and the replies we send</td><td>Answer your request</td><td>Performance of the service you asked for, if you have an account (Art. 6(1)(b)); otherwise legitimate interest in answering people who contact us (point f)</td></tr>
<tr><th scope="row">Private feedback</th><td>Message, category, rating and optional answers; not linked to the account; email only if you leave it</td><td>Improve the product and support the academic project's evaluation</td><td>Legitimate interest (point f), with the safeguards described below</td></tr>
<tr><th scope="row">Public testimonial</th><td>The text and, only if you allow it, the display name</td><td>Show your opinion on the website</td><td>Consent (point a), which you can withdraw at any time</td></tr>
</tbody></table>
<p>Vault content may include anything you type, including sensitive data. Because it is encrypted on your device, the server cannot read it and does not process it for any purpose other than storing and syncing it.</p>
<p>We make no automated decisions with legal effects and build no marketing profiles.</p>
<h3>Legitimate interests (Art. 6(1)(f))</h3>
<ul>
<li><strong>Security and abuse prevention</strong> (IP address, logs, rate limits, sessions): needed to protect accounts and the service, with no less intrusive alternative that avoids them; we limit ourselves to what is necessary and to the periods in section 9.</li>
<li><strong>Private feedback</strong> (product improvement and academic evaluation): low-impact processing, not linked to the account, no unnecessary data requested, kept for 365 days at most; you may object or ask for erasure at any time (section 11).</li>
<li><strong>Answering people who contact us without an account:</strong> we use only the message and email to reply.</li>
</ul>
<p>In every case we weighed our interest against your rights and freedoms, and you have the right to object.</p>` },
      { id: 'limits', h: 'What the server sees and does not see', html: `
<ul>
<li><strong>We do not receive</strong> the vault master password or the encryption keys, and we cannot see decrypted entries, notes, documents, names, descriptions or labels.</li>
<li><strong>We do receive</strong> the <em>account</em> password when you type it (over HTTPS; we store only a hash). If you reuse the same text as the master password, it reaches the server: do not do that.</li>
<li><strong>We see metadata</strong>: account, vault identifier, record type and opaque identifiers, sizes, revisions, deletions, times and traffic.</li>
<li><strong>Design limits:</strong> a compromised server could withhold or roll back encrypted data or serve malicious code to the browser. Recovering account access never recovers the vault; without the master password and the recovery kit, nobody, including the author, can recover the vault.</li>
</ul>` },
      { id: 'sync-sharing', h: 'Sync and secure sharing between accounts', html: `
<p>With sync, the server stores and delivers to your devices the same encrypted records, with the metadata described above.</p>
<p><strong>Secure sharing between accounts</strong> is optional and may be switched off on the service. When enabled, the item is encrypted with its own key, and that key is wrapped for the recipient's public key; the server only keeps the envelope and metadata. Only individual accounts exist: there are no groups, families, organisations or teams. <strong>Revoking a share stops future access but does not erase copies the recipient has already obtained.</strong> Deleting an account removes the shares it sent and received, without deleting the other account's data.</p>` },
      { id: 'status', h: 'Current status of the hosted service', html: `
<p>As of this version (6 December 2026) the hosted service is in a <strong>closed beta</strong>: public account creation is switched off, vault writes on the service (and therefore sync) are not yet open to the public, and <strong>secure sharing between accounts is disabled</strong>. Service emails (verification, password reset and security notices) are active, sent from <code>notifications@pocketvault.pt</code> through the provider's mail server, as is the support mailbox. The public feedback and testimonial form is not accepting submissions; support is by email. This policy also describes what happens when each feature is switched on; we will announce it on this page.</p>` },
      { id: 'backups', h: 'Backups', html: `
<p><strong>On your computer:</strong> backups (<code>.pvbak</code>) you create are yours, stay where you store them and keep the vault encrypted; you decide where to keep them and when to delete them.</p>
<p><strong>On the hosted service:</strong> the hosting provider makes periodic backups of the infrastructure. Data you delete may therefore remain in those backups until the end of their retention period (section 9), without being used for any other purpose.</p>` },
      { id: 'retention', h: 'How long we keep data', html: `
<table class="legal-table"><caption>Retention periods</caption>
<thead><tr><th scope="col">Data</th><th scope="col">Period</th></tr></thead>
<tbody>
<tr><th scope="row">Account, encrypted vault, devices and shares</th><td>For as long as the account exists. Deleting the account (section 12) removes this data.</td></tr>
<tr><th scope="row">Web sessions</th><td>8 hours per session; the token is stored only as a hash.</td></tr>
<tr><th scope="row">Security codes and challenges</th><td>Short-lived and single-use (for example, password reset: 30 minutes by default).</td></tr>
<tr><th scope="row">Feedback and support</th><td>Up to 365 days; then deleted by the administration, or earlier on request. A published testimonial stays until you withdraw consent.</td></tr>
<tr><th scope="row">Messages received in the support mailbox</th><td>We delete messages more than 365 days after the last exchange, by manual review of the mailbox at least every three months; a message may therefore remain for up to about 15 months. You can ask for earlier deletion at any time.</td></tr>
<tr><th scope="row">Server technical logs (IP, date and time, request, user agent)</th><td>PocketVault keeps no technical log archive of its own. Hosting logs belong to the provider: application event logs visible for 7 days in its panel, and access logs (IP, date and time, request, user agent) kept by the provider for up to 6 months under its policy; that period is the provider's, not ours. We do not use them for any other purpose or export them.</td></tr>
<tr><th scope="row">Hosting backups (provider's)</th><td>Automatic daily database backups kept by the provider for about three weeks (21 days under the provider's terms, no guarantee); data you delete may remain in them until they expire. Apart from those, the author sometimes makes one-off manual backups before maintenance: they are deleted when no longer needed and, as a rule, within 30 days.</td></tr>
<tr><th scope="row">Technical tombstone of a deleted account</th><td>Minimal record with no email, password hash or name (internal identifiers and deletion date only) to keep the database consistent.</td></tr>
</tbody></table>` },
      { id: 'recipients', h: 'Who receives data, and international transfers', html: `
<ul>
<li><strong>MonsterASP.NET</strong> (MonsterASP.NET s.r.o., Prague, Czech Republic): hosting, SQL Server database, encrypted file storage and transactional email. It processes service data as a processor under the data processing agreement (GDPR Article 28) that the provider accepts in its terms for paid services. The service is contracted in the «EU» region: the provider's control panel shows European Union servers for hosting, database and mail, and the provider's policy names Hetzner Online GmbH (Germany and Finland) as the data centre operator.</li>
<li><strong>Microsoft</strong> (Microsoft Store): distributes the app and processes your Microsoft account and installation data as an independent controller.</li>
<li><strong>Buy Me a Coffee</strong>: only if you choose to support the project voluntarily through the external link; an independent service with its own policy (section 15).</li>
<li><strong>Authorities</strong>, when required by law, and only the minimum necessary.</li>
</ul>
<p>We do not sell data or share it for advertising. We chose the European Union region and do not configure transfers of personal data outside the European Economic Area. The hosting provider states that some of its own sub-processors (for example for payments and form protection on the provider's side) are established in the United States, relying on the EU-US Data Privacy Framework or standard contractual clauses; that concerns the provider's own customer-account data, not the content of the PocketVault service. If an independent provider (for example Microsoft) processes data outside the EEA, it does so under its own policy and the Chapter V GDPR mechanisms.</p>` },
      { id: 'rights', h: 'Your rights', html: `
<p>You have the right of <strong>access, rectification, erasure, restriction, portability and objection</strong> (GDPR Articles 15 to 21) and may <strong>withdraw consent</strong> at any time, without affecting earlier processing.</p>
<p>To exercise them, write to ${mail} from the account email. We may ask for reasonable proof of identity. We reply within one month, extendable as permitted by law. Vault content can be exported in the Desktop; we provide account data in a structured format on request.</p>
<p><strong>Complaints:</strong> you may complain to the <a href="https://www.cnpd.pt/" rel="noopener noreferrer">Portuguese data protection authority (CNPD)</a> or to the supervisory authority in your country of residence.</p>` },
      { id: 'deletion', h: 'Deleting your account', html: `
<p>You can delete your account from the account page, with strong confirmation (account password, authentication or recovery code, and the confirmation phrase). Deletion <strong>irreversibly removes</strong> the encrypted vault and documents from the service, sessions, devices, passkeys, MFA, shares sent and received and the photo, and revokes all access. Only a minimal technical record of the deleted account remains, without email, name or password, with the deletion date. We send a confirmation email when email sending is active. Data you exported to your computer and backups you created are not affected.</p>
<p>Feedback and support messages are not linked to the account and follow their own period in section 9, or your deletion request. Hosting backups expire within the period in section 9.</p>` },
      { id: 'security', h: 'Security', html: `
<p>Current measures: client-side vault encryption (AES-256-GCM), HTTPS with HSTS, <code>HttpOnly</code>, <code>Secure</code>, <code>SameSite=Strict</code> session cookies, hashed tokens, two-step authentication and passkeys, rate limits, a restrictive Content Security Policy (CSP) and least-privilege database access.</p>
<p>There has been no independent professional security audit. What exists, and must not be mistaken for an audit, is: <strong>automated tests</strong> of the code; <strong>internal reviews</strong> by the author; and <strong>AI-assisted reviews</strong> during development, which can miss things and do not replace a professional audit.</p>
<p>PocketVault is an academic project in beta, <strong>without independent external audit</strong>. These measures do not remove risk: do not keep information here whose loss or disclosure would be critical without keeping your own backups. In case of a personal data breach, we will notify the CNPD and, where required, the data subjects, within the legal deadlines.</p>` },
      { id: 'cookies', h: 'Cookies and local storage', html: `
<p>We use only strictly necessary cookies and local storage, plus interface preferences. There are no advertising or analytics cookies. Details in the <a href="/en/cookies/">Cookie policy</a>.</p>` },
      { id: 'donations', h: 'Voluntary support (Buy Me a Coffee)', html: `
<p>PocketVault is free and nothing is unlocked by a donation. If a support link exists, it opens the Buy Me a Coffee website, an independent platform. PocketVault uses neither its API nor its SDK, adds no trackers, does not receive or store payment data and does not record who supports it. Processing of support data is the responsibility of Buy Me a Coffee under its own policy.</p>` },
      { id: 'children', h: 'Children', html: `
<p>The Cloud account is intended for people aged 16 or over. At registration we ask for a declaration that you are 16 or older; it is only a declaration: we do not verify age or store your date of birth. If you learn that a minor has created an account, contact us and we will delete it. Local Desktop use needs no account.</p>` },
      { id: 'changes', h: 'Changes to this policy', html: `
<p>If we make a material change, we will show the new date and notify you in the app or by email before it takes effect.</p>` },
      { id: 'contacts', h: 'Contacts', html: `
<p>Privacy, support and rights requests: ${mail}. More contacts on the <a href="/en/support/index.html">support page</a>.</p>` }
    ]
  }
};
