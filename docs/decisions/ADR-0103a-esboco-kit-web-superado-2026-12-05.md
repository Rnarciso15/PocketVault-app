# ADR-0103a — Esboço do kit de recuperação Web (superado por ADR-0103)

- Estado: **Superado por [ADR-0103](ADR-0103-kit-de-recuperacao-obrigatorio-na-web-proposta-2026-12-05.md)** (ramo `ramo-interno`); mantido só como histórico. Era uma proposta não implementada (2026-12-05). Nenhuma alteração de formato, esquema, endpoint ou criptografia foi feita.
- Relacionada: [ADR-0057](ADR-0057-offline-vault-recovery-kit.md) (kit Desktop), [ADR-0064](ADR-0064-account-recovery-and-vault-crypto-isolation.md) (isolamento da recuperação de conta), [ADR-0100](ADR-0100-partilha-segura-entre-contas-2026-12-03.md).

## Contexto

O kit passou a ser obrigatório em cofres Desktop novos (adenda à ADR-0057). A Web cria o cofre no browser (Argon2id + AEAD, cabeçalho write-once no servidor) e não tem recuperação de password principal: os «códigos de recuperação» do login são do MFA da conta. Um utilizador Web que esqueça a password principal perde os dados. Nesta fase a criação Web só exige uma declaração explícita desse facto.

## Opções

1. **Kit Web análogo ao PVKR:** o browser gera 256 bits, embrulha a VEK (formato PVKR v1 e AAD já congelados), mostra o código uma vez e envia ao servidor apenas o descriptor cifrado. Recuperar = o browser desembrulha com o código e reembrulha com a nova password; o servidor substitui o cabeçalho por um endpoint novo.
2. **Só informativo (atual):** declaração e aviso; sem alterar formato.
3. **Kit no Desktop apenas, Web só leitura de cabeçalho:** rejeitado — o Desktop recusa cofres sincronizados (ADR-0057 §5).

## Decisão proposta

Avançar só com a opção 1 e só depois de: (a) especificação do endpoint de substituição de cabeçalho com CAS e prova de posse do kit (o servidor não pode verificar o kit; uma sessão de conta sozinha **não** pode autorizar a substituição — manter a invariante de isolamento); (b) interoperabilidade do formato PVKR entre C# e JS com vetores de teste comuns; (c) migração aditiva, backup prévio e testes de compatibilidade; (d) revisão do contrato de sync para cofres com kit; (e) UX equivalente à do Desktop (passo obrigatório, declaração, guardar em ficheiro). Até lá a Web mantém a declaração obrigatória.

## Consequências

Sem esta decisão implementada, a Web continua sem recuperação da password principal e o texto da interface di-lo. Não prometer revogação retroativa de kits (ADR-0057). Qualquer implementação exige ADR aceite pelo proprietário.
