---
id: PVH-ARTICLE-0009
title: Criar e restaurar uma cópia de segurança
slug: cofre-local/criar-e-restaurar-copia-de-seguranca
description: Tutorial com um cofre de teste para criar um backup no Desktop, perceber onde fica e ensaiar o restauro sem tocar em dados reais.
category: cofre-local
subcategory: copias-de-seguranca
tags: [tutorial, backup, restauro, recuperação]
keywords: [criar backup, restaurar backup, cópia de segurança]
synonyms: [backup do cofre, restaurar cofre]
intent: criar uma cópia do cofre e ensaiar o restauro num cofre de teste
type: tutorial
locale: pt-PT
platforms: [Windows Desktop]
plans: []
feature_status: IMPLEMENTADO_E_VALIDADO
product_version: "estado de 2026-12-16 (ramo integracao-ux-2026-12-05): backup completo, cópia externa, apagar backups e exportação em CSV"
status: published
reviewed: 2026-12-16
sources:
  - path: src/PocketVault.App/Views/BackupsView.xaml
    evidence: página «Backups», botão «Criar backup», painel de progresso com «Cancelar», cartão «Onde estão», lista e botão «Restaurar…»
  - path: src/PocketVault.App/Presentation/BackupsViewModel.cs
    evidence: confirmação «Restaurar», pedido de palavra-passe, verificação, avisos sobre documentos e mensagens de resultado
  - path: src/PocketVault.App/Presentation/BackupsViewModel.Presentation.cs
    evidence: criação do backup completo, pergunta para backups grandes, progresso, aviso de documentos em falta e tipo de cada linha da lista
  - path: docs/full-backup-button-2026-11-11.md
    evidence: decisão de ligar o backup completo ao botão (ADR-0068), retenção e tratamento de erros
  - path: src/PocketVault.App/Presentation/BackupsViewModel.Presentation.cs
    evidence: textos «Último backup», «Ainda não há backups» e marca «guardado antes de um restauro»
  - path: src/PocketVault.App/Views/MasterPasswordPrompt.xaml
    evidence: diálogo «Palavra-passe principal», «Confirma para continuar», botões «Cancelar» e «Continuar»
  - path: docs/decisions/ADR-0106-exportacao-de-palavras-passe-e-janela-preta-em-partilhas-2026-12-12.md
    evidence: exportação em CSV não cifrado, com aviso e nova palavra-passe principal; formato name,url,username,password,note
  - path: docs/full-backup-design.md
    evidence: desenho do contentor de backup completo (entradas, notas, metadados e conteúdo dos documentos)
related: [PVH-ARTICLE-0002, PVH-ARTICLE-0005]
prerequisites: [PocketVault Desktop com um cofre de teste e uma entrada fictícia; não ensaiar o restauro no cofre principal]
limitations: [textos lidos no código e não numa instalação; a cópia vive no mesmo computador por omissão; o comportamento do backup completo foi ensaiado em testes automáticos com dados sintéticos, não numa instalação real]
changes: ["2026-12-16: cópia fora do computador (pen), apagar backups, exportação em CSV não cifrado; capturas antigas retiradas por mostrarem a página anterior", "2026-11-10: novo tutorial com os nomes exatos de ecrãs e botões do código da master", "2026-11-11: «Criar backup» passa a criar o backup completo, com os documentos (ADR-0068); progresso, cancelamento, aviso de tamanho e tipo na lista"]
---

> **Estado da verificação.** Texto escrito a partir do código da aplicação e de ensaios locais com dados sintéticos. Ainda não foi ensaiado num Windows limpo nem no serviço alojado: confirma sempre o que vês no ecrã.

## Objetivo

Criar uma cópia de segurança de um cofre de teste, perceber onde ela fica e ensaiar o restauro, para saberes o que acontece antes de precisares dele a sério.

## Disponibilidade

Descrição lida no código da `master`, sem instalação concreta. Os nomes dos botões e das mensagens têm de ser confirmados na versão que usares.

> **Aviso.** Faz este ensaio com um cofre descartável. O restauro substitui os dados atuais do cofre pelos da cópia. Não o experimentes no cofre principal.

## Pré-requisitos

- Um cofre de teste aberto, com pelo menos uma entrada fictícia (ver [Criar o primeiro cofre e guardar uma entrada](../comecar/criar-cofre-de-teste.md)).
- A palavra-passe principal desse cofre de teste: o restauro volta a pedi-la.

## Passos: criar o backup

1. No menu lateral, grupo **FERRAMENTAS**, escolhe **Backups**. A página mostra o título «Backups» e, se ainda não houver nenhum, «Ainda não há backups» e «Cria o primeiro: fica guardado neste computador, cifrado.»
2. Prime **Criar backup**. O backup que o botão cria é sempre **completo**: leva palavras-passe, notas, definições e os ficheiros dos Documentos, tudo cifrado. Se o cofre ainda não tiver documentos, o backup leva só a base de dados, mas continua a ser do tipo completo.
   - Se o backup for grande (o código pergunta a partir de cerca de 512 MB), aparece «Criar um backup grande?» com o tamanho estimado e o número de documentos. Podes confirmar com **Criar backup** ou desistir; desistir não cria nada («Backup não criado.»).
