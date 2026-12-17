# ADR-0038 — O Desktop é o produto; o Web é mantido como companheiro

**Estado:** aceite; **decisão 6 revista em parte pelo [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md); decisões 2, 3 e 4 revistas pelo [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md) (2026-10-01)** · **Data:** 2026-09-30
**Relacionadas:** ADR-0025, ADR-0031, ADR-0036, e os dois ADR-0037 das branches `feat/remove-creator-and-portability` (Desktop instalado, sem Creator) e `feat/clipboard-guard` (ClipboardGuard). Este usa o número 0038 porque o 0037 já está duas vezes em uso nessas branches, ainda por integrar.
**Altera:** a decisão 1 do ADR-0036 (o Desktop passa a *legado*, o G4 a única cópia do cofre) e o contexto que a motivava.
limites por tipo, a comporta `Vault:WritesEnabled` e o seu backup gate. Também não altera o zero-knowledge, PVLT, os AAD, o
KDF nem nenhum envelope. Não há criptografia nova.

## Contexto

O ADR-0036 registou que o Desktop era a «v1» e ia ser descontinuado, com o Web a fazer tudo. O dono revê agora o
posicionamento: o PocketVault vai ser **vendido**, e o produto que se vende é o Desktop (instalado no Windows, offline, sem conta nem
nuvem). O Desktop já deixou de ser portátil (ADR-0037 desktop-instalado-sem-creator), por isso a página **não** o apresenta
como «de pen» nem como portátil. O Web já construído (F1 a F7) não se deita fora, mas deixa de ser o destino da evolução do produto: fica mantido.

Há uma limitação do Web que o Desktop não tem e que um comprador tem de saber antes de escolher: o browser não garante
limpar a área de transferência depois de uma cópia, e a cópia fica no histórico do Windows (Win+V). O Desktop limpa-a
por si. No Web, a app opcional `PocketVault.ClipboardGuard` (ADR-0037 clipboardguard-app-local) atenua isto só no
Windows onde estiver instalada; sem ela, ou noutro dispositivo, a limitação mantém-se.

## Decisão

1. **O Desktop é o produto principal.** Deixa de ser legado: continua a ser desenvolvido, corrigido e suportado, e é o que a
   página pública apresenta e vende. O aviso «não edites aqui a pensar que ficou guardado» exigido pelo ADR-0036 (decisão 1)
   **deixa de ser necessário** e não se implementa.
2. **O Web é mantido, não expandido.** *(Revista pelo [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md): o Web ganha a credencial de dispositivo e a rota de backups, para o sync.)* Continua a existir como companheiro opcional. Recebe correções, atualizações de
   segurança e de dependências, e manutenção operacional (backups, deploy no G4). Não se abrem novas fases de funcionalidade
   do Web (mudar a password principal, chave de recuperação, definições) sem um pedido novo do dono; o que já está feito
   (F1 a F7) fica como está.
3. **Desktop e Web são cofres independentes.** *(**Revista pelo [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md), aceite em 2026-10-01:** há sync Desktop↔G4 por um agente separado, o G4 manda e cada desktop carrega o mesmo cofre. O que segue é o texto original.)* Não há sincronização (o ADR-0031 continua por implementar e sem prazo). Em
   cada cofre, o sítio onde vive é o único que o conhece; o formato partilhado (`.pvbak`, PVLT, `PvDocFormat`) serve para
   importar e exportar, não para manter cópias em paralelo. O `PvDocFormat` do Desktop continua a ser o **oráculo de
   formato** do Web.
4. **O backup gate do ADR-0036 mantém-se** para o Web: `Vault:WritesEnabled` continua desligada por omissão e só liga em
   produção depois de um restauro completo provado num sítio limpo. Se o cofre real do dono vive no G4 ou no Desktop é uma
   decisão operacional dele, registada em `docs/current-status.md` quando a tomar; este ADR não a toma. *(**Resolvido pelo [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md): o cofre real do dono vive no G4.**)*
5. **A limitação da área de transferência no Web tem de estar dita** na própria interface do Web (junto à ação de copiar)
   e na comunicação pública. Texto de referência: *«No browser, o conteúdo copiado não pode ser limpo automaticamente da
   área de transferência como na aplicação Desktop.»* O aviso nomeia a app ClipboardGuard como atenuação opcional só
   enquanto ela existir e estiver distribuída, e nunca a apresenta como garantia. Não se esconde nem se suaviza em «nível de segurança».
6. **Regras para a comunicação pública (página de marketing).** *(Revistas em parte pelo [ADR-0040](ADR-0040-multi-utilizador-e-servico-alojado.md): «sem conta, sem nuvem» só se diz do Desktop independente; o serviço alojado, se for mencionado, diz que os dados cifrados ficam em servidores do operador, e nada dele se anuncia antes dos pré-requisitos desse ADR.)*
   - O Desktop é o herói da página (instalado, offline, sem conta; **sem** o argumento da pen, que já não existe); o Web aparece como complemento, com o aviso da decisão 5.
   - Nunca se publica a stack, a infraestrutura nem versões (runtime, servidor, base de dados, rede privada, o G4): dão ao
     atacante um mapa e ao comprador nada. Os **algoritmos** (Argon2id, AES-256-GCM, zero-knowledge) podem aparecer, numa
     secção de segurança sóbria e nunca no herói: a segurança não depende de os esconder e quem escolhe um gestor de
     passwords precisa de os ver.
   - Só se afirma o que está provado e documentado. Não se usa «militar», «inviolável» nem equivalentes.
   - **Nada se vende antes de:** a revisão de segurança de 2026-09-29 ter os achados críticos fechados, existir um
     instalador ou executável preparado para distribuição, com integridade verificável e testes de atualização; Authenticode é recomendado, mas não obrigatório salvo exigência externa, e existirem termos, política de privacidade e contacto de suporte. Até lá a página
     pode captar uma lista de espera, sem pagamento.

7. **Usar o Desktop numa pen é tolerado, não é o objetivo.** O Desktop é para usar **no computador**, e a razão é a performance: cada gravação do cofre são escritas aleatórias pequenas, que numa pen medida custam cerca de 20 ms cada (0,21 MB/s, `docs/storage-characterisation.md`). Quem quiser correr o executável a partir de uma pen pode, mas: não é um cenário de produto, não é testado nem medido, não tem tratamento especial e não é prometido na página nem na documentação de utilizador. **Os dados ficam sempre no computador onde a aplicação corre** (`%LOCALAPPDATA%\PocketVault`, ADR-0037), nunca na pen; para levar um cofre para outro computador usa-se uma cópia de segurança (`.pvbak`). O Creator, que instalava na pen, foi removido (ADR-0037).

## Consequências

- `AGENTS.md`, `docs/architecture.md`, `docs/security-invariants.md` e `docs/future-sync-and-web.md` deixam de dizer que o
  Desktop é legado.
- O roadmap do Web fica em manutenção; a F8 (produção e duas semanas de rodagem) só avança se o dono decidir pôr o cofre
  dele no G4.
- O modelo de preço, o idioma da página e o estado do lançamento ficam por decidir e não fazem parte deste ADR.

## Alternativas rejeitadas

- **Manter o Desktop como legado e vender o Web:** o Web depende de um servidor do comprador ou de um serviço nosso, o que
  contradiz a proposta de valor (offline, sem conta, sem nuvem) e o modelo de ameaça aceite.
- **Descontinuar o Web:** deitava fora trabalho feito e provado, e o dono ainda o usa. Mantê-lo custa pouco.
- **Sincronizar os dois:** é o ADR-0031; continua fora de âmbito.
