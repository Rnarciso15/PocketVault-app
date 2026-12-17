# ADR-0087 — Exceção de rede: descarga opcional de logos dos sites no Desktop (2026-11-12)

Estado: **proposto, aguarda aprovação do proprietário**. Nada disto está implementado. Trabalho **pós-RC**, respeita o congelamento do [plano do RC](../release-candidate-plan-2026-11-11.md). Executa o ponto 4 e a resposta P-15 do [ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md) e abre, de forma deliberada e limitada, uma exceção à regra «o Desktop não faz HTTP fora do que está aprovado». Não autoriza publicação, cobrança nem alteração de produção. Especificação: [perfil-familia-logos-tutorial-2026-11-12.md](../specs/perfil-familia-logos-tutorial-2026-11-12.md) §10.

## Contexto

Hoje o Desktop só faz HTTP em `PocketVault.Infrastructure.Updates` (atualizações assinadas, ADR-0057) e em `PocketVault.Sync` (e nas fábricas aprovadas da App); `NetworkBoundaryTests` impede qualquer outro uso. `ServiceIcon.cs` declara «O PocketVault não obtém favicons» e `branding/services/README.md` repete a promessa («nenhum pedido de favicon»). O catálogo local tem 72 domínios com logos aprovados ou monograma. A política de privacidade (§3.3) afirma o mesmo.

O proprietário decidiu (ADR-0084 ponto 4) que os logos dos sites das credenciais podem ser descarregados **por opção do utilizador**, guardados **cifrados no cofre**, com a opção nas Definições, **desligada por omissão**, perguntada no tutorial inicial; e (P-15) que, ao ligar a opção, o Desktop vai buscar logo os logos das credenciais já existentes.

Isto cria um pedido de rede **do dispositivo do utilizador para um site arbitrário**, escolhido pelo conteúdo do cofre. É a primeira vez que o produto contacta destinos que o utilizador não escolheu um a um. Revela a esse site (e a quem observa a rede ou o DNS) que aquele dispositivo o contactou, ou seja, o interesse do utilizador nesse site.

## Decisão

### 1. Âmbito da exceção

1. **Um único sítio novo com rede:** o namespace `PocketVault.Infrastructure.SiteIcons`. Recebe um **host** e devolve **bytes de imagem ou nada**; nunca recebe nem lê o cofre, o nome de utilizador, a password, o URL completo, caminhos nem parâmetros. `NetworkBoundaryTests` é atualizado **antes de existir código** (RED primeiro) para admitir **só** este namespace, além dos dois atuais.
2. **O servidor PocketVault nunca faz pedidos de logo e nunca recebe o URL nem o domínio de uma credencial.** Nenhum `HttpClient` novo em `Web.Application`/`Web.Infrastructure` para este fim (teste de arquitetura). O pedido sai do **dispositivo**.
3. **Só o Desktop.** A **Web** só mostra ícones já guardados no cofre; não os descarrega: a CSP (`connect-src 'self'`, `img-src 'self'`) e o CORS impedem-no e **a CSP não é relaxada** (recusado). Na Web os ícones desenham-se em `<canvas>` a partir de `createImageBitmap`, sem `<img>`, `blob:` nem `data:`.
4. **A extensão não captura logos** até estar fechado o pedido «Guardar password?» (T23, ramo `feat/extension-save-prompt-20261111`) e o âmbito estreito **`vault.icons.write`** (P-09) com consentimento explícito e `security-review`. Então só lê o ícone **na própria página** (`<link rel="icon">` da mesma origem, `credentials: "omit"`, corte a 262 144 bytes), sem destino novo, sem permissões nem origens novas no manifest (teste do manifest gerado). Recodifica no documento offscreen. Até lá, nada na extensão.

### 2. Consentimento

