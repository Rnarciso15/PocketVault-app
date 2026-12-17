# ADR-0077 — Demonstração académica com cobranças em Sandbox e organização do GitHub (2026-11-11)

Estado: **aceite** pelo proprietário em 2026-11-11. **Altera o [ADR-0069](ADR-0069-decisoes-de-lancamento-2026-11-11.md) #3** (pagamentos em Stripe live no beta) e complementa o ADR-0074 e o ADR-0075. Nada aqui publica, faz push ou cobra: cada passo continua sujeito aos gates G1–G4 e à confirmação expressa do proprietário.

| # | Decisão | Consequência |
|---|---|---|
| 1 | **Meta a 2 meses:** beta público aberto. | Objetivo do [plano de estabilização](../release-candidate-plan-2026-11-11.md). |
| 2 | **Cobranças só em Sandbox (Stripe Test mode)**: o projeto é uma **demonstração académica**; passará a negócio mais tarde. | Não se liga Stripe live, nem se emite faturação real. Fica **adiado para a fase de negócio**: entidade vendedora, IVA/faturação, política de reembolso real, custódia da chave de licenças de produção (ADR-0073) e, eventualmente, certificado de assinatura. Os textos legais públicos têm de dizer, sem ambiguidade, que é uma demonstração, que os pagamentos são de teste, que não há cobrança real e que as licenças são de demonstração. |
| 3 | **Repositório público e source-available já no beta.** | Antes de publicar: ADR de licença (T27) validado por jurista; curadoria do repositório (docs internos, contexto profissional/pessoal, material de recuperação); scan de segredos de todo o histórico (já feito sem achados: 670 commits) e do ficheiro de trabalho; SECURITY.md com canal de reporte. |
| 4 | **GitHub: issues, labels e quadro; CI com GitHub Actions; releases e changelog.** | Plano em [github-organization-plan-2026-11-11.md](../github-organization-plan-2026-11-11.md). Tudo preparado localmente; escrever no GitHub é o gate G3. |
| 5 | **Só um ramo permanente: `main`.** Commits e ramos organizados. | Consolidação local e remota; apagar ramos/worktrees é o gate G2 e só se executa com confirmação e com o pacote de recuperação atualizado. O trabalho congelado (T23 e outros) é arquivado fora do `main`. |
| 6 | **Envio para o GitHub por um único PR** da branch final para o remoto. | Revisão e CI antes de fundir; depois o ramo por omissão passa a `main`. |

**Custo se estiver errado:** tornar o repositório público cedo expõe o trabalho antes da limpeza e da validação jurídica da licença (mitigação: só publicar depois do checklist de curadoria); cobranças em Sandbox num beta público podem confundir utilizadores se a comunicação não for explícita; apagar ramos é irreversível localmente (mitigação: bundle de recuperação).
