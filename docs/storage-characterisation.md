# Caracterização do armazenamento — Kingston `NARCISO_WORK`

Medição do próprio utilizador com CrystalDiskMark 9.0.3, NTFS. Substitui a
referência anterior de ~4,1 MB/s registada em
[current-status histórico](history/current-status-through-2026-09-29.md#L312), que era uma cópia sequencial única
e não separava leitura de escrita nem sequencial de aleatório.

| Padrão | Leitura | Escrita |
|---|---:|---:|
| SEQ1M Q8T1 | 120,96 MB/s | 28,44 MB/s |
| SEQ1M Q1T1 | 119,03 MB/s | 26,57 MB/s |
| RND4K Q32T1 | 12,37 MB/s | **0,39 MB/s** |
| RND4K Q1T1 | 8,26 MB/s | **0,21 MB/s** |

## O que isto muda na leitura de resultados

A escrita aleatória 4K é o ponto fraco por duas ordens de grandeza: 0,21 MB/s a
Q1T1 são cerca de **50 operações de 4K por segundo**, ou ~20 ms por escrita
individual. Tudo o que o PocketVault faz em SQLite com `journal_mode=DELETE` e
`synchronous=FULL` cai exatamente neste padrão — cada commit é um conjunto pequeno
de escritas dispersas mais dois `FlushFileBuffers`, não um fluxo sequencial.

A leitura sequencial, em contrapartida, é boa: 120 MB/s explica por que o arranque
e a leitura completa do cofre não são o problema, e por que uma atualização que
reescreve poucos ficheiros grandes corre bem.

A consequência prática para qualquer análise futura: **o número que interessa numa
operação de escrita não são os MB, é o número de commits**. Um backup de 5 MB
escrito sequencialmente e 200 entradas gravadas uma a uma são a mesma quantidade
de dados e ordens de grandeza diferentes de tempo.

## Como medir da próxima vez

Quando voltarmos a performance, medir separadamente, e nunca como um único número
agregado:

1. **Startup** — processo até janela, cofre bloqueado. É leitura sequencial e
   ligação de tipos .NET; não toca no cofre.
2. **Unlock** — separar o Argon2id (CPU puro, ~700 ms medidos, independente da pen)
   da abertura SQLite e da primeira projeção (I/O).
3. **CRUD SQLite** — por operação e contando commits, que é onde os 0,21 MB/s
   aparecem.
4. **Pesquisa** — em memória sobre a projeção; deve ser independente da pen, e se
   não for, é sinal de que algo está a reler.
5. **Backups** — escrita sequencial de um ficheiro; deve aproximar-se dos
   26 MB/s, não dos 0,21.
6. **Updates** — dominados pelo número de ficheiros alterados e pelo `File.Copy`
   sequencial, não pelo tamanho total da distribuição.

Sem esta separação não é possível distinguir o que é CPU (Argon2id, que não
melhora com uma pen melhor) do que é I/O da pen (que não melhora com mais CPU).
