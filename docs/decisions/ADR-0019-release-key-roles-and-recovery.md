# ADR-0019: Papéis das chaves de assinatura, e uma chave de recuperação

Status: Aceite. Papéis implementados; chave de recuperação decidida e **por provisionar**.

> **Nota de 2026-10-01 (ADR-0037):** o Creator, que validava estas chaves, foi removido do projeto (Fase 1). O que fica de pé é só a política de papéis e de recuperação das chaves de assinatura de releases; nada hoje verifica a assinatura de um ficheiro instalado. O que fazer com as chaves (guardar, rodar ou retirar) está por decidir; ver `docs/overview.md`.

## Contexto

A chave operacional `pocketvault-release-2026-09` é não exportável e vive numa só máquina. Isso
protege-a de acabar num backup ou num *secret* de CI, e tem um preço: perder a máquina é perder a
capacidade de assinar atualizações. A recuperação seria uma rotação, cujo primeiro passo é
distribuir manualmente um Creator que já confie na chave nova — ou seja, refazer o bootstrap em
todas as instalações.

A pergunta é se uma segunda chave, guardada offline e usada só em desastre, encaixa no que já
existe.

## O que a análise encontrou primeiro

O `PinnedDistributionTrustStore` **servia dois propósitos que ninguém tinha separado**:

1. verificar o `PocketVault.distribution.json` das instalações que já existem nas pens;
2. aceitar uma atualização nova do próprio Creator.

Um `Dictionary<keyId, chave pública>` responde à pergunta «reconheces isto?» e não à pergunta
«isto pode assinar o quê?». Consequência concreta e independente da recuperação: a chave reformada
`pocketvault-release-2026-01` — cuja privada continua nesta máquina — **podia assinar uma
atualização nova do Creator e seria aceite**. Reformar uma chave não lhe tirava nada.

Isto tinha de ser resolvido antes de acrescentar uma terceira chave, senão a chave de recuperação
entraria num conjunto onde ser reconhecido já significava poder tudo.

## Decisão

### Papéis explícitos

`SigningKeyRole` com três valores, e `IManifestSignatureVerifier.RoleOf(keyId)`:

| Papel | Verifica o que já assinou | Assina releases novas | Onde vive a privada |
|---|:---:|:---:|---|
| **Operational** | sim | sim | `Cert:\CurrentUser\My`, não exportável |
| **Legacy** | sim | **não** | onde estiver; já não interessa |
| **Recovery** | sim | sim | offline, cifrada, **nunca instalada** |

O validador de releases do Creator passa a recusar uma chave `Legacy` **depois** de a reconhecer e
antes de verificar a assinatura. A verificação de distribuições instaladas não muda: continua a
aceitar a chave reformada, porque as pens que já existem trazem manifestos assinados por ela e
recusá-los transformaria uma rotação numa reinstalação forçada.

### A chave de recuperação encaixa sem tocar no formato

Não precisa de campo novo no manifesto, nem de alteração no esquema, nem na forma canónica, nem na
assinatura. O `keyId` já lá está e o papel é derivado dele pelo Creator. Uma release de recuperação
é, no fio, indistinguível de uma normal — e isso é bom: nada de novo para verificar, nada de novo
para falhar.

A entrada existe mas está vazia (`RecoveryReleasePublicKey = ""`) e o conjunto só a inclui quando
for preenchida. Enquanto isso, `RoleOf` devolve `null` e `HasTrustedKey` devolve falso: não há
entrada por preencher em que se possa confiar por acidente.

### O que a impede de ser usada por engano

Três recusas na ferramenta, correspondendo a três enganos diferentes:

- chave que o Creator não conhece → recusa;
- chave reformada → recusa;
- chave de recuperação → recusa, a menos que venha `--recovery-release sei-que-esta-e-a-chave-de-recuperacao`.

A confirmação é uma frase e não uma flag booleana de propósito. Uma flag protege contra distração;
contra copiar um comando antigo não protege nada, porque a flag vem colada ao comando. A frase não
está em nenhum comando que se repita.

