# ADR-0035 — Backups do Web por rotina no host, sem endpoint

**Estado:** aceite; decisão 8 superada pelo ADR-0036 (F4, 2026-09-27); descrição da origem verdadeira do cofre superada pelos ADR-0036/0037 ·
**Data:** 2026-09-26 · **Relacionadas:** ADR-0025, ADR-0032, ADR-0033, ADR-0034, ADR-0036, ADR-0037
**Nota de história:** o contexto de que o Web era só de leitura e de que o Desktop mantinha o cofre verdadeiro descreve o estado à data desta ADR; não descreve o estado actual.

> **Nota de 2026-10-01:** o [ADR-0039](ADR-0039-sync-do-desktop-com-o-g4.md) (aceite) abre **uma** exceção à decisão 1: uma rota nova, só de escrita, estreita e auditável, para o Desktop enviar `.pvbak` (decisão 10 desse ADR). O backup do G4 continua a ser a rotina do host; a rota só entrega ficheiros cifrados e opacos numa pasta fora do site, listados no manifesto.
**Estado:** aceite; decisão 8 alterada pelo ADR-0036 e enquadrada pelo ADR-0037 — ver «Atualização» no fim ·
**Data:** 2026-09-26 · **Relacionadas:** ADR-0025, ADR-0032, ADR-0033, ADR-0034, ADR-0036, ADR-0037
**Não altera:** nenhuma rota, esquema, cookie, formato ou criptografia. À data da decisão o Web era só de leitura;
o ADR-0037 substitui essa direção por Server autoritativo com clientes Web e Desktop, mantendo estes gates de backup.

## Contexto

