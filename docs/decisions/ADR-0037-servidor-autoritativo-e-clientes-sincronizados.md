# ADR-0037 — PocketVault Server autoritativo e clientes Web/Desktop sincronizados

**Estado:** aceite, execução faseada · **Data:** 2026-10-01
**Relacionadas:** ADR-0025, ADR-0027, ADR-0028, ADR-0029, ADR-0030, ADR-0031, ADR-0033, ADR-0035, ADR-0036
**Substitui:** ADR-0036 quanto ao Web como fonte da verdade, ao Desktop como legado e ao G4 como elemento conceptual.

## Contexto

O ADR-0036 decidiu descontinuar progressivamente o Desktop e tornar o Web a fonte da verdade. Essa direção já não
corresponde à visão do produto nem ao âmbito do projeto de licenciatura. O PocketVault terá dois clientes oficiais:
Web e Desktop. O Desktop mantém o valor original de funcionar offline e de poder ser executado de forma portátil.

change log, o controlo de concorrência, a idempotência, os tombstones, os documentos cifrados, os backups e o cliente
Web são fundações válidas para um servidor autoritativo. O que muda é a relação entre os componentes.

## Decisão

### 1. Produto e componentes

PocketVault é uma plataforma de gestão de passwords e informação sensível composta por:

- **PocketVault Web**, cliente no browser que cifra e decifra localmente;
- **PocketVault Desktop**, cliente oficial inicialmente Windows, instalado ou portátil, com cofre local cifrado e
  funcionamento offline;
- **PocketVault Server**, backend .NET responsável por autenticação, autorização, persistência de ciphertext,
  sincronização, controlo de versões, documentos cifrados e operação de backups.

O Creator é tooling operacional de instalação, atualização, configuração e recuperação. Não é um terceiro cliente do
cofre nem uma linha principal do produto.

### 2. Autoridade do estado

O estado autoritativo partilhado do cofre cifrado é mantido pelo **PocketVault Server**. Web e Desktop são clientes
desse estado. “Autoritativo” não significa cópia física única: a base, os blocos de documentos e a configuração
necessária à recuperação têm backups independentes, e um backup só é confiável depois de um restauro completo real.

O G4/HomeCloud é apenas o deployment atual. Não entra nos contratos, no modelo de domínio nem na identidade do
produto. Outro host compatível poderá substituir o G4, embora o deployment atual ainda dependa de Windows, IIS,
Tailscale e DPAPI `LocalMachine`; remover essas dependências operacionais exige trabalho futuro, não uma promessa desta
decisão.

### 3. Fronteira de confidencialidade

A password principal, a password key, a VEK e o conteúdo desencriptado do cofre não são enviados para o servidor. Os
clientes fazem unlock, cifra e decifra. O servidor autentica a conta, autoriza o `VaultId`, valida forma e limites e
guarda envelopes e blocos já cifrados, além dos metadados operacionais mínimos do protocolo.

Esta fronteira preserva o ADR-0025 e não altera PVLT, PVHC, Argon2id, AES-GCM, AAD nem propósitos de envelope. Também
não significa ausência total de conhecimento: o servidor observa `AccountId`, `VaultId`, tipos e IDs opacos,
revisões, tamanhos, cadência, cursores e tombstones. Um servidor Web comprometido pode ainda servir JavaScript
malicioso ao browser. A documentação usa “zero-knowledge” apenas como abreviatura da confidencialidade do conteúdo e
expõe estas limitações.

### 4. Sincronização simples por concorrência otimista

Mantém-se o modelo já decidido nos ADR-0028 a ADR-0031:

- cada registo possui uma `Revision` aleatória e opaca no intervalo `1..2^62`;
- uma atualização ou eliminação envia `expectedRevision`;
- o servidor aplica a mutação apenas se a revisão corrente coincidir, de forma atómica;
- uma mutação aceite avança uma vez o `StoreVersion` monotónico do cofre e acrescenta uma linha ao change log;
- uma eliminação produz um tombstone operacional;
- uma repetição usa idempotência; um pedido diferente com a mesma chave falha;
- um conflito não é resolvido por timestamps nem por last-write-wins e nunca sobrepõe silenciosamente uma versão.

A sequência conceptual `7 → 8` corresponde aqui a `expectedRevision → nova Revision aleatória`; `StoreVersion`
fornece a ordem global. Esta separação já existe, evita expor o número de edições por registo e é mais simples do que
introduzir um segundo modelo de versão. CRDTs, peer-to-peer e algoritmos distribuídos sofisticados ficam fora do MVP.

### 5. Desktop offline

Uma mutação Desktop confirma-se primeiro no armazenamento SQLite local com as garantias de durabilidade existentes.
A indisponibilidade da rede não impede abrir, consultar ou editar o cofre local. Quando houver conectividade, o
Desktop envia alterações pendentes, lê o change log e reconcilia o estado.