A verificação corre **duas vezes** — ao construir e ao assinar — porque assinar é uma invocação
separada, muitas vezes noutro dia, e é aí que a chave é de facto usada.

O `--check-key` mostra o papel de cada chave e avisa em maiúsculas se encontrar a chave de
recuperação instalada nesta máquina: se estiver aqui, perde-se com a máquina, e a razão de existir
desaparece sem que nada o assinale.

## Consequências

**A chave de recuperação tem exatamente o mesmo poder que a operacional.** Não podia ser de outra
forma: se fosse mais fraca não conseguiria fazer aquilo para que existe. O que se ganha é deixar
de haver o cenário «a máquina morreu, refaz o bootstrap em todo o lado»; o que se perde é passar a
haver um envelope algures que, se for roubado, assina o que quiser.

Essa é a troca, e é uma troca real. É defensável porque o envelope está offline e cifrado, e
porque o uso é deliberado — mas não é gratuita, e não deve ser apresentada como tal.

**Não há revogação online.** Se a chave de recuperação for comprometida, a única resposta é
publicar uma versão que a retire do conjunto, assinada com a operacional. Quem não atualizar
continua a aceitar o que ela assinar. É a mesma limitação que já existe para a operacional, e vem
de uma escolha deliberada: um Creator que precisasse de contactar um servidor para saber em que
chaves pode confiar deixaria de funcionar offline.

**A cerimónia tem um momento fraco.** A privada tem de ser gerada algures. O ideal é uma máquina
que não seja esta, e o mínimo aceitável é gerá-la, cifrá-la, escrevê-la em suporte offline e
destruir tudo o que ficou no disco. Não há forma de a gerar sem que exista em memória em algum
momento; dizer o contrário seria falso.

**Se a chave de recuperação nunca for provisionada, nada disto muda o comportamento.** Os papéis
valem por si — já corrigiram a chave reformada poder assinar — e a entrada vazia não faz nada.

## Alternativas consideradas

**Não ter chave de recuperação.** É o estado atual. Simples, e o desastre custa um bootstrap
manual. Defensável enquanto houver poucas instalações; deixa de o ser quando forem muitas ou não
forem todas do próprio autor.

**Chave operacional exportável, com `.pfx` offline.** Uma chave só, com cópia. Troca o cenário
«máquina morre, fim da linha» por «o `.pfx` está algures» — mas sem separar os papéis: o mesmo
material que assina todos os dias é o que está guardado. A chave de recuperação é a mesma ideia
com uma diferença que importa: o que está guardado **não é** o que se usa todos os dias, portanto
não anda a ser copiado para lado nenhum durante o trabalho normal.

**Duas chaves operacionais, ambas instaladas.** Não resolve nada: perdem-se as duas com a máquina.

**Limitar por assinatura o que uma release de recuperação pode conter.** Atraente e sem conteúdo:
o manifesto descreve ficheiros e hashes, não intenções. Não há nada nele que permita afirmar «esta
release só introduz uma chave nova». A restrição teria de ser uma convenção, e uma convenção não é
uma restrição.

## Decidido em 2026-09-09

1. **Provisionar a chave de recuperação.** A cerimónia concreta está em
   [recovery-key-ceremony.md](../recovery-key-ceremony.md) e ainda não foi corrida.
2. **A privada fica offline e cifrada, fora desta máquina** — fora de repositórios, de CI e de
   qualquer pasta sincronizada. Onde exatamente vive o suporte é a única parte deste sistema que
   não deve estar escrita neste repositório.
3. **A interface identifica uma atualização de recuperação**, com título próprio e um aviso a
   dizer o que significa. Implementado: uma release de recuperação é indistinguível de uma normal
   no fio, portanto a interface é o único sítio onde a diferença pode aparecer — e uma atualização
   fora do normal deve parecer fora do normal.
