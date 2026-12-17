# Avaliação preliminar pública e requisitos de fecho — 2026-11-07

## Âmbito e método

Pedido do proprietário: reforçar segurança/CSP no plano, usar ferramentas de avaliação e pesquisar pedidos/queixas de utilizadores de gestores de passwords. Foram usados os sites WAVE/WebAIM e PageSpeed Insights, HTTP direto e Chromium isolado por CDP, apenas com páginas públicas e pesquisa genérica «backup». Nenhuma conta/cofre real, cookie do utilizador, código privado ou segredo foi enviado aos avaliadores. Não foram submetidos formulários de suporte/feedback, feitos scans intrusivos, instalada extensão ou recolhidas respostas de participantes.

Páginas observadas: https://www.pocketvault.pt/ , https://help.pocketvault.pt/ , https://help.pocketvault.pt/pt-PT/cofre-local/ e https://help.pocketvault.pt/pt-PT/comecar/o-que-e-pocketvault/ . A avaliação do cofre autenticado/WPF/extensão pertence às fases anteriores e não é substituída por este ensaio público.

Esta é uma avaliação preliminar, não certificação WCAG, auditoria de criptografia, teste de penetração ou estudo representativo de usabilidade.

## Ferramentas e resultados realmente obtidos

| Verificação | Resultado | Interpretação/limite |
|---|---|---|
| WAVE, início do Help | 0 erros automáticos, 0 erros de contraste, 1 alerta «Redundant link»; AIM 10/10 | Páginas/estilos do Help apareceram corretamente no relatório inspecionado. O alerta precisa de revisão contextual; pontuação não prova acessibilidade/usabilidade. |
| WAVE, artigo «O que é o PocketVault…» | 0 erros automáticos, 0 erros de contraste, 0 alertas; AIM 10/10 | Só este artigo, não todos os artigos/estados do portal. |
| WAVE, landing | Inconclusivo | O relatório carregou sem CSS/imagens corretos e marcou 222 contrastes; a captura direta da landing carregou corretamente. O número e AIM 1,9/10 não são aceites como achados válidos do site sem validação independente. Não enfraquecer CSP para obter uma nota. |
| PageSpeed Insights, Help e landing | Não produziu métricas: «Não é possível resolver…» | Os dois sites responderam HTTP 200 diretamente; consultas A por Google Public DNS tiveram Status 0 e respostas; sem override PocketVault no hosts local. Não foi demonstrado defeito de DNS do site; não inventar nota/performance nem alterar DNS por este resultado isolado. |
| Reflow/labels visíveis por DOM | Landing, categoria e artigo a 320/390/768/1440: zero overflow horizontal e nenhum campo visível sem label/aria-label/aria-labelledby na sonda | Sonda geométrica/semântica limitada; não equivale a zoom real, leitor de ecrã, contraste integral ou adequação dos rótulos. |
| Teclado no início do Help | Primeiro Tab chegou a «Saltar para o conteúdo»; Ctrl+K focou hero-search; Escape ocultou os painéis de pesquisa e conservou o foco no campo | Percurso parcial; não toda a navegação por teclado. |

Capturas e textos reais dos relatórios estão externamente ao repositório em `public-audit-20261107/` na pasta de visualizações do chat. Ficheiros: wave.png/wave.txt, wave-article.png/.txt, wave-landing.png/.txt (ensaio inconclusivo), psi.png/.txt, psi-landing.png/.txt, landing.png, help-local.png, help-article.png e help-search-backup.png. Logs/scripts descartáveis em `%TEMP%/PocketVaultLandingUi20261106`. Não foi criada uma dependência no produto para estes ensaios.

## Achados que entram no plano

### P1 — Resultados/feedback da pesquisa cortados no Help móvel

Observado a 390×844 no início do Help ao pesquisar «backup». A mensagem «Sem resultados. Experimenta outros termos.» ocupa y=353,78…420,56; o ancestral `.hero` tem overflow hidden e termina em y=369,78. Cerca de 50,78 px do painel ficam abaixo do limite de recorte. É um problema funcional de visibilidade, apesar da nota WAVE 10/10.