3. Enquanto trabalha, o botão mostra «A criar backup…» e aparece um painel com «A criar o backup…» e uma percentagem, uma barra de progresso e o botão **Cancelar**. Cancelar não deixa nenhum ficheiro a meio e não altera o cofre («Criação da cópia cancelada.»). Bloquear o cofre durante o backup também o interrompe.
4. Quando terminar, o estado mostra «✓ Backup completo criado» com o tamanho e o número de documentos, e o topo da página passa a «Último backup» com o tempo decorrido.
5. Em **Backups neste computador** aparece a nova linha, com a data por extenso, o tipo («Completo»), o tamanho e a marca «a mais recente». Os backups mais antigos, feitos antes desta alteração, e os que o PocketVault faz sozinho antes de importar ou restaurar aparecem como «Só a base de dados».
6. Lê o cartão **Onde estão**: indica a pasta dos backups. O texto diz que ficam «Neste computador, na pasta de dados do PocketVault» e avisa: «Se perderes o computador, perdes também estes backups: copia-os de vez em quando para outro sítio.»

O cartão acrescenta que cada backup novo «leva palavras-passe, notas, definições e os ficheiros dos Documentos, tudo cifrado», que os mais antigos marcados «Só a base de dados» não levam os documentos, e estima quanto espaço ocupa um backup novo.

Se algum ficheiro de documento já não existir no disco, o backup é feito na mesma, sem esse ficheiro, e a página mostra o aviso «Alguns documentos ficaram de fora» com a contagem (nunca os nomes).

O PocketVault guarda automaticamente os backups completos mais recentes (os dez últimos, um por dia nos últimos cinco dias e um por semana nas últimas quatro semanas) e apaga os mais antigos. Com documentos grandes isto pode ocupar bastante espaço; o tamanho de um backup novo vem indicado no cartão **Onde estão**.

## Copiar o backup para fora do computador (pen ou disco externo)

Um backup só no mesmo computador não te protege se o computador se perder. Na página **Backups**, o cartão **Cópia fora deste computador** guarda uma cópia cifrada numa unidade externa:

1. Liga a pen ou o disco externo.
2. Prime **Escolher pasta…** e seleciona uma pasta da unidade. O PocketVault lembra-se da pasta.
3. Prime **Criar cópia externa**. É criado um backup completo (com os documentos) nessa pasta. Se o PocketVault indicar «A unidade escolhida não está disponível. Liga-a ou escolhe outra pasta.», liga a unidade ou escolhe outra pasta; se não houver espaço, diz quanto é preciso.
4. Ejeta a unidade com segurança. Guarda-a num sítio seguro: a cópia é cifrada, mas continua a ser uma cópia do cofre.

Para levar o cofre para outro computador com esta cópia, ver [Instalar o PocketVault e levar o cofre para outro computador](../comecar/instalar-e-levar-o-cofre.md).

## Apagar backups antigos

Em **Backups neste computador**, o botão **Apagar…** (aparece com o rato ou o foco por cima da linha, como **Restaurar…**) pergunta «Apagar o backup de» seguido da data. Confirma com **Apagar**: «Este backup é apagado deste computador e não pode ser recuperado. O cofre e os outros backups não são alterados.» Só apaga ficheiros de backup (`.pvbak` e `.pvbak-full`) da pasta de backups do PocketVault; nunca o cofre.

## Exportar as palavras-passe para outro gestor (CSV)

O cartão **Exportar para outro gestor** cria um ficheiro **CSV não cifrado** com as palavras-passe (colunas `name,url,username,password,note`), para importares noutro gestor. **Não é um backup**: quem abrir o ficheiro lê todas as tuas palavras-passe.

1. Prime **Exportar…** e lê o aviso «Exportar as palavras-passe?». Escolhe **Continuar**.
2. Escreve outra vez a **palavra-passe principal** (o PocketVault confirma-a antes de exportar).
3. Escolhe onde guardar o ficheiro. Nem o caminho nem o conteúdo ficam registados.
4. Depois de importares no outro gestor, **apaga o CSV**: «O ficheiro não está cifrado: apaga-o depois de importar.» Só entram palavras-passe; notas e documentos ficam de fora.

## Passos: restaurar a cópia (só no cofre de teste)

