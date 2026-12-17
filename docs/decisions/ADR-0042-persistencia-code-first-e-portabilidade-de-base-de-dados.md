# ADR-0042 — Persistência Code First e portabilidade de base de dados

**Estado:** aceite · **Data:** 2026-10-02 · **Relacionadas:** ADR-0002, ADR-0028, ADR-0034, ADR-0037, ADR-0039

## Contexto

sobre transações, limites, blobs cifrados, pragmas, índices e migrações, e é apropriada para o MVP. Contudo, o modelo
de negócio não pode ficar preso a tipos, SQL ou detalhes de uma base de dados concreta. O projeto pretende conseguir
substituir uma persistência quando houver uma necessidade real de operação, sem reescrever casos de uso, clientes ou
formatos criptográficos.

«Code First» nesta decisão significa que o modelo, os contratos de persistência e a história de migrações vivem no
repositório e são revistos como código. Não significa adotar EF Core por definição nem fingir que fornecedores SQL têm
semântica idêntica.

## Decisão

   connection strings nem entidades de fornecedor.
2. Cada adaptador em `Infrastructure` possui o seu mapeamento, SQL, índices, transações e migrações versionadas. O
   esquema é criado e evolui a partir do código versionado; alterações manuais não documentadas à base são proibidas.
3. Mantêm-se SQL explícito e migrações explícitas no MVP. EF Core continua rejeitado enquanto não resolver uma
   necessidade concreta melhor do que o custo adicional em dependências, materialização implícita e auditoria.
4. Uma mudança de fornecedor é um trabalho deliberado: implementa uma porta já existente (ou uma nova porta mínima
   justificada), cria migrações do novo fornecedor, valida transações/CAS/idempotência/índices, ensaia backup e
   restauro e faz migração de dados testada. Não é uma alteração de string de ligação.
5. Não se criam repositórios genéricos, `UnitOfWork` genérico, modelos de domínio duplicados por tabela nem ramos
   condicionais para vários fornecedores sem um segundo fornecedor real. As portas atuais existem apenas nas
   fronteiras de persistência, segurança, SO, tempo e aleatoriedade.
6. Formatos criptográficos, AAD, revisões, envelopes e backups não dependem do fornecedor. Uma mudança nesses
   formatos continua a exigir ADR, migração versionada, backup cifrado prévio e testes de compatibilidade.
7. Clean Architecture e Clean Code são aplicados de forma pragmática: uma alteração nasce no modelo/caso de uso e
   recebe apenas os adaptadores externos de que necessita. Não se acrescentam mediadores, fachadas, DTOs, mapeadores
   ou interfaces sem uma fronteira concreta, uma segunda implementação ou um requisito de teste/segurança que os
   justifique.

## Consequências

- A portabilidade passa por contratos pequenos, testes de integração por adaptador e dados/migrações versionados; não
  por uma abstração universal que esconda diferenças de concorrência, tipos ou transações.
- Cada novo fornecedor tem de documentar dependência, licença, ativos nativos, impacto de publicação, operação,
  backups e postura de manutenção/segurança em `docs/dependencies.md` antes de entrar em produção.
- As migrações são aditivas e reversíveis operacionalmente através de backup/restauro testado; não se aceita perda de
  ciphertext, tombstones, outbox, idempotência ou histórico de change log para facilitar uma troca de base.
- A troca de fornecedor preserva os casos de uso, mas não é automática: o novo adaptador tem de tornar explícitas e
  testar as suas diferenças de tipos, isolamento, concorrência e recuperação.

## Alternativas rejeitadas

- **Introduzir EF Core apenas para chamar à arquitetura Code First:** não resolve por si só diferenças entre SQLite e
  reescrita transversal.
- **Criar desde já uma camada multi-fornecedor:** aumenta interfaces, testes e caminhos não exercitados sem uma
  necessidade concreta.

## Avaliação empírica — 2026-10-24

Foi medida uma leitura paginada de histórico comercial sobre a mesma base LocalDB descartável, com 400 versões
sintéticas, página de 25, decoding idêntico, 40 warmups e 240 chamadas por alternativa. ADO.NET parametrizado:
média 2,204 ms, P95 3,061 ms e aproximadamente 190 665 bytes alocados/chamada. LINQ/EF Core com `AsNoTracking`,
projeção e paginação: média 3,519 ms, P95 4,606 ms e aproximadamente 309 532 bytes/chamada. Ambas fizeram uma
viagem ao servidor. Na execução final registada, EF ficou ~63% mais lento em média, ~60% pior no P95 e ~62% acima
nas alocações; uma execução emparelhada anterior deu o mesmo sentido com outra latência absoluta. O CPU foi observado
apenas agregado; a amostra não demonstra desempenho de produção nem substitui plano/IO sob carga.

**Decisão desta avaliação:** manter ADO.NET no runtime e limitar a referência EF Core ao projeto de testes para
repetir a comparação. A quota permanece uma agregação SQL `DATALENGTH` dentro da transação e lock de conta já
existentes, pois trocar para LINQ exigiria provar equivalência em bytes, round-trips e concorrência sem materializar
ciphertext. Reavaliar apenas com benchmark de quota específico e comparação do SQL/execução. Nenhuma alteração de
schema ou migration decorre deste resultado.

## Recuperação de deadlocks e uploads órfãos — 2026-10-24

O benchmark sintético LocalDB revelou SQL 1205 em reservas concorrentes por contas distintas, apesar do lock de
aplicação ser por conta. A transação de quota mantém isolamento Serializable e é repetida no máximo três vezes apenas
quando o SQL Server confirma que foi escolhida como deadlock victim; cada tentativa abre nova ligação/transação e
repete ownership, uso lógico e capacidade. Timeout, perda de ligação e resultado de commit desconhecido não são
repetidos.

Para uma reserva expirada sem row de metadata, a limpeza segue a ordem account app-lock/reservation row → key-range
de metadata → lock de filesystem. A row da quota expirada e o intervalo ausente ficam bloqueados até a pasta órfã ser
removida e a reserva libertada. Assim, um Begin que já esteja a criar metadata espera pela remoção completa; um Begin
que já tenha reservado/renovado torna a reserva inelegível para esta limpeza. Em falha/cancelamento antes do commit,
a operação volta a ser elegível para retry; a eliminação física é idempotente. Esta coordenação preserva a ordem de
isolamento existente e não altera formato, schema ou migration.

**Evidência/limites:** regressões de concorrência e de limpeza passaram em SQL Server LocalDB descartável. No ensaio
final a 100 concorrentes, uploads completos não tiveram vítimas 1205; a carga separada de reserva distinta registou
uma vítima não resolvida após os retries limitados. LocalDB não representa o host SQL alojado; rever plano/IO e
repetir sob carga alvo antes de qualquer afirmação de capacidade. Sem escrita/migração operacional.
