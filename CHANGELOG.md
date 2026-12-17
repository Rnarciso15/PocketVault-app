# Registo de alterações

Todas as alterações relevantes do PocketVault ficam registadas aqui, segundo [Keep a Changelog](https://keepachangelog.com/pt-PT/1.1.0/) e [Versionamento Semântico](https://semver.org/lang/pt-BR/) com sufixo `-beta.N` enquanto o produto estiver em beta. O PocketVault é uma demonstração académica: os pagamentos são de teste (Stripe Sandbox) e as versões **não** estão aprovadas para proteger credenciais reais (ver `SECURITY.md`).

Este ficheiro é o registo de desenvolvimento do repositório. O Centro de Ajuda mantém o seu próprio catálogo de versões publicadas (`docs/releases/catalog.yml`), que só ganha uma entrada depois de existir distribuição oficial; ver `docs/github/release-process.md` para a relação entre os dois.

Categorias: **Adicionado**, **Alterado**, **Obsoleto**, **Removido**, **Corrigido**, **Segurança**.

## [Não lançado]

### Removido
- Modelo comercial (Stripe, licenças PVLL, planos, Premium, Família, checkout, demonstrações com prazo) do código, do cliente Web, do site e do Centro de Ajuda; as migrations históricas e as tabelas antigas mantêm-se por compatibilidade.

### Adicionado
- Quotas técnicas iguais para todas as contas e níveis de capacidade 70/85/95 %; páginas de estado PT/EN (404/500/503) e contingência no IIS; painel lateral de detalhe a toda a altura; ZIP determinístico da extensão; modelo de manifesto MSIX x64; núcleo criptográfico da partilha segura (HPKE, RFC 9180) ainda sem rotas; ligação externa opcional ao Buy Me a Coffee.

## [0.6.0-beta.1] — provisório, data por definir

> **Provisória.** Reconstruída a partir de `docs/current-status.md` e do histórico Git entre o commit de origem do `0.5.3-beta.1` (2026-10-22) e a branch final de integração (2026-11-12). **Não é uma versão publicada**: nenhum instalador foi construído a partir destas alterações para publicação, e a validação completa final e o ensaio humano (`docs/release-candidate-plan-2026-11-11.md`) ainda não estão concluídos. A lista só passa a definitiva quando o proprietário confirmar a versão e a data; até lá nada aqui constitui uma promessa de funcionalidade.

### Adicionado

**Desktop**
- Editor de notas de painel único com Markdown aplicado ao escrever, barra com estado, desfazer próprio e «Ver Markdown»; colar HTML/RTF (Word, Google Docs) como Markdown, tabelas GFM editáveis, procurar/substituir, mover e duplicar linhas, mapa de atalhos e exportação para HTML estático. O formato guardado e a cifra não mudaram.
- Botão «Criar backup» passa a criar sempre um backup completo (`.pvbak-full`: base de dados e ficheiros dos documentos), com progresso, cancelamento, aviso de espaço e retenção própria.
- Fluxo de atualizações assinadas offline e kit de recuperação offline do cofre.
- Notas e documentos com ações só de ícone, duplicar nota e edição de documento no sítio.

**Web e conta**
- Editor de notas Web de um só painel com as mesmas capacidades do Desktop (colar com formatação por lista de permissão, tabelas, procurar/substituir, mover, exportar HTML) e imagens cifradas guardadas como documentos.
- Entrada e criação de conta em passos (`/entrar`, `/criar-conta`), com passkey primeiro e indicador de passos; página de Conta; diálogos do Design System no cofre.
- Edição de nome e descrição de documentos e substituição do conteúdo de um documento.
- Identidade de clientes e sessões, direitos Cloud, limitação de pedidos e réplica cifrada do cofre (base da sincronização Desktop–Web).
- Email transacional (SMTP) com fila de saída, para verificação de conta e reposição de password. SMTP real por verificar.

- Registo por convite de uso único, teto de contas e de armazenamento do beta com interruptor de emergência (administração), demonstração Pro Cloud do Sandbox com prazo (45 dias por omissão, renovável) e máximo de 5 clientes Desktop por conta, com lista e remoção em `/account` (ADR-0078).
- Eliminação de conta com confirmação forte (password, segundo fator e frase escrita): apaga sessões, dispositivos, cofres de que a conta é o único membro e enfileira a purga dos documentos em disco; a conta fica como registo sem dados pessoais para manter a faturação consistente (ADR-0080).
- Banner de consentimento de cookies no site, no Centro de Ajuda e no cofre Web: nada facultativo ativo por omissão, escolha guardada só no browser.

**Comercial (Sandbox)**
- Ciclo comercial com Stripe em modo de teste: checkout, webhooks, subscrições, licença Lifetime Local e fila de revisão, com prova de direito Cloud offline (PVCE/v1). Sem cobrança real (ADR-0077).
- Política de disputas e reembolsos em Sandbox: uma disputa aberta ou perdida suspende o direito, uma ganha restaura-o, um reembolso abre revisão manual; ação de operador «Terminar direito» com autenticação reforçada e auditoria; recolha opcional de nome, morada e NIF no checkout (ADR-0083).

**Extensão do browser**
- Popup com tokens oficiais, seleção de cofre legível, desbloqueio com nova tentativa, cores forçadas (alto contraste) e nomes acessíveis.

**Design System, Help e site**
- Tokens gerados e partilhados por WPF, Web e extensão; marcas locais e ícones de sites por URL.
- Fonte do Centro de Ajuda e governação de releases (`docs/releases/`).
- Landing em grafite com benefícios comerciais, ilustrações responsivas e ligação ao LinkedIn.

### Alterado

- Persistência Web migrada para EF Core/LINQ (17 adaptadores e o billing Stripe); o schema SQL Server passa a migrations EF com baseline do DDL histórico (ADR-0066, ADR-0076).
- Quotas de armazenamento passam de `sp_getapplock` para bloqueio por linha na conta; os uploads passam a leases em tabela (`document_upload_leases`) com expiração e renovação. **Exige parar a versão anterior antes de arrancar a nova** (locks incompatíveis).
- Desktop e Web adotam os tokens do Design System (estados, alvos, contraste, hover, interruptores, deslizador, barras de deslocação).
- Textos de conta deixam de usar garantias absolutas («nunca sai do browser», «nunca é enviada»).

### Corrigido

- Registo interrompido da conta Web retoma sem ficar sem saída.
- Passo TOTP só avança (anti-repetição), repetição de deadlocks no store de autorização da extensão e fecho de ligação manual de contexto em pool.
- Conflitos e edições pendentes de documentos; mensagens corretas ao substituir após conflito; guardas ao substituir documentos.
- Limpeza de uploads expirados sem I/O dentro da transação de quota; páginas da cópia do snapshot limitadas em bytes; nome de pasta determinístico quando as maiúsculas variam.
- Correções da revisão independente final e de 19 achados da auditoria de acessibilidade de 2026-11-10 (nomes constantes em botões, lista vazia, `forced-colors`, regiões vivas no Help, foco do checkout, bordas de campos).

### Segurança

- Limites de pedidos por origem (IPv6 por /64), por email normalizado e por conta, tetos globais só como último recurso, `Retry-After` em todas as respostas 429 e `X-Forwarded-*` apenas com proxies configurados.
- Fila de email com quotas (anónimos limitados, reserva para segurança, despacho prioritário) e avisos de segurança em melhor esforço.
- Integridade referencial e retenção de snapshots reforçadas em SQL.

### Removido

- Formulários, lógica e funções de sessão da atualização de conta antiga na interface Web (os endpoints `/api/auth/legacy/*` ficam até à Fase 5).

### Limitações conhecidas

- O parecer de segurança de 2026-10-28 continua «NÃO APTO» até haver revisão externa; usar apenas dados sintéticos.
- Instalador sem assinatura Authenticode (o Windows pode avisar); instalação, atualização e desinstalação ainda não validadas numa VM limpa.
- Por verificar: SQL Server real e carga, SMTP/DNS reais, proxy real, leitor de ecrã, IME, Firefox/Safari e clipboard real do Word/Docs.
- Não há instância Web pública e a sincronização Desktop–Web continua em validação; o alojamento ainda não foi decidido.
- Fora desta versão (backlog congelado): pedido «Guardar password?» na extensão, Firefox, passkeys/TOTP no cofre, saúde das passwords e fugas, imagens e histórico de versões das notas no Desktop, SQLite→EF e apps móveis.

## [0.5.3-beta.1] — 2026-10-22

- Primeira beta pública para teste, distribuída como release de pré-lançamento no repositório de binários `PocketVault-Downloads`: instalador Windows x64 sem assinatura Authenticode. SHA-256 `9cf3797dc8779f298b9552b0631879a6bd160515f433b2241327861b9888de9c`. Origem: commit do repositório de desenvolvimento anterior (não incluído no histórico público).

## [0.4.14-alpha] — 2026-09-08

- Pré-lançamento alpha (a única etiqueta do repositório de desenvolvimento anterior; as ligações de comparação entre versões serão acrescentadas depois de o repositório público existir).