Para que isto seja verdade sem perda silenciosa ainda são necessários: fila durável de operações, cursor local,
tombstones locais, transporte de envelopes, autenticação do cliente Desktop, aplicação atómica de alterações remotas,
download/upload de documentos, ressincronização completa e UX de conflitos. Até esses elementos existirem, “sync
Desktop” e “edição offline sincronizável” são objetivos arquiteturais, não funcionalidades implementadas.

Se duas alterações divergirem, ambas têm de ser preservadas até resolução explícita. Edição contra eliminação também
exige decisão explícita. Retenção de tombstones, acknowledgements, expiração de clientes antigos, mudança da password
principal com clientes offline e identidade/revogação de dispositivos continuam decisões em aberto.

### 6. Âmbito académico

fluxo inicial, cifra no cliente, passwords, notas, pastas, gerador e documentos `.pvdoc` no âmbito mínimo definido
posteriormente pela [ADR-0045](ADR-0045-ambito-de-documentos-no-mvp-academico.md), sincronização Web/Desktop, modo
offline Desktop, distribuição portátil, backups/restauro, testes, documentação e análise de segurança.

Ficam fora: aplicações móveis nativas, implementações macOS/Linux, organizações, equipas, partilha empresarial,
billing, subscrições, marketplace e funcionalidades SaaS avançadas. macOS/Linux são possibilidades futuras; o código
não deve criar acoplamento desnecessário novo, mas não se fará uma abstração ou refatoração especulativa para os
antecipar.

### 7. Privacy by design

O desenho minimiza dados pessoais, metadados, logs e retenção. Exportação, eliminação de conta, efeito nos backups,
retenção de tombstones e documentos e separação entre conta e conteúdo cifrado têm de ser fechados antes de uma
distribuição pública. Isto é preparação arquitetural para princípios de proteção de dados; não é uma declaração de
conformidade jurídica com o RGPD.

## Estado de implementação em 2026-10-01

Implementado e testado:

- cofre Desktop Windows offline, portátil, com SQLite e funcionalidades principais;
- cliente Web com unlock e cifra/decifra no browser para entradas, notas e documentos;
- autenticação Web TOTP, sessão por cookie e autorização Owner por `VaultId`;
- rotas Web CRUD e armazenamento por blocos cifrados para documentos;
- idempotência e limites de taxa nas escritas;
- backups locais e cópia cifrada fora do host, tooling de ensaio de restauro;
- `PocketVault.Sync` capaz de ler e validar páginas do change log para entradas, notas e metadados de documentos.
- fundação local de sync com migração 3, outbox de ciphertext, cursor e tombstones, protegida por backup pré-migração;

Parcial:

- a escrita Web existe, mas em Production permanece atrás de `Vault:WritesEnabled`;
- o deployment atual é específico do G4/Windows;
- o modelo de contas suporta membership, mas o fluxo operacional atual é um Owner e um `InitialVaultId`;
- os documentos Web permitem enviar, listar, descarregar e apagar, mas ainda têm lacunas de UX e operação.

Não implementado:

- integração de `PocketVault.Sync` no Desktop;
- envio ou aplicação de alterações Desktop, ligação da migração ao ciclo normal e cobertura de importações em lote;
- armazenamento e utilização da credencial no Desktop; o registo, resolução e revogação Server da ADR-0038 já existem;
- resolução de conflitos Desktop/Web e ressincronização completa;
- mudança da password principal coordenada pelo servidor;
- versão Desktop instalada e clientes macOS/Linux;
- eliminação/exportação de conta e política completa de retenção;
- deployment portável do Server independente de Windows/IIS/DPAPI.

## Comportas

1. `Vault:WritesEnabled` não é ligado em Production antes de um restauro completo real, num local limpo, da base,
   documentos e cópia cifrada fora do host.
2. O Desktop não envia dados reais antes de guardar a credencial de forma protegida, ter fila durável, idempotência e
   testes de compatibilidade e conflito.
3. Nenhuma alteração de formato criptográfico é inferida desta decisão; se for necessária, aplicam-se ADR, migração
   versionada, backup cifrado pré-migração e testes de compatibilidade.
4. Nenhuma declaração de conformidade RGPD ou de proteção contra servidor/browser comprometido é autorizada por esta
   decisão.

## Consequências

- O ADR-0036 fica preservado como histórico e marcado como substituído.
- A arquitetura passa a nomear o Server, e não o Web nem o G4, como autoridade do estado partilhado.
- O Desktop volta a ser produto oficial; a sua integração de sync é trabalho prioritário e não uma refatoração
  cosmética.
- Os componentes Web/Server já construídos são reutilizados; não há reescrita funcional nesta fase documental.
- A implementação académica mantém um único serviço modular .NET, em vez de microserviços sem necessidade demonstrada.
