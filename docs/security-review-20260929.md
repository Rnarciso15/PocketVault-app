# Revisão de segurança — 2026-09-29

> Documento histórico, produzido antes do ADR-0037. As referências ao Web/G4 como única fonte da verdade foram
> substituídas pelo PocketVault Server autoritativo com clientes Web/Desktop. As conclusões técnicas continuam a ser
> evidência datada; `docs/current-status.md` regista quais recomendações já foram executadas.

Levantamento do estado de segurança do projeto no seu conjunto (Desktop e Web), a pedido do
dono, antes de decidir onde investir a seguir. Não muda nenhum código, configuração nem CI — é
só o retrato e uma lista de melhorias priorizada. Cada citação `ficheiro:linha` foi confirmada
contra o repositório nesta data; se o ficheiro mudar depois, a citação pode ficar desatualizada.

## Follow-up documental — 2026-10-06

Esta secção atualiza o estado das recomendações; **não é uma nova auditoria** e não altera o
veredito técnico emitido em 2026-09-29.

Concluído depois da revisão:

- `security-checks.yml` passou a verificar pacotes NuGet/npm vulneráveis, procurar segredos no
  histórico completo e executar CodeQL para C# e JavaScript/TypeScript;
- o threat model ganhou a superfície Web;
- existe um fuzz harness semanal/manual para `CryptoEnvelopeCodec.Deserialize` e
  `PvDocFormat.ReadHeaderAsync`;
- o ensaio de restauro escreve evidência JSON persistente e o release Desktop inclui SBOM.

Continua em aberto:

- provar um restauro completo real no G4, incluindo documentos e cópia externa cifrada;
- ativar o Dependabot nativo, se o dono o autorizar;
- rever a primeira corrida útil de CodeQL e decidir regras/severidades que passam a bloquear o
  workflow — hoje o SARIF é apenas artefacto;
- executar a suite JavaScript no CI de release; o workflow de release atual corre apenas
  `dotnet test`, apesar de os testes do browser existirem fora da solution;
- realizar uma auditoria independente atual antes de aceitar credenciais reais.

## Estado verificado na missão de conclusão — 2026-10-14

Correspondência baseada no workflow, ADRs e relatório de auditoria final; não reabre decisões históricas já substituídas.

| Recomendação de 2026-09-29 | Estado observado em 2026-10-14 | Limite atual |
|---|---|---|
| Auditoria de dependências no CI | `security-checks.yml` corre auditoria NuGet e `npm audit` para Web/WebCryptoProof; revalidação local sem vulnerabilidades conhecidas. | BrowserExtension não tem `dependencies` nem lockfile, pelo que `npm audit` devolve `ENOLOCK`; o workflow não fabrica lockfile. |
| Scan de segredos no CI | Gitleaks corre sobre histórico completo com baseline; reexecução local encontrou zero novos leaks em 407 commits. | A baseline mantém ocorrências sintéticas/publicamente justificadas; alterações à baseline exigem revisão. |
| Restauro integral no G4 | A premissa G4 foi substituída por ADR-0046; código e testes sintéticos locais cobrem restauro, e a escrita Production permanece gated. | Ensaio operacional no host que vier a ser escolhido, incluindo cópia externa, ainda não foi feito; não ligar escrita Production. |
| SAST/CodeQL | O workflow executa CodeQL C# e JavaScript/TypeScript e retém SARIF como artefacto. | Code Scanning não está ativo neste repositório e a análise não falha por findings; resultados requerem revisão humana por corrida. |
| Modelo de ameaças Web | O documento agora inclui a superfície Web, extensão e sync e recebeu aviso de âmbito alinhado com ADR-0037/0046. | Secções legadas sobre G4, servidor como única cópia, Tailscale, USB, TOTP e ClipboardGuard ainda precisam de revisão integral por superfície. |
| Fuzzing dos parsers | `security-checks.yml` inclui fuzz harness para `CryptoEnvelopeCodec.Deserialize` e `PvDocFormat.ReadHeaderAsync`; execução agendada/manual observada a 2026-10-12 passou. | A cobertura limita-se a estes parsers e ao tempo configurado do harness. |
| `VaultSecurityService` sem `ThrowIfRevoked` | Invariante 17 continua registada como risco aceite na ADR-0016; revisão desta missão não construiu sequência concreta de exploração. | Não é prova de ausência de corrida; resolver requer caso reproduzível/teste e análise sem enfraquecer zeroização ou compatibilidade. |
| SBOM/assinatura do artefacto Web | SBOM permanece nos artefactos Desktop; a cadeia de dependências Web está limitada e auditada nos projetos com lockfile. | Site Web público e artefacto distribuível assinado não estão preparados; deployment e termos continuam por decidir. |

