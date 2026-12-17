# ADR-0054 — Gate de interoperabilidade OPAQUE no Web

> **Estado vigente (ADR-0055/0056): rejeitado para a implementação atual.** Este documento preserva evidência da investigação histórica. Não retomar nem descrever OPAQUE como requisito atual; a autenticação usa Identity + TOTP com passwords de conta e cofre separadas.

**Estado:** interoperabilidade cruzada demonstrada; avaliação de conformidade, segurança e deployment pendente · **Data:** 2026-10-20
**Contexto:** plano de abertura automática do cofre Web e migração das contas para OPAQUE, aprovado pelo proprietário em 2026-10-20.

## Decisão

O par `@serenity-kit/opaque` 1.1.0 no cliente e `Vaultic.OPAQUE.Net` 1.4.0 no servidor passou uma prova sintética cruzada de registo e login: o cliente WASM/browser e o servidor .NET produziram a mesma session key e o mesmo export key após login, e a password errada foi recusada. Isto remove o bloqueio de interoperabilidade prática para continuar a implementação numa fase local controlada.

Esta prova não executou os vetores RFC 9807, não audita o wrapper .NET nem demonstra o comportamento nos RIDs do alojamento. A integração continua condicionada à verificação desses pontos, aos testes do fluxo de autenticação/cofre e à revisão de segurança antes de qualquer deployment. Não escrever nem adaptar primitivas criptográficas próprias.

## Avaliação

### `@serenity-kit/opaque`

- O projeto declara implementação JavaScript baseada em `opaque-ke`, licença MIT e cliente/servidor. Documenta um teste de penetração e revisão white-box feitos à implementação original através da Open Technology Fund e 7ASecurity; essa revisão não cobre automaticamente outros forks, versões ou a integração PocketVault.
- A implementação usa WASM e permite executar o cliente no navegador com os módulos da própria origem da aplicação. A instalação acrescentaria uma dependência entregue à página que lida com passwords e chaves, pelo que requer versão fixada, auditoria da árvore, teste de build e validação CSP.
- A opção de Argon2id apresentada como recomendada pelo RFC usa 2^21−1 KiB, 1 iteração e paralelismo 4 porque o valor RFC 2^21 KiB falha em certos navegadores segundo o mantenedor. O pacote reporta cerca de 13 segundos por `finishRegistration`/`finishLogin` num MacBook Pro M1 de 2020. A opção predefinida é mais rápida e menos resistente a ataques de dicionário offline. A escolha exige medição representativa e aprovação de parâmetros; nenhum foi escolhido nesta fase.
- A documentação consultada descreve uma implementação baseada no `opaque-ke` atual, cujo changelog 4.0.0 indica sincronização com RFC 9807. Isto não prova por si só compatibilidade com o pacote .NET abaixo.

### `Vaultic.OPAQUE.Net` 1.4.0

- NuGet lista 1.4.0 (publicado em 2026-08-07), alvo .NET 8+, pacote de 1,3 MB e binários nativos para Windows/Linux/macOS, x64 e ARM64. A fonte declara MIT; confirmar se o `.nupkg` distribuído inclui os avisos/licenças de todas as dependências Rust antes de fixar a dependência. O pacote é um wrapper Rust; os binários nativos e os RID publicados pelo Web têm de ser verificados antes da adoção. A publicação recente demonstra manutenção do pacote, mas a página indica pouca utilização pública e não encontrei revisão independente do wrapper/artefactos próprios.
- A documentação da versão ainda chama `RfcDraftRecommended` aos parâmetros Argon2id e referencia o draft-17. O `Cargo.toml` do repositório fonte consultado fixa `opaque-ke = 3.0.0-pre.4`. O changelog de `opaque-ke` regista que só a versão 4.0.0 sincronizou o protocolo com RFC 9807. Não encontrei evidência verificável de que o binário distribuído em 1.4.0 use uma implementação final RFC 9807.
- A mesma API documenta export key, fluxos de registo/login e configuração do servidor, mas API semelhante não estabelece compatibilidade de wire format, ciphersuite, serialização, KSF ou vetores. As páginas consultadas não fornecem matriz de interoperabilidade entre esta versão e o cliente JavaScript atual.
- O teste/revisão de segurança referido pelo pacote é da implementação original. Não encontrei uma revisão pública que abranja a camada C#, binding nativo, build Rust e assets do pacote Vaultic.
- O `.nupkg` 1.4.0 declara no nuspec o commit de fonte `723ea49a9a9e9a9dc9f0c9eb052246c3fa2962c8`, inclui ficheiro de licença MIT e binários nativos por RID. O commit declara `opaque-ke 3.0.0-pre.4`; esta versão é anterior ao changelog de `opaque-ke` que refere sincronização com RFC 9807 em 4.0.0. O pacote passou interop cruzada abaixo, mas a divergência de versão/documentação exige teste de vetores RFC e revisão da origem do binário antes de adoção final.

### Alternativa de servidor fora de .NET

