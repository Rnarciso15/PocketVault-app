# ADR-0113 — Verificação opcional de passwords expostas (HIBP, k-anonimato) (2026-12-17)

**Estado:** aceite em 2026-12-17 (Desktop e Web) e implementada. Desktop: botão «Verificar» no editor de passwords (consentimento por sessão do cofre, chamada direta com 5 caracteres do SHA-1). Web: relé no servidor `POST /api/account/security/pwned-range` (sessão + antiforgery, prefixo no corpo e nunca registado, limite 30/min por conta e origem, `no-store`, falha fechada com 502), **desligado por omissão** (`PocketVault:Security:PwnedRelayEnabled`) e escondido no cofre local do browser; a CSP mantém `connect-src 'self'`. O servidor vê o prefixo e a origem, nunca a password nem o hash completo. Não altera formatos nem criptografia do cofre (sem migração). Ativar em produção é decisão do proprietário (pedido de saída para terceiros) e exige atualizar o texto de privacidade.

## Contexto
O PocketVault não tem hoje nenhuma verificação de passwords expostas em fugas de dados (confirmado no código em 2026-12-17: nenhuma referência ao serviço «Pwned Passwords»). É uma funcionalidade comum nos gestores e útil, mas toca um princípio do produto: **Offline First / Privacy First** — as passwords nunca saem do dispositivo, e só o Sync faz HTTP (Core, Application e Infrastructure não fazem; a Web impõe `connect-src 'self'` e a extensão também).

O serviço Pwned Passwords (Have I Been Pwned) permite consulta por **k-anonimato**: o cliente calcula o SHA-1 da password, envia **só os 5 primeiros caracteres hexadecimais** a `GET https://api.pwnedpasswords.com/range/{prefixo}` e recebe todos os sufixos conhecidos com esse prefixo (centenas), comparando localmente. O serviço não pede chave nem conta para este endpoint e aceita o cabeçalho `Add-Padding: true`, que enche a resposta com entradas falsas para esconder o tamanho do resultado. A password e o hash completo nunca saem do dispositivo. (Fontes a confirmar antes de implementar: documentação pública do endpoint e termos de utilização.)

## Opções
1. **Não fazer.** Sem risco de privacidade; perde-se uma proteção comum. Documentar como decisão consciente.
2. **Por ação explícita, k-anonimato, a partir de cada cliente** (recomendada, com as condições abaixo).
3. **Verificação automática ao guardar ou em segundo plano.** Rejeitada: pedidos de rede sem ação do utilizador contrariam Offline First e criam um padrão de tráfego observável.
4. **Descarregar a lista completa e verificar offline.** Rejeitada para já: ficheiros de dezenas de GB; poderia ser reavaliada com um filtro comprimido, mas é outro projeto.

## Decisão proposta (opção 2)
- **Desligada por omissão e sempre por ação explícita**: um botão «Verificar passwords expostas» (e, por entrada, «Verificar esta password»), com texto claro do que é enviado («só 5 caracteres do hash; a password nunca sai daqui») e consentimento na primeira utilização. Sem verificação ao guardar, ao importar nem em segundo plano.
- **Sem registo nem persistência** do prefixo, do hash ou do resultado por palavra; o resultado só vive na sessão desbloqueada (limpo no bloqueio) e mostra «exposta N vezes» / «não encontrada». Nunca se regista a password nem o hash completo, em logs, exceções ou telemetria (invariante existente).
- **Cabeçalhos:** `Add-Padding: true`; sem cookies; `User-Agent` genérico (sem versão nem identificadores do utilizador); timeout curto; falha fechada (erro de rede = «não foi possível verificar», nunca «segura»).
- **Cálculo local:** SHA-1 apenas para esta consulta (é o formato do serviço, não uma escolha criptográfica do produto; não substitui nenhum algoritmo do cofre). Em memória, com `CryptographicOperations`/zeragem do buffer da password quando possível.
- **Onde corre cada parte (respeitando os limites de camadas):**
  - **Desktop:** adaptador HTTP no projeto de transporte (`PocketVault.Sync` ou projeto irmão), exposto à `App` apenas por uma interface na raiz de composição (como o Sync); caso de uso em `Application` sem HTTP.
  - **Web:** o browser **não pode** chamar o serviço sem enfraquecer a CSP (`connect-src 'self'`, regra a manter). Decidir entre (a) um endpoint no servidor PocketVault que reencaminha o prefixo de 5 caracteres (o servidor passa a ver o prefixo e o IP, mas nunca a password; precisa de limites de taxa e de não registar o prefixo) ou (b) não oferecer na Web. **Decidir.**
  - **Extensão:** fora do âmbito inicial (`connect-src 'self'`, permissões mínimas).
- **Documentar** na política de privacidade (Web, Desktop) e no relatório de segurança; sem alteração de dependências (HttpClient da plataforma).

## Decidir (proprietário)
1. Opção 1 (não fazer) ou 2 (fazer por ação explícita)?
2. Se 2: Desktop primeiro e Web só depois, ou Desktop e Web juntos (com o reencaminhamento no servidor)?
3. O texto de consentimento e a página de privacidade precisam de rever o aviso de «dados nunca saem do dispositivo».

## Testes previstos
- Unidade: cálculo do prefixo/sufixo, comparação em tempo constante do sufixo, resposta com padding e contagem zero, falhas de rede, nada é registado (sentinela sintética no log).
- Integração com servidor HTTP falso local (sem rede real); nenhum teste chama o serviço verdadeiro.
- Verificação manual com um `HttpMessageHandler` falso; nunca com passwords reais.

## Consequências e riscos
- O pedido revela ao serviço (e a quem observe a rede) que o utilizador usa o PocketVault e o prefixo consultado; mitigado por consentimento, padding e ação explícita. Um prefixo de 5 caracteres não identifica a password (cada prefixo corresponde a centenas de passwords).
- Dependência de um serviço de terceiros (disponibilidade, termos); falha fechada e funcionalidade opcional.
- Passwords repetidas dentro do próprio cofre (reutilização) e fracas podem ser detetadas **sem rede**; é uma melhoria independente e recomendada primeiro.
