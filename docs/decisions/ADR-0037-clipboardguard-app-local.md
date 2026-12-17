# ADR-0037 — PocketVault ClipboardGuard: uma app local opcional para o Win+V

**Estado:** aceite · **Data:** 2026-09-30 · **Relacionadas:** ADR-0025, ADR-0036

**Não altera:** nenhuma rota, esquema, cookie ou criptografia do Web ou do Desktop. Copiar
continua a funcionar exatamente como hoje sem esta app instalada.

## Contexto

Copiar uma password no Web (`navigator.clipboard.writeText()`) fica retida no histórico do Windows
(Win+V) — em qualquer browser, não é uma lacuna do PocketVault: a API de clipboard do browser não
tem nenhum equivalente às flags Win32 que o Desktop já usa
(`WindowsClipboardBackend.cs`, `ExcludeClipboardContentFromMonitorProcessing`) para se excluir do
histórico. O dono confirmou que quer corrigir isto a sério, não só documentá-lo.

Investigação encontrou uma API do Windows que apaga **só a entrada mais recente** do histórico, não
o histórico inteiro:
[`Clipboard.GetHistoryItemsAsync`](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.datatransfer.clipboard.gethistoryitemsasync)
+ [`Clipboard.DeleteItemFromHistory`](https://learn.microsoft.com/en-us/uwp/api/windows.applicationmodel.datatransfer.clipboard.deleteitemfromhistory)
(Windows 10 1809+). A documentação oficial não confirma nem desmente se a chamada exige que a app
esteja em primeiro plano. Uma prova de conceito descartável (fora do repositório) resolveu a
dúvida antes de qualquer código de produção ser escrito: correu sem nenhuma janela em primeiro
plano — lançada por uma ferramenta de automação, com a saída redirecionada, sem HWND visível
nenhum — copiou um marcador sintético, chamou `GetHistoryItemsAsync()` e recebeu `Status=Success`,
depois `DeleteItemFromHistory()` devolveu `true` no item mais recente. **A app pode correr
silenciosa na bandeja do sistema**; não precisa de pedir um clique por cada cópia.

## Decisão

1. **Uma app nova e pequena**, `PocketVault.ClipboardGuard` (`src/PocketVault.ClipboardGuard`), e
   não uma extensão do Desktop existente — decisão explícita do dono. Corre na bandeja do sistema
   (`NotifyIcon`, visível, com "Sair"), sem janela principal.
2. **TFM `net10.0-windows10.0.19041.0`**, não `net10.0-windows`: é o que dá ao CsWinRT a projeção
   automática das APIs de histórico do clipboard, sem nenhum pacote NuGet novo
   (`docs/dependencies.md` regista porquê, e a colisão de nomes que isso introduz com
   `System.Windows.Forms.Clipboard`, resolvida com `using` explícitos em
   `WindowsClipboardHistoryCleaner.cs`).
3. **`IClipboardHistoryCleaner`** identifica a entrada a remover só pelo timestamp mais recente,
   nunca por conteúdo — o valor copiado no Web nunca precisa de voltar a atravessar para este
   processo para ser encontrado. `WindowsClipboardHistoryCleaner` é a implementação real;
   `FakeClipboardHistoryCleaner` (testes) permite testar sem tocar no Win+V a sério.
4. **Um servidor HTTP local** (`GuardHttpServer`, `HttpListener`), a ouvir só em
   `http://localhost:<porta>/` — nunca um endereço curinga, nunca outra máquina consegue chegar
   lá:
   - `GET /health` → `200` com um texto fixo sem segredos.
   - `POST /clear-recent-clipboard-history` → sem corpo nenhum (não há nada para um segredo
     atravessar), devolve `204` se limpou, `200` se o histórico está desligado no Windows, ou `500`
     genérico para qualquer outra falha.
   - **Lista de origens permitidas**, vazia por omissão (`clipboardguard.settings.json`, ao lado
     do executável — não há segredo nenhum nesse ficheiro, por isso fica fora das regras de
     `AppContext.BaseDirectory` para dados do cofre, que aqui não existem). Sem ela, **qualquer
     site aberto no mesmo browser** poderia chamar este endpoint — o dano seria pequeno (nunca um
     segredo, só apagar a entrada mais recente do histórico), mas não há razão para o deixar
     aberto.
5. **O lado do browser é sempre opcional.** `vault-page.js`, depois de `clipboard.writeText()` ter
   sucesso, tenta (`clipboard-guard-client.js`) um `fetch` de 1,5 s para a app local. Sucesso muda a
   notícia ("...copiada e removida do histórico do Windows."); ausência, recusa ou tempo esgotado
   cai silenciosamente na notícia de sempre ("...copiada.") — nunca um erro visível, nunca um
   atraso percetível, nunca bloqueia a cópia que o utilizador já tem.
6. **Nenhum arranque automático com o Windows.** As regras do projeto proíbem tocar no Registo
   (`AGENTS.md`); esta app não escreve lá. Quem quiser que arranque sozinha cria o próprio atalho
   em `shell:startup` — uma escolha manual, documentada, não código desta app.

## O que esta app não faz

- **Não ajuda noutra máquina.** Só limpa o histórico do Windows onde ela própria está a correr; um
  telemóvel ou outro PC nunca beneficia — o cofre continua a funcionar, só sem a limpeza.
- **Não apaga retroativamente** entradas de sessões antigas do Win+V — só a mais recente, no
  momento da cópia, é alcançável pela API.
- **Não mexe no Cloud Clipboard do Windows** além do que a própria API cobrir de borla.
- **Não é uma dependência do cofre.** O Web e o Desktop funcionam exatamente iguais sem ela
  instalada; é sempre uma melhoria, nunca um requisito.

## Consequências

- Primeira coisa no histórico do PocketVault a correr persistentemente em segundo plano — por
  isso o ícone na bandeja fica sempre visível, para o dono saber que está ativa, e não há arranque
  automático sem uma ação manual do dono.
- `PocketVault.ClipboardGuard.Tests` cobre o servidor HTTP (origens permitidas/recusadas,
  `OPTIONS`/CORS, os três resultados de `/clear-recent-clipboard-history`) e `GuardSettings`
  (ficheiro ausente, válido, corrupto). `WindowsClipboardHistoryCleaner` em si só tem um teste
  manual documentado aqui — não é automatizável em CI sem um Windows a sério com o histórico do
  clipboard ligado.
- `vault-page-test.mjs` cobre os três casos do lado do browser (app presente, ausente, a lançar
  erro) sem nunca bloquear ou falhar a cópia.
- Distribuição: um ZIP portátil próprio, não assinado (mesma razão do ADR-0007), documentado em
  `docs/current-status.md`/`docs/roadmap.md`.

## Alternativas rejeitadas

- **Estender o Desktop existente** para fazer isto: o dono escolheu explicitamente uma app nova e
  pequena, para não acoplar uma função de segundo plano sempre ativa a uma app que hoje só corre
  quando o dono a abre.
- **Exigir um clique por cópia** (notificação/toast): só seria necessário se a Fase 0 tivesse dado
  `AccessDenied` em segundo plano — não deu, por isso o desenho silencioso ficou.
- **Enviar o valor copiado para a app local** para ela confirmar que está a apagar a entrada certa:
  desnecessário — o timestamp mais recente já identifica a entrada certa sem o segredo alguma vez
  sair do browser.
