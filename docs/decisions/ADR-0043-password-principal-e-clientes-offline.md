# ADR-0043 — Password principal e clientes sincronizados offline

**Estado:** aceite · **Data:** 2026-10-04 · **Relacionadas:** ADR-0037, ADR-0038, ADR-0039, ADR-0040

## Contexto

Mudar a password principal não volta a cifrar entradas, notas nem documentos: verifica a password atual, deriva uma
MK nova e reembrulha a mesma VEK num cabeçalho local novo. Os envelopes e os blocos `.pvdoc` continuam válidos porque
a VEK, o `VaultId`, os IDs e os respetivos AAD não mudam.

O Server já conserva uma cópia do cabeçalho cifrado para o Web, mas a porta atual só o importa uma vez. Não existe
uma mutation de cabeçalho no change log, nem CAS, idempotência, snapshot ou política de conflito para ele. Enviar o
novo cabeçalho como se fosse mais um registo seria errado: um cliente offline que ainda só conhece a password antiga
deixaria de abrir o estado partilhado, e um último escritor poderia destruir silenciosamente o único wrap útil.

## Decisão

1. A mudança atual de password é estritamente **local**: reembrulha a VEK do cofre instalado e não publica nem
   substitui o cabeçalho guardado no Server. Continua segura e útil para um cofre não sincronizado.
2. O produto não anuncia nem trata esta ação como «mudança de password do cofre partilhado». Enquanto uma instalação
   sincronizada existir, a interface deve avisar que a alteração é local; antes de disponibilizar mudança de password
   em cofre sincronizado é obrigatório implementar o protocolo abaixo.
3. O protocolo futuro transportará um `VaultHeader` opaco como recurso próprio, com `HeaderRevision` aleatória,
   CAS, chave de idempotência, mudança no snapshot e história auditável. O Server valida limites e identidade, mas não
   interpreta password, MK ou VEK. O header só pode substituir o anterior se a revisão esperada coincidir.
4. A confirmação de uma alteração partilhada exige pull limpo, outbox sem `Pending`/`Conflict`, backup cifrado local
   validado e uma sessão desbloqueada. Primeiro cria-se o cabeçalho novo local; só depois o CAS remoto é aceite; só
   então a revisão local é confirmada. Uma falha preserva o header anterior e não remove a capacidade offline.
5. Conflito de cabeçalho não é resolvido por relógio nem automaticamente. O Desktop mantém ambos os wraps locais de
   forma temporária, cifrados sob a VEK, pede a password aplicável e exige escolha explícita. A retenção, formato e
   limpeza dessa recuperação necessitam de ADR, migração, backup prévio e testes antes de qualquer implementação.

## Consequências

- Não se altera hoje PVLT, AAD, KDF, `.pvdoc`, outbox de registos ou a semântica de bloqueio.
- Um cliente offline com password antiga continua a abrir a sua cópia, mas não deve concluir que a password mudou em
  todos os clientes; esta limitação aparece na documentação e na interface quando a opção for exposta com sync.
- A implementação futura é uma alteração de protocolo e armazenamento, não uma chamada adicional depois de
  `ChangeMasterPasswordAsync`; requer migração versionada, backup/restauro, compatibilidade Desktop/Web e cenários
  de concorrência/offline.

## Alternativas rejeitadas

- **Último header vence:** perde acesso sem escolha e viola a regra de não usar last-write-wins.
- **Reembrulhar a VEK remota sem CAS:** permite que um cliente atrasado torne o header inútil para outro.
- **Enviar password, MK ou VEK ao Server:** viola zero-knowledge e as invariantes de segredo.
- **Criar agora vários headers ou sincronização automática de credenciais:** multiplica estados de recuperação sem um
  fluxo provado e é overengineering para o MVP.