Correção planeada: garantir que o painel de pesquisa/estado vazio fica visível e alcançável por teclado, sem introduzir overflow horizontal ou sobreposição que esconda o foco. Rever termos com/sem resultados, vários comprimentos, carregamento, erro, Escape e nomes acessíveis. Reproduzir com teste de geometria e inspeção visual antes/depois.

### P1 — Conteúdo essencial de ajuda ainda ausente

A categoria Cofre local respondeu 200 mas mostra «Não existem artigos nesta categoria». Na página inicial, Cofre local e Segurança e privacidade têm 0 artigos; a pesquisa «backup» não encontra resultado. Para uma tarefa de segurança tão básica, a estrutura visual não chega.

Correção planeada: priorizar criar/guardar entradas, backup/restauro, bloqueio/offline e diferenças entre recuperação da conta/cofre, com passos da versão validada; rever cartões de categorias vazias para orientar sem criar becos sem saída. Não publicar drafts ou promessas de funcionalidades futuras para preencher espaço.

### P2 — Alerta de ligação redundante

WAVE sinalizou um alerta na página inicial do Help. Localizar o par de ligações e avaliar se é redundância prejudicial, navegação intencional ou repetição necessária; não retirar links úteis só para reduzir um contador.

### P2 — Revisão dos headers de transporte do Help

Na resposta observada, a landing tem HSTS `max-age=2592000`; não foi observado Strict-Transport-Security no Help. Rever consistência de HTTPS e HSTS no host do Help após validar o ambiente. Não ativar includeSubDomains/preload sem confirmar todos os hosts aplicáveis. A ausência de X-Frame-Options no Help não é tratada isoladamente como vulnerabilidade, pois há frame-ancestors 'none'.

## CSP e segurança observadas

Landing: default-src 'self'; base-uri 'self'; object-src 'none'; frame-ancestors 'none'; form-action 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self'; img-src 'self'; font-src 'self'; manifest-src 'self'; worker-src 'self'; connect-src 'self'. Headers observados: nosniff, no-referrer, Permissions-Policy restritiva, DENY e HSTS.

Help: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'. Headers observados: nosniff e strict-origin-when-cross-origin. A política específica do Help não deve ser substituída pela política mais permissiva do host Web só para uniformizar ficheiros.

Nenhuma política foi modificada. A presença destes headers não demonstra segurança da autenticação, da base de dados, da extensão, da cadeia de dependências ou da criptografia. A validação integrada terá de ser repetida após cada alteração/deployment autorizado.

## Pesquisa qualitativa de pedidos e reclamações

Foram lidas discussões selecionadas no Reddit, documentação de avaliação e um relato público de acessibilidade no GitHub. Não é uma contagem das funcionalidades «mais pedidas» no mercado; comentários/submissões não são utilizadores únicos, há seleção de amostra e os relatos referem versões/plataformas específicas, por vezes antigas. Não se conclui que os concorrentes mantenham os problemas hoje.

| Tema identificado | Aplicação ao PocketVault | Prioridade/estado |
|---|---|---|
| Autofill previsível e sem preencher por engano ao abrir uma entrada | Separar Ver/Copiar/Preencher, identificar domínio/conta antes da ação, manter consentimento e explicar falhas com fallback manual seguro | P1; requisitos de interação e testes, sem autorizar autofill automático silencioso |
| Pesquisa, pastas e cópia com poucos passos | Pesquisa por campos permitidos, âmbito claro, resultados legíveis, nome+utilizador+domínio visíveis; ensaiar acentos/espaços/hífens e entradas semelhantes | P1/P2; critério de usabilidade antes de escolher algoritmos/novas dependências |
| Offline, exportação e restauro compreensíveis | Demonstrar o que funciona offline, o que o backup inclui, formatos/limites e recuperação em perfil sintético limpo; clarificar efeito do plano/licença sem alterar direitos aprovados | P1; preservar acesso e segurança existentes |
| Teclado, leitor de ecrã e rótulos em ícones | Nome/papel/estado, foco visível, menus sem armadilhas, atalhos previsíveis, DPI/zoom e diálogo acessível | P1; testes manuais e automáticos combinados |
| Previsibilidade entre versões e feedback de sync | Não mudar a ação principal de uma linha sem justificação/testes; distinguir última tentativa de sync de último sucesso e estado offline/pendente | P2; não anunciar sync validado sem E2E |
| Tags, ações em lote, partilha mais rica, passkeys guardadas para sites e novas plataformas | Backlog de hipóteses, com avaliação própria de domínio/criptografia/direitos/custo. Passkey da conta não equivale a guardar/autopreencher passkeys de outros serviços | Candidatos; não implementados nem aprovados automaticamente por aparecerem em fóruns |

