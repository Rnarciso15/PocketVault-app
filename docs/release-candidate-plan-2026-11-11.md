# Plano de estabilização para o mercado — congelamento de funcionalidades (2026-11-11)

**Decisão do proprietário (2026-11-11):** parar de acrescentar funcionalidades e estabilizar o que existe para o levar ao mercado. Este plano define o âmbito do **candidato a lançamento (RC)**, o que fica adiado e o caminho mais curto até abrir o beta. Complementa o [checklist de produção](production-readiness-2026-11-11.md) e o [ADR-0069](decisions/ADR-0069-decisoes-de-lancamento-2026-11-11.md).

## 1. Congelamento (a partir de agora)

- **Nenhuma funcionalidade nova** entra no RC. Só correções, testes, documentação, segurança, implantação e o que o checklist exige.
- Qualquer pedido novo vai para o *backlog pós-beta* (secção 3) e só entra com decisão explícita do proprietário.
- Cada mudança no RC exige: teste a falhar primeiro quando é correção, suite verde, e entrada no registo de execução.

## 2. Âmbito do RC (o que já existe e se estabiliza)

| Área | Incluído no RC | Estado |
|---|---|---|
| Desktop local (cofre cifrado, Free) | criar/abrir cofre, entradas, gerador, importar CSV, backup completo no botão, restauro, recuperação, bloquear | integrado; falta ensaio humano |
| Lifetime Local | licença offline | falta chave de produção e custódia (ADR-0073) |
| Web + sync (Pro Cloud) | conta, MFA, cofre Web, sync, documentos, quotas | integrado; falta SQL Server real, SMTP real e implantação |
| Notas Markdown | editor de painel único (Web e Desktop) com atalhos, listas, tarefas, tabelas, colar com formatação, procurar/substituir, mover, exportar HTML | integrado; **sem ensaio humano**: ver §4 |
| Extensão do browser | preencher e copiar (modo Cloud) | em teste manual; sem canal de instalação |
| Pagamentos | Pro Cloud + Lifetime (Stripe) | **só Sandbox**; ver §5 |
| Help Center e site | rascunhos | publicação exige a tua confirmação |

## 3. Adiado para depois do beta (backlog congelado)

Fica **fora** do RC, mesmo que haja trabalho feito ou desenhado:

- Pedido «Guardar password?» na extensão (T23) — trabalho em ramo próprio, parado.
- Imagens nas notas e histórico de versões das notas (ADR-0070/0071/0072, propostas).
  - **Adenda de 2026-11-12:** o código das imagens nas notas **Web** já estava integrado antes do congelamento (commit `eb9862b8`, 2026-11-11; `Client/ui/markdown-images.js`, `Client/security/markdown-note-editor.js`, `imageStore` em `Client/security/vault-page.js`). **Decisão do proprietário (2026-11-12):** manter as imagens Web ativas no RC. O Desktop continua pós-RC. A adenda do [ADR-0071](decisions/ADR-0071-imagens-nas-notas-desktop.md) regista a decisão e os limites de ensaio.
  - **Decisão do proprietário (2026-11-12):** as imagens nas notas **Web** ficam ativas no RC; o Desktop e o histórico de versões continuam pós-RC.
- Firefox, passkeys, TOTP no cofre, saúde das passwords, fugas e Windows Hello (T24–T26).
- Licença source-available (T27) e abertura do repositório.
- Migração do SQLite do Desktop para EF (T13): **risco alto no formato local; não entra no RC**.
- Enriquecimento amplo do Help (só ficam os artigos essenciais: instalar/aviso do Windows, primeiros passos, backup, perdi acesso, planos/privacidade quando os textos legais forem validados).
- Plano Família e extras de armazenamento (já fora do foco inicial).
- Apps móveis.

## 4. Caminho mais curto até ao RC (por ordem)

1. **Fechar o que está em curso** sem acrescentar: segurança do beta (rate limit, fila de email, minors), integração das migrations EF, validação completa da junção e `master` local atualizado.
2. **Revisão independente final** (T9) sobre o `master` e correção de Critical/Important.
3. **Política de disputa e reembolso** alinhada com o ADR-0074 (reembolso total em 14 dias) — correção de conformidade, não funcionalidade nova.
4. **Eliminar conta (T19), banner de cookies (T20) e recolha opcional de NIF (T21)** — exigências legais já decididas; mínimas, sem extras.
5. **Textos legais finais** (T22) validados por jurista; Help essencial e aviso do Windows.
6. **Ensaio humano guiado** (matriz §6) no Desktop e na Web com cofres sintéticos: instalação limpa, notas/editor, backup/restauro, sync, extensão, email, pagamento em modo teste.
7. **Infraestrutura (P):** MonsterASP, segredos, SMTP real, migrações explícitas com backup e **prova de restauro**, preflight, deploy com paragem da versão antiga.
8. **Revisão/pentest externo** que reveja o parecer «NÃO APTO» (bloqueante, ADR-0074 #6).
9. **Beta fechado primeiro** (convidados), depois público — ver §5.

## 5. Recomendação de redução de risco (decisão tua)

Embora tenhas escolhido beta público com pagamentos, o caminho mais seguro é **abrir por camadas**: (a) beta fechado sem cobranças → (b) beta público sem cobranças → (c) ligar o Stripe live com valor mínimo e só Pro Cloud → (d) Lifetime. Assim os problemas de sync, email e implantação aparecem antes de haver dinheiro e reembolsos em jogo.

## 6. Matriz de ensaio humano (antes do RC)

| # | Cenário | Plataforma | Dados |
|---|---|---|---|
| 1 | Instalar do zero (SmartScreen / Smart App Control), criar cofre, bloquear/desbloquear | Desktop | sintéticos |
| 2 | Criar notas: títulos, listas, tarefas, tabela, colar do Word, procurar/substituir, mover, exportar HTML; desfazer/refazer; «Ver Markdown» | Desktop e Web | sintéticos |
| 3 | Criar backup completo, apagar o cofre, restaurar numa pasta limpa, comparar documentos | Desktop | sintéticos |
| 4 | Criar conta Web, MFA, sincronizar, resolver conflito, bloquear | Desktop + Web | sintéticos |
| 5 | Recuperação (password esquecida, telemóvel perdido, kit de recuperação) | Web + Desktop | sintéticos |
| 6 | Extensão: iniciar sessão, desbloquear, preencher, copiar | Chrome/Edge | sintéticos |
| 7 | Email: verificação, reposição de password (SMTP real) | Web | conta de teste |
| 8 | Pagamento em modo teste: checkout, webhook, direito atribuído, reembolso | Web | cartões de teste Stripe |
| 9 | Acessibilidade: leitor de ecrã (NVDA/Narrator), teclado, zoom 200/400 %, alto contraste | Desktop e Web | sintéticos |
| 10 | Eliminar conta, exportar dados | Web | conta de teste |

## 7. Critério de «pronto para RC»

- Suite completa verde (.NET e Node) no commit candidato; revisão independente sem Critical/Important abertos.
- Checklist de produção: itens 1–11 e 13–15 concluídos com evidência; item 16 só com a tua confirmação.
- Matriz §6 executada e registada, sem falhas de segurança nem perda de dados.
- Instalador, hash e artigo do aviso do Windows prontos; textos legais validados.
