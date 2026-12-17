# Pacote autónomo de revisão — kit de recuperação Web do PocketVault (ADR-0103, Proposto)

Destinatário: docente/revisor de criptografia e segurança. Não contém dados reais: só valores sintéticos.

> **Declaração.** Tudo o que aqui está foi analisado por IA (incluindo uma segunda análise adversarial por outro agente). **Isso não é auditoria profissional independente.** O objetivo deste pacote é pedir essa revisão. Sem ela, o kit Web fica adiado (o kit Desktop mantém-se).

| Ficheiro | Conteúdo |
|---|---|
| `01-resumo-executivo.md` | 1–2 páginas: problema, solução, provado vs por provar |
| `02-especificacao.md` | Protocolo, algoritmos e parâmetros, formatos binários, mensagens, diagramas de sequência, falhas |
| `03-ameacas-hipoteses-limites.md` | Modelo de ameaças, hipóteses, testes negativos, limitações conhecidas |
| `04-perguntas-ao-revisor.md` | Perguntas concretas |
| `build-package.ps1` | Gera o ZIP (documentos + código da PoC + vetores) |

Código e vetores (no repositório): `experiments/PocketVault.WebRecoveryKitPoc/` (C#: `Protocol.cs`, `PocSqlServer.cs`, `PocClient.cs`; JS: `js/kit-core.mjs`; vetores: `interop/*.json`; testes: `*Tests.cs`, `js/interop.test.mjs`). Contexto: `docs/decisions/ADR-0103-…`, `ADR-0064`, `docs/web-recovery-kit-review-2026-12-05.md`.

Como reproduzir (LocalDB e .NET 10 / Node 24 necessários):
```
dotnet test experiments/PocketVault.WebRecoveryKitPoc -c Release -m:1
node --test experiments/PocketVault.WebRecoveryKitPoc/js/interop.test.mjs
```
Resultado em 2026-12-05: 36/36 C#, 6/6 JS.
