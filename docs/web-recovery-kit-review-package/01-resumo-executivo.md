# Resumo executivo

## O problema
O PocketVault é um gestor de passwords. O cofre é cifrado no cliente: uma chave de cofre (VEK, 256 bit) cifra os registos e é guardada «embrulhada» (AES-GCM) por uma chave derivada da password mestra (Argon2id). O servidor Web nunca vê password nem VEK. Consequência: **quem esquece a password perde o cofre**. O Desktop já tem um *kit de recuperação* (código de 256 bit impresso pelo utilizador que embrulha a VEK uma segunda vez). Queremos o mesmo na Web.

Dificuldade específica da Web: o cabeçalho do cofre (parâmetros KDF, salt, VEK embrulhada) é **escrito uma só vez** (imutável por trigger e pelo contrato de réplica). Recuperar a password implica **substituir o cabeçalho**, mas sem deixar que um atacante com acesso ao servidor ou a um cookie roubado o substitua (isso seria destruir o cofre ou fixar uma password do atacante).

## A solução (proposta)
1. **Gerações de cabeçalho append-only** (tabela aditiva); o cabeçalho ativo é a geração mais alta; a linha legada fica intacta. A VEK **não muda**; nenhum registo é recifrado.
2. **Todo o criptográfico no browser**: gerar kit, embrulhar/desembrulhar, derivar.
3. **Prova de posse do kit por desafio-resposta**: do código do kit (256 bit) deriva-se, com HKDF-SHA256 e rótulos próprios, um par **ECDSA P-256**. O servidor guarda **só a chave pública**. Para substituir o cabeçalho, o cliente assina um desafio de uso único que liga: ação, cofre, geração do cabeçalho, kit ativo, **hash do cabeçalho novo** e **hash do kit novo**. Nada reutilizável (nem o código nem um derivado secreto) é enviado.
4. **Controlos adicionais**: sessão de conta válida + CAS da geração; reautenticação recente (step-up) para ativar o primeiro kit; prova de posse da chave nova na ativação; janela de maturação (24 h) antes de um kit novo poder recuperar; revogação pelo titular; marca de geração máxima no cliente (anti-regressão).
5. **Recuperação de conta ≠ recuperação de cofre** (ADR-0064): recuperar a conta nunca dá acesso aos dados.

## Provado (na PoC, LocalDB descartável, dados sintéticos)
- O servidor com a base completa e uma sessão válida **não recupera nada**.
- Recuperação funciona; VEK e registos intactos; cofres existentes continuam acessíveis antes/durante/depois da migração aditiva; interrupção em cada passo deixa o cofre abrível; reversão até à primeira recuperação.
- Repetição, reutilização, mudança de ação/cabeçalho/kit/dono do desafio, expiração, concorrência (um só vencedor) são recusados; tentativa falhada queima o desafio.
- Interoperabilidade C#↔JS: derivação, chave pública, descriptor PVKR v1, cabeçalho e assinaturas coincidem byte a byte (vetores comuns).
- Sync: Desktop online/offline, regressão de geração, clientes anteriores, edições concorrentes, sessão comprometida (36 testes C# + 6 JS).
- Fluxo completo com Argon2id de produção (256 MiB/3/4).

## Por provar / abertos
- **Revisão criptográfica independente** (o pedido deste pacote).
- Endpoints HTTP reais, UI, CSP, CSRF, limite de taxa; `PocketVault.Sync` real; Firefox e Safari (derivação da chave pública no browser verificada só em Chromium 156 e Node 24).
- **R1**: a password antiga continua válida na linha legada imutável (rotação da VEK, P4, por decidir).
- Um servidor malicioso pode regredir o cabeçalho para clientes sem marca persistida; a mesma chave de kit é usada como chave AES e como IKM do HKDF (PVKR v1 congelado).
- Migração real e ensaio de restauro em esquema de produção.

## Pedido
Rever o esquema (ver `04-perguntas-ao-revisor.md`) e dizer se é aceitável, o que alterar ou se devemos adiar o kit Web.