1. **Desligada por omissão**, guardada na preferência sincronizada `siteIcons.enabled` (ADR-0085). Vive em Definições («Privacidade» → «Mostrar logos dos sites») e é perguntada no passo 1 do tutorial inicial, com este aviso: «Para ir buscar o logo, o PocketVault faz um pedido ao próprio site. Esse site (e a tua rede) fica a saber que este dispositivo o contactou. O pedido não leva o teu nome de utilizador nem a tua password, e não passa pelos servidores do PocketVault.»
2. **O consentimento é por dispositivo.** Os pedidos saem do dispositivo; uma preferência ligada noutro dispositivo (por sync) **não** autoriza pedidos aqui. Um Desktop que veja a opção ligada sem decisão local mostra o diálogo **antes** de qualquer pedido. A decisão local vive num marcador (JSON em `%LOCALAPPDATA%\PocketVault`, resolvido por `AppDataVaultPaths`), fora do cofre.
3. **Descarga retroativa ao ligar (≠ recomendação anterior; P-15).** Ao ligar, o Desktop obtém os logos das credenciais já existentes, mas só depois de um diálogo com os **números exatos**: «Tens N credenciais com endereço. O PocketVault vai fazer um pedido a M sites diferentes, um pedido por site» (M exclui os sites que já têm logo no catálogo local ou ícone guardado), mais o aviso do ponto 1, mais «O teu fornecedor de internet ou o servidor de DNS que usas também podem ver quais os sites contactados» e a estimativa de duração. Botões «Ligar e obter logos» e **«Agora não»** (foco inicial; a opção fica desligada). Sem «Ligar», **zero pedidos**.
4. **Execução da descarga em lote:** os endereços lêem-se localmente com o cofre aberto (nada disto sai do dispositivo); fila deduplicada por host; no máximo **2 pedidos em simultâneo**, um por host e **2 por segundo**; teto de **500** ícones por cofre (se M > 500, o diálogo avisa e processam-se os 500 sites das credenciais alteradas há menos tempo); progresso com barra **e** texto («A obter logos: 12 de 87», anunciado a cada 10 sites em `aria-live="polite"`); **Cancelar** sempre visível, que pára pedidos novos, aborta os em curso e mantém o obtido; bloquear o cofre ou terminar a aplicação cancela do mesmo modo; não retoma sozinho («Obter logos agora» recalcula só o que falta); resumo final sem listar domínios.
5. **Outros gatilhos:** ao guardar uma credencial com URL (opção ligada, sem ícone para o domínio) e a ação explícita «Obter logos agora». **Nunca** ao listar e nunca em segundo plano sem uma destas ações.
6. **Desligar** pára pedidos novos e mantém os ícones; «Apagar logos guardados» remove-os (com confirmação) e só a eles.
7. O texto de privacidade muda **no mesmo trabalho** que liga a funcionalidade: política §3.3 («Por omissão não pedimos logos a nenhum site. Se ligares «Mostrar logos dos sites», o teu dispositivo pede o logo ao próprio site, incluindo, ao ligar, aos sites das credenciais que já tens; nós não recebemos nem vemos esses pedidos. O site, o teu fornecedor de internet e o servidor de DNS que usas podem ver o contacto.»), §3.4 (os sites contactados não são subcontratantes), `branding/services/README.md`, o comentário de `ServiceIcon.cs`, o site público e o Centro de Ajuda, com pesquisa obrigatória por «favicon» e «sem pedidos a terceiros» em `docs/`, `marketing/` e `src/`. Nada disto se publica sem revisão do proprietário.

### 3. O pedido

1. `GET https://<host>/favicon.ico`; se falhar, `GET https://<host>/apple-touch-icon.png`. **Sem análise de HTML** (menos superfície de ataque para um ganho estético). Só **HTTPS, porta 443**, validação de certificado por omissão (nunca desativada), proxy do sistema sem credenciais.
2. Sem cookies, sem autenticação, **sem `Referer`**, `User-Agent` genérico e sem versão, `Accept: image/png,image/x-icon,image/jpeg`. Não leva nada do cofre.
3. Resolução de nomes pelo resolvedor do sistema; o DNS é, portanto, visível a quem o resolve (e o consentimento diz-o). Não se adiciona DNS-over-HTTPS, que seria outro destino de rede.

