// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
// Gera docs/academic/relatorio/capitulos/13-anexos.md a partir dos documentos do repositório (ADRs, diário, índice de
// evidências, matriz de variáveis). Os extratos são determinísticos; o glossário e as siglas são texto fixo abaixo.
// Uso: node gerar-anexos.mjs
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const read = (p) => fs.readFileSync(path.join(root, p), 'utf8');
const clean = (s, max = 170) => {
  let t = String(s).replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').replace(/[`*]/g, '').replace(/\|/g, '/').replace(/\s+/g, ' ').trim();
  if (t.length > max) { t = t.slice(0, max); t = t.slice(0, Math.max(t.lastIndexOf(' '), 40)).replace(/[,;:(\s]+$/, '') + '…'; }
  return t;
};
const out = [];

out.push('# Anexo A. Quadro de decisões de arquitetura (ADR)', '',
  'Lista dos ficheiros do diretório de decisões do repositório (`docs/decisions/`), com o número e o assunto, extraídos automaticamente do título de cada documento. A numeração tem repetições históricas (vários ficheiros com o mesmo número, de ramos paralelos); por isso a coluna «Ficheiro» identifica cada documento sem ambiguidade. O estado e a precedência de cada decisão devem ser confirmados no próprio ADR: uma decisão posterior prevalece apenas nos pontos que declara substituir.', '');
const dec = fs.readdirSync(path.join(root, 'docs/decisions')).filter(f => f.endsWith('.md') && f !== 'README.md').sort();
out.push('**Quadro:** Decisões de arquitetura e de produto registadas no repositório', '', '| N.º | Assunto | Ficheiro |', '|---|---|---|');
for (const f of dec) {
  const head = read(`docs/decisions/${f}`).split(/\r?\n/).find(l => l.startsWith('# ')) ?? f;
  const m = head.match(/^#\s*(?:ADR[- ]?)?([0-9]{4}(?:\.[0-9])?|B2[.\d-]*)?\s*[—–:-]?\s*(.*)$/i);
  const num = m?.[1] ?? (f.match(/^(?:ADR-)?(\d{4})/)?.[1] ?? '—');
  out.push(`| ${num} | ${clean(m?.[2] || head.replace(/^#\s*/, ''), 150)} | \`${f.length > 60 ? f.slice(0, 57) + '…' : f}\` |`);
}
out.push('', `*Fonte: diretório \`docs/decisions/\` (${dec.length} ficheiros).*`, '');

// Anexo B — diário
out.push('# Anexo B. Resumo do diário de desenvolvimento', '',
  'Entradas do diário de desenvolvimento (`docs/academic/development-diary.md`), por ordem do ficheiro, com a data indicada na própria entrada. Quando a entrada não traz data no título nem nas linhas seguintes, indica-se «n/d»: a data não foi inventada. As datas dos *commits* são metadados do Git e não provam a data de uma ideia.', '');
const diary = read('docs/academic/development-diary.md').split(/\r?\n/);
out.push('**Quadro:** Entradas do diário de desenvolvimento', '', '| Entrada | Assunto | Data |', '|---|---|---|');
for (let i = 0; i < diary.length; i++) {
  const m = diary[i].match(/^## (DEV-2026-[0-9X]+|[0-9]{4}-[0-9]{2}-[0-9]{2}|Revisão independente)(?:\s*[—-]\s*(.*))?$/);
  if (!m) continue;
  const block = diary.slice(i, i + 8).join(' ');
  const iso = (diary[i].match(/\d{4}-\d{2}-\d{2}/) ?? block.match(/\d{4}-\d{2}-\d{2}/))?.[0] ?? 'n/d';
  const subject = (m[2] ?? '').replace(/\s*—\s*\d{4}-\d{2}-\d{2}\s*$/, '');
  out.push(`| ${m[1].startsWith('20') ? 'Marco' : m[1]} | ${clean(subject || m[1], 130)} | ${iso} |`);
}
out.push('', '*Fonte: `docs/academic/development-diary.md`.*', '');

// Anexo C — evidências
out.push('# Anexo C. Índice de evidências', '',
  'Extrato do índice de evidências (`docs/academic/evidence-index.md`): identificador, título, e estado de disponibilidade. Os artefactos locais (capturas, registos de testes) estão num diretório ignorado pelo Git e não acompanham o repositório; o índice distingue o que está «disponível localmente» do que apenas é referido. Capturas sintéticas não representam participantes reais.', '');
const ev = read('docs/academic/evidence-index.md').split(/\r?\n/).filter(l => /^\| EVD-2026-\d+/.test(l));
out.push('**Quadro:** Evidências registadas', '', '| Identificador | Título | Estado |', '|---|---|---|');
for (const l of ev) {
  const cells = l.split(/(?<!\\)\|/).slice(1, -1).map(c => c.trim());
  const id = cells[0].match(/EVD-2026-\d+/)[0];
  const title = clean(cells[0].replace(/EVD-2026-\d+\s*/, ''), 110);
  out.push(`| ${id} | ${title} | ${clean(cells.at(-1), 60)} |`);
}
out.push('', `*Fonte: \`docs/academic/evidence-index.md\` (${ev.length} evidências indexadas).*`, '');

// Anexo D — matriz de variáveis, sem valores
out.push('# Anexo D. Matriz de variáveis de ambiente de produção (sem valores)', '',
  'Extrato da matriz interna de variáveis de ambiente de produção (`docs/operations/matriz-variaveis-producao-2026-11-24.md`). **Não se incluem valores**, nem exemplos de segredos: apenas o nome da variável, a finalidade resumida, se é segredo e a ação prevista. As variáveis só são lidas no arranque, por isso qualquer alteração exige reiniciar a aplicação.', '');
const mat = read('docs/operations/matriz-variaveis-producao-2026-11-24.md').split(/\r?\n/);
out.push('**Quadro:** Variáveis de ambiente de produção, finalidade, segredo e ação', '', '| Variável | Finalidade | Segredo | Ação |', '|---|---|---|---|');
let n = 0;
for (const l of mat) {
  if (!l.startsWith('| `')) continue;
  const c = l.split(/(?<!\\)\|/).slice(1, -1).map(x => x.trim());
  if (c.length < 6) continue;
  const finalidade = clean(c[1].split(/\.\s/)[0], 120);
  out.push(`| ${clean(c[0], 90)} | ${finalidade} | ${clean(c[3], 14)} | ${clean(c[5], 40)} |`);
  n++;
}
out.push('', `*Fonte: matriz de variáveis de 24/11/2026 (${n} linhas extraídas). A matriz completa é um documento interno do autor.*`, '');

// Anexo E — glossário
const glossario = [
  ['AEAD', 'Cifra autenticada com dados associados: garante confidencialidade e integridade, e liga o texto cifrado a um contexto.'],
  ['Argon2id', 'Função de derivação de chave resistente a ataques por memória e paralelismo, usada para derivar a chave a partir da palavra-passe principal.'],
  ['Ativação', 'Associação de uma instalação do Desktop a uma conta, feita no navegador; não é uma proteção contra cópia.'],
  ['Cofre', 'Conjunto cifrado de entradas (credenciais), notas e documentos de uma pessoa.'],
  ['CAS (controlo otimista de concorrência)', 'Escrita que só é aceite se a revisão esperada coincidir com a atual, evitando sobrescrever alterações alheias.'],
  ['Cifra no cliente', 'Cifra e decifra feitas no dispositivo do utilizador; o servidor só guarda texto cifrado.'],
  ['CSP (política de segurança de conteúdo)', 'Cabeçalho que restringe as origens de código e recursos que o navegador pode carregar.'],
  ['Direito', 'Capacidade concedida por um plano (por exemplo, usar a Web ou notas); independente de preços e quotas.'],
  ['DPAPI', 'Mecanismo do Windows para proteger dados com a identidade do utilizador do sistema.'],
  ['Envelope', 'Estrutura que contém um registo cifrado, o *nonce* e os dados necessários à sua verificação.'],
  ['Família', 'Plano de demonstração para um grupo, com quota partilhada; não partilha cofres.'],
  ['*Feedback*', 'Opinião enviada pelo utilizador através do formulário público; distingue-se de um pedido de suporte.'],
  ['Idempotência', 'Propriedade de uma operação que, repetida com a mesma chave, produz o mesmo resultado sem duplicar efeitos.'],
  ['Impasse (*deadlock*)', 'Situação em que duas transações esperam uma pela outra; a base de dados aborta uma delas.'],
  ['Lifetime Local', 'Licença de demonstração para uso local, assinada e verificável offline.'],
  ['Migração', 'Alteração versionada do esquema de dados, executada com cópia de segurança prévia.'],
  ['*Nonce*', 'Valor único usado uma só vez por chave numa cifra autenticada.'],
  ['Palavra-passe principal', 'Palavra-passe que protege o cofre; nunca é guardada nem registada.'],
  ['Palavra-passe da conta', 'Palavra-passe que autentica a pessoa no servidor; distinta da principal e sem poder de decifrar o cofre.'],
  ['PVLL, PVCE', 'Formatos de licença e de direito do projeto (offline assinado e renovável online, respetivamente).'],
  ['*Sandbox*', 'Ambiente de testes de um fornecedor de pagamentos, sem movimento de dinheiro real.'],
  ['Segundo fator (2FA)', 'Verificação adicional, aqui um código temporário gerado por uma aplicação Authenticator.'],
  ['Sincronização', 'Troca de registos cifrados entre os clientes e o servidor, com resolução explícita de conflitos.'],
  ['TOTP', 'Código de uso único baseado no tempo, de 6 dígitos, renovado a cada 30 segundos por omissão.'],
  ['Zero conhecimento (limitado)', 'Princípio de o servidor não conseguir ler o conteúdo; no PocketVault é limitado, por exemplo se o navegador ou o servidor Web forem comprometidos.']
];
out.push('# Anexo E. Glossário', '', 'Termos usados ao longo do relatório, em português de Portugal. Os termos em inglês, quando existem, aparecem em itálico.', '');
out.push('**Quadro:** Glossário', '', '| Termo | Definição |', '|---|---|');
for (const [t, d] of glossario) out.push(`| ${t} | ${d} |`);
out.push('');

// Anexo F — siglas
const siglas = [
  ['ADR', 'Registo de decisão de arquitetura (*architecture decision record*)'], ['AEAD', 'Cifra autenticada com dados associados'], ['AES-GCM', 'Cifra simétrica AES no modo Galois/Counter'],
  ['AGPL', 'Licença pública geral GNU Affero'], ['API', 'Interface de programação de aplicações'], ['ASVS', 'Norma de verificação de segurança de aplicações da OWASP'],
  ['CAS', 'Controlo otimista de concorrência por revisão'], ['CI', 'Integração contínua'], ['CSP', 'Política de segurança de conteúdo'], ['CSV', 'Valores separados por vírgulas'],
  ['DPAPI', 'API de proteção de dados do Windows'], ['EF Core', 'Entity Framework Core, mapeador objeto-relacional'], ['KPI', 'Indicador-chave de desempenho'],
  ['LINQ', 'Consulta integrada na linguagem'], ['MFA / 2FA', 'Autenticação de múltiplos fatores / segundo fator'], ['MSI', 'Pacote de instalação do Windows Installer'],
  ['NPS', 'Índice de recomendação (*net promoter score*)'], ['OWASP', 'Open Worldwide Application Security Project'], ['PNG', 'Formato de imagem de gráficos portáteis'],
  ['RGPD', 'Regulamento Geral sobre a Proteção de Dados'], ['SMTP', 'Protocolo de envio de correio eletrónico'], ['SPF / DKIM / DMARC', 'Mecanismos de autenticação de correio eletrónico de um domínio'],
  ['SQL', 'Linguagem de consulta estruturada'], ['SUS', 'Escala de usabilidade de sistemas (*system usability scale*)'], ['TOTP', 'Palavra-passe de uso único baseada no tempo'],
  ['UTC', 'Tempo universal coordenado'], ['VU', 'Utilizador virtual (teste de carga)'], ['WPF', 'Windows Presentation Foundation']
];
out.push('# Anexo F. Lista de siglas', '', '**Quadro:** Siglas e abreviaturas', '', '| Sigla | Significado |', '|---|---|');
for (const [s, m] of siglas) out.push(`| ${s} | ${m} |`);
out.push('');

fs.writeFileSync(path.join(root, 'docs/academic/relatorio/capitulos/13-anexos.md'), out.join('\n'));
console.log('13-anexos.md escrito:', out.length, 'linhas');
