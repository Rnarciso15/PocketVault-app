# Registo do ensaio de recuperação do PocketVault Server

Este formulário regista a recuperação de uma cópia cifrada off-host, conforme `docs/web-backup.md` e ADR-0037. É um
modelo vazio, não evidência de que o ensaio ocorreu. Preenche-o fora do repositório e guarda-o no arquivo operacional
protegido. Não anexes backups, dumps, `appsettings`, `secrets`, credenciais, dados pessoais ou conteúdo do cofre.

## Identificação

- Data/hora UTC do ensaio:
- Operador:
- Revisor:
- Nome da pasta de backup (`yyyyMMdd-HHmmss-scheduled|pre-update`):
- Origem confirmada: cópia recuperada do destino off-host (sim/não):
- SHA-256 do ficheiro `.age` recuperado:
- SHA-256 de `manifest.json`:
- Identificador não sensível do ambiente isolado:

## Verificações

Marca um estado e acrescenta apenas notas não sensíveis.

| Verificação | Passou | Falhou | N/A | Notas sem dados sensíveis |
|---|:---:|:---:|:---:|---|
| Cópia obtida do destino off-host (não do `BackupRoot` no G4) | [ ] | [ ] | [ ] | |
| `age` decifrou o ficheiro sem erro | [ ] | [ ] | [ ] | |
| Arquivo extraído numa pasta temporária nova e isolada | [ ] | [ ] | [ ] | |
| Manifesto e hashes validados pelo `web-restore-drill.ps1` | [ ] | [ ] | [ ] | |
| Dump restaurado numa base temporária; tabelas esperadas presentes | [ ] | [ ] | [ ] | |
| Documentos committed conferem em IDs, índices, contagem e bytes cifrados | [ ] | [ ] | [ ] | |
| Registo JSON do drill emitido após limpeza da base/árvore temporárias | [ ] | [ ] | [ ] | |
| Configuração recuperável aplicada sem transportar segredos DPAPI de outro host | [ ] | [ ] | [ ] | |
| Instância inicia com `Vault:WritesEnabled` desligado e sem ligação à Production | [ ] | [ ] | [ ] | |
| Verificação funcional feita apenas com conta/documento sintéticos descartáveis | [ ] | [ ] | [ ] | |
| Bases, pastas e ficheiros temporários descartáveis foram removidos | [ ] | [ ] | [ ] | |

## Resultado

- Resultado global: [ ] Completo  [ ] Incompleto  [ ] Falhou
- Referência não sensível ao registo JSON do drill:
- SHA-256 do registo JSON do drill:
- Incidentes/limitações e ação seguinte (sem segredos ou dados do cofre):
- Decisão de gate: [ ] Continua desligado  [ ] Elegível para revisão formal do gate

«Elegível para revisão» não liga escritas. A decisão de ativar `Vault:WritesEnabled` requer revisão humana da
evidência completa, confirmação dos restantes gates de deployment e autorização explícita; um drill local ou este
formulário preenchido isoladamente não constitui aprovação.
