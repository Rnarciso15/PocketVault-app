# Baseline de performance pós-Fase-3 — 2026-09-16

Referência oficial para as próximas fases do redesign (Backups, Importar, Definições, Segurança).
Tudo medido com o harness externo `C:\Users\<user>\PocketVault-Perf` e cofres **sintéticos**; nenhum
cofre real, nenhuma pen.

## O que é a baseline

- **Commit:** `f4c8c09` no branch local `redesign/wpf-fase-1-2`. O código da aplicação é o de `05f46bd`
  (os dois commits seguintes só acrescentam documentação). Working tree limpa no momento da medição.
- **Worktree fixa:** `C:\Users\<user>\Desktop\Projetos\PocketVault-baseline-fase3` (detached em `f4c8c09`).
- **Projeto do harness que a compila:** `PocketVault-Perf\src-base-fase3\PocketVault.PerfBaseline.Fase3.csproj`
  — o mesmo código do harness (`..\src\*.cs`), referenciando a worktree.
- **Resultados brutos, scripts e resumos:** `PocketVault-Perf\results\baseline-pos-fase3\`
  (`baseline-pos-fase3.jsonl`, `fase3-final.jsonl`, `fase3-ui.jsonl`, `notes-before-after.jsonl`,
  `motion-before-after.jsonl`, os `run-*.sh` e `summarize-*.mjs` que os produziram, e os `RESUMO-*.md`).

## Como comparar a partir daqui

**Só A/B intercalado na mesma sessão.** Os valores absolutos variam com o estado da máquina — nesta
sessão a mesma versão mediu cerca de 2× mais devagar à tarde do que de manhã (ver abaixo). Para uma
alteração nova:

1. publicar `src-base-fase3/PocketVault.PerfBaseline.Fase3.csproj` como «antes» e `src/` como «depois»
   (`dotnet publish -c Release -r win-x64 --self-contained true`);
2. correr os mesmos cenários alternando antes/depois (ver `run-fase3.sh`);
3. ler com a regra de sempre: **comprovada** quando os intervalos [mín–máx] não se sobrepõem e
   |Δ| ≥ 10 %; **sem diferença** quando |Δ| < 5 %; **inconclusivo** no resto.

## Valores de referência (A/B intercalado, sessão da manhã)

Código final da Fase 3, medido em A/B contra as Fases 1–2 (`690b946`). É esta a tabela a usar para
«que ordem de grandeza é normal».

| Área | Métrica | Valor |
|---|---|---:|
| Memória | RAM desbloqueada — privada (286) | **137 MB** [136–139] |
| Memória | RAM desbloqueada — working set (286) | 208 MB [206–211] |
| Memória | RAM bloqueada — privada (286) | 123 MB [123–135] |
| Repouso | CPU em repouso, desbloqueado | **0 %** de um núcleo [0–0,1] |
| Repouso | CPU em repouso, bloqueado | 0,9 % [0,9–2,1] |
| Repouso | Relógios de animação ativos, desbloqueado | **0** |
| Repouso | Relógios ativos, bloqueado | **1** — só o cursor a piscar no campo com foco; 0 sem fim fora dele |
| Arranque | Processo → primeiro render | 1 621 ms [1 577–1 653] |
| Desbloqueio | Confirmar → lista (286) | 1 047 ms [1 032–1 049] |
| Desbloqueio | UI pós-desbloqueio — revelar → utilizável (286) | **114 ms** [110–119] ¹ |
| Pesquisa | Um resultado (286) | **15,2 ms** [14,9–17,8] — regressão conhecida, ver abaixo |
| Pesquisa | Limpar, lista inteira (286) | 13,3 ms [13,1–13,8] |
| Pesquisa | Um resultado (5 000) | 21,2 ms [17,3–21,2] |
| Pesquisa | Limpar, lista inteira (5 000) | 19,2 ms [18,8–19,4] |
| Lista | Voltar a Entradas sem mudanças (286 / 5 000) | 2,3 ms / 2,8 ms |
| Lista | Abrir uma entrada (286 / 5 000) | 7,7 ms / 11,7 ms |
| Lista | Scroll até ao fim (5 000) | 0,2 ms |
| Páginas (morna, 286) | Abrir Pastas | **30,7 ms** [25,8–31,8] |
| Páginas (morna, 286) | Abrir Notas | **21,4 ms** [19,7–22,5] |
| Páginas (morna, 286) | Abrir Documentos | **45,4 ms** [39,8–50,9] |
| Páginas (morna, 286) | Abrir Favoritos / Gerador | 31,9 ms / 2,6 ms |

¹ Medido antes de `05f46bd`, que só mudou os avisos da lista durante a pesquisa. No passe da tarde
(abaixo) deu 183 ms, na mesma proporção do abrandamento geral dessa sessão (desbloqueio 1,75×).

### Notas grandes (A/B contra a página antiga, 3 corridas)

| Métrica | ~1 000 linhas (900 blocos) | ~3 000 linhas (2 700 blocos) |
|---|---:|---:|
| Abrir a nota até ficar parada | **46 ms** (antes 1 445) | **62 ms** (antes 3 694) |
| Abrir — só o comando | 10 ms | 24 ms |
| Caixas de texto construídas | **15** (antes 1 000) | **15** (antes 3 000) |
| Elementos visuais na nota | 175 | 175 |
| Escrever uma tecla | **0,1 ms** | **0,2 ms** |
| Rolar até ao meio e ao fim | 70 ms (antes 0,8) | 74 ms (antes 2,3) |

## Passe único oficial no commit `f4c8c09` (sessão da tarde)

Um só host, compilado do commit que fecha a fase, com a working tree limpa: 5 corridas de memória,
CPU e relógios, 3 de UI pós-desbloqueio, 3 de páginas e pesquisa, 3 de notas por tamanho e 3 com
5 000 entradas.

**Ambiente:** ligado à corrente, plano de energia **Silent**, Chrome aberto. Todos os tempos saíram
~1,5–2× acima da sessão da manhã, de forma uniforme; memória, CPU em repouso e relógios bateram. É por
isso que a comparação futura tem de ser A/B na mesma sessão, e não contra estes números absolutos.

| Área | Métrica | Mediana [mín–máx] |
|---|---|---:|
| Memória | RAM desbloqueada — privada | 134 MB [108–137] |
| Memória | RAM bloqueada — privada | 118 MB [105–123] |
| Repouso | CPU em repouso, desbloqueado / bloqueado | 0 % / 0,5 % de um núcleo |
| Repouso | Relógios ativos, desbloqueado / bloqueado (fora o cursor) | 0 / 0 |
| Desbloqueio | Confirmar → lista | 1 832 ms [1 820–1 922] |
| Desbloqueio | UI pós-desbloqueio | 183 ms [182–193] |
| Pesquisa | Um resultado (286 / 5 000) | 34,8 ms / 35,4 ms |
| Pesquisa | Limpar (286 / 5 000) | 24,6 ms / 41 ms |
| Lista | Voltar a Entradas (286 / 5 000) | 3,9 ms / 3,6 ms |
| Lista | Abrir uma entrada (286 / 5 000) | 17,2 ms / 26,3 ms |
| Páginas | Abrir Pastas / Notas / Documentos | 47,8 ms / 32,9 ms / 69,7 ms |
| Notas ~1 000 | Abrir até parada / tecla / rolar | 69 ms / 0,2 ms / 114 ms — 15 caixas |
| Notas ~3 000 | Abrir até parada / tecla / rolar | 91 ms / 0,3 ms / 131 ms — 15 caixas |

## Limites a vigiar nas próximas fases

- **Memória desbloqueada:** sem regressão significativa face à baseline (A/B); referência ~137–139 MB.
- **Repouso:** 0 relógios ativos com o cofre aberto; com ele bloqueado, só o cursor. CPU em repouso
  praticamente nula. Qualquer indicador de operação só existe enquanto a operação decorre
  (`IdleAnimationTests`, `TransitionsTests`).
- **Listas:** continuam virtualizadas (testes com 300 entradas, 600 documentos, 1 000 pastas, notas de
  1 000 e 3 000 linhas).
- **Pesquisa:** regressão conhecida e **congelada** — 12,7 → 15,2 ms com 286 entradas. Não se volta a
  otimizar esta área, a menos que o A/B com 5 000 entradas mostre crescimento relevante (hoje 19,2 →
  21,2 ms, inconclusivo).
- **Notas:** rolar do meio ao fim custa ~70 ms (manhã) — é o preço aceite da virtualização.
- **Janela mínima:** 840 × 450, fixo (`WindowMinimumSizeTests` exige que seja o mínimo medido).
