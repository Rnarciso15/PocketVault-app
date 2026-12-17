# Análise de mercado — onde o PocketVault pode ficar à frente (2026-11-11)

**Âmbito e limites.** Pesquisa web feita em 2026-11-11 sobre gestores de passwords. As fontes são sobretudo comparativos com afiliados e blogues; **os preços variam entre fontes e têm de ser confirmados nas páginas oficiais** antes de qualquer decisão. O Reddit não foi acessível à ferramenta. O que o PocketVault já tem vem dos docs do repositório (`docs/product.md`, `docs/commercial-and-extension-decisions-2026-10-22.md`); o que não está confirmado como implementado está marcado como tal. Isto é uma análise de apoio à decisão, não um estudo de mercado quantitativo.

## 1. Paisagem

Três campos, segundo os comparativos: **comerciais** (1Password, Dashlane, Keeper), **abertos/valor** (Bitwarden, KeePassXC) e **privacidade** (Proton Pass), mais os **integrados no sistema** (Apple, Google, Microsoft). Preços indicativos reportados: Bitwarden Premium ~10–20 USD/ano; 1Password ~3–4 USD/mês; Proton Pass ~2 USD/mês; Dashlane sem plano gratuito. Todos se apresentam como «zero-knowledge». A grande pressão do mercado são as **passkeys**: os gestores estão a evoluir para «gestores de credenciais».

| Referência | Porque escolhem | Fraqueza que podemos explorar |
|---|---|---|
| Bitwarden | grátis/barato, open source, auto-alojável | UX mais técnica, preços a subir segundo uma fonte |
| 1Password | melhor experiência, polimento | caro, subidas de preço reportadas |
| Proton Pass | privacidade (cifra até URLs), ecossistema | assinatura recorrente |
| KeePassXC | 100 % local, grátis, ficheiro seu | sem sync nem apps nativas polidas; manutenção manual |
| Nativos (Apple/Google/MS) | já estão lá, sem custo | presos ao ecossistema, pouca portabilidade |

## 2. Porque é que alguém escolheria o PocketVault (proposta de valor credível)

1. **Local-first no Windows com sync opcional**: «o KeePassXC com a facilidade do Bitwarden». O cofre funciona offline por desenho; a Web é um complemento, não um requisito.
2. **Preço**: Lifetime Local a **9,99 € uma vez** e Pro Cloud a **19,99 €/ano** (ou 1,99 €/mês) estão abaixo ou ao nível dos concorrentes; o Lifetime quase não tem equivalente comercial.
3. **Produto em português de Portugal**, ajuda e suporte na língua, alojamento na UE (a confirmar) e RGPD à vista; hoje os grandes tratam PT como tradução.
4. **Cofre + espaço de escrita**: notas Markdown com um editor «tipo Word» e documentos cifrados no mesmo cofre, algo que os gestores de passwords só fazem de forma básica.
5. **Recuperação offline preparada** (kit de recuperação do cofre) e **transparência honesta** sobre limites (documentos públicos, ADRs, testes). *Cuidado:* não prometer «zero-knowledge» sem qualificação enquanto o parecer de segurança de 2026-10-28 for «NÃO APTO».
6. **Sem telemetria** e metadados mínimos (há testes de privacidade de metadados) — diferenciador para quem desconfia.

## 3. O que falta para ficar à frente (por prioridade)

**Entrada (sem isto não se compete):**
- **Confiança verificável**: auditoria/pentest independente, instalador assinado e, idealmente, código aberto ou «source-available». Num gestor de passwords a confiança é o produto; hoje o parecer interno é «NÃO APTO» para dados reais.
- **Aplicações móveis** (Android primeiro, iOS depois). Hoje não existem; o PWA/Web ajuda mas não substitui o preenchimento automático nativo. É a maior lacuna face a qualquer concorrente.
- **Preenchimento automático fiável** e extensão em **Chrome/Edge/Firefox** (e Safari mais tarde): hoje só Chromium em teste manual, sem canal de instalação público.
- **Passkeys** (guardar e usar) e **gerador de códigos TOTP** dos sites dentro do cofre: tendências centrais de 2026.

**Para igualar:**
- **Monitorização de fugas** e **relatório de saúde de passwords** (reutilizadas, fracas) — verificar se já existe no Desktop; a pesquisa de fugas deve usar k-anonimato.
- **Desbloqueio biométrico/Windows Hello** (não confirmado nos docs).
- **Importação a partir dos principais gestores** (existe CSV; falta o guia por origem: Chrome, Bitwarden, 1Password, LastPass).
- **Partilha e acesso de emergência** (a Família existe como plano, a partilha de itens não está confirmada).
- **macOS/Linux** (público menor; pode ficar para depois).

**Para ganhar (diferenciar):**
- **Migração em «um clique»** a partir do que os utilizadores usam hoje, com guias em PT.
- **Notas e documentos como produto**, com o editor Word-like e pesquisa; um «cofre de vida» (documentos importantes, IDs, contratos) com acesso de emergência.
- **Preço previsível**: manter o Lifetime e comunicá-lo bem; **Família** simples.
- **Privacidade extra**: cifrar também metadados (URLs/nomes), como o Proton, e dizê-lo com prova.

## 4. Recomendação de posicionamento

> «O cofre de passwords e notas que vive no teu computador, funciona offline, sincroniza se quiseres, custa menos e fala português.»

Segmentos iniciais com maior probabilidade de adoção: utilizadores de Windows que hoje usam KeePass/ficheiros ou o gestor do browser e querem algo simples, local e barato; famílias portuguesas; pequenos profissionais que guardam documentos. **Não** competir já com 1Password/Bitwarden em equipas e empresas.

## 5. Plano mínimo para o beta público competir

1. Fechar a revisão de segurança externa (item bloqueante do checklist) e publicar o relatório resumido.
2. Estabilizar o preenchimento e o «Guardar password?» na extensão; Firefox a seguir.
3. TOTP no cofre e passkeys (desenho e ADR primeiro).
4. Relatório de saúde e verificação de fugas (k-anonimato).
5. Android (ou PWA com preenchimento) como segunda plataforma.
6. Guias de importação por origem no Help.

## 6. O que falta saber (e como obter)

- Quem é o utilizador-alvo e o que o faz desistir dos atuais: entrevistas a 10–15 pessoas e um inquérito curto; análise de tópicos e avaliações (Reddit, lojas de extensões) feita **por ti** ou com a extensão do Chrome ligada, porque a ferramenta não acede ao Reddit.
- Preços atuais confirmados nas páginas oficiais; funcionalidades exatas por plano dos 5 concorrentes principais.
- Estado real no produto de Windows Hello, saúde de passwords, fugas, partilha (verificar no código antes de afirmar).

## 7. Decisões do proprietário (2026-11-11)

Registadas no [ADR-0075](decisions/ADR-0075-posicionamento-e-prioridades-de-produto-2026-11-11.md): público = Windows local/simples + profissionais/freelancers + técnicos conscientes da privacidade; mensagem = «Local e privado»; paridade = Firefox/preenchimento, passkeys/TOTP, saúde/fugas/Windows Hello (mobile fora desta fase); código = source-available.
