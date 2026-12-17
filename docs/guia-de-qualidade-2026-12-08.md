# Guia de qualidade do PocketVault

Data: 2026-12-08. Origem: decisões do proprietário (Rodrigo Narciso) em resposta a perguntas diretas. Aplica-se ao Desktop (WPF), à Web/PWA, à extensão, aos emails e ao site. Não substitui as invariantes de segurança nem os ADR.

## 1. Princípio

Qualidade acima de tudo: funcional, utilizável e com um toque premium. Referência de sensação: a simplicidade das Palavras-passe da Apple com a velocidade do Linear. O valor percebido nasce de rapidez, movimento coerente, consistência absoluta e pormenores que ninguém pede mas todos sentem.

## 2. Critérios de qualidade percebida (todos obrigatórios)

1. **Rapidez percebida.** Feedback a cada ação abaixo de 100 ms. Nada trava a interface.
2. **Movimento fluido e coerente.** 150 a 250 ms nas entradas e transições; as saídas (fechar, desaparecer) podem ser mais curtas, entre 100 e 200 ms, porque a saída deve parecer mais rápida do que a entrada (decisão de 2026-12-08: mantém-se o token de saída de 120 ms). Curvas suaves, uma só «física» em todo o produto. Só `transform` e `opacity` na Web. Respeitar «reduzir animações» (Windows e `prefers-reduced-motion`).
3. **Consistência absoluta.** Desktop, Web, extensão e emails parecem o mesmo produto: mesmos ícones, termos, espaçamentos, raios e comportamentos. Design System First (tokens únicos).
4. **Pormenores invisíveis.** Estados vazios, a carregar e de erro cuidados; foco impecável; atalhos; nunca perder o que o utilizador escreveu.

## 3. Regras de interação

- **Carregamento.** Esqueleto (forma do conteúdo final) até cerca de 1 s, só se a espera passar de ~150 ms. Acima de 1 s, barra de progresso real com etapas (importar, exportar, cópias, sincronização). Leitores de ecrã ouvem «A carregar».
- **Confirmação de ações.** Discreta e inline: o próprio botão muda («Copiado» com visto) e uma pequena notificação desaparece sozinha. Sem janelas de confirmação, exceto nas destrutivas de grande alcance.
- **Apagar.** Sem janela de confirmação; apaga com «Anular» durante alguns segundos (a eliminação definitiva só ocorre depois da janela de anulação, sem novo modelo de dados). Apagar o cofre inteiro mantém uma confirmação forte.
- **Teclado.** Paleta de comandos (Ctrl+K) para pesquisar entradas e executar ações (novo, gerar, bloquear, definições), igual no Desktop e na Web. Todos os fluxos usáveis só com teclado.
- **Primeira utilização.** Lista curta de 3 passos no ecrã inicial (criar cofre, guardar o kit, adicionar ou importar a primeira palavra-passe). Desaparece quando concluída. Sem tutoriais em janelas.
- **Interruptores.** Opções ligar/desligar usam o interruptor tipo iOS. Declarações de consentimento e reconhecimentos mantêm a caixa clássica.

## 4. Orçamento de desempenho (regra do projeto, medida e testada)

Metas escritas e verificadas por testes que falham se piorarem. Valores iniciais a medir e fixar na primeira medição real (não inventar números sem medição):

- abrir o cofre depois de desbloquear e a primeira pesquisa: alvo 300 ms;
- resposta visual a um clique ou toque: 100 ms;
- janela de movimento: 150 a 250 ms.

Registar método, dados e limites de cada medição. Não acrescentar dependências nem complexidade sem evidência.

## 5. Escrita

Tom calmo, direto e humano. Diz o que aconteceu e o que fazer, sem culpar nem exagerar. Português europeu, «palavra-passe» em todo o produto. Sem travessões decorativos, slogans, emojis nem exclamações. Preservar a precisão em segurança, privacidade, autenticação e recuperação. Textos legais só mudam com justificação.

## 6. Acessibilidade

WCAG 2.2 AA em tudo, com testes automáticos em cada alteração: contraste, teclado, leitor de ecrã, movimento reduzido, alvos de toque de pelo menos 44 px, foco visível.

## 7. Emails

Estilo minimalista: marca P, uma mensagem e um botão. Fundo limpo, tipografia do produto, claro e escuro automáticos, alternativa em texto simples. Avisos de segurança aprovados: novo início de sessão num dispositivo desconhecido, palavra-passe ou segundo fator alterados, kit de recuperação gerado ou usado. Verificação e recuperação mantêm-se. Os avisos de dispositivo não podem guardar mais dados do que os já existentes sem decisão de privacidade própria.

## 8. Extensão

Preencher e guardar com o mínimo de cliques: detetar o formulário, sugerir a conta certa num clique, guardar novas palavras-passe com um aviso discreto. A extensão e a Web ficam ao mesmo nível do Desktop em qualidade e fluxos; o popup prioriza pesquisa e estado, com as ações essenciais à mão.

## 9. Governação

1. Este guia é a referência única para qualquer sessão ou colaborador.
2. Lista de verificação antes de cada alteração de interface: consistência com tokens e ícones; estados vazio, a carregar e erro; teclado e foco; movimento reduzido; contraste; texto (terminologia e tom); desempenho dentro do orçamento; Desktop, Web e extensão coerentes.
3. Testes automáticos de desempenho e visual (orçamentos de tempo e comparação de capturas) para detetar regressões.

## 10. Pontos que exigem decisão ou desenho próprio (não são polimento)

- **Paleta de comandos, «Anular» ao apagar, lista de primeiros passos e barras de progresso reais** são alterações de comportamento: entram como trabalho planeado, com testes, e não como ajustes visuais.
- **Aviso de novo dispositivo** exige uma decisão de privacidade (que dados do dispositivo se guardam, por quanto tempo). Fica ligado ao ADR de simplificação de conta, e-mail e kit.
- **Extensão ao nível do Desktop** convive com um popup minimalista: definir por fluxo o que é essencial no popup e o que abre a Web ou o Desktop.
- **Web só com tema escuro** por decisão de 2026-12-08; o tema claro fica para o futuro.
