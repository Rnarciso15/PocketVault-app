> **Emenda de produto, 2026-10-10:** [ADR-0046](decisions/ADR-0046-desktop-local-web-sincronizada-e-alojamento.md) prevalece em alojamento e direção: Desktop local cifrado + Web sincronizada; Cloudflare/MonsterASP por escolher; G4/VPN não são requisitos. Preservam-se as invariantes técnicas e gates de segurança. Descrições anteriores de cloud-first ou host obrigatório são históricas.

# PocketVault Sync e Web — proposta histórica
# PocketVault Sync e Web — proposta histórica

Estado: **substituído como direção do produto pelo
[ADR-0037](decisions/ADR-0037-servidor-autoritativo-e-clientes-sincronizados.md), em 2026-10-01. Web e Desktop são
clientes oficiais do PocketVault Server e a sincronização Desktop passou a fazer parte do MVP académico. O resto deste
documento preserva a proposta original e não descreve o estado atual nem um protocolo aprovado.**

Estado: **documento histórico**. A proposta USB-first/offline-first abaixo foi ultrapassada pela
direção cloud-first e multi-cliente aprovada em 2026-10-07 e formalizada no
[ADR-0037](decisions/ADR-0037-clientes-de-primeira-classe-do-servidor.md). O ADR-0036 continua a
definir o Server como fonte da verdade; o ADR-0037 define Web, Windows e Browser Extension como
clientes oficiais e substitui a classificação do Desktop como legado e os pressupostos de
participação offline do Windows. O texto original é preservado para contexto e não é a especificação vigente.
Estado: **a parte do Web foi decidida em 2026-09-27 pelo [ADR-0036](decisions/ADR-0036-o-web-como-fonte-da-verdade.md): o Web passa a ser a fonte da verdade e o Desktop fica como legado — posição revista em 2026-09-30 pelo [ADR-0038](decisions/ADR-0038-desktop-como-produto-e-web-mantido.md): o Desktop é o produto e o Web é mantido como companheiro. A sincronização com o Desktop foi decidida em 2026-10-01 pelo [ADR-0039](decisions/ADR-0039-sync-do-desktop-com-o-g4.md) (aceite, por implementar); a cloud continua sem GO. O resto deste documento é o contexto original e não descreve o estado atual.**

Estado original: ideia e direção de produto guardadas em 2026-09-06; já não vigente.
Origem: proposta do utilizador na conversa de 2026-09-06, preservada a seu pedido
para passagem de contexto entre agentes.

## Proposta original (histórica; não vigente)

As secções seguintes preservam a proposta antes da decisão cloud-first de 2026-10-07.

### Como usar a proposta histórica

Este documento conserva a intenção do utilizador e os pontos que uma futura fase
de desenho terá de resolver. Não é um protocolo final, uma ADR aceite, um calendário
de entrega ou evidência de funcionalidade existente. As versões abaixo são indicativas.

A visão e o âmbito atuais estão em [project-context.md](project-context.md), `AGENTS.md` e ADR-0037. Mudanças de formato
continuam a exigir ADR, migração versionada, backup cifrado prévio e testes de compatibilidade. Não usar este documento
histórico para autorizar DeviceId, tabelas, dependências ou serviços que o roadmap atual não justifique.

## Intenção de produto

Manter o PocketVault **USB-first, offline-first**, com sincronização opcional
end-to-end encrypted (objetivo zero-knowledge): o serviço armazena dados cifrados,
mas não recebe a password principal nem chaves de desencriptação em claro.

- Sem Internet, a pen continua a abrir e editar o cofre local normalmente.
- Com Internet e sync explicitamente ativado, os clientes trocam alterações cifradas.
- Acesso web é opcional ao mesmo cofre; mobile é uma possibilidade posterior.
- Uma indisponibilidade ou encerramento do servidor não impede o uso do cofre local.
- Sync não substitui backups: uma eliminação ou erro pode propagar-se aos clientes.
- (Histórico: o Creator preparava instalações limpas e independentes; foi removido, ADR-0037.) Associar um
  cliente a um cofre sincronizado será um fluxo explícito separado; criar pens não
  deve juntá-las automaticamente ao mesmo cofre.

```text
PocketVault Desktop / USB
          |
          | alterações já cifradas
          v
PocketVault Sync API + armazenamento
          ^
          | alterações já cifradas
          |
PocketVault Web (consulta primeiro; edição depois)
```

## Chaves, conta e desbloqueio

Preservar conceptualmente a hierarquia atual:

```text
Password principal -> Argon2id -> Master Key (MK)
MK -> autentica/desembrulha a Vault Encryption Key (VEK)
VEK -> cifra/desencripta os conteúdos do cofre no cliente
```

