# Política de segurança

> **Versão académica em preparação.** O PocketVault é um projeto de licenciatura. **Ainda não está aprovado para proteger credenciais reais**: o parecer de segurança interno de 2026-10-28 é «NÃO APTO» e a revisão externa independente ainda não foi feita (ver [`docs/production-readiness-2026-11-11.md`](docs/production-readiness-2026-11-11.md), item 13). Usa **apenas dados sintéticos**. O projeto é gratuito e já não tem pagamentos, planos nem licenças. Passar nos testes automáticos, no CodeQL, na auditoria de dependências ou no fuzzing não aprova, por si, uma versão para segredos reais.

*English summary: PocketVault's academic version is being prepared and is not approved for real secrets. Report vulnerabilities privately through GitHub's "Report a vulnerability" (Security tab) or by email (see the private contact below), never in a public issue. Response times below are best effort for a one-person project; there is no bug bounty and no legal safe-harbour guarantee.*

## Como reportar uma vulnerabilidade

**Não abras uma issue pública, um pull request nem uma discussão** para vulnerabilidades. Usa um destes canais privados:

1. **Reporte privado de vulnerabilidades do GitHub** (preferido): separador *Security* do repositório → *Report a vulnerability*. A conversa fica entre ti e o proprietário, com histórico, e permite pedir um aviso de segurança (GHSA/CVE) quando houver correção. *(A funcionalidade tem de estar ativa nas definições do repositório; se o botão não aparecer, usa o email.)*
2. **Email:** `owner@example.invalid`. Assunto começado por «PocketVault segurança». Se precisares de cifrar a mensagem, pede primeiro uma chave por este endereço (ainda não há chave PGP publicada).

### O que incluir

- A versão ou o commit afetados e o componente (Desktop, Web, extensão, sincronização, instalador, workflow).
- Passos para reproduzir, o impacto que observas e um caso de teste mínimo **sem segredos**.
- Se quiseres, o nome ou pseudónimo com que queres ser creditado.

### O que nunca anexar

Cofres reais, passwords mestras, segredos TOTP ou de arranque, material de recuperação, chaves, tokens, cookies, conteúdos da área de transferência, dumps de base de dados ou de memória, nem registos decifrados. Se a prova exigir dados, cria-os sintéticos.

## Versões suportadas

Só existe suporte de segurança para o **código mais recente do ramo `main`** e para a **última versão publicada** do instalador Desktop. Não há correções retroativas para versões anteriores. A última versão de teste publicada é a `0.5.3-beta.1`, que é histórica e não representa a versão académica em preparação; esta ainda não tem instalador publicado. Versões `alpha` e ZIPs antigos não têm suporte.

## Âmbito

**Dentro do âmbito**

- A aplicação Desktop Windows (cofre local cifrado, backups, restauro, atualizações, instalador).
- O cofre Web, a conta, a administração e a API, incluindo a sincronização de registos cifrados. O PocketVault não opera hoje uma instância Web pública: reporta o que encontrares no código ou numa instância que tu próprio executes.
- A extensão do browser.
- O código-fonte, os workflows do GitHub Actions e os scripts de build e publicação deste repositório (por exemplo, segredos expostos, injeção em workflows, dependências comprometidas).
- Falhas de criptografia, de autorização entre contas, de fuga de dados no servidor, de política de segurança de conteúdo (CSP) ou de integridade dos backups.

**Fora do âmbito**

- Engenharia social, phishing e ataques físicos.
- Negação de serviço volumétrica ou testes de carga contra serviços de terceiros ou do proprietário sem acordo prévio.
- Falhas em serviços de terceiros (fornecedor de email, fornecedor de alojamento, GitHub) que não resultem de uma configuração nossa.
- Um anfitrião ou browser já comprometido, *keyloggers*, ferramentas de captura de ecrã, monitores da área de transferência ou extração privilegiada de memória: o [modelo de ameaças](docs/threat-model.md) reconhece que uma aplicação gerida não os consegue mitigar por completo.
- Relatórios automáticos sem prova de impacto (por exemplo, cabeçalhos em falta sem exploração demonstrada).
- Fraquezas já descritas como limitações conhecidas no [modelo de ameaças](docs/threat-model.md) ou no [`CHANGELOG.md`](CHANGELOG.md), salvo se mostrares um impacto maior do que o descrito.

O servidor Web guarda texto cifrado, mas pode observar metadados operacionais e pode omitir ou repetir estado cifrado válido dentro dos limites aceites pela arquitetura ([modelo de ameaças](docs/threat-model.md), [arquitetura](docs/architecture.md)).

## Prazos de resposta (melhor esforço)

Este é um projeto individual, sem equipa de segurança nem acordo de nível de serviço. Os prazos abaixo são uma intenção realista, não uma garantia:

| Etapa | Alvo |
|---|---|
| Confirmar a receção | até 7 dias |
| Primeira avaliação (aceite, pedido de mais informação ou fora do âmbito) | até 14 dias |
| Correção ou mitigação de uma falha confirmada | alvo de 90 dias; mais rápido para gravidade alta ou crítica, mais lento se exigir mudança de formato do cofre (ADR, migração e backup cifrado prévio) |
| Atualizações de estado ao reportante | pelo menos a cada 30 dias enquanto aberta |

## Divulgação coordenada

- Pedimos que não divulgues publicamente a falha antes de haver correção ou de terem passado **90 dias** desde a confirmação da receção, o que ocorrer primeiro; o prazo pode ser prorrogado por acordo mútuo se a correção exigir uma migração de dados.
- Publicamos a correção e, quando fizer sentido, um aviso de segurança (GHSA/CVE) e uma entrada no [`CHANGELOG.md`](CHANGELOG.md), creditando o reportante se este o quiser. Detalhes exploráveis só depois de a correção estar disponível.
- Não oferecemos recompensas monetárias.
- Agimos de boa-fé com quem reporta de boa-fé: testa só com contas e dados teus ou sintéticos, não acedas a dados de terceiros, não degrades serviços e pára ao primeiro sinal de acesso indevido. Esta política **não** é uma isenção jurídica formal: a redação definitiva (por exemplo, uma cláusula de porto seguro) está por rever com um jurista, juntamente com os textos legais do beta.

## Estado do produto relevante para a segurança

- As escritas Web em produção ficam desligadas até cumprir o gate de backup e restauro do ADR-0036 (backup completo da base e dos documentos, cópia cifrada fora do anfitrião e restauro comprovado numa localização limpa).
- O código próprio está sob AGPL-3.0-only; componentes de terceiros conservam as respetivas licenças e avisos (ver [`README.md`](README.md)).
- O instalador do Desktop não tem assinatura de editor (Authenticode); o Windows pode mostrar um aviso. Confirma sempre o SHA-256 publicado na página da versão antes de executar.
- Os riscos residuais conhecidos estão no [modelo de ameaças](docs/threat-model.md); as invariantes de segurança em [`docs/security-invariants.md`](docs/security-invariants.md).
