# Perguntas concretas ao revisor

1. **Derivação/proteção da chave ECDSA.** HKDF-SHA256 (`seed`) + HKDF-Expand com rejeição (`0<d<n`) é adequado para produzir `d` de P-256? A reutilização da `kitKey` como IKM do HKDF e como chave AES-GCM do descriptor cria algum risco prático? Convém exigir chaves independentes (PVKR v2)?
2. **Entropia.** 256 bit gerados por CSPRNG e codificados em base32 com 4 bits de enchimento a zero (canónico): há risco no formato de transcrição/validação (bits de enchimento, maleabilidade)?
3. **Desafios.** 32 B aleatórios, TTL 120 s, uso único consumido mesmo em falha, ligados a (conta, cofre), cap 8: suficiente? Deve o desafio ser gerado/armazenado como *hash*? Faltam ligações (sessão, IP, dispositivo)?
4. **Associação da assinatura.** A mensagem de comprimento fixo liga ação, nonce, cofre, geração, kit ativo, hash do cabeçalho novo e do kit novo. Há ambiguidade de canonicalização ou omissão (p. ex. `KdfParameters`, versão do protocolo, identidade da conta)? O `newHeaderHash` zero em ReplaceKit/ActivateKit é aceitável?
5. **Canonicalização e interoperabilidade C#↔JS.** Os vetores cobrem as divergências típicas (ordem de bytes de GUID, P1363 vs DER, normalização de código, SHA-256 prefixado)? Que vetores adicionais pedir?
6. **Revogação e substituição.** O modelo Pendente/Ativo/Substituído/Retirado, a maturação (24 h) e a revogação por step-up cobrem o roubo de conta? Qual a janela adequada? Como evitar *denial of recovery* por um atacante com a conta?
7. **Concorrência.** CAS por geração + transações *serializable* + consumo atómico do desafio são suficientes contra corridas e *deadlocks*? Há *TOCTOU* entre verificação de maturação e inserção?
8. **Replay.** Existe algum caminho de repetição entre ações (ReplaceKit↔RecoverHeader↔ActivateKit) ou entre cofres/contas?
9. **Compatibilidade com sync/gerações.** Clientes antigos continuam a ler a linha legada e Desktop offline fundem edições sem sobrescrever a geração; a marca máxima persistida chega contra regressão? Recomenda cadeia de hashes de gerações / transparência?
10. **Independência conta↔cofre.** A recuperação da conta nunca dá VEK; o kit nunca dá sessão de conta. Há canais laterais (metadados, tempos, mensagens de erro) que enfraqueçam isto?
11. **R1.** Aceitável publicar com a password antiga ainda válida na linha legada, desde que documentado? Quando exigir rotação da VEK (P4)?
12. **Browsers.** Derivação da chave pública via `pkcs8`→`jwk` é fiável/portátil, ou deve-se usar uma biblioteca revista (`@noble/curves`)?
13. **Alternativas.** Preferem um esquema padronizado (p. ex. OPAQUE/SRP para a prova, ou chave de assinatura gerada aleatoriamente e embrulhada no descriptor em vez de derivada)? Justificar.
14. **Veredito.** Aceitável tal como está, aceitável com alterações (quais), ou adiar o kit Web?
