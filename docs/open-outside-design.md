# Abrir fora — desenho e modelo de ameaça

Passo 8 do cofre de documentos. **Decisões fechadas e implementado** (§11).

Esta é a única operação do PocketVault que materializa texto em claro sem o utilizador escolher
onde. Tudo o resto ou fica dentro do cofre, ou é uma exportação para um sítio que ele indicou. Por
isso vale a pena dizer, antes de mais, o que ela **não** consegue prometer.

## 1. O que não se consegue garantir

| | Porquê |
|---|---|
| Apagar fisicamente os bytes | Numa pen exFAT ou num SSD com *wear levelling*, apagar um ficheiro não sobrescreve nada; e sobrescrever também não, porque o controlador escreve noutro bloco |
| Impedir cópias do programa externo | Um leitor de PDF pode fazer cópia de trabalho, autosave, ou histórico próprio |
| Impedir a entrada em «ficheiros recentes» | Muitos programas chamam `SHAddToRecentDocs` sozinhos |
| Impedir miniaturas | Se alguma coisa mostrar a pasta no Explorador, a miniatura vai para `thumbcache_*.db` |
| Impedir a leitura pelo antivírus | Vai ler, e alguns enviam amostras para a nuvem |

O aviso tem de dizer isto por palavras. Não «pode deixar rastos»: **«o Windows e o programa que
abrir o ficheiro podem guardar cópias, e o PocketVault não as consegue apagar»**.

## 2. Onde criar o ficheiro — a decisão que carrega o resto

Duas hipóteses sérias, e nenhuma é confortável.

