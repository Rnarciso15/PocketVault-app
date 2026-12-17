# Partilha segura de documentos — análise de viabilidade (2026-12-05)

**Natureza:** documento de análise. Nada foi implementado, a funcionalidade de partilha continua **candidata e desativada** (`PocketVault:Sharing:Enabled` desligado por omissão) e a envolvente **não** aumenta. Parte do [ADR-0100](decisions/ADR-0100-partilha-segura-entre-contas-2026-12-03.md) (credenciais e notas) e de [documents-vault-design.md](documents-vault-design.md).

## 1. Ponto de partida (factos do código)
- Envolvente: 189 bytes fixos + 256 de metadados por linha; `payload` cifrado com teto `MaxSharePayloadBytes` = **64 KiB** por omissão (configurável entre 1 KiB e 1 MiB em `CloudTechnicalQuotas`). Chaves de elemento por partilha, HPKE P-256 para o destinatário, assinatura da envolvente (formato 2), revogação a reduzir o payload a 16 bytes.
- Documentos: formato `.pvdoc`, blocos de **1 MiB** AES-256-GCM, chave por conteúdo, AAD com cofre/documento/conteúdo/índice/total, **limite de 250 MB por documento**, ficheiros fora da base de dados.
- Conclusão imediata: um documento típico (centenas de KiB a dezenas de MiB) **não cabe** no payload da envolvente nem deve ser forçado a caber. Aumentar o teto da envolvente para o tamanho de documentos está fora de questão: inflaciona linhas SQL, transações serializáveis e o contador de quota por conta.

## 2. Desenho proposto (sem aumentar a envolvente)
A envolvente passa a transportar só **metadados e a chave**: `document_id`, versão, tamanho, número de blocos, algoritmo, hash do manifesto e a **chave de conteúdo embrulhada** com HPKE para o destinatário (poucas centenas de bytes, dentro dos 64 KiB). O conteúdo viaja em **objetos de blocos** à parte (`share_blobs`), cifrados com a chave de conteúdo e AAD que inclui `share_id` e índice/total (reordenar, truncar ou transplantar falha na autenticação).

Duas opções de armazenamento:
| Opção | Prós | Contras |
|---|---|---|
| A. Cópia dedicada por partilha (recifrar com chave nova) | revogação/expiração apagam só a cópia; o original do remetente não é tocado; chave nova por partilha | o remetente paga o armazenamento duplicado; recifrar 250 MB no cliente custa tempo/CPU |
| B. Referenciar os blocos do remetente | sem duplicação | a chave de conteúdo do remetente passa a ser conhecida do destinatário (revogar não a muda sem recifrar o original); apagar/alterar o original afeta a partilha |

**Recomendação: A**, com tecto de tamanho próprio e menor do que o do cofre.

## 3. Pontos pedidos
- **Limite da envolvente:** inalterado (64 KiB; metadados + chave embrulhada). Nenhum documento atravessa a envolvente.
- **Tamanho:** tecto próprio de partilha de documentos (proposta inicial **25 MiB**, configurável, subindo só com medição); acima disso, recusar com mensagem clara. Transferência em blocos de 1 MiB, retomável, com limite de pedidos e de largura de banda por conta.
- **Armazenamento cifrado:** blocos AES-256-GCM no servidor (ficheiros fora do SQL, metadados em SQL), nunca texto limpo; o servidor não vê nome, tipo nem conteúdo (o nome vai cifrado no manifesto). Tamanho e número de blocos continuam visíveis (sem enchimento, como no cofre) — limite assumido.
- **Quotas:** os blocos contam na quota de armazenamento do **remetente** (mesmo mecanismo de `account_quota_locks` e contador global); o destinatário conta apenas partilhas recebidas e envolvente. Acrescentar um teto global de bytes de partilhas e de transferência diária; o contador global tem de incluir os `share_blobs` na reconciliação.
- **Expiração:** obrigatória por omissão para documentos (por exemplo 7 dias, máximo 30), aplicada no servidor (deixa de entregar) e no cliente; a purga apaga os blocos e liberta a quota (serviço semelhante a `SharingPurgeHostedService`, que reduz ao resíduo).
- **Revogação:** o servidor deixa de entregar e apaga os blocos; **não se promete apagar cópias já obtidas** (igual ao ADR-0100). Alterar o documento gera nova versão e nova chave de conteúdo; a antiga nunca é reutilizada.
- **Controlo de acesso:** autorização por conta no servidor (só o remetente cria/revoga, só o destinatário descarrega), respostas neutras para recursos alheios, limites por par e bloqueio de remetentes já existentes; descarga com pedido autorizado de curta duração, sem URLs públicas nem listagem.

## 4. Riscos e custos
1. **Armazenamento e tráfego** no alojamento gratuito (MonsterASP): 25 MiB × partilhas ativas × contas pode esgotar disco/largura de banda; exige quotas globais medidas antes de ativar.
2. **Abuso** (distribuição de ficheiros maliciosos): o conteúdo é cifrado, logo não analisável; mitigar com tecto de tamanho, expiração curta, bloqueio de remetentes, limites de taxa e aviso ao destinatário.
3. **Desktop e Web** precisam de transferência por blocos com retoma e de zeragem de chaves em memória (como a identidade de partilha).
4. **Recifrar** documentos grandes no cliente é lento em hardware modesto (ver caracterização de armazenamento: 26,57 MB/s sequencial na pen de teste).
5. **Complexidade criptográfica:** requer nova revisão (ADR próprio): formato do manifesto, AAD com `share_id`, versão de chave, vetores de teste JS↔C#, revisão de segurança antes de qualquer ativação.
6. **Migração:** tabelas novas e aditivas (`share_blobs`, colunas de manifesto); sem apagar migrações históricas.

## 5. Veredicto
**Viável como fase própria**, depois de estabilizar credenciais/notas em produção: esforço médio-alto (ADR, formato, servidor de blobs, quotas, UI Web/Desktop, testes de ataque). Pré-requisitos: medir capacidade do host, fixar tecto e expiração, ADR criptográfico aprovado e revisão de segurança. Até lá a partilha mantém-se **candidata/desativada** e nenhum limite existente é alterado.