Esta tabela atualiza o destino das recomendações; a evidência do build/teste e as limitações de release estão no [relatório final da missão](final-audit-2026-10-14.md). Não é uma nova auditoria independente nem aprovação de release.

## Veredito por área

### Criptografia (Core/Infrastructure)

**Sólida.** AES-256-GCM (`src/PocketVault.Infrastructure/Cryptography/AesGcmCryptoService.cs`)
com nonce novo por cifra vindo de `RandomNumberGenerator.GetBytes`, e zeragem do buffer de texto
claro se a autenticação falhar — nunca fuga de texto claro num erro. Argon2id
(`src/PocketVault.Core/Cryptography/KdfParameters.cs:5-10`) com limites de memória (64–1024 MiB),
iterações (1–10) e paralelismo (1–16) impostos por validação, recomendado 256 MiB / 3 iterações /
paralelismo 4. Os envelopes (`CryptoEnvelopeCodec.cs`) são versionados e autenticam o propósito, a
chave, o registo e o cofre — doze propósitos distintos impedem que um envelope de um tipo seja
lido como se fosse de outro (por exemplo, um bloco de documento não pode ser apresentado como o
seu próprio cabeçalho). O gerador de passwords usa sempre `RandomNumberGenerator.GetInt32` com
amostragem por rejeição, nunca `Math.random`/`Random`. Isto está coberto por testes de
interoperabilidade genuínos — o C# do Desktop cifra, o browser decifra (e o inverso), com vetores
fixos, nunca um lado a chamar o outro em tempo de teste.

### Web — autenticação, sessão e superfície de rede (ADR-0036 e correlatas)

**Bem desenhada, com um risco aceite conscientemente.** O servidor nunca vê a password principal
nem a chave do cofre: só valida forma e guarda bytes opacos (`browser-vault-session.js` importa a
chave do cofre como duas `CryptoKey` não extraíveis e zera os bytes em claro logo a seguir). A
conta usa TOTP (RFC 6238) em vez de passkey — o ADR-0027 tinha escolhido WebAuthn, mas o ADR-0033
substituiu-o depois de um problema real de registo, e documenta explicitamente o que se perde:
suscetibilidade a phishing do código, e a exigência de o servidor guardar o segredo partilhado (ao
contrário de uma passkey, que nunca sai do dispositivo). É uma troca consciente, registada, não um
esquecimento. Sessão web em cookie `__Host-`, `Secure`, `HttpOnly`, `SameSite=Strict`; CSRF por
antiforgery + origem estrita; CSP restritivo sem `unsafe-inline`/`unsafe-eval`, verificado por
teste (`tests/PocketVault.Web.IntegrationTests/SecurityHeadersTests.cs`). Limitação de taxa
dedicada nas rotas de escrita (60/min) e `Idempotency-Key` obrigatória em `POST`/`PUT`/`DELETE`.
Nenhum reverse proxy está configurado como confiável em frente do site — `docs/web-auth-deployment.md`
já avisa que isso é uma pré-condição a resolver explicitamente antes de um dia haver um.

### Backups e custódia de chaves

**Bem desenhado, com uma prova ainda por fazer.** Backup local verificado por hash antes de
contar como válido (`web-backup-g4.ps1`), cópia obrigatória fora do G4 cifrada com `age` para a
chave pública do dono — a privada nunca toca no host (ADR-0036, decisão sobre a F4). A comporta
`Vault:WritesEnabled` em produção (`src/PocketVault.Web/Program.cs:93-97`, só mapeia
`/api/vaults/{id}/records/*` e `/documents/*` quando ligada) está desligada por omissão
precisamente para forçar essa prova antes de a produção passar a única cópia com escrita. Segundo
`docs/current-status.md`, essa prova de restauro completo real no G4 ainda não tem registo de ter
sido feita.

### Dependências e cadeia de fornecimento

**Disciplina genuína, mas sem automação.** `docs/dependencies.md` regista propósito, ativos
nativos, licença e postura de manutenção de cada pacote antes de ser aceite — inclui mesmo
pacotes já removidos (`Fido2`/`Fido2.AspNet`, `Yubico.YubiKey`), "para ninguém mais tarde
perguntar porquê". Os únicos audits de vulnerabilidade registados são manuais e datados (NuGet em
2026-09-03, `npm audit` em 2026-09-23 — `docs/dependencies.md:24,41`), cada um com a ressalva
honesta de que "ausência do feed de avisos não é um audit". Não há nenhum passo agendado ou no CI
que repita isto automaticamente.

### CI/CD

**Higiene boa no que existe, mas cobre só build+test.** O único workflow
(`.github/workflows/release.yml`) fixa todas as ações por hash de commit (`checkout`,
`setup-dotnet`, `setup-node`, `upload-artifact`), usa `permissions: contents: read` por omissão e
só eleva para escrita na criação do release. Não há nenhum passo de análise estática (CodeQL ou
equivalente), nenhuma verificação automática de dependências vulneráveis, e nenhuma verificação de
segredos (gitleaks ou equivalente).

