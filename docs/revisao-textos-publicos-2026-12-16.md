# Revisão dos textos públicos e legais (2026-12-16)

Ramo `integracao-ux-2026-12-05`, sem push, nada publicado no servidor, nas lojas nem em master. Skill `pt-pt-language-quality`; CSP das páginas legais inalterada (`default-src 'none'`). Não é aconselhamento jurídico.

**Aviso técnico:** `marketing/build/generate-legal.cjs` (e `legal-*.cjs`) está **desatualizado** em relação às páginas (usa «password», sem o parágrafo da extensão, data fixa 2026-12-05). Voltar a corrir o gerador sobrescreve as páginas e perde estas correções; editar o HTML diretamente ou atualizar primeiro o gerador.

## Inconsistências encontradas e corrigidas

| # | Onde | Problema | Correção |
|---|---|---|---|
| 1 | Privacidade PT/EN §3 | «Instalação tradicional» e atualizador com consulta de IP, contra «Desktop só pela Microsoft Store» | Só Store (`%USERPROFILE%\PocketVault`); versões de teste anteriores mencionadas; atualizador desligado, sem servidor de atualizações |
| 2 | Privacidade PT/EN §3 | Extensão: faltavam leitura por omissão, pesquisa só no popup, ícone opcional com permissão de host opcional | Parágrafo acrescentado |
| 3 | Privacidade PT/EN §3 | «Guardar password?» descrito como funcional; o escopo `vault.entries.write` não está ligado no servidor | Dito que só funciona quando o serviço ativar a escrita; hoje a extensão só lê |
| 4 | Privacidade PT/EN §4 | Feedback «categoria, email se o deixares» e testemunho público ativo; o formulário atual tem seis perguntas, só a classificação é obrigatória, sem email e sem testemunho | Linhas reescritas; suporte inclui tipo, assunto, nome opcional e recibo com referência |
| 5 | Privacidade/Termos/Cookies | Data 2026-12-05, e §7 com 6 dezembro | Atualização 2026-12-16 (o §7 continua datado de 6 dez.: ver decisão D1); teste `legal-pages` atualizado |
| 6 | Termos PT/EN §1 | Sem Store nem extensão | Frase acrescentada (extensão «quando disponível») |
| 7 | Confiança PT/EN | Remetia para «Aviso legal», que não existe | Remete para a Política de privacidade |
| 8 | Chrome Web Store | «open source» com repositório privado | «projeto académico … orientado para código aberto» |
| 9 | Chrome Web Store | Guardar password anunciado como operacional; faltava a pesquisa no popup | Dependência do servidor explicitada; pesquisa acrescentada; «sem planos pagos» |
| 10 | Chrome Web Store, instruções ao revisor | Ignoravam registo público desligado e escrita de cofres não aberta | Aviso: sem cofre no servidor o revisor não testa |
| 11 | Microsoft Store (§7 do doc, checklist) | Rascunho com «código aberto», extensão e título «unvirtualizedResources» (não declarado) | Texto canónico novo em `packaging/msix/listing/listagem-pt-PT-en-GB.md`; §7 e checklist apontam para ele; en-GB diz que a UI é só pt-PT |

## Depende do proprietário (não inventado)

- **D1** Estado do serviço alojado (§7 da privacidade: beta fechada, registo público desligado, escrita/sync/partilha fora): confirmar a realidade no dia da publicação e atualizar a data.
- **D2** «Código aberto» e AGPL-3.0: repositório privado; escolher entre manter «orientado para código aberto» ou tornar público/rever licença (decisão «em avaliação»).
- **D3** Entidade responsável: pessoa singular (Rodrigo Narciso) e só email, sem morada (art. 10.º DL 7/2004 por validar juridicamente); DPA do prestador por obter; retenção da caixa de suporte (revisão manual trimestral, até ~15 meses) e dos registos do prestador.
- **D4** Idade mínima 16 e validação jurídica geral; `docs/legal-confirmacao-2026-12-06.md` (16 pontos) continua válido.
- **D5** Domínio canónico das URLs (`pocketvault.pt` vs `www.pocketvault.pt`) para o campo de privacidade nas duas lojas.
- **D6** Conta e cofre de demonstração no servidor para o revisor da Chrome Web Store (a escrita de cofres não está aberta) e ID da extensão atribuído pela loja no `ExtensionAuth`.
- **D7** Migração `20261114000300_ExtensionEntryWrites` e escopos, com backup e prova de restauro, para que «Guardar password?» funcione.
- **D8** Publicação das páginas legais (`LEGAL_ACTIVATE_PAGES`, retirar «Minuta»), URL no Partner Center, IARC e capturas.

## Verificação

`npm test` em `marketing/`: 124 aprovados, 0 falhas (1 ignorado). Não foi publicado nem verificado em produção.
