# PocketVault Web como app instalada no telemóvel

O site pode ser adicionado ao ecrã principal e abre como uma app, sem a barra do browser. **Nada muda no que
protege o cofre**: continua a ser o mesmo site, na mesma origem, com a mesma CSP, e o cofre continua a
decifrar-se só no browser. Isto é só a forma de o abrir.

## O que existe

| Peça | Onde | Para quê |
|---|---|---|
| Manifesto | `wwwroot/manifest.webmanifest` | Nome, `start_url` `/vault`, modo `standalone`, cores do sistema de design, três ícones |
| Ícones | `wwwroot/icons/` (gerados por `scripts/build-web-icons.ps1` a partir de `branding/pocketvault-primary-blue.png`) | 192 e 512 (`any`), 512 `maskable`, e 180 para o iOS. Todos opacos, porque o iOS enche a transparência de preto |
| Metadados | `Components/App.razor` | `viewport-fit=cover`, `theme-color`, `apple-mobile-web-app-*`, `apple-touch-icon` |
| Áreas seguras | `MainLayout.razor.css` | Margens `env(safe-area-inset-*)` para o entalhe em paisagem e o indicador do ecrã principal |
| Service worker | `wwwroot/sw.js`, registado por `Client/ui/pwa.js` | Só a página "Sem ligação" (ver abaixo) |
| CSP | `Program.cs` | `manifest-src 'self'` e `worker-src 'self'`; o resto não mudou |

## O que o service worker faz, e o que não faz

Faz muito pouco, de propósito. O cofre não funciona sem o servidor: o texto cifrado vem de lá de cada vez, e uma
cache persistente de qualquer coisa que o servidor devolva seria uma cópia que as invariantes do projeto dizem
que não deve ficar. Por isso:

- Guarda, uma vez, `/offline.html` e as duas folhas de estilo que essa página usa. É uma página estática, igual
  para toda a gente, que diz que não há ligação ao HomeCloud e que nada do cofre está lá.
- Quando uma **navegação** falha (a VPN está desligada), mostra essa página. Serve esses três ficheiros, pelo
  caminho exato, da cache.
- **Não toca em mais nada**: scripts, `/api`, a réplica, imagens, outras origens, e qualquer resposta que corra
  bem passam pelo browser sem serem lidas nem guardadas. Depois de instalar não chama `put()` nem `add()`.

Está testado em Node com uma cache que nem sequer tem `put()`, e no browser: com o servidor desligado, abrir
`/vault` mostra a página, já com o estilo.

## Instalar no iPhone

1. Liga a VPN (Tailscale) e abre `https://host.tailnet.example:8003/vault` **no Safari**.
2. Partilhar → **Adicionar ao Ecrã Principal**.
3. Abre a app pelo ícone. Entra com o código do Authenticator, e depois desbloqueia com a password principal.

Coisas a saber, e que só se confirmam num iPhone verdadeiro:

- **A app instalada é um espaço à parte do Safari.** Tem o seu próprio armazenamento e as suas próprias cookies,
  por isso vais entrar de novo lá dentro. É esperado.
- **A origem é a identidade da app.** Mudar o host ou a porta (`:8003`) cria outra app e obriga a instalar
  outra vez. Por isso a origem não deve mudar sem plano (ver `web-g4-update.md`).
- **O Argon2id usa 256 MiB de memória no browser.** O iOS pode matar uma página que use muita memória, e não
  medi isto num iPhone: se a app fechar sozinha ao desbloquear, é isto, e diz-me o modelo e a versão do iOS.
- **Sem VPN a app abre e mostra "Sem ligação ao teu HomeCloud".** Não há cofre offline: o texto cifrado não é
  guardado no telemóvel, e guardá-lo seria uma decisão nova, com a sua própria ADR.
- O bloqueio automático (60 s escondida, 15 min parada) aplica-se também à app instalada.

## Se um dia o cofre mudar de domínio

A app instalada fica presa ao domínio antigo e há que instalar de novo (o Authenticator não depende do domínio, mas
as cookies e a app instalada sim). É uma migração planeada, não uma alteração de configuração, e passar a estar na Internet pública exige
antes rever o registo, a entrada e a limitação de pedidos.