Uma conta PocketVault seria distinta da password principal. A conta, com email e
passkey e/ou 2FA a definir, autentica pedidos à API e autoriza o acesso aos blobs.
A password principal desbloqueia o cofre localmente. Recuperar a conta não pode
desencriptar o cofre nem redefinir silenciosamente a sua proteção.

No browser: autenticar conta, obter cofre cifrado e cabeçalho, pedir password
principal, validar cabeçalho e limites KDF, derivar MK localmente, autenticar o
wrapping da VEK e desencriptar apenas os dados necessários. Não enviar a password
principal ao servidor nem reutilizá-la como credencial da API. A autenticação da
conta controla downloads legítimos; uma cópia de ciphertext já obtida continua
sujeita a tentativas offline e depende da proteção criptográfica do cofre.

Além dos envelopes das entradas, a sincronização terá de transportar o cabeçalho
versionado necessário ao desbloqueio: parâmetros/salt KDF e VEK embrulhada, sem
expor a VEK em claro. O formato atual e a AAD estão descritos em
[vault-format.md](vault-format.md) e na
[ADR-0005](decisions/ADR-0005-envelope-v2-and-authenticated-vault-header.md).
Não alterar nem reduzir Argon2id para acomodar o browser. Validar interoperabilidade
Desktop/Web com vetores partilhados, incluindo codificação de passwords, IDs,
envelopes, AAD, nonce/tag e versões; selecionar e rever a implementação WASM numa
fase própria. A política recomendada atual é 256 MiB, 3 iterações, paralelismo 4.

## Sincronização por registo

Direção pretendida: sincronizar envelopes/alterações individuais, sem upload e
substituição do ficheiro SQLite inteiro. A base local continua com as garantias
atuais de transações, rollback journal, `synchronous=FULL`, flush e recuperação.

Campos conceptuais de uma alteração (não constituem um schema/API aprovado):

- VaultId e EntryId aleatórios;
- revisão e referência à versão de origem;
- DeviceId;
- envelope cifrado completo, com os metadados criptográficos necessários;
- timestamps técnicos;
- tipo de alteração e informação de eliminação/tombstone, segundo desenho a aprovar.

O serviço coordena a troca de alterações. O desenho terá de definir admissão
condicional sobre a revisão de origem, identificadores idempotentes, cursores,
paginação, retry após falha e gravação local durável de alterações pendentes.
Confirmar uma alteração local não pode depender da disponibilidade da rede.
Integrar lock, invalidação da sessão e shutdown com as camadas já existentes,
sem criar uma segunda sessão ou permitir resultados tardios após bloqueio.

Não usar timestamps do cliente como árbitro de conflitos. Duas atualizações que
partem da mesma revisão devem preservar ambas as versões, incluindo conteúdo
cifrado, até resolução explícita. Exemplo de UX: “Existem duas versões desta conta”,
com “Manter esta”, “Manter a outra” e “Guardar ambas”. Aplicar também uma política
explícita a edição versus eliminação; nunca perder silenciosamente uma password
através de last-write-wins.

Eliminações precisam de tombstones para clientes que estiveram offline. Uma
retenção temporal por si só não basta: definir acknowledgements, expiração de
clientes e/ou ressincronização completa antes de permitir que um cliente antigo
reenvie dados, evitando ressuscitar contas apagadas. Retenção e representação
autenticada dos tombstones continuam por decidir.

## Privacidade e limites a rever

O servidor poderá conhecer AccountId, VaultId, DeviceId, IDs opacos de entradas,
revisões, tamanho de blobs, momentos de sync e informação de tráfego. Documentar
também metadados visíveis ao alojamento/proxy; “zero-knowledge” não significa
ausência de metadados.

Nome da conta, utilizador/email, URL, password, notas, etiquetas, pastas e favorito
devem continuar dentro da parte cifrada. Não criar índices plaintext na cloud nem
reter passwords em caches/ViewModels como otimização. Projeções locais são dados
sensíveis de sessão e devem ser limpas no lock.

Pontos obrigatórios para o desenho de segurança futuro:

- A revisão técnica atual é apenas optimistic concurrency, **não anti-rollback**.
  AEAD rejeita adulteração de conteúdo, mas não garante frescura nem completude de
  um histórico válido. Decidir como tratar replay, rollback, omissão e histórias
  divergentes fornecidas por um servidor não confiável.
- Definir a ligação autenticada de metadados de sync, tombstones e versões ao
  VaultId/EntryId/contexto. Não assumir que acrescentar uma revisão na API já a
  inclui na autenticação do envelope atual.
- Mudança de password principal, atualização do cabeçalho e clientes offline
  precisam de coordenação. Reembrulhar a mesma VEK não retira acesso a quem já
  possui essa VEK ou uma cópia anterior do cofre/cabeçalho.