Foi encontrado `bytemare/opaque`, implementação Go que declara compatibilidade RFC 9807 e é mantida por um dos autores da RFC, sob MIT. O próprio projeto declara que não foi auditado independentemente. Não é um par .NET integrado, não foi demonstrada interoperabilidade com o cliente JavaScript considerado e introduziria um serviço/runtime Go fora da composição atual do Web. Não é selecionado nesta fase sem uma decisão arquitetural e análise de deployment próprias.

Foi também identificado o projeto Tessera da Ciphera: núcleo Rust baseado em `opaque-ke 4.0.1`, sidecar, SDK de browser/TypeScript e SDK Go, com kit de conformidade partilhado. A informação pública declara licença Apache-2.0, suite fixada e autoavaliação, mas confirma que não houve auditoria independente; o pacote core está na versão `0.0.3` e o repositório tem pouca adoção pública. O teste `cargo test --locked` passou 34/34 no contentor descartável Docker com o checkout só de leitura. Isto não executa os vetores do kit nem substitui revisão externa. O kit não foi executado e o candidato não foi selecionado. O sidecar documentado usa socket Unix, incompatível sem adaptação com a integração .NET/Windows atualmente prevista para o Web alojado; introduzi-lo exigiria rever a arquitetura e a compatibilidade de hospedagem.

### Conclusão de interoperabilidade

**Interoperabilidade funcional: PASS.** Em `C:\Users\<user>\AppData\Local\Temp\PocketVault-OpaqueInterop-20261020`, um harness descartável usou `@serenity-kit/opaque` 1.1.0 (npm integrity `sha512-Y6v/+hRMn0MdMEk5+/ArM0vPIiFfFEbdTZc7oAx+cWyvGODGezAQ/sMjXBVogf7NsS9z9EV0Ve5paZCVULuedw==`) e `Vaultic.OPAQUE.Net` 1.4.0, sem alterar o repositório. O fluxo registou credencial sintética, concluiu login cruzado, comparou as session keys e confirmou que os export keys de registo/login coincidem; um login com password incorreta foi recusado. O harness usou Argon2id `memory-constrained` apenas para tornar a prova local eficiente; não aprova esse parâmetro para o produto.

**Conformidade completa: pendente.** A prova não executou os seis vetores reais RFC 9807 nem cobre replay/rate limit, persistência de estados, passkey, CSP/runtime browser, RIDs de produção ou revisão do binário/wrapper. Não integrar em deployment até estes pontos passarem.

## Condições para reabrir o gate

1. Executar os vetores reais RFC 9807 nos dois lados ou justificar documentalmente como a biblioteca e o teste providenciam essa conformidade; não inferir conformidade apenas do teste cruzado.
2. Rever o wrapper .NET e a cadeia de build/binários nativos, confirmar licença dos binários/dependências e testar todos os RID alvo do alojamento.
3. Manter testes cruzados de registo/login com mensagens/registos do pacote, rejeição de password errada, divergência de identidade/servidor e início de conta desconhecida.
4. Medir Argon2id em hardware/browser representativos e selecionar parâmetros com análise de segurança, medição reproduzível e limites de pedidos do servidor.
5. Fixar versão e hashes do par, registar dependências, binários, avisos de segurança e impacto de publicação em `docs/dependencies.md`.
6. Avaliar a alternativa browser+Go Tessera com prova descartável e análise de licença, manutenção, threat model, dependências transitivas, artefactos e forma de alojamento; não adicionar como dependência de produto nesta avaliação.

Se algum requisito de conformidade ou operação falhar, parar antes de deployment e reabrir a decisão; não substituir OPAQUE por criptografia própria.

## Impacto e segurança

- ADR-0053 continua a descrever o fluxo atualmente implementado (password Identity separada da password principal). A nova direção do proprietário pretende uma credencial OPAQUE partilhada entre autenticação e abertura do cofre, com reinscrição obrigatória e preservação do cofre por reembrulho. ADR-0053 deve ser revista numa decisão posterior, depois do gate técnico.
- A prova não alterou a base SQL, Identity, sessão, MFA, passkeys, `VaultHeader`, envelope, ciphertext, conteúdo do cofre ou migrações.
- O pacote NuGet foi restaurado para harness temporário e ficou na cache normal do NuGet; a dependência não foi adicionada ao projeto PocketVault. A dependência npm foi instalada apenas na pasta temporária. Não houve ligação à base configurada, execução do host Web, migração, alteração de segredos de deployment, pagamento ou publicação.

## Fontes consultadas

