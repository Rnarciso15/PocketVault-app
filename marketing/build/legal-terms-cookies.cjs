// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Fonte única dos Termos e da Política de cookies (PT-PT e EN). Nada aqui é aconselhamento jurídico.
const CONTACT = 'support@pocketvault.pt';
const mail = `<a href="mailto:${CONTACT}">${CONTACT}</a>`;

module.exports = {
  terms: {
    pt: {
      title: 'Termos e condições',
      lead: 'Condições de utilização do PocketVault, um projeto académico gratuito e orientado para código aberto.',
      sections: [
        { id: 'quem', h: 'Quem somos e o que é o PocketVault', html: `
<p>O PocketVault é um gestor de passwords para Windows com cofre cifrado local e, opcionalmente, um serviço alojado para sincronizar. É um <strong>projeto académico, gratuito e orientado para código aberto</strong> mantido por <strong>Rodrigo Narciso</strong>, pessoa singular, em Portugal. Contacto: ${mail}. Estes termos aplicam-se ao software, ao site e ao serviço alojado; a <a href="/privacidade/">Política de privacidade</a> e a <a href="/cookies/">Política de cookies</a> fazem parte deles.</p>` },
        { id: 'gratuito', h: 'Serviço gratuito, sem planos nem pagamentos', html: `
<p>O PocketVault é gratuito. Não há subscrições, planos, licenças pagas, funcionalidades premium nem pagamentos. As quotas de armazenamento do serviço alojado são <strong>limites técnicos</strong>, iguais para todas as contas, e podem ser ajustadas para proteger o serviço.</p>` },
        { id: 'licenca', h: 'Licença do software (AGPL-3.0-only)', html: `
<p>O código-fonte do PocketVault é licenciado ao abrigo da <strong>GNU Affero General Public License, versão 3 (AGPL-3.0-only)</strong>. Podes usá-lo, estudá-lo, modificá-lo e redistribuí-lo nos termos dessa licença. Os componentes de terceiros mantêm as suas licenças. A marca e o logótipo PocketVault não são abrangidos pela licença do código. «Windows» e «Microsoft» são marcas da Microsoft; o PocketVault não é afiliado nem patrocinado por ela.</p>` },
        { id: 'uso-local', h: 'Uso local sem conta', html: `
<p>O cofre local do Desktop funciona sem conta, sem ativação e sem Internet. Os teus dados ficam no teu computador e são da tua responsabilidade, incluindo as cópias de segurança.</p>` },
        { id: 'conta', h: 'Conta Cloud', html: `
<p>Só precisas de conta para a Cloud (sincronização). Deves ter 16 anos ou mais (no registo pedimos uma declaração nesse sentido; não verificamos a idade nem guardamos a data de nascimento), indicar um email teu, proteger as tuas credenciais e usar a autenticação em dois passos exigida pelo serviço. És responsável pela atividade da tua conta. Podes eliminá-la a qualquer momento na página da conta (ver <a href="/privacidade/#eliminacao">Política de privacidade</a>).</p>` },
        { id: 'password-principal', h: 'Password principal e recuperação', html: `
<p>A password principal abre o cofre e <strong>não é enviada ao servidor</strong>. Se perderes a password principal e o kit de recuperação, <strong>ninguém, nem o autor, consegue recuperar o cofre</strong>. Recuperar o acesso à conta não recupera o cofre. Mantém cópias de segurança tuas.</p>` },
        { id: 'uso-aceitavel', h: 'Uso aceitável', html: `
<p>Não uses o serviço para atividade ilegal, para atacar ou sobrecarregar a infraestrutura, para aceder a contas ou dados de terceiros, para contornar limites técnicos ou para armazenar conteúdo cuja posse seja ilícita. Podemos limitar ou suspender contas que o façam, para proteger o serviço e outros utilizadores.</p>` },
        { id: 'partilha', h: 'Partilha segura entre contas', html: `
<p>Se estiver ativa, a partilha segura permite enviar credenciais e notas a outra conta individual. <strong>Revogar uma partilha não apaga cópias que o destinatário já tenha obtido</strong>; partilha apenas com quem confias. Não existem grupos, famílias, organizações nem equipas.</p>` },
        { id: 'estado', h: 'Estado do produto e disponibilidade', html: `
<p>O PocketVault está em fase académica e beta, <strong>sem auditoria externa independente</strong>. O serviço é prestado «tal como está», sem garantia de disponibilidade contínua; pode ser interrompido, alterado ou descontinuado, com aviso razoável quando possível. Faz cópias de segurança do que não podes perder.</p>` },
        { id: 'responsabilidade', h: 'Responsabilidade', html: `
<p>Na medida permitida pela lei, e dado tratar-se de um serviço gratuito, o autor não responde por danos indiretos nem por perdas de dados resultantes de perda de passwords, de falhas do teu dispositivo ou de ausência de cópias de segurança. <strong>Nada nestes termos exclui ou limita a responsabilidade que não possa ser excluída ou limitada por lei, nem os direitos que a lei reconhece aos consumidores.</strong></p>` },
        { id: 'donativos', h: 'Apoio voluntário', html: `
<p>Podes apoiar o projeto de forma voluntária através de uma ligação externa para a Buy Me a Coffee, quando disponível. Um donativo é uma liberalidade: não dá acesso a funcionalidades, quotas, prioridade ou suporte especial, e é processado pela plataforma externa segundo os seus termos.</p>` },
        { id: 'o-teu-conteudo', h: 'O teu conteúdo', html: `
<p>O conteúdo do teu cofre é teu. O autor não adquire quaisquer direitos sobre ele e, por estar cifrado no teu dispositivo, não o consegue ler.</p>` },
        { id: 'alteracoes', h: 'Alterações e cessação', html: `
<p>Podemos alterar estes termos; indicamos a data de atualização e avisamos de alterações relevantes antes de entrarem em vigor. Podes deixar de usar o serviço e eliminar a conta quando quiseres.</p>` },
        { id: 'lei', h: 'Lei aplicável e litígios', html: `
<p>Aplica-se a lei portuguesa, sem prejuízo dos direitos que a lei do teu país de residência te garanta como consumidor. Não há foro exclusivo: podes recorrer aos tribunais legalmente competentes e às entidades de resolução alternativa de litígios de consumo. Dados pessoais: ver a Política de privacidade e o direito de reclamação junto da autoridade de proteção de dados.</p>` },
        { id: 'contactos', h: 'Contactos e suporte', html: `
<p>${mail} ou a <a href="/support/index.html">página de suporte</a>.</p>` }
      ]
    },
    en: {
      title: 'Terms and conditions',
      lead: 'Terms of use for PocketVault, a free academic project oriented towards open source.',
      sections: [
        { id: 'who', h: 'Who we are and what PocketVault is', html: `
<p>PocketVault is a Windows password manager with a local encrypted vault and, optionally, a hosted service for syncing. It is a <strong>free academic project oriented towards open source</strong> maintained by <strong>Rodrigo Narciso</strong>, an individual, in Portugal. Contact: ${mail}. These terms apply to the software, the website and the hosted service; the <a href="/privacy/">Privacy policy</a> and the <a href="/en/cookies/">Cookie policy</a> are part of them.</p>` },
        { id: 'free', h: 'Free service, no plans or payments', html: `
<p>PocketVault is free. There are no subscriptions, plans, paid licences, premium features or payments. Storage quotas on the hosted service are <strong>technical limits</strong>, the same for every account, and may be adjusted to protect the service.</p>` },
        { id: 'licence', h: 'Software licence (AGPL-3.0-only)', html: `
<p>The PocketVault source code is licensed under the <strong>GNU Affero General Public License, version 3 (AGPL-3.0-only)</strong>. You may use, study, modify and redistribute it under that licence. Third-party components keep their own licences. The PocketVault name and logo are not covered by the code licence. «Windows» and «Microsoft» are Microsoft trademarks; PocketVault is not affiliated with or sponsored by Microsoft.</p>` },
        { id: 'local', h: 'Local use without an account', html: `
<p>The Desktop local vault works without an account, without activation and without Internet. Your data stays on your computer and is your responsibility, including backups.</p>` },
        { id: 'account', h: 'Cloud account', html: `
<p>You only need an account for the Cloud (sync). You must be 16 or older (at registration we ask for a declaration to that effect; we do not verify age or store your date of birth), give an email address of your own, protect your credentials and use the two-step authentication the service requires. You are responsible for activity on your account. You can delete it at any time from the account page (see the <a href="/privacy/#deletion">Privacy policy</a>).</p>` },
        { id: 'master-password', h: 'Master password and recovery', html: `
<p>The master password opens the vault and is <strong>not sent to the server</strong>. If you lose the master password and the recovery kit, <strong>nobody, including the author, can recover the vault</strong>. Recovering account access does not recover the vault. Keep backups of your own.</p>` },
        { id: 'acceptable', h: 'Acceptable use', html: `
<p>Do not use the service for illegal activity, to attack or overload the infrastructure, to access other people's accounts or data, to bypass technical limits or to store content that is unlawful to possess. We may limit or suspend accounts that do, to protect the service and other users.</p>` },
        { id: 'sharing', h: 'Secure sharing between accounts', html: `
<p>When enabled, secure sharing lets you send credentials and notes to another individual account. <strong>Revoking a share does not erase copies the recipient has already obtained</strong>; share only with people you trust. There are no groups, families, organisations or teams.</p>` },
        { id: 'status', h: 'Product status and availability', html: `
<p>PocketVault is an academic beta, <strong>without independent external audit</strong>. The service is provided «as is», with no guarantee of continuous availability; it may be interrupted, changed or discontinued, with reasonable notice where possible. Back up anything you cannot lose.</p>` },
        { id: 'liability', h: 'Liability', html: `
<p>To the extent permitted by law, and because the service is free, the author is not liable for indirect damages or for data loss caused by lost passwords, device failures or missing backups. <strong>Nothing in these terms excludes or limits liability that cannot be excluded or limited by law, nor the rights the law gives consumers.</strong></p>` },
        { id: 'donations', h: 'Voluntary support', html: `
<p>You may support the project voluntarily through an external link to Buy Me a Coffee, when available. A donation is a gift: it gives no access to features, quotas, priority or special support, and is processed by the external platform under its own terms.</p>` },
        { id: 'content', h: 'Your content', html: `
<p>Your vault content is yours. The author acquires no rights over it and, because it is encrypted on your device, cannot read it.</p>` },
        { id: 'changes', h: 'Changes and termination', html: `
<p>We may change these terms; we show the update date and notify material changes before they take effect. You may stop using the service and delete your account whenever you wish.</p>` },
        { id: 'law', h: 'Governing law and disputes', html: `
<p>Portuguese law applies, without prejudice to the rights that the law of your country of residence gives you as a consumer. There is no exclusive forum: you may go to the courts that are competent under the law and to consumer alternative dispute resolution bodies. Personal data: see the Privacy policy and the right to complain to the data protection authority.</p>` },
        { id: 'contacts', h: 'Contacts and support', html: `
<p>${mail} or the <a href="/en/support/index.html">support page</a>.</p>` }
      ]
    }
  },
  cookies: {
    pt: {
      title: 'Política de cookies',
      lead: 'Que cookies e armazenamento local usamos, para quê e como mudar a tua escolha.',
      sections: [
        { id: 'resumo', h: 'Resumo', html: `
<p>Só usamos cookies e armazenamento local <strong>estritamente necessários</strong> e preferências de interface. <strong>Não há cookies de publicidade, de análise nem de rastreio</strong>, e não partilhamos dados com redes publicitárias. Como não há categorias facultativas, não precisamos do teu consentimento para o que usamos, mas guardamos a tua escolha e podes alterá-la a qualquer momento em «Preferências de cookies».</p>` },
        { id: 'lista', h: 'O que usamos', html: `
<table class="legal-table"><caption>Cookies e armazenamento local</caption>
<thead><tr><th scope="col">Nome</th><th scope="col">Tipo</th><th scope="col">Para quê</th><th scope="col">Duração</th></tr></thead>
<tbody>
<tr><th scope="row"><code>__Host-PocketVault-Session</code></th><td>Cookie necessário (<code>HttpOnly</code>, <code>Secure</code>, <code>SameSite=Strict</code>)</td><td>Manter a tua sessão na app Web depois de iniciares sessão</td><td>Até 8 horas</td></tr>
<tr><th scope="row">Cookie antifalsificação</th><td>Cookie necessário</td><td>Proteger os formulários (feedback, suporte, ações da conta) contra pedidos forjados</td><td>Sessão do browser</td></tr>
<tr><th scope="row"><code>pocketvault.consent</code></th><td>Armazenamento local necessário</td><td>Lembrar a tua escolha sobre cookies neste browser; nunca sai do browser</td><td>Até a alterares</td></tr>
<tr><th scope="row">Preferências de interface</th><td>Armazenamento local necessário</td><td>Lembrar preferências como o idioma ou a vista, quando as alteras</td><td>Até as alterares ou limpares o browser</td></tr>
<tr><th scope="row">Cofre local no browser (IndexedDB)</th><td>Armazenamento local necessário, só se usares essa funcionalidade</td><td>Guardar uma cópia <strong>cifrada</strong> do teu cofre neste browser; limpar os dados do browser pode apagá-la</td><td>Até a apagares</td></tr>
</tbody></table>
<p>A área de administração usa um cookie próprio, apenas para a administração, e não é usada por visitantes.</p>` },
        { id: 'terceiros', h: 'Terceiros', html: `
<p>O site e a app não carregam scripts, fontes, imagens nem frames de terceiros, e não usam ferramentas de análise. Se clicares numa ligação externa (por exemplo, para apoiar o projeto na Buy Me a Coffee), passas a estar sujeito à política desse site; só nesse momento esse serviço pode colocar os seus próprios cookies. O alojamento do serviço (MonsterASP.NET) recebe, como qualquer servidor, o endereço IP e os dados técnicos do pedido (ver a <a href="/privacidade/">Política de privacidade</a>). Na versão da Microsoft Store, a instalação é tratada pela Microsoft, sob a sua política.</p>` },
        { id: 'gerir', h: 'Como gerir ou apagar', html: `
<p>Usa o botão «Preferências de cookies» no rodapé de cada página. Podes também apagar cookies e dados do site nas definições do browser; isso termina a sessão e pode apagar preferências e o cofre local do browser, se o usares.</p>` },
        { id: 'base', h: 'Fundamento legal', html: `
<p>Cookies e armazenamento estritamente necessários para prestar o serviço pedido estão isentos de consentimento (artigo 5.º da Lei n.º 41/2004, que transpõe a Diretiva 2002/58/CE, «ePrivacy»). O tratamento de dados pessoais associado segue a <a href="/privacidade/">Política de privacidade</a>.</p>` },
        { id: 'direitos', h: 'Os teus direitos e reclamação', html: `
<p>Quanto aos dados pessoais associados, tens os direitos de acesso, retificação, apagamento, limitação, portabilidade e oposição, e podes retirar o consentimento quando o tratamento dele dependa (ver a <a href="/privacidade/">Política de privacidade</a>). Podes apresentar reclamação à <a href="https://www.cnpd.pt/" rel="noopener noreferrer">Comissão Nacional de Proteção de Dados (CNPD)</a>.</p>` },
        { id: 'contactos', h: 'Contactos', html: `<p>${mail}</p>` }
      ]
    },
    en: {
      title: 'Cookie policy',
      lead: 'Which cookies and local storage we use, why, and how to change your choice.',
      sections: [
        { id: 'summary', h: 'Summary', html: `
<p>We use only <strong>strictly necessary</strong> cookies and local storage, plus interface preferences. <strong>There are no advertising, analytics or tracking cookies</strong>, and we share no data with ad networks. Since there are no optional categories, we do not need your consent for what we use, but we store your choice and you can change it any time under «Cookie preferences».</p>` },
        { id: 'list', h: 'What we use', html: `
<table class="legal-table"><caption>Cookies and local storage</caption>
<thead><tr><th scope="col">Name</th><th scope="col">Type</th><th scope="col">Purpose</th><th scope="col">Duration</th></tr></thead>
<tbody>
<tr><th scope="row"><code>__Host-PocketVault-Session</code></th><td>Necessary cookie (<code>HttpOnly</code>, <code>Secure</code>, <code>SameSite=Strict</code>)</td><td>Keep your session in the Web app after you sign in</td><td>Up to 8 hours</td></tr>
<tr><th scope="row">Anti-forgery cookie</th><td>Necessary cookie</td><td>Protect forms (feedback, support, account actions) against forged requests</td><td>Browser session</td></tr>
<tr><th scope="row"><code>pocketvault.consent</code></th><td>Necessary local storage</td><td>Remember your cookie choice in this browser; it never leaves the browser</td><td>Until you change it</td></tr>
<tr><th scope="row">Interface preferences</th><td>Necessary local storage</td><td>Remember preferences such as language or view when you change them</td><td>Until you change them or clear the browser</td></tr>
<tr><th scope="row">Local browser vault (IndexedDB)</th><td>Necessary local storage, only if you use that feature</td><td>Keep an <strong>encrypted</strong> copy of your vault in this browser; clearing browser data may erase it</td><td>Until you delete it</td></tr>
</tbody></table>
<p>The administration area uses its own cookie, for administration only, and visitors do not use it.</p>` },
        { id: 'third', h: 'Third parties', html: `
<p>The site and app load no third-party scripts, fonts, images or frames, and use no analytics tools. If you follow an external link (for example, to support the project on Buy Me a Coffee), that site's own policy applies, and only then may that service set its own cookies. The hosting of the service (MonsterASP.NET) receives, like any server, the IP address and technical data of the request (see the <a href="/privacy/">Privacy policy</a>). In the Microsoft Store version, installation is handled by Microsoft under its own policy.</p>` },
        { id: 'manage', h: 'How to manage or delete', html: `
<p>Use the «Cookie preferences» button in the footer of each page. You can also delete cookies and site data in your browser settings; this ends your session and may erase preferences and the local browser vault, if you use it.</p>` },
        { id: 'basis', h: 'Legal basis', html: `
<p>Cookies and storage strictly necessary to provide the requested service are exempt from consent (Article 5 of Portuguese Law 41/2004, implementing Directive 2002/58/EC, the ePrivacy Directive). Related personal data processing follows the <a href="/privacy/">Privacy policy</a>.</p>` },
        { id: 'rights', h: 'Your rights and complaints', html: `
<p>As regards the related personal data, you have the rights of access, rectification, erasure, restriction, portability and objection, and may withdraw consent where processing depends on it (see the <a href="/privacy/">Privacy policy</a>). You may lodge a complaint with the Portuguese data protection authority, the <a href="https://www.cnpd.pt/" rel="noopener noreferrer">Comissão Nacional de Proteção de Dados (CNPD)</a>, or with the authority of your country of residence.</p>` },
        { id: 'contacts', h: 'Contacts', html: `<p>${mail}</p>` }
      ]
    }
  }
};
