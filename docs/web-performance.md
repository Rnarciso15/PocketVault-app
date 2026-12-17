# Performance do Web: o que se mediu e o que se decidiu

Regra: só se otimiza o que os números mostram. As medições saem de `scripts/web-measure.ps1` (servidor local, réplica
sintética com texto cifrado aleatório do tamanho de um cofre real, sem conta) e de
`experiments/PocketVault.WebCryptoProof/argon2id-timing.mjs`. Repete-as depois de qualquer mudança nesta área.

## Medições (2026-09-26, este computador, `localhost`)

Resposta de `/api/vault/replica`, 30 pedidos por tamanho depois de um de aquecimento.

| Entradas | Corpo | gzip pedido | Brotli pedido | 1.º byte ms (mediana / p95) | Total ms (mediana / p95) | Total ms gzip / Brotli (mediana) |
|---:|---:|---:|---:|---:|---:|---:|
| 12 | 14 KiB | 10 KiB (71 %) | 10 KiB (71 %) | 1,3 / 4,3 | 1,5 / 4,4 | 1,7 / 1,7 |
| 300 | 255 KiB | 181 KiB (71 %) | 181 KiB (71 %) | 8,4 / 10,5 | 9,9 / 18,3 | 14,9 / 12,0 |
| 3000 | 2 520 KiB | 1 781 KiB (71 %) | 1 792 KiB (71 %) | 73 / 183 | 89 / 202 | 86 / 53 |

Antes da mudança o servidor não comprimia nada (`gzip`/`Brotli` iam a 100 %). Argon2id de produção (256 MiB, 3 passagens,
4 vias, WASM com SIMD) no Node deste computador: **cerca de 730 ms** (mediana de 3 corridas), com 256 MiB de memória WASM.
**Não foi medido num telemóvel**: mede-se à mão, do toque em «Desbloquear» até o cofre aparecer, e o risco de memória
no iOS continua descrito em [web-pwa.md](web-pwa.md).

## O que entrou

1. **Compressão só em `/api/vault/replica`** (Brotli e gzip, nível `Optimal`): −29 % de bytes, por cerca de 2 a 5 ms de CPU
   por pedido a 300 entradas. O nível por omissão (`Fastest`) só chegava a 93 % em gzip. O corpo é texto cifrado em
   base64url, igual para toda a gente autorizada, sem nada refletido do pedido nem tokens, por isso a família de ataques
   BREACH não se aplica; mesmo assim liga-se **só nesta rota** e nunca ao site (o `/api/auth/antiforgery` leva um token e
   fica fora, com teste). Código: `src/PocketVault.Web/Hosting/ReplicaCompressionExtensions.cs`.
2. **Ficheiros do cliente com hash no nome são imutáveis** (`Cache-Control: public, max-age=31536000, immutable` em
   `/dist/assets/*-<hash>.js|css`). O `MapStaticAssets` só reconhece a sua própria impressão digital e servia os do Vite com
   `no-cache`, ou seja, um pedido condicional por ficheiro em cada abertura. O que não tem hash (`sw.js`,
   `tokens.css`, `manifest.webmanifest`) nunca é imutável: o service worker ficaria preso no telemóvel. Testes em
   `StaticAssetHeadersTests`.

## O que se decidiu não fazer (e quando reabrir)

| Ideia | Decisão | Porquê / quando reabrir |
|---|---|---|
| **`ETag`/`304` na réplica** | **Não.** | A invariante de não haver caches persistentes de dados (a mesma que impede o service worker de guardar `/api`) manda `no-store`. Não muda com medições. |
| **Cache do snapshot no servidor** | Não por agora. | Ler e analisar o ficheiro custa cerca de 8 a 10 ms por pedido a 300 entradas, num site com um utilizador; a rede pesa mais do que isso. Só reabrir se o cofre passar de umas 3 000 entradas (o p95 já mostra picos de 180 ms, sinal de alocações grandes) ou se o site passar a ter vários utilizadores. |
| **Cache da sessão** | Não por agora. | A ida à base por pedido autenticado não se mediu isolada e não há sintoma; uma conta desativada demoraria até ao TTL a perder acesso, custo de segurança sem ganho provado. |
| **Reduzir o Argon2id** | **Não.** | Regra do projeto: não se enfraquece o KDF para melhorar tempos. Se o telemóvel sofrer, o caminho é mostrar progresso, não baixar parâmetros. |
| **Registo de logs** | Já está bem. | `Microsoft.AspNetCore` já fica em `Warning` no `appsettings.json`. |

## Como repetir

```powershell
.\scripts\web-measure.ps1 -NoBuild -OutFile artifacts\web-perf\medicao.md
node experiments\PocketVault.WebCryptoProof\argon2id-timing.mjs 3
```

`web-measure.ps1` põe a réplica de teste ao lado do host Release, arranca uma instância em `http://127.0.0.1:5290` em
Development e apaga a réplica no fim. Não usa contas, base de dados nem o G4.