sessões, TOTP, cofres) e a pasta do site com a réplica cifrada (`replica\`), os segredos (`secrets\`) e a
(`web-g4-update.md`), e nada agendado, nada que verifique que o dump se restaura, nada que guarde a pasta do site.

A pergunta era se o backup devia ser uma rota da API. O dono decidiu que não.

## Decisão

1. **O backup é um script do host**, `scripts/web-backup-g4.ps1`, agendado no Agendador de Tarefas do G4 e corrido à
   mão antes de cada atualização (`-Reason pre-update`). **A API não ganha nenhuma rota**: uma rota que exportasse a
   base de contas e as sessões seria superfície nova num site cuja regra é ser só de leitura.
   `secrets\`, `appsettings.Production.json` e `manifest.json` com o SHA-256 e o tamanho de cada ficheiro.
   Se falha, apaga-se a pasta incompleta, escreve-se um evento no Registo de Eventos (fonte `PocketVaultWebBackup`,
   id 4201, sem valores de configuração) e sai-se com código 1.
   do `pgpass.conf` da conta que corre a tarefa. O log e a saída só têm caminhos e contagens.
5. **Fora da pasta do site.** `BackupRoot` dentro de `SiteRoot` é recusado: uma atualização que trocasse a pasta do
   site levava os backups atrás. A pasta do backup fica restrita a SYSTEM e Administrators (`-RestrictAcl`), como
   `secrets\`.
6. **Retenção** reaproveita a política do Desktop (`docs/architecture.md`, "Persistence and recovery"): os 10 mais
   recentes, o mais recente de cada um dos 5 dias e das 4 semanas ISO mais recentes, e os 3 últimos `pre-update`.
   Só se apagam pastas cujo nome segue o padrão do script; o resto nunca é candidato.
7. **Ensaio de restauro**, `scripts/web-restore-drill.ps1`: confere o manifest, restaura o dump numa base de ensaio
   (nome terminado em `_restore_test`, nunca a de produção), confirma que as tabelas de contas, sessões, cofres, TOTP
   e registos cifrados existem e imprime só quantas linhas têm, verifica a réplica guardada com
   `PocketVault.WebReplicaImport --verify` (que usa o mesmo leitor e os mesmos limites do site) e apaga a base de
   ensaio aconteça o que acontecer. Nada é restaurado por cima do site.
8. **Destino só local no G4, por agora.** Enviar cópias para outro disco, outro PC ou para a nuvem (cifradas antes de
   sair) fica explicitamente adiado e pede a sua própria decisão sobre chave e fornecedor.

## O que este backup não faz

- **Não cobre a máquina inteira.** Um disco do G4 perdido leva os backups locais com ele; é o preço da decisão 8.
- **`secrets\recovery-secrets.json` só se restaura na mesma máquina.** Está cifrado com DPAPI `LocalMachine` (ADR-0032).
  Noutra máquina a cópia não abre, e o caminho é voltar a correr o `WebRecoveryProvisioner` (`web-recovery-deployment.md`)
  e registar de novo o autenticador. A cópia serve para restaurar o mesmo G4 (disco novo, reinstalação com o mesmo
  perfil de máquina não garante o mesmo DPAPI: contar com o provisionador como plano B).
- **Não define exportação do cofre para o utilizador.** A frase histórica desta decisão dizia que o `.pvbak` era original porque o cofre verdadeiro vivia no Desktop. O ADR-0036 tornou o Server a fonte da verdade; backup operacional do G4 e exportação cifrada do utilizador são problemas distintos, e a segunda continua por desenhar.

## Consequências

- Uma tarefa agendada e um ensaio mensal passam a fazer parte da operação do G4, descritos em `docs/web-backup.md`.

## Alternativas rejeitadas

- **Rota autenticada que devolve o dump:** cómoda a partir do telemóvel, mas exporta contas e sessões por HTTP e abre
  uma escrita/exportação num site desenhado para não as ter.
  da pasta do site, e falharia calado quando o site estivesse em baixo, que é quando mais interessa.

## Atualização (ADR-0036, F4 — 2026-09-27): a decisão 8 muda

O ADR-0036 (decisão 8) já anunciava que o G4 passar a ser o único armazém operacional autoritativo tornava
uma cópia de recuperação fora do G4 obrigatória antes de se poder ligar `Vault:WritesEnabled`. Os backups não
são stores concorrentes. Está feito: `scripts/web-backup-offsite.ps1` pega no
backup local mais recente (depois de conferir os hashes do seu `manifest.json` — nunca manda um backup adulterado
ou incompleto para fora), empacota-o com `tar` e cifra o pacote com [age](https://github.com/FiloSottile/age),
uma ferramenta de cifra de ficheiros moderna e auditada, para a **chave pública** do dono. A chave privada nunca
está no G4; gera-se uma vez fora dele (`age-keygen`) e guarda-se onde o dono guarda os seus segredos — só ela
decifra as cópias. O destino (`-Destination`) é uma pasta qualquer fora da dos backups locais: outro disco, uma
pasta de rede, ou uma pasta sincronizada com a nuvem — o script só copia para lá, e "fora do G4" é uma escolha do
caminho, não algo que o script imponha. Mesma retenção do ADR-0035 (decisão 6), aplicada também ao destino.

O resto do ADR-0035 mantém-se: continua um script do host, sem rota na API, com a mesma estrutura de backup local,
a mesma verificação e a mesma retenção. Só a decisão 8 (destino só local, por agora) deixa de valer. Ver
`docs/decisions/ADR-0036-o-web-como-fonte-da-verdade.md`, «Estado da execução», F4.

## Atualização (ADR-0037 — 2026-10-01): autoridade não significa cópia única

O Server mantém o estado autoritativo partilhado, mas nunca deve ser a única cópia física. Mantêm-se integralmente a
cópia cifrada fora do host, a prova de restauro e a comporta antes de ativar escritas. “G4” passa a designar apenas o
deployment atual; qualquer alojamento futuro precisa de um procedimento equivalente de backup e recuperação.

## Atualização de execução (2026-10-05): consistência dos documentos

O backup consulta `document_contents` para obter a contagem committed de cada conteúdo e recusa completar se faltar
um dos blocos cifrados esperados. O ensaio restaura a base numa base temporária, reconstrói os ficheiros de documentos
numa árvore temporária limpa e compara os IDs, índices, contagem e soma de bytes cifrados com as linhas committed.
Árvore e base temporárias são removidas no fim, incluindo em caso de falha. O registo de sucesso guarda apenas
contagens, versão do ensaio e SHA-256 do manifesto verificado; cada registo tem um nome único e só é criado depois
da limpeza.

Isto melhora a cobertura local do procedimento, mas não constitui um restauro real no G4 nem valida a cópia cifrada
off-host. Esses passos continuam a exigir execução operacional e evidência registada antes de ligar escritas em
Production.

O runbook `docs/web-backup.md` também define agora a prova da cópia `.age` num ambiente isolado: decifrar a cópia
recuperada do destino externo, executar o restore drill sobre essa extração, restaurar operacionalmente base,
documentos e configuração recuperável numa instância descartável com escritas desligadas e guardar hashes/resultados
sem segredos, usando `docs/backup-recovery-evidence-template.md` como registo vazio. A atualização documental não é
evidência de execução e não altera o gate de Production.

## Atualização de execução (2026-10-05): cobertura do manifesto

`scripts/lib/backup-manifest.ps1` é agora o validador partilhado pelo criador do backup, pelo restore drill e pelo
emissor da cópia off-host. Recusa caminhos absolutos, traversal, entradas repetidas, hashes/tamanhos inválidos,
ficheiros alterados, reparse points e qualquer ficheiro de payload que o `tar` incluiria mas o manifesto não cobre.
`manifest.json` e `backup.log` são as únicas exclusões deliberadas. O campo `scriptVersion` passou a `2`; o formato do
manifest continua `1`. A seleção manual do backup no restore drill e no envio off-host também rejeita caminhos e aceita
apenas nomes com o padrão criado pelo script. Os testes sintéticos passaram de 126 para 145, incluindo recusa de
payload não listado, traversal, tamanho adulterado e caminho repetido antes de tocar na base ou iniciar o `tar`. Isto
fortalece a integridade local e off-host; não substitui a decifra e o restauro reais antes de Production.