- [RFC 9807 — OPAQUE](https://www.rfc-editor.org/rfc/rfc9807.html), informativa, não Internet Standards Track.
- [Serenity Kit — implementação JavaScript e documentação do protocolo](https://github.com/serenity-kit/opaque).
- [Vaultic — fonte OPAQUE.Net](https://github.com/Vaultic-LLC/OPAQUE.Net), em particular `Cargo.toml` e `src/lib.rs`.
- [Vaultic OPAQUE.Net — licença MIT](https://github.com/Vaultic-LLC/OPAQUE.Net/blob/main/LICENSE).
- [Vaultic.OPAQUE.Net 1.4.0 no NuGet](https://www.nuget.org/packages/Vaultic.OPAQUE.Net/1.4.0).
- [Commit de fonte exato publicado no NuGet](https://github.com/Vaultic-LLC/OPAQUE.Net/tree/723ea49a9a9e9a9dc9f0c9eb052246c3fa2962c8).
- [opaque-ke changelog](https://github.com/facebook/opaque-ke/blob/main/CHANGELOG.md), versão 4.0.0 sincronizada com RFC 9807.
- [bytemare/opaque](https://github.com/bytemare/opaque), alternativa Go considerada, que declara compatibilidade RFC 9807 e ausência de auditoria independente.
- [Ciphera Tessera — repositório e kit de conformidade](https://github.com/ciphera-net/tessera), que declara suite RFC 9807 e núcleo Rust/sidecar.
- [Ciphera Tessera TypeScript — SDK de browser](https://github.com/ciphera-net/tessera-ts), que declara interoperabilidade com os SDKs Go/Rust e ausência de auditoria independente.
- [Ciphera — estado de auditoria divulgado](https://ciphera.net/trust), que indica autoavaliação sem auditoria externa independente.
- [WebAuthn Level 3 — PRF](https://www.w3.org/TR/webauthn-3/#prf): a extensão deriva outputs de 32 bytes para uma credencial, mas suporte depende do autenticador/agente.

## Reavaliação do gate — 2026-10-20

A reavaliação independente não encontrou implementação que satisfaça ao mesmo tempo conformidade demonstrada com RFC 9807, revisão independente da versão concreta e compatibilidade de execução comprovada para Windows/IIS/MonsterASP. O par da prova cruzada continua rejeitado para adoção: o commit .NET usado deriva de `opaque-ke 3.0.0-pre.4`, anterior à sincronização da linha 4.x com a RFC, e não há auditoria pública do wrapper/binários próprios. O cliente Serenity mantém utilidade como candidato browser/WASM, mas a revisão da implementação upstream não cobre o wrapper PocketVault.

`opaque-ke 4.x` é a melhor base técnica candidata para um adapter .NET pequeno, mas a auditoria independente divulgada refere-se à versão 0.5.0 em 2021, não à linha 4.x nem ao adapter. Tessera oferece SDKs e kit cross-SDK e usa `opaque-ke 4.0.1`, mas o fornecedor declara ausência de auditoria independente, a linha core observada é 0.0.3 e o sidecar usa socket Unix; não é uma opção de produção para o host Windows atual. `bytemare/opaque` é mantida por autor da RFC e declara implementação final, mas também declara que não foi auditada independentemente e não traz integração pronta com o cliente atual.

**Decisão operacional:** não integrar OPAQUE nesta fase, não reembrulhar material existente e não automatizar criação/desbloqueio do cofre. Manter password Identity + TOTP/passkey para a sessão e password principal local para o cofre. A sessão/MFA não possui a chave necessária para abrir o cofre. A arquitetura candidata é um adapter .NET restrito sobre `opaque-ke` 4.x com protocolo no browser WASM, condicionado a auditoria independente da versão/binários/adapter, execução dos vetores RFC em ambos os lados, interop com registos/login/utilizador desconhecido e publicação/execução no RID e IIS Windows de destino. FFI/sidecar não é autorizado como atalho.

Antes de desbloquear PRF, confirmar a semântica de derivação por credencial, binding do VEK/envelope e teste em autenticadores suportados. Sem PRF, o fallback aprovado continua a ser o unlock local com material criptográfico separado; MFA/passkey autenticada nunca substitui a chave do cofre. Contas existentes ficam inalteradas até haver migração/reinscrição com backup cifrado validado, rewrap verificável e caminho de rollback.


## Decisão do proprietário — alternativa simples sem OPAQUE (2026-10-20)

A decisão operacional acima, que bloqueava qualquer abertura automática, fica substituída para o fluxo Web Owner: o proprietário rejeitou OPAQUE e qualquer sidecar e pediu a implementação simples com a password Identity já existente, reutilizada localmente pelo browser após MFA. Não foi adicionada dependência OPAQUE, Rust ou outra implementação de protocolo. Mantêm-se as notas de avaliação e o gate caso OPAQUE volte a ser considerado no futuro; não são um bloqueio à funcionalidade local escolhida.

Esta opção não tem a propriedade de conhecimento-zero: Identity recebe a password no pedido HTTPS de autenticação e persiste somente o hash. O browser usa a mesma password para Argon2id e unwrap do envelope. O servidor recebe apenas o cabeçalho cifrado quando cria o cofre. Reinscrição de contas existentes, reembrulho de cabeçalhos antigos e PRF para passkeys ficaram fora desta fase; dados e cabeçalhos existentes nunca são substituídos.

O detalhe normativo e operacional foi separado para [ADR-0055 — password da conta e abertura local do cofre Web](ADR-0055-password-conta-e-abertura-local-do-cofre-web.md). Esta ADR permanece como registo da avaliação OPAQUE, não como bloqueio ao fluxo escolhido pelo proprietário.
