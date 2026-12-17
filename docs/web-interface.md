# Interface do cofre Web (mosaicos)

Estado da interface de `/vault` e `/account`. O redesenho original alterou apenas a apresentação;
desde então a mesma interface passou a suportar escrita cifrada de entradas, notas, pastas e
documentos ao abrigo da ADR-0036.

## Estrutura

- **Barra de ícones** à esquerda (Entradas, Favoritos, Pastas, Notas, Documentos, Conta,
  Bloquear); em ecrãs até 720 px passa a barra inferior.
- **Mosaicos** ao centro (`repeat(auto-fill, minmax(var(--tile-min), 1fr))`), papéis ARIA `listbox`/`option`, setas, Home e End.
- **Gaveta** à direita com o detalhe: ao lado do conteúdo acima de 1100 px, por cima até 720 px, ecrã inteiro no telemóvel.
- **Ctrl K** ou `/` foca a pesquisa; Enter abre o primeiro resultado; Esc limpa e depois fecha a gaveta.
- **Revelar** a password mostra-a durante 15 s com contagem; sai logo ao fechar a gaveta, mudar de entrada, pesquisar, mudar de vista, bloquear ou esconder a página. A password nunca está no DOM antes de ser revelada.
- **Ícones de serviço**: letra inicial e um de oito tons (`--hue-1..8`) escolhido por hash FNV-1a do nome. Sem favicons nem imagens externas (a CSP não os permite e pedi-los revelaria os sites).
- **Escrita**: a gaveta cria e edita entradas e notas, resolve conflitos `409` com escolha
  explícita e altera pastas entrada a entrada. O separador Documentos envia, lista, descarrega e
  apaga conteúdo cifrado; ainda não edita nome/descrição nem mostra barra de progresso.

## Ficheiros

| Ficheiro | Função |
| --- | --- |
| `Components/Pages/Vault.razor` | markup, ganchos `data-vault-*` (estáveis: os testes dependem deles) |
| `Client/security/vault-page.js` | ciclo de vida, geração anti-assíncrono, bloqueio, revelar, teclado |
| `Client/ui/{avatar,search,icons,tiles}.js` | funções de desenho e ordenação, sem importar `security/` |
| `wwwroot/css/{base,signin,shell,tiles,drawer,account}.css` | CSS global, classes `pv-`, só tokens |

## Regras

Cores só de `tokens.css` (`DesignTokenTests`, incluindo contraste ≥ 4,5:1 dos oito tons); movimento só por `motion.js` e fora de `Client/security/` (`MotionBoundaryTests`: nenhum módulo de segurança importa `motion.js` nem GSAP, e `motion.js` não lê conteúdo; `transform` em CSS só posiciona, não anima); sem estilos inline. Testes JS: `vault-page-test.mjs`, `ui-parts-test.mjs` e os testes dos módulos de transporte, sessão e documentos em `experiments/PocketVault.WebCryptoProof`.

## Limitações atuais

- Modo claro.
- Editar nome/descrição de documentos, mostrar progresso e retomar transferências.
- Validação visual/E2E real da interface de documentos no G4 ou em Development com base e
  segredos sintéticos configurados.
- A suite JavaScript ainda não é executada pelo workflow de release, que hoje corre apenas os
  testes .NET.

A escrita em Produção existe, mas só fica acessível com `Vault:WritesEnabled=true`; esse gate não
pode ser ligado antes do ensaio de restauro exigido pela ADR-0036.

## Mosaicos | Lista

O botão junto ao título alterna entre mosaicos e linhas densas. A escolha fica em `localStorage` (`pocketvault.view`), tratada em `Client/entries/vault.js` porque o módulo da página nunca toca em armazenamento; se estiver bloqueado, ficam os mosaicos.