- Revogar um dispositivo impede novos acessos à API; não apaga cópias offline nem
  revoga retroativamente chaves obtidas. Separar revogação de tokens de uma eventual
  rotação de chaves, cujo protocolo ainda não está definido.
- Identidade de dispositivo numa pen portátil exige decisão: representar a
  instalação, o computador ou o browser; tratar também cópias/clones e nomes
  escolhidos pelo utilizador, sem fingerprinting implícito.

## Backend e cliente web propostos

Stack candidato: ASP.NET Core/.NET para autenticação, Sync API, gestão de
são opções de entrada, não dependências escolhidas. Não introduzir RabbitMQ ou
microserviços sem necessidade demonstrada. Fornecedor, alojamento, endpoints,
retenção, quotas e dependências não estão decididos.

O Web começa em **consulta**: desbloquear, pesquisar, consultar e copiar. Edição,
criação e eliminação chegam apenas após validar autenticação, interoperabilidade e
sync Desktop/Desktop. Consulta reduz a complexidade de escrita, mas continua a
expor segredos num endpoint desbloqueado e requer a mesma atenção à confidencialidade.

Direção de hardening web a validar antes de implementação:

- CSP restritiva, proteção contra clickjacking e Trusted Types onde aplicável;
- sem scripts de terceiros ou analytics dentro do cofre; preferir recursos próprios
  e avaliar SRI se houver recursos externos;
- WebCrypto onde adequado e Argon2id WASM revisto, sem trocar primitivas por conveniência;
- chaves e plaintext apenas em memória, cleanup no lock/logout e auto-lock;
- não guardar plaintext em LocalStorage/IndexedDB; usar `Cache-Control: no-store`
  nas respostas sensíveis e definir explicitamente políticas de cache/service worker;
- autenticação de conta por passkeys/WebAuthn e/ou 2FA, separada do unlock;
- rever XSS, dependências, extensões, clipboard, memória e entrega de código web.

Um browser ou computador comprometido pode observar plaintext enquanto o cofre
está aberto. Além disso, um servidor/CDN de frontend comprometido pode entregar
código que captura a password principal. Cifragem no cliente e CSP não eliminam
esta fronteira de confiança. Definir este risco no threat model antes de fazer
claims de proteção contra comprometimento do servidor; limpeza de memória em
.NET/JavaScript é best effort, não garantia de apagamento físico.

## Dispositivos e recuperação

UX futura em Segurança: lista de dispositivos com nome, tipo, último acesso e
ação de revogação. Os exemplos “PC pessoal”, “Web” ou “PC trabalho” são ilustrativos,
não um compromisso de recolher hostname ou outros identificadores do computador.

Manter a regra de que o serviço não recupera a password principal nem possui uma
chave mestra oculta. Um Recovery Kit seria opcional e criado no cliente, guardado
pelo utilizador, sem fornecer esse segredo ao servidor. O mecanismo criptográfico,
rotação, perda e compromissos de recuperação exigem desenho/ADR próprios; não estão
aprovados nem implementados. A chave de assinatura de releases do Creator é
independente e nunca pode ser reutilizada para cofres, contas ou recuperação.

## Sequência sugerida pelo utilizador

| Versão indicativa | Objetivo |
|---|---|
| 0.4 | USB, Creator, backups e onboarding; consolidar experiência pessoal offline. |
| 0.5 | Desenhar preparação para sync: identidade de dispositivo, revisões, conflitos e compatibilidade. |
| 0.6 | Sync API experimental entre dois clientes Desktop. |
| 0.7 | Gestão de dispositivos e hardening. |
| 0.8 | PocketVault Web para consulta, pesquisa e cópia. |
| 0.9 | Edição web e sync bidirecional. |
| 1.0 | Auditoria de segurança, decisão sobre recuperação e release estável. |

Avançar por gates verificáveis, não por números de versão. Antes de cada GO,
confirmar estado real do repositório e fechar as decisões correspondentes. A futura
validação deve cobrir dois clientes offline, conflitos, exclusões antigas, retries
idempotentes, revogação, alterações de password principal, compatibilidade binária,
lock/shutdown e serviço indisponível. Usar exclusivamente dados sintéticos.

## Passagem de contexto para o próximo agente

1. Ler `AGENTS.md`, contexto, estado real, invariantes e ADRs aceites antes deste plano.
2. Tratar este documento como intenção futura guardada, sem inferir aprovação de implementação.
3. Preservar funcionamento offline e independência das instalações criadas pelo Creator.
4. Quando existir GO, produzir threat model e decisões explícitas para os pontos em aberto.
5. Atualizar este documento quando o utilizador decidir algo; manter histórico distinguindo
   proposta, decisão aceite e funcionalidade realmente implementada.
