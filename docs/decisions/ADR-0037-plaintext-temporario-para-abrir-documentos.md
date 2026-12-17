# ADR-0037 — Cópia temporária local para abrir documentos externamente

**Estado:** aceite · **Data:** 2026-10-07  
**Relacionadas:** ADR-0008, ADR-0016, ADR-0036  
**Não altera:** formato PVLT/PVHC/PVDOC, cifragem, KDF, dados persistidos do cofre ou backups.

## Contexto

O Desktop permite abrir um documento cifrado numa aplicação Windows externa. O shell exige um caminho de ficheiro, portanto não é possível entregar diretamente um stream desencriptado sem materializar plaintext. A implementação anterior escrevia essa cópia em `data/.open` na pen. A remoção física da pen podia assim expor um documento mesmo quando o cofre e os backups continuavam cifrados.

## Decisão

1. Materializar o documento no diretório temporário indicado pelo Windows, nunca junto ao cofre portátil. O subdiretório da instalação é derivado do GUID do volume portátil e do caminho relativo da aplicação, sem guardar a letra da unidade. Um lock exclusivo dentro da pasta impede duas instâncias com a mesma identidade de instalação de varrerem ou escreverem em simultâneo.
2. Só escrever quando o diretório temporário está num volume local NTFS ou ReFS e tem uma DACL protegida com controlo total apenas para o utilizador atual. Diretórios reparse e proprietários inesperados são recusados. A abertura externa falha fechada quando estes requisitos não se verificam; a aplicação do cofre continua disponível.
3. Continuar a usar subpastas CSPRNG não reutilizadas, nome de ficheiro saneado, escrita parcial seguida de rename e varrimento best-effort no desbloqueio, lock, antes de nova abertura e no encerramento normal. A limpeza do caminho antigo na pen é repetida nos mesmos pontos de ciclo de vida.
4. Não terminar aplicações externas para libertar um handle, não usar “secure delete” e não declarar o conteúdo fisicamente apagado. Um handle aberto, crash, falha de energia, paginação, indexação ou a própria aplicação externa podem deixar cópias recuperáveis. A DACL protege contra outras contas locais, não contra malware na sessão do utilizador.

## Consequências

O risco de remover ou perder a pen com documentos em claro diminui. Em contrapartida, o computador anfitrião recebe uma cópia local temporária que pode sobreviver ao processo e deve ser considerado confiável. O diretório temporário não faz parte do backup do cofre. Não há alteração de formato nem migração de dados cifrados; resíduos do caminho antigo são removidos best-effort na próxima execução enquanto a pen estiver disponível.

## Validação

Os testes automatizados verificam destino fora da base portátil, ACL, falha fechada para caminhos fora do temp, limpeza de resíduos legados e retry após libertar handles. Não demonstram eliminação física nem substituem validação em máquinas e volumes reais.