### Testes de segurança

**Acima da média para um projeto deste tamanho.** Além da interoperabilidade cripto já referida,
há testes de fronteira de arquitetura que impedem uma camada de vazar para outra —
a Infraestrutura/Host) e `MotionBoundaryTests.cs` (o GSAP, de licença proprietária, nunca pode
entrar em `Client/security`) — cada um com um "controlo positivo" que prova que a própria deteção
não está silenciosamente partida. Não existe nenhum teste de fuzzing em nenhum sítio do
repositório.

## Riscos aceites conscientemente (não são lacunas)

Estes já foram decididos com os olhos abertos, com a justificação registada — não precisam de
ação, só de se saber que existem:

- **TOTP em vez de passkey** (ADR-0033): aceita-se suscetibilidade a phishing e a exigência de o
  servidor guardar o segredo, em troca de uma implementação que de facto funciona no ambiente do
  dono.
- **Bloqueio de conta única após 5 tentativas** (ADR-0033): qualquer pessoa na tailnet pode
  bloquear o dono por 15 minutos; aceite porque a alternativa (sem bloqueio) é pior.
- **Cópia única do cofre em produção** (ADR-0036): o G4 passa a ser a única fonte da verdade; a
  mitigação é a F4 (backup + cópia fora do G4) ser condição para ligar a escrita, não uma garantia
  de que o erro nunca acontece.
- **Sem SRI nos scripts servidos** (`docs/dependencies.md`): documentado como não fazendo sentido
  aqui — um atributo de integridade calculado pelo mesmo servidor que serve o ficheiro não protege
  contra esse servidor.
- **Tailscale como defesa em profundidade, não substituto**: o ADR-0027 é explícito que a rede
  Tailscale nunca substitui autenticação/autorização própria da aplicação.

## Lacunas por decidir, priorizadas

| # | Prioridade | O quê | Porque importa | Esforço estimado |
|---|---|---|---|---|
| 1 | Alta | Verificação de dependências vulneráveis no CI (`dotnet list package --vulnerable`, `npm audit --audit-level=high`, ou Dependabot/Renovate) | Os audits atuais são manuais e ficam desatualizados sem ninguém reparar | Baixo — um passo novo no workflow existente |
| 2 | Alta | Verificação de segredos no CI (ex. gitleaks) | Barata, e apanha um commit acidental (uma password de dev, uma connection string) antes de entrar no histórico público | Baixo — uma ação de CI |
| 3 | Alta | Provar o restauro completo real no G4 (base + documentos + cópia fora do G4) | É a própria pré-condição que o ADR-0036 já definiu para ligar `Vault:WritesEnabled` em produção com segurança | Médio — é trabalho operacional do dono, não código |
| 4 | Média | SAST no pipeline de release (ex. CodeQL) | Apanha classes de bugs que testes unitários não cobrem sistematicamente (ex. padrões inseguros introduzidos sem se perceber) | Baixo–Médio — configuração de workflow |
| 5 | Média | Estender `docs/threat-model.md` com uma tabela para o Web | A tabela atual só cobre o roubo da pen (Desktop); os riscos do TOTP/sessão só existem em prosa dentro do ADR-0033, não no modelo de ameaças central | Médio — é escrita, não código |
| 6 | Média | Fuzzing ou testes baseados em propriedades nos parsers binários (`CryptoEnvelopeCodec.Deserialize`, `PvDocFormat`) | São os únicos sítios do projeto que leem bytes de origem não totalmente confiável (um `.pvdoc` ou um envelope corrompido); hoje só têm testes com casos escolhidos à mão | Médio |
| 7 | Baixa | Ponto de situação sobre a invariante 17 (`VaultSecurityService` sem `ThrowIfRevoked()`) | Já é um débito assumido e documentado (`docs/security-invariants.md:22`); vale a pena decidir uma janela para o resolver em vez de o deixar indefinido | Baixo — decisão, não código |
| 8 | Baixa | SBOM e assinatura de código do artefacto Web do CI | Hoje só o Creator é assinado (ADR-0019/0006); o Web distribui-se só para o próprio dono, por isso o risco é menor, mas vale a pena decidir isso explicitamente em vez de por omissão | Baixo–Médio |

## Como avançar

Isto é só o retrato. Cada item da tabela que o dono queira atacar vira o seu próprio pedido — os
itens 1, 2 e 4 são suficientemente pequenos para serem uma tarefa de CI isolada cada; o item 3 é
puramente operacional (o dono a correr os scripts já escritos no G4); os itens 5 e 6 merecem um
ciclo de trabalho próprio, com testes, como qualquer mudança neste projeto.