| | Na pen, `data/.open/<aleatório>/` | Na máquina, `%LocalAppData%\PocketVault\open\` |
|---|---|---|
| Resíduo depois de um crash | Fica na pen | Fica no computador |
| Quem o pode vir a limpar | O PocketVault, na próxima vez que a pen for usada — **em qualquer computador** | Só o PocketVault, **nesse computador**, se lá voltar a correr |
| Num computador emprestado | Não fica nada quando a pen sai | Fica, e o utilizador nunca mais lá volta |
| Se a pen se perder | Um documento em claro ao lado do cofre | Nada |
| Permissões | **Nenhumas** — exFAT não tem ACLs | DACL só para o utilizador atual |
| Velocidade | 26,6 MB/s | Velocidade do disco interno |
| Indexação do Windows | Unidades removíveis não são indexadas por omissão | `%LocalAppData%` também não é |

**Recomendo a pen**, e o argumento que decide é a linha da limpeza. Um resíduo na máquina só
desaparece se o PocketVault voltar a correr *nessa* máquina — e o PocketVault existe precisamente
para ser usado em máquinas onde não se volta. Um resíduo na pen é varrido na abertura seguinte,
seja onde for.

O preço é real e é preciso dizê-lo: **na pen não há permissões**, e se a pen se perder com um
`.open/` por limpar, esse documento vai em claro. Mitiga-se com a agressividade da limpeza (§5),
não se elimina.

Se preferires o contrário, a alternativa está desenhada e muda três linhas de código — mas troca
uma exposição que se limpa sozinha por uma que fica.

## 3. Nome do ficheiro

**Pasta com nome aleatório, ficheiro com o nome original.**

```
data/.open/7f3a…c1/contrato-arrendamento.pdf
```

O nome original porque é o que o programa externo mostra na barra de título e o que aparece se o
utilizador fizer «Guardar como» — um `a7f3c1.tmp` torna o ficheiro irreconhecível e transforma
uma operação simples num quebra-cabeças. A pasta aleatória porque resolve colisões, isola cada
abertura, e faz da limpeza um `Directory.Delete` em vez de uma correspondência de nomes.

**O custo é o nome.** Se o programa registar o ficheiro nos recentes, fica lá `contrato-
arrendamento.pdf` — e um nome pode ser tão revelador como o conteúdo. Está no aviso.

## 4. Permissões

Em NTFS, a pasta é criada com um DACL explícito: herança desligada, uma única ACE para o
utilizador atual, e mais nada. Não vale a pena excluir os Administradores — quem é administrador
toma posse — e fingir o contrário seria pior do que não fazer nada.

Em exFAT não há ACLs. A pasta é criada com `Hidden`+`System`, como `data/` já é, o que impede o
Explorador de a mostrar por acidente e reduz a hipótese de miniatura. Não é uma permissão; é uma
cortina, e como cortina está documentada.

`FileOptions.DeleteOnClose` **não serve**: só apaga quando o *nosso* handle fecha, e o programa
externo precisa de abrir o ficheiro. Manter o handle aberto com `FILE_SHARE_DELETE` funcionaria
apenas com programas que também abram assim, o que quase nenhum faz.

## 5. Limpeza — e porque não se espera pelo processo

**`Process.Start` não diz quando o programa acaba.** Com `UseShellExecute=true`, o shell
frequentemente entrega o ficheiro a uma instância que já corre e o processo devolvido termina de
imediato. Esperar por `Exited` apagaria o ficheiro debaixo dos pés do utilizador, com o documento
ainda aberto — é um erro clássico e daria a impressão de estar bem feito.

A limpeza é por **tentativa repetida**, e o sinal de sucesso é o próprio sistema de ficheiros:
enquanto o programa tiver o ficheiro aberto, o `Delete` falha; quando fechar, passa.

```
no arranque da aplicação  → varre tudo
ao desbloquear            → varre tudo, de qualquer idade
ao bloquear               → tenta apagar tudo
ao entrar na página       → tenta apagar tudo
antes de cada abertura    → varre, para que uma nova nunca conviva com resíduos de outra
«Tentar limpar agora»     → à ordem, quando o utilizador fechar o programa
```

Não há temporizador periódico. Tocar na pen de trinta em trinta segundos para tentar apagar um
ficheiro que o utilizador ainda está a ler custa acessos a um suporte lento e não adianta o
momento em que o programa o larga — que é o único que decide. Os gatilhos acima cobrem todos os
caminhos por onde alguém volta a olhar para o cofre, e o botão cobre o resto.

O varrimento ao desbloquear é o que fecha o crash e o reboot: **tudo o que estiver em `.open/` é
descartável por construção**, portanto não há decisão a tomar sobre o que apagar. Não há limite de
idade, e não há estado a persistir — a pasta *é* o estado.

## 6. O programa fica aberto muito tempo

O ficheiro vive enquanto ele o tiver. Não se mata o processo do utilizador.

O que se faz é **mostrá-lo**: enquanto houver aberturas por limpar, a página de documentos tem um
aviso com a contagem e a lista, e um botão «Tentar limpar agora». Um documento em claro esquecido
na pen é uma coisa a saber, não uma coisa a esconder.

Ao bloquear o cofre com aberturas pendentes, o aviso di-lo antes de bloquear: bloquear não faz o
ficheiro desaparecer, e deixar o utilizador com essa ideia seria pior do que não avisar.

## 7. Crash e reboot

Nem um nem outro apagam o que quer que seja, e nenhum dos dois precisa de tratamento próprio: o
varrimento do arranque e do desbloqueio apanha os dois casos pela mesma via. É a mesma disciplina
do `.pvdoc.partial` e da pasta `.restore-…` — o que sobra de uma operação interrompida tem um
sítio próprio, e esse sítio é varrido inteiro.

Na pen isto funciona em qualquer computador. Era este o argumento do §2.

## 8. Executáveis — recusar

Um cofre de documentos que faz `ShellExecute` a tudo o que tem lá dentro é um lançador de malware
com um cadeado à porta. **Abrir fora recusa** extensões executáveis:

Cinco categorias, em `ShellExecutePolicy`:

| Categoria | Exemplos |
|---|---|
| Executáveis | `.exe` `.com` `.scr` `.pif` `.dll` `.ocx` `.sys` `.efi` |
| Guiões | `.bat` `.cmd` `.ps1` `.vbs` `.js` `.wsf` `.hta` `.jar` `.py` `.sh` |
| Instaladores | `.msi` `.msp` `.mst` `.msix` `.appx` |
| Atalhos | `.lnk` `.url` `.website` `.scf` |
| Carga sobre o sistema | `.reg` `.msc` `.cpl` `.inf` `.chm` `.settingcontent-ms` |

Um ficheiro **sem extensão conhecida** também é recusado: sem ela o shell não sabe o que fazer, e
adivinhar por ele seria decidir em nome do sistema operativo numa matéria em que ele é a
autoridade.

A classificação usa a **última** extensão. `relatorio.pdf.exe` é um `.exe`, e é precisamente esse
o disfarce que a verificação existe para não deixar passar.

A recusa oferece exportar em vez disso: quem quiser mesmo correr aquilo exporta-o, vê-o na pasta,
e decide com o Windows a avisá-lo — que é o caminho onde as proteções do sistema operativo estão.

A lista é por extensão e não por tipo declarado, porque é a extensão que o shell usa para decidir
o que fazer.

## 9. Duas ações, e não uma

**Sim, `Abrir cópia temporária` deve ser separado de `Exportar`.** Não é arrumação de menu: são
intenções e resíduos diferentes.

| | Exportar | Abrir cópia temporária |
|---|---|---|
| O que o utilizador quer | ficar com o ficheiro | ver o ficheiro agora |
| Onde fica | onde ele escolher | onde o PocketVault decidir |
| Quem o gere depois | ele | o PocketVault, enquanto puder |
| Quando desaparece | nunca, é dele | assim que o programa largar |

Juntar as duas obrigaria a escolher um dos dois erros: ou a exportação passava a apagar ficheiros
do utilizador, ou a abertura deixava ficheiros que ele tem de andar a caçar. E o diálogo de
`Abrir fora` deve oferecer `Exportar…` como alternativa, para que a saída controlada esteja à
vista de quem hesitar.

## 10. O aviso, tal como deve aparecer

> **Abrir «contrato-arrendamento.pdf» fora do PocketVault?**
>
> O documento é desencriptado para um ficheiro temporário na pen, e aberto no programa que o
> Windows escolher.
>
> - O programa que o abrir, e o próprio Windows, podem guardar cópias, entradas em «ficheiros
>   recentes», miniaturas ou índices.
> - O PocketVault apaga o ficheiro temporário assim que o programa o largar, **mas não consegue
>   garantir que os bytes deixam de existir no dispositivo**.
> - Se o PocketVault fechar antes disso, o ficheiro é apagado na próxima abertura do cofre.
>
> `Cancelar` · `Exportar em vez disso...` · `Abrir cópia temporária`

Três botões, e o perigoso não é o predefinido. O do meio existe porque é a resposta certa para
metade das pessoas que chegam aqui.

## 11. As decisões, fechadas

1. **Na pen**, `data/.open/<id-aleatório>/`. O argumento foi a limpeza num computador
   emprestado; o preço aceite é a ausência de ACLs em exFAT.
2. **Nome original** dentro da pasta sorteada. O preço aceite é o nome poder ficar nos recentes.
3. **Sem «não voltar a perguntar».** O aviso aparece sempre.

A ocultação `Hidden`+`System` de `.open/` é **arrumação visual e não um controlo de segurança**,
e está assim escrita no código para ninguém a confundir com uma proteção.
