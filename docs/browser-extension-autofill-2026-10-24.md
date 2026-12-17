# Autofill Web da extensão — integração local

Data: 2026-10-24. Implementação local neste checkout, sem commit, push ou publicação. Foram usados apenas dados sintéticos.

## Implementado

- O popup consulta cofres e cabeçalhos pela API Web existente e prepara o desbloqueio no contexto offscreen usando BrowserCore e Argon2id existente.
- Entradas cifradas são paginadas com limites; a extensão descifra apenas os resumos que correspondem ao host HTTPS atual. O popup apresenta nome e username, nunca a password.
- O preenchimento exige escolha explícita. O worker revalida a tab ativa, URL HTTPS, frame principal, documentId quando disponível, host correspondente e geração do cofre. Só a entrada escolhida é recuperada e enviada ao content script. Navegação, bloqueio ou mudança de geração invalidam a operação; formulários não são submetidos.
- O gerador usa Web Crypto, aceita 12–64 caracteres, inclui as classes selecionadas, permite excluir caracteres ambíguos, copia para o clipboard e não guarda histórico.
- O prazo da preparação limita o início do KDF. Depois de aceite, a conclusão pode ultrapassar esse prazo; lock, revogação e alteração de geração continuam a cancelar o resultado.
- A CSP continua sem `unsafe-inline` e `unsafe-eval`; os scripts/CSS ficam em ficheiros locais. O pacote MV3 inclui dependências locais e não concede host permissions por omissão.

## Verificações

- `npm test`: 109/109 passou.
- `npm run build`, com origin e client ID sintéticos: passou.
- `dotnet restore`: passou. `dotnet build PocketVault.slnx --configuration Release -m:1`: passou, zero avisos e erros.
- Testes .NET focados: `BrowserDiagnosticBridgeTests` 2/2, `BrowserExtensionOriginTests` 11/11 e testes HTTP OAuth/listagem de entradas 12/12.
- Projeto `PocketVault.IntegrationTests` completo, executado separadamente com logger detalhado e timeout de hang: 397 passaram, 4 testes de clipboard real foram ignorados, zero falhas; duração aproximada 7m08s. A solução .NET completa não foi concluída numa única execução.
- Prova no Chrome Stable: popup, OAuth sintético, API, seleção de cofre e leitura do cabeçalho foram observados. O primeiro fixture de E2E tinha um envelope de chave incompatível com os parâmetros Argon2id reduzidos; isso foi corrigido com um envelope sintético correspondente. Na repetição, o harness perdeu a sessão popup/DevTools enquanto aguardava o desbloqueio. Não foi possível determinar se o KDF concluiu; não houve pedido de entradas nem preenchimento confirmado.
- Prova no Edge Stable: o fluxo de OAuth parou ao navegar para o callback sintético `*.chromiumapp.org`, cuja resolução falhou no ambiente. Não houve teste de desbloqueio/preenchimento no Edge.
- A tentativa com Chromium for Testing não conseguiu ativar a sessão DevTools do target. Assim, nenhum browser confirmou o critério de ponta a ponta.

## Capturas e limites

As imagens abaixo foram renderizadas pela página real da extensão no Edge com um perfil temporário. São do estado sem sessão e servem para comparar tema e conteúdo; não representam a janela de ação da toolbar nem provam o fluxo autenticado.

- [Popup em tema claro](academic/evidence/browser-autofill/autofill-edge-popup-light.png)
- [Popup em tema escuro](academic/evidence/browser-autofill/autofill-edge-popup-dark.png)

O código de listagem, seleção e entrega está implementado, mas o autofill permanece **não validado funcionalmente** até o browser concluir o desbloqueio, mostrar a credencial correspondente e preencher o formulário HTTPS sintético. No Chrome, a fixture incoerente foi corrigida; continua pendente manter/recuperar a sessão popup/DevTools durante o desbloqueio e então validar a entrega ao formulário. No Edge, o harness precisa suportar o callback OAuth sem depender da resolução de um domínio público `chromiumapp.org`. Nenhum Desktop foi necessário ou instalado. Sem Registry, perfil real, password real, publicação ou push.