1. Altera o cofre de teste para teres uma diferença visível, por exemplo acrescenta uma palavra-passe fictícia nova.
2. Em **Backups**, passa o rato sobre a linha do backup (ou foca-a com o teclado). O botão **Restaurar…** só aparece nessa linha com o rato ou o foco por cima. Prime-o.
3. O PocketVault pergunta «Restaurar o backup de» seguido da data. Explica que «O cofre é bloqueado e os dados atuais são substituídos por este backup. Antes, o PocketVault guarda um backup do estado atual.» O foco começa em **Cancelar**. Para continuar, prime **Restaurar**.
4. Abre-se o diálogo **Palavra-passe principal** («Confirma para continuar») com o texto: «Para restaurar «nome do ficheiro» é preciso a Master Password do cofre que está nessa cópia.» Introduz a palavra-passe do cofre de teste e prime **Continuar**. A palavra-passe pedida é a do cofre que está na cópia, e o texto do diálogo chama-lhe «Master Password» embora o ecrã de entrada lhe chame «Palavra-passe principal».
5. O estado mostra o progresso: «A verificar a cópia de segurança...» e depois «A preparar o restauro...» com uma percentagem.
6. Podem aparecer perguntas extra, se houver diferenças em documentos:
   - **Restaurar apaga documentos mais recentes?** Aparece se o cofre atual tem documentos que a cópia não tem; o botão é **Restaurar mesmo assim**. O texto avisa que apagar é definitivo.
   - **Restaurar sem os documentos em falta?** Aparece se a cópia refere documentos que não se conseguem recuperar; o botão é **Restaurar parcialmente** e o cofre fica marcado como incompleto até isso ser resolvido.
7. O cofre bloqueia-se e é substituído. No fim, o estado diz «✓ Cópia restaurada. Desbloqueia novamente o cofre.»
8. Abre o cofre com a palavra-passe principal (ecrã **Abrir cofre**).

## Resultado e verificação

- A entrada fictícia acrescentada no passo 1 já não deve existir, e as que existiam quando criaste o backup devem estar lá.
- Em **Backups** aparece também uma linha marcada «guardado antes de um restauro»: é o backup do estado anterior que o PocketVault fez antes de substituir os dados.

## Se algo correr mal

- «Restauro cancelado.» ou «Restauro cancelado. Nada foi alterado.»: desististe em algum passo; o cofre anterior ficou onde estava.
- «A Master Password não abre o cofre desta cópia.»: a palavra-passe introduzida não é a do cofre que está no backup.
- «Esta cópia de segurança está danificada e não pode ser restaurada. O cofre atual não foi alterado.»
- «Não foi possível criar o backup.» com a dica «Confirma que há espaço livre e permissões na pasta de backups, e tenta outra vez.»
- Se o disco não tiver espaço para o backup completo, o PocketVault recusa antes de começar a escrever e diz quanto espaço é preciso e quanto há; liberta espaço ou apaga backups antigos e tenta outra vez.
- «Não foi possível ler a pasta dos backups. O cofre não foi alterado.», com a ligação **Tentar outra vez**.

## Limitações

- O backup está no mesmo computador que o cofre. Para proteger contra perda do computador, copia a pasta de backups para outro local controlado por ti. Um backup é um ficheiro cifrado, mas continua a pedir a palavra-passe principal do cofre que o criou.
- Uma cópia não substitui a palavra-passe principal nem o kit de recuperação: sem elas, não abres o que está dentro.
- Não envies o backup nem a pasta de dados ao suporte; ver [Pedir ajuda sem partilhar segredos](../seguranca/pedir-ajuda-sem-partilhar-segredos.md).

## O que ainda não foi ensaiado

- **O que a cópia inclui em documentos.** Testes automáticos com dados sintéticos mostram que o botão cria um backup completo e que o restauro numa pasta de dados limpa recupera entradas, notas, metadados e o conteúdo dos documentos. Ainda não foi ensaiado numa instalação real, com um cofre com muitos documentos grandes, nem num disco quase cheio ou numa pen USB; confirma os textos do painel de progresso e da pergunta para backups grandes na versão que usares.
- **Restaurar a partir de um backup anterior a esta alteração.** Um backup «Só a base de dados» refere os documentos, mas não os traz: se os ficheiros já não existirem neste computador, o restauro avisa e só avança parcialmente com a tua confirmação.
- Se o botão **Restaurar…** continua visível apenas ao passar o rato ou com o foco (como o código indica) numa instalação real, e como isso se comporta com leitores de ecrã.
- Quantos backups ficam guardados: o código fala de uma retenção que mantém a lista abaixo de vinte linhas, mas o artigo não afirma um número.
- O restauro de uma cópia vinda de outro computador (por exemplo, de uma pen) não foi ensaiado de ponta a ponta: o caminho descrito em [Instalar o PocketVault e levar o cofre para outro computador](../comecar/instalar-e-levar-o-cofre.md) segue o código, não um ensaio real.
- Os ecrãs desta página mudaram (cartões de cópia externa e exportação, botão Apagar…): as capturas antigas foram retiradas até haver captura nova da versão atual.

## Artigos relacionados

- [Cópias de segurança locais: o que deves saber](backup-local-conceito.md)
- [Cópia de segurança e sincronização: o que muda?](copia-de-seguranca-e-sincronizacao.md)
- [Criar o primeiro cofre e guardar uma entrada](../comecar/criar-cofre-de-teste.md)
- [Instalar o PocketVault e levar o cofre para outro computador](../comecar/instalar-e-levar-o-cofre.md)
