# «Plano e faturação» — plano de ligação à página «A minha conta»

**Estado:** componentes independentes prontos e testados; **não ligados**. Nenhum ficheiro existente foi substituído: `Account.razor`, `account.css`, `Client/entries/account.js`, `Client/security/account-page.js`, `vault-page.js` e o `wwwroot/dist` versionado ficam como estão. A ligação final espera pela reconciliação com a worktree de modernização visual e pela autorização para reconstruir o `dist`.

## O que existe

| Ficheiro | Papel |
|---|---|
| `src/PocketVault.Web/Client/account/plan-billing-panel.js` | Módulo ES: `describePlan` (modelo puro), `renderPlanBilling` (DOM sem `innerHTML`), `createPlanBillingPanel` (ligação à API). |
| `src/PocketVault.Web/wwwroot/css/plan-billing.css` | Estilos grafite dark-only com os tokens existentes (`tokens.css`); foco visível, `prefers-reduced-motion`, 30 rem responsivo. |
| `experiments/PocketVault.WebCryptoProof/plan-billing-panel-test.mjs` | Teste Node (`node experiments/PocketVault.WebCryptoProof/plan-billing-panel-test.mjs`): estados, quota decimal, ausência de valores simulados, CSRF do portal, recusa de URL hostil, falha de rede. |
| `GET /api/billing/entitlements`, `POST /api/billing/portal` | API já implementada e testada (cookie Web; antiforgery no POST). |

## O que o painel mostra (apenas dados reais da API)

Plano (Gratuito, Lifetime Local, Pro Cloud, Pro Cloud + Lifetime) · estado do pagamento (Em dia, Cancela no fim do período pago, Pagamento em atraso, Pagamento falhado, Cancelada, Em pausa, Acesso revogado) · «Período pago até»/«O acesso termina em»/«O acesso pago terminou em» · quota contratada (base + extra, GB decimais) · **utilização efetiva: «Ainda não disponível»** (a API não a devolve; nunca é simulada) · direito Lifetime Local · «Gerir subscrição» (só com subscrição) → Customer Portal. Avisos: pagamento falhado, janela Web de 30 dias, garantia de que o cofre local não depende da subscrição, situação em revisão. Falha do pedido: «Não foi possível obter o estado do plano agora» sem dados.

## Passos de ligação (a executar só com autorização)

1. **Reconciliar** com a worktree de modernização visual: confirmar o estado final de `Account.razor`, `account.css` e do Design System antes de tocar nesses ficheiros.
2. **Markup** em `Account.razor`, dentro de `[data-account-authenticated]`, nova secção:
   ```html
   <section class="account-settings" aria-labelledby="plan-title" data-plan-billing>
       <h2 id="plan-title">Plano e faturação</h2>
       <p class="account-status" data-plan-status aria-live="polite"></p>
       <div class="pv-plan" data-plan-body></div>
   </section>
   ```
3. **Entrada Vite:** importar `createPlanBillingPanel` em `Client/entries/account.js` (`createPlanBillingPanel(root.querySelector("[data-plan-billing]")).refresh()` depois de a sessão estar confirmada) e incluir `plan-billing.css` na ligação CSS da página.
4. **Reconstruir** `wwwroot/dist` (`npm ci && npm run build` em `src/PocketVault.Web`) e atualizar o manifesto; correr `ClientAssetTests`, `SecurityHeadersTests` e a verificação CSP (sem scripts nem estilos inline; as ligações são `same-origin` e `https://billing.stripe.com` só como destino de navegação — confirmar `form-action`/`navigate-to` na política).
5. **Composição:** o painel só tem dados quando o billing estiver composto (G-WIRE). Até lá `/api/billing/*` devolve 404 e o painel mostraria «indisponível» — por isso a secção deve ficar escondida atrás da mesma flag de composição.
6. **Verificação visual** no browser (grafite, ícones, teclado, 320 px) e actualização de `docs/current-status.md`.

## Limites assumidos

Sem histórico de faturas próprio (só no Customer Portal da Stripe), sem preços na página, sem Família, sem convites. A utilização real da quota exige expor o contador existente na API de direitos (decisão e teste próprios).
