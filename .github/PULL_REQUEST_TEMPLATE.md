## Objetivo

Descrever a mudança e ligar a issue (`Closes #N`). Uma alteração por PR.

## Decisões e continuidade

- [ ] Consultei `docs/product.md`, `docs/estado-atual.md` e os ADR aplicáveis em `docs/decisions/`.
- [ ] Atualizei a documentação, os ADR e o `CHANGELOG.md` aplicáveis.
- [ ] Se toca em criptografia, formato do cofre, rede ou dependências: há ADR/registo em `docs/dependencies.md` e backup cifrado prévio na migração.

## Verificações

Indicar os comandos realmente executados e o resultado (build `-m:1`, testes .NET, `npm test`, CI). Usar apenas dados sintéticos. Não incluir cofres, credenciais ou logs sensíveis.

## O que não foi verificado

Listar o que ficou por testar (ecrã real, leitor de ecrã, SQL Server real, instalação limpa, etc.). «Nada» só se for verdade.

## Riscos e reversão

O que pode correr mal e como se reverte.

## Antes de fundir

- [ ] `CI` e `Security checks` verdes.
- [ ] Sem segredos, dados pessoais nem caminhos locais no diff.
- [ ] Preservei atribuições legítimas e divulgações obrigatórias.
- [ ] Nada publicado, enviado ou cobrado por esta alteração sem confirmação do proprietário.