Fontes consultadas em 2026-11-07:
- https://www.reddit.com/r/Bitwarden/comments/1va7weo/the_autofill_logic_is_pain_and_torture/ — ambiguidade Ver/Preencher e alterações de comportamento.
- https://www.reddit.com/r/Bitwarden/comments/1ukb0u4/the_new_ui_is_bad/ — pesquisa, pastas, densidade, ações e consistência; distinguir plataformas/versões discutidas.
- https://www.reddit.com/r/1Password/comments/1qrsq4v/1password_feature_questions/ — expectativas de exportação/offline/licença; não usar respostas como especificação técnica de versões atuais do concorrente.
- https://github.com/keepassxreboot/keepassxc/issues/8265 — relato histórico de rótulos/armadilhas de teclado, não afirmação do estado atual do KeePassXC.
- https://community.bitwarden.com/t/complaints-after-trying-bitwarden-for-1-hour/59129 — resultado de pesquisa localizado, mas abertura devolveu 403; não foi usado como relato integral verificado.

## Avaliação final proposta

Combinar Lighthouse/PageSpeed ou execução local equivalente quando disponível, WAVE/axe em páginas/estados representativos, revisão WCAG 2.2 AA e testes manuais por tarefas. Ferramentas automáticas encontram apenas parte das barreiras; não medem sozinhas facilidade de utilização. Uma nota 100 não é critério suficiente de passagem.

Usabilidade: sucesso/falha/ajuda, erros, cliques/passos desnecessários e tempo observado para instalar a versão de teste, criar conta/cofre, encontrar/copy/preencher a conta certa, editar sem perder rascunho, repetir um desbloqueio incorreto, interpretar sync/offline e encontrar/executar instruções de backup/restauro. Definir objetivos depois de medir baseline; não inventar tempos/resultados ou entrevistas.

Acessibilidade: teclado completo, foco/retorno, rótulos/nomes/estados, contraste efetivo, formulários/erros, zoom real 200/400%, reflow, movimento reduzido e NVDA/Narrator quando disponíveis, mais DPI/alto contraste WPF. Participantes, se recrutados futuramente, exigem autorização/consentimento e dados sintéticos; combinar perfis iniciantes/experientes e pessoas com necessidades de acessibilidade, sem extrapolar amostras voluntárias para todo o mercado.

Fontes metodológicas:
- https://wave.webaim.org/ e https://webaim.org/articles/evaluationguide/
- https://pagespeed.web.dev/ e https://developers.google.com/speed/docs/insights/v5/about
- https://developer.chrome.com/docs/lighthouse/accessibility/scoring
- https://www.w3.org/WAI/test-evaluate/easy-checks/
- https://www.w3.org/WAI/test-evaluate/involving-users/
- https://www.w3.org/WAI/WCAG22/quickref/
- https://www.deque.com/axe/devtools/

## Estado

Avaliação preliminar realizada e requisitos acrescentados ao plano; nenhuma correção de aplicação, mudança CSP/headers, dependência, publicação, migração ou operação GitHub foi executada. A avaliação final da versão consolidada continua pendente.
