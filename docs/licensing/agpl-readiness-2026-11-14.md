# Preparação AGPLv3 — inventário inicial — 2026-11-14

Estado: decisão do proprietário aceite em ADR-0091; texto aplicado ao código próprio nesta fase; ver aditamento final. Inspeção read-only da candidata, sem instalação, download de pacotes, build ou alteração de licenças de terceiros. Este inventário não é parecer jurídico nem SBOM completo.

## Resultado relevante

**GSAP não é bloqueio atual do runtime.** `src/PocketVault.Web/package.json` e o respetivo lockfile já não contêm o pacote; `docs/dependencies.md`, secção «Movimento nativo — remoção de GSAP», regista a retirada em 2026-11-07. `tests/PocketVault.Web.IntegrationTests/MotionBoundaryTests.cs` já protege a ausência de imports e de marca do GSAP no bundle. Referências antigas em comentários e secções históricas não comprovam distribuição atual. Não é necessário remover código de movimento existente para esta transição.

**Remotion é ferramenta separada.** `media/remotion/package.json` fixa Remotion/CLI 4.0.527 e React/ReactDOM 19.3.0. O projeto está fora de `src` e da solução; `PocketVault.Web.csproj` publica a landing e o bundle cliente, sem referenciar `media/remotion`. A licença Remotion tem condições próprias e não passa a AGPL pela escolha da licença do PocketVault. Manter ferramentas e avisos separados; não redistribuir dependências vendorizadas como se fossem código próprio. A página oficial de licenciamento confirmou condições para indivíduos/organizações e remete para o texto da licença: [Remotion](https://www.remotion.dev/pricing). O texto da versão fixada deve ser conservado/revisto antes de qualquer distribuição da ferramenta.

## Código e avisos já existentes

- Na inspeção inicial não existia `LICENSE` e o README declarava source-available. A aplicação posterior ao código próprio está registada no aditamento final.
- `git shortlog -sn HEAD` apresenta um nome de autor. Isto é evidência do histórico, não prova de titularidade integral nem confirmação de condições da instituição/empregador/contribuições importadas.
- Argon2id vendorizado: `src/PocketVault.BrowserCore/src/kdf/argon2id/LICENSE` e `NOTICE.md` preservam MIT, origem, hashes e alteração de compatibilidade; existe também LICENSE na árvore Web servida. Conservar esses textos.
- `branding/services/NOTICE.txt` conserva atribuições de ícones CC0, CC-BY-4.0 e BSD-3-Clause. O projeto Desktop copia o aviso e o Web inclui-o no inventário de assets. A referência histórica a `docs/site-icons-provenance.json` aponta a ficheiro ausente nesta candidata; corrigir ou recuperar a proveniência antes de declarar inventário fechado.
- `branding/provenance.json` identifica o asset aprovado e hashes, mas não demonstra autoria/direitos do desenho original. Marcas de serviços, LinkedIn e imagens continuam sujeitas às condições próprias, não devem ser relicenciadas em bloco.

## Metadados de lockfiles observados

Leitura JSON local dos campos `packages.*.license` (inclui ferramentas/transitivos, não equivale ao payload distribuído):

| Projeto | Licenças declaradas observadas |
|---|---|
| Web e marketing | MIT, ISC, BSD-3-Clause, Apache-2.0, MPL-2.0 |
| Extensão | MIT |
| Help | MIT/ISC/BSD/Apache, MPL-2.0, expressão EPL-2.0 OR GPL-3.0-or-later, CC-BY-4.0/OFL-1.1, PSF-2.0, 0BSD, Unlicense |
| Remotion | Inclui Remotion License e SEE LICENSE IN LICENSE.md além de permissivas |

Não inferir incompatibilidade só pela presença de uma licença no lockfile. Mapear pacote/versão → uso → ficheiro distribuído → avisos exigidos. NuGet e assets nativos precisam do mesmo levantamento; `docs/dependencies.md` é ponto de partida, não substitui a inspeção dos artefactos finais.

## Próximo incremento mínimo

1. Mapear dependências efetivamente distribuídas de Desktop/Web/extensão/Help e gerar/conservar avisos correspondentes, incluindo fontes/WASM/assets.
2. Confirmar titularidade do código próprio e âmbito das marcas/imagens; não reabrir a escolha AGPLv3 já aprovada.
3. Acrescentar o texto oficial AGPLv3 e indicar claramente o âmbito de código próprio e exceções de terceiros; atualizar README e informação de fonte nas superfícies hospedadas. Não acrescentar «ou posterior» sem decisão explícita.
4. Disponibilizar código correspondente à versão hospedada/distribuída, com instruções de build e avisos; verificar os artefactos reais.

A tentativa de consulta ao texto AGPL em gnu.org falhou por timeout nesta execução; não foi copiado nem reconstruído texto jurídico de memória. A inspeção inicial não aplicou a licença; o aditamento final regista a alteração posterior. Testes existentes foram inspecionados, não executados nesta tarefa; nenhum serviço ou dado foi alterado.

## Aplicação ao código próprio — 2026-11-14

O proprietário escolheu expressamente AGPLv3. Acrescentado LICENSE com o texto AGPL-3.0-only obtido do repositório oficial SPDX license-list-data (https://raw.githubusercontent.com/spdx/license-list-data/main/text/AGPL-3.0-only.txt), sem reconstrução manual. README e CONTRIBUTING delimitam o código próprio e preservam licenças/avisos de terceiros. Não foi acrescentada a opção «ou posterior». A escolha não dispensa o inventário de artefactos, direitos de marcas/imagens e entrega da fonte correspondente antes da distribuição pública. Não altera retroativamente releases já distribuídas.

## Auditoria de artefactos e documentos — 2026-11-16

O estado acima é complementado pela auditoria read-only desta data; não constitui parecer jurídico nem clearance completo.

- **Extensão:** `build.mjs` copia agora o `LICENSE` raiz e o texto MIT original do `tldts` para `dist/LICENSE` e `dist/vendor/tldts-LICENSE`. A regressão compara os textos empacotados com as fontes e verifica o runtime; `node --test tests/build-config.test.mjs` passou 11/11 e `npm test` passou 334/334. A árvore completa `dist` é a unidade de distribuição documentada; nenhum ZIP externo foi verificado.
- **Dependências Desktop:** os pacotes SQLitePCLRaw 2.1.12 declaram Apache-2.0, não MIT; `docs/dependencies.md` foi corrigido. O conteúdo de avisos necessário para o `e_sqlite3.dll` distribuído ainda deve ser verificado no artefacto final.
- **Web SQL Client:** o grafo resolvido contém `Microsoft.Data.SqlClient.SNI.runtime` 7.1.0 e termos Microsoft específicos, incluindo condições de distribuição/indemnização e restrição relativa a determinadas licenças excluídas. O RID, payload escolhido e aplicação destes termos ao pacote ainda não foram revistos; isto não permite concluir incompatibilidade automática.
- **WPF-UI:** os avisos da versão 4.3.0 contêm termos separados para Segoe Fluent Icons. A inspeção de strings não determinou se o recurso incorporado distribuído é esse font; a proveniência e os recursos efetivos da assembly continuam por verificar.
- **Proveniência de ícones:** a referência obsoleta em `branding/services/NOTICE.txt` foi corrigida para `branding/services/catalog.json`, que contém origem, licença, hash e alterações dos ícones. A proveniência da marca própria continua a não provar titularidade original.
- **Web hospedada e pacotes:** ainda não existe um mecanismo comprovado que ofereça, anonimamente e por versão, a fonte correspondente ao commit servido. Também não foram construídos e inspecionados os artefactos finais Desktop/MSI, Web publish e Help para confirmar todos os avisos.
- **Titularidade e coerência:** a escolha AGPL-3.0-only está aplicada documentalmente ao código próprio, mas `git shortlog` ou proveniência de ficheiros não provam direitos sobre contribuições/importações, arte, marcas, trabalho institucional ou profissional. Foi alinhada a redação de ADR-0091 com README e CONTRIBUTING sem declarar os direitos ou compatibilidade resolvidos.

**Resultado:** a omissão dos avisos no build local da extensão e duas imprecisões documentais foram corrigidas. Continuam pendentes o inventário de todos os binários/fontes/nativos, os termos SNI, a fonte da assembly WPF-UI, a titularidade, a revisão de terceiros e a oferta de fonte exata da Web. Não publicar com estes pontos apresentados como aprovados.