### 4. Proteção contra SSRF (o Desktop como cliente de URLs controlados por dados do cofre)

1. **Recusa antes de resolver:** IP literais (v4, v6), nomes de um só rótulo, `localhost`, `.local`, `.internal`, `.lan`, `.home.arpa` e hosts com credenciais, porta ou caracteres de controlo.
2. **Recusa depois de resolver:** loopback, privados RFC 1918, link-local (incl. 169.254.169.254), CGNAT, ULA, multicast, não especificado, IPv4 mapeado em IPv6 de qualquer destes. A ligação é feita ao **endereço já validado** (`ConnectCallback`/`SocketsHttpHandler`), para fechar o **DNS rebinding**.
3. **Redirecionamentos:** no máximo **2**, só HTTPS, só para o mesmo host ou a sua variante `www.`, cada salto revalidado integralmente.
4. **Limites:** 5 s no total por pedido; corpo ≤ **262 144 bytes** lido em fluxo com corte; formatos **PNG, ICO e JPEG** confirmados por **bytes mágicos** (SVG e GIF recusados); dimensões do frame ≤ 512×512 verificadas **antes** de renderizar; no ICO escolhe-se o maior frame ≤ 256 px.
5. **Recodificação obrigatória:** `BitmapDecoder` (WPF/WIC, primeiro frame, `OnLoad`) → 64×64 → `PngBitmapEncoder`. Sem dependência nova. O PNG recodificado (≤ 16 384 bytes) é o que se cifra (propósito 16, ADR-0085); o original descarta-se.
6. **Falha é silenciosa** (fica o monograma). Cache negativa só em memória durante a sessão: **não se persiste em claro nenhuma lista de domínios tentados**. Nada é registado em log além de um contador sem domínio. O `recordId` do ícone é aleatório e o domínio só existe dentro do ciphertext.

### 5. Armazenamento e apresentação

Imagem pequena (≤ 16 384 bytes), cifrada no cofre como registo `site-icons` (ADR-0085); a exportação e o backup incluem-na; sincroniza com o cofre; conta para a quota; sai com o cofre na eliminação de conta. Ordem de apresentação: ícone guardado → logo aprovado do catálogo local (72 domínios, alternativa sem rede) → monograma. O ícone é decorativo (escondido da árvore de acessibilidade) com tamanho reservado.

## Testes obrigatórios

1. `NetworkBoundaryTests` admite **só** `PocketVault.Infrastructure.SiteIcons` (RED antes de haver código); teste de arquitetura impede `HttpClient` para este fim no servidor.
2. Com a opção desligada, **contador de pedidos a zero** num servidor local sintético, incluindo ao desbloquear, listar, sincronizar e abrir definições.
3. Recusa de IP literal, `localhost`, nomes internos, DNS para IP privado/loopback/link-local/CGNAT/ULA, **DNS rebinding**, redirecionamento para outro host ou para HTTP, corpo acima do limite, tempo esgotado, SVG e GIF, ICO com vários frames, dimensões excessivas, cabeçalho a mentir.
4. Descarga retroativa: o diálogo mostra N e M exatos; sem «Ligar» zero pedidos; concorrência ≤ 2 e ≤ 2/s; um pedido por host; Cancelar pára e preserva o obtido; bloquear o cofre cancela; preferência vinda por sync sem decisão local ⇒ diálogo antes de pedidos; M > 500 ⇒ aviso e teto.
5. Domínio nunca em claro fora do ciphertext; limite de 500; conflito entre dispositivos resolve para um ícone; falha silenciosa; nenhum domínio em logs.
6. CSP servida igual byte a byte; manifest da extensão sem permissões nem origens novas; consola sem violações; Web mostra ícones sem alterar a CSP.
7. Fuzzing do descodificador de ícones (`tools/PocketVault.FuzzHarness`) e `security-review` dedicada (SSRF, DNS, TLS, parser de imagem) **antes** de ligar a funcionalidade; medição de 500 registos de ícones contra o limite `writes` e a quota.

