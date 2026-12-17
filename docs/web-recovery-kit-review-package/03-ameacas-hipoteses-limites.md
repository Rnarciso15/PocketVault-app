# Modelo de ameaças, hipóteses, testes negativos e limitações

## 1. Adversários
A1 servidor/BD comprometido (leitura total, escrita arbitrária, MITM do tráfego); A2 cookie de sessão roubado (sem step-up); A3 atacante com sessão + step-up (conta totalmente comprometida, sem o código do kit); A4 atacante que observa tráfego/registos (TLS quebrado ou logs); A5 repetição de pedidos; A6 clientes antigos/Desktop offline; A7 utilizador distraído (perde o kit, ou kit exposto).
Fora de âmbito: malware no browser/endpoint do utilizador, *side-channels* de hardware, coerção.

## 2. Hipóteses de segurança (a validar pelo revisor)
H1 O código tem 256 bit de entropia e só o utilizador o conhece. H2 HKDF-SHA256 com rótulos distintos separa chave de embrulho, semente e escalar. H3 ECDSA P-256 é EUF-CMA; a assinatura não revela `d`. H4 A chave pública não permite obter `kitKey` nem decifrar o descriptor. H5 O desafio é imprevisível, de uso único, ligado a (conta, cofre) e expira. H6 A mensagem liga inequivocamente ação, cofre, geração, kit ativo, cabeçalho novo e kit novo (sem ambiguidade de concatenação: campos de comprimento fixo). H7 TLS protege o canal; mesmo sem ele, nada reutilizável viaja. H8 O servidor não pode forjar assinatura sem `d`. H9 Apenas o titular com o código decifra a VEK do descriptor.

## 3. Ameaças → mitigação → teste
| Ameaça | Mitigação | Teste (C#) |
|---|---|---|
| A1 recupera sozinho | prova de posse; servidor só tem `Q` | `AServerWithTheWholeDatabaseAndAValidSessionCannotRecoverAnything` |
| A2 substitui kit/cabeçalho | exige assinatura do kit atual; 1.º kit exige step-up | `AnAccountSessionAloneCannotReplaceAnActiveKit`, `AStolenCookieWithoutStepUp…` |
| A3 instala o seu kit | maturação 24 h + revogação pelo titular; rotação com prova herda maturidade | `EvenAnAttackerWithStepUp…`, `AFirstKitMatures…` |
| Ativar chave pública que ninguém possui | prova da chave nova na ativação; cliente compara `Q` derivada com a guardada | `ActivationRequiresProofOfTheNewKey…` |
| Replay / reutilização | desafio de uso único (consumido mesmo em falha) | `AProofCannotBeReplayed…` |
| Reencaminhar prova para outro pedido | mensagem liga ação, cabeçalho novo, kit novo, geração, dono do desafio | `ASignatureIsBoundTo…` |
| Desafio expirado | TTL 120 s | `ExpiredChallenges…` |
| Mesmo pedido em paralelo | consumo atómico `UPDATE … WHERE consumed=0` | `TheSameSignedRequestSentConcurrently…` |
| Duas recuperações em corrida | CAS da geração | `TwoConcurrentRecoveries…` |
| Kit antigo reutilizado | estados nunca voltam a Ativo | `ARotatedOrRecoveredKit…` |
| Descriptor de outro cofre | validação de vaultId/vaultKeyId/recoveryId/geração | `ADescriptorFromAnotherVault…` |
| Esgotar desafios | máx. 8 ativos | `TheNumberOfActiveChallenges…` |
| Fuga em pedidos, logs, BD | nada secreto viaja; verificação por *snapshot* em cada chamada (e por mutação) | `NoSecretCrossesTheWire…` |
| Regressão de geração | marca máxima persistida no cliente | `AClientNeverAccepts…`, `TheGenerationHighWaterMark…` |
| Interrupção | transações; falha injetada | `InterruptionAtEveryStep…` |
| Reverter após uso | só interruptor de escrita; gerações nunca removidas | `TheMigrationIsReversibleUntil…` |
| Escrita concorrente de registos / Desktop offline | CAS por registo; geração não sobrescrita | `SyncContractTests` (7) |
| Conta comprometida revoga/recupera | step-up + prova | `ACompromisedAccountSession…` |
| Interop | vetores C#↔JS | `InteropVectorTests`, `interop.test.mjs` |

## 4. Limitações conhecidas (honestas)
- **R1** A linha legada é imutável: a password **antiga** continua a abrir a VEK por essa via. Recuperar o acesso não revoga uma password comprometida; só a rotação da VEK (recifrar registos, P4) o faria.
- **Regressão do cabeçalho** por servidor malicioso, para clientes sem marca persistida (novo dispositivo): possível; mitigação parcial (cadeia de *hash* de gerações é proposta, não implementada).
- A mesma `kitKey` é chave AES (descriptor) e IKM do HKDF (prova): separação por rótulos/derivação, mas PVKR v1 está congelado e não permite chaves independentes.
- O servidor decide a maturação e o relógio; um servidor malicioso pode encurtá-la (A1 já é admitido como adversário de integridade).
- Derivação da chave pública no browser por `importKey("pkcs8")` sem chave pública + `exportKey("jwk")` — comportamento verificado em Node 24 e Chromium 156; **não** em Firefox/Safari (alternativa: `@noble/curves`, nova dependência).
- `ReplaceKit`/`ActivateKit` assinam com `newHeaderHash` zero (a ligação ao kit novo está no `KitHash`/chave pública); a pergunta é se é suficiente.
- O código do kit exposto (A7) dá recuperação a quem também tenha sessão de conta e espere a maturação; é, por desenho, o segredo de recuperação.
- A PoC não implementa HTTP, UI, CSRF, CSP, limite de taxa por IP/conta, nem a integração com o `PocketVault.Sync` real; esquema SQL espelho mínimo.
- Revisões feitas: apenas por IA (duas, independentes entre si, mas **não** auditoria profissional).
