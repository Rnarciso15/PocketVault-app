# PocketVault 0.5.0 — notas de lançamento

## Antes de atualizar: o teu cofre deixa de abrir em versões anteriores

Esta versão traz o **Cofre de Documentos** — guardar ficheiros dentro do cofre, cifrados como as
passwords e as notas. Para isso, o cofre passa a usar uma organização interna nova (o
«esquema 2»).

**A partir do momento em que ativares os Documentos, este cofre deixa de poder ser aberto pelo
PocketVault 0.4.14 ou anterior.** É definitivo: não há forma de voltar atrás.

Isso acontece de duas maneiras:

- ativas os Documentos e confirmas o aviso que aparece — a atualização é feita nesse momento;
- restauras uma cópia de segurança de um cofre que já tinha Documentos.

Enquanto não fizeres nenhuma das duas, **nada muda**: o cofre continua a abrir na versão antiga
exatamente como abre hoje.

### O que fazer antes

1. **Faz uma cópia de segurança e confirma que ela existe.** Cópias de segurança → *Criar cópia
   de segurança*. Guarda-a fora da pen, se puderes.
2. **Depois de atualizares, não voltes a abrir este cofre com uma versão antiga do PocketVault.**
   Se tiveres o PocketVault noutra pen ou noutro computador, atualiza-o também.

### O que vês se tentares mesmo assim

A versão 0.4.14 recusa abrir o cofre com uma mensagem genérica — algo como «não foi possível
abrir» — **sem explicar que a causa é a versão**. Não fica danificado nem perde nada; só não
abre ali. A mensagem clara («atualiza o PocketVault») só existe a partir desta versão, e é por
isso que este aviso está aqui, no princípio, e não a meio.

---

## O que há de novo

### Cofre de Documentos

Guardar ficheiros dentro do cofre, até 250 MB cada, cifrados com uma chave própria por ficheiro.

- **Guardar, listar, exportar, substituir e apagar.** Cada operação é explícita: nada é guardado
  sem escolheres um ficheiro, nada é exportado sem escolheres um destino, nada é apagado sem
  confirmares.
- **Associar documentos a entradas.** Um documento pode pertencer a várias entradas e uma
  entrada pode ter vários documentos. Apagar uma entrada não apaga documentos.
- **Pré-visualizar imagens** sem escrever nada em disco: a imagem é decifrada em memória e a
  memória é limpa a seguir.
- **Abrir fora do PocketVault**, quando é mesmo preciso outro programa. Cria uma cópia
  temporária desencriptada na pen, avisa-te do que isso implica, e apaga-a assim que o programa
  a largar. Programas, guiões, instaladores e atalhos não são abertos por aqui — podem ser
  exportados, e é o Windows que te avisa a partir daí.

### Cópias de segurança

- O `.pvbak` de sempre continua igual, e passa a saber dizer que documentos o cofre referencia.
- **O `.pvbak` não leva os ficheiros dos documentos** — leva o cofre e a lista do que ele
  referencia. Se usas Documentos, guarda junto da cópia a pasta `data\documents\` da pen. Para
  recuperar, repõe essa pasta no sítio antes de restaurar: o restauro encontra os ficheiros e
  decifra-os todos antes de dar o cofre por bom.
- Uma cópia completa num só ficheiro, que junta as duas coisas, já existe por dentro mas ainda
  **não tem botão na aplicação**. Chega na 0.5.1.
- **Restaurar valida tudo antes de mexer no cofre atual**, incluindo decifrar cada bloco de cada
  documento. Só depois é que o cofre é substituído.
- Se faltarem documentos, o restauro **para e mostra a lista** em vez de continuar em silêncio.
  Podes restaurar parcialmente, mas é uma escolha tua — e o cofre fica marcado como incompleto
  até isso ser resolvido.
- **Restaurar uma cópia antiga apaga os documentos que guardaste depois dela.** É perguntado
  antes, com a contagem, e depois é dito quantos saíram. Não há como os recuperar: os dados que
  diziam o nome e o tipo de cada um desapareceram com a cópia que voltou. Se houver algum que
  interesse guardar, exporta-o antes de restaurar.

### Notas, atalhos e área de transferência

- **Notas cifradas** em Markdown, com blocos de código.
- **Página de atalhos** de teclado.
- **Tempo de vida da área de transferência** configurável.

### Windows

- **Integração opcional com o menu Iniciar**, por computador, explícita e reversível. Num
  computador novo não é criado nada até responderes.

---

## Notas

- Um cofre criado de raiz por esta versão continua a ser um cofre «esquema 1» enquanto não
  ativares os Documentos, e abre em versões anteriores.
- Criar um cofre demora alguns segundos: a proteção da Master Password é deliberadamente cara de
  calcular. A aplicação mostra «A criar cofre…» enquanto isso acontece.