## Alternativas consideradas

| Alternativa | Porque não |
|---|---|
| Descarregar a partir do **servidor PocketVault** (proxy) | O servidor passaria a conhecer os domínios das credenciais, contra o princípio E2E, e ganharia SSRF no lado do servidor |
| Serviço de favicons de terceiros (por exemplo um serviço público de ícones) | Revela os domínios a um terceiro adicional e cria dependência e novo destino fixo de rede |
| Manter só o catálogo local de 72 domínios | É o estado atual e continua como alternativa sem rede; o proprietário pediu a descarga opcional |
| Analisar o HTML da página (`<link rel="icon">`) no Desktop | Um analisador de HTML é mais superfície de ataque (e mais tráfego) para ganho estético |
| Ligada por omissão | Contraria a promessa de privacidade e a decisão do proprietário |
| Retroativa sem diálogo de números ou sem Cancelar | A revelação de muitos sites de uma vez exige consentimento informado e saída fácil |
| Retroativa só nas próximas gravações (recomendação anterior) | Contraria P-15 |
| Relaxar a CSP da Web para descarregar no browser | Recusado: enfraquece a defesa principal da Web |
| Processo isolado para descodificar imagens | Fora da primeira versão (P-07); reavaliar após fuzzing |

## Consequências

- O produto passa a ter **um** ponto de rede novo no Desktop, pequeno, auditável e coberto por teste de fronteira; a promessa «sem pedidos a terceiros» deixa de ser absoluta e passa a ser «sem pedidos a terceiros, exceto se ligares os logos».
- Aumenta a superfície de ataque do Desktop (descodificação de imagens de origem não confiável no processo que tem o cofre aberto, e um cliente HTTP guiado por dados do cofre). Mitigada por lista de formatos, limites, recodificação, SSRF em duas fases e fuzzing; risco residual registado.
- O dispositivo revela a sites, ao fornecedor de internet e ao DNS uma amostra dos sites que o utilizador tem no cofre; o consentimento torna isto explícito e por dispositivo.
- O tutorial inicial passa a depender deste ADR para o passo 1; a Web mostra mas não descarrega.

## Custo se estiver errado

- **Utilizador não percebe o que consente:** exposição de interesses a terceiros. Mitigação: texto claro, números exatos, «Agora não» por omissão, opção desligável e apagável, e um ADR curto que se pode revogar retirando o namespace e a opção.
- **Bypass do filtro SSRF:** pedido do Desktop para a rede interna do utilizador. Mitigação: dupla validação (nome e IP), ligação ao IP validado, só HTTPS/443, redirecionamentos revalidados, sem devolver o corpo ao utilizador além da imagem recodificada; resíduo: serviços internos com certificado público válido e IP público.
- **Falha no descodificador:** exploração local. Mitigação: formatos fechados, limites antes de descodificar, recodificação, fuzzing; reavaliar o isolamento por processo (P-07).
- **Rajada de 500 pedidos e de 500 uploads:** bloqueio por sites ou pelo limite `writes`. Mitigação: concorrência e cadência baixas, Cancelar, medição antes de ligar.
- **Reverter:** retira-se o namespace e a opção; os ícones guardados são registos do cofre e podem ser apagados em massa por «Apagar logos guardados».

## Perguntas ainda abertas

P-09 (extensão: âmbito `vault.icons.write` já respondida na decisão, mas depende de T23), P-23 (consentimento por dispositivo e teto de 500 na primeira passagem: recomendação sim às duas). Detalhe na especificação §16.2.

## Relações

[ADR-0084](ADR-0084-perfil-familia-e-logos-dos-sites-2026-11-12.md), [ADR-0085](ADR-0085-formato-dos-registos-de-perfil-e-icones.md) (formato do ícone e da preferência), [ADR-0057](ADR-0057-desktop-signed-updates.md) (a outra exceção de rede do Desktop), `branding/services/README.md`, [docs/legal/politica-de-privacidade.md](../legal/politica-de-privacidade.md).
