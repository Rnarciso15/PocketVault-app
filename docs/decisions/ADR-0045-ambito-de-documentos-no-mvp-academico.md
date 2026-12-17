# ADR-0045 — Âmbito de documentos no MVP académico

**Estado:** aceite · **Data:** 2026-10-05 · **Relacionadas:** ADR-0037, ADR-0041, ADR-0042, ADR-0044

## Contexto

A visão do PocketVault apresenta documentos cifrados como funcionalidade principal do MVP, mas o contexto do projeto e
o fim da Fase 6 deixavam em aberto a possibilidade de os reduzir ou cortar para proteger o calendário. Entretanto, o
núcleo já tem formato `.pvdoc` interoperável, armazenamento opaco no Server, operação local/offline no Desktop e
sincronização com resolução explícita de conflitos. A matriz de documentos foi testada localmente e por HTTP com

## Decisão

Documentos cifrados **fazem parte do MVP académico**. O âmbito mínimo é:

- um documento é um ficheiro `.pvdoc`; cliente cifra e autentica cabeçalho/blocos, e o Server só armazena conteúdo
  cifrado e metadata operacional mínima;
- o Desktop importa, consulta e exporta documentos a partir do cofre local cifrado, continua funcional offline e
  sincroniza por ação explícita;
- o Web permite enviar, listar, descarregar e eliminar documentos cifrados através do Server;
- alterações concorrentes de documentos no Desktop preservam os dois lados até resolução explícita, sem
  last-write-wins;
- a interoperabilidade do formato, a recuperação autenticada antes de aplicar estado remoto e os limites de tamanho
  continuam regidos pela arquitetura, ADRs e testes existentes.

Não fazem parte deste âmbito: pré-visualização ou edição do conteúdo plaintext dentro da aplicação, edição de
metadados pela UI Web, histórico de versões, partilha externa, organizações/equipas, pesquisa no plaintext ou promessa
de retoma automática de transferências pela interface Web.

## Evidência e gates

experiência num browser real nem o deployment G4. Testes E2E, confirmação de sync no deployment e restauro completo
da cópia off-host continuam gates de estabilização/Production da ADR-0044. Esta decisão de âmbito não os dispensa,
não autoriza dados reais e não liga `Vault:WritesEnabled`.

## Consequências

- `project-context.md`, `overview.md` e `roadmap.md` deixam de tratar documentos como âmbito opcional;
- lacunas fora do âmbito mínimo ficam declaradas como limitações, não como comportamento implementado;
- qualquer redução futura exige rever esta ADR e a visão do produto antes de alterar a matriz académica.
