// SPDX-License-Identifier: AGPL-3.0-only
// Copyright (c) 2026 Rodrigo Narciso
import { hasPermission, hasRecentMfa } from './api.js';

const labels = {
  pt: {
    loading:'A carregar feedback…', failed:'Não foi possível carregar os dados. Tenta novamente.',
    unavailable:'O serviço de feedback ainda não está disponível.', saved:'Alteração guardada.',
    privacy:'Dados privados. Consulta apenas o necessário e não copies informações pessoais para o relatório académico.',
    sample:'Submissões voluntárias, não participantes únicos. Cada média indica o número de respostas válidas; respostas não aplicáveis ficam excluídas.',
    empty:'Ainda não existem respostas neste período.', days:'Período', plan:'Plano indicado', version:'Versão indicada',
    all:'Todos', apply:'Aplicar filtros', statistics:'Indicadores', submissions:'Feedback recebido', evaluations:'Avaliações recebidas',
    global:'Média global', pending:'Feedback por analisar', supportPending:'Suporte pendente', testimonials:'Testemunhos publicados',
    recommendation:'Recomendação (NPS)', recommendationHelp:'Apenas com pelo menos 10 respostas. Não representa todo o mercado.',
    count:'Respostas válidas', value:'Valor', timeline:'Evolução do feedback', ratings:'Distribuição das avaliações',
    categories:'Categorias de feedback', support:'Estado do suporte', dimensions:'Satisfação por dimensão', satisfaction:'Evolução da satisfação',
    opportunities:'Oportunidades de melhoria', noOpportunities:'Ainda não existem respostas suficientes para destacar melhorias.',
    opportunityHelp:'Dimensões com médias mais baixas e respetivas amostras. Estes sinais ajudam a investigar; não demonstram a causa dos problemas.',
    list:'Submissões', kind:'Tipo', feedback:'Feedback e avaliações', supportKind:'Suporte', search:'Pesquisar', category:'Categoria',
    status:'Estado', from:'Desde (UTC)', to:'Até (UTC)', next:'Seguinte', previous:'Anterior', export:'Exportar CSV',
    page:'Página', total:'registos', detail:'Detalhes', open:'Consultar', close:'Fechar', save:'Guardar estado',
    delete:'Eliminar', publish:'Publicar testemunho', withdraw:'Retirar testemunho', name:'Nome ou pseudónimo', email:'Email',
    subject:'Assunto', comment:'Comentário', context:'Contexto indicado pelo utilizador, não verificado',
    consent:'Autorização para publicar o comentário', nameConsent:'Autorização para publicar o nome', yes:'Sim', no:'Não',
    confirmDelete:'Eliminar este registo? A eliminação também retira o testemunho público.',
    confirmPublish:'Confirmas que reveste o comentário e que pode ser publicado? Confirma que não contém dados pessoais ou confidenciais.',
    confirmWithdraw:'Retirar este testemunho da página pública?', mfa:'Confirma novamente o MFA para eliminar, publicar ou exportar.',
    noRead:'Esta conta não tem permissão para consultar feedback.', noOperate:'Consulta apenas. Esta conta não pode alterar registos.',
    problem:'Problema', suggestion:'Sugestão', experience:'Experiência geral', new:'Novo', reviewing:'Em análise', resolved:'Resolvido',
    usability:'Facilidade de utilização', performance:'Rapidez e desempenho', design:'Design', features:'Funcionalidades', valueDimension:'Qualidade/preço',
    'value-free':'Qualidade/preço · utilização gratuita', 'value-paid':'Qualidade/preço · experiência paga', supportDimension:'Suporte recebido',
    table:'Consultar valores do gráfico', date:'Data', average:'Média', distribution:'Classificação', noRating:'Sem avaliação',
    anonymised:'Não apresenta identidades. Os dados agregados continuam a exigir cuidado com amostras pequenas.', unknown:'Não indicado',
    filterHelp:'Os gráficos usam o período, plano e versão. Os restantes filtros aplicam-se à lista e à exportação.', technical:'Problema técnico', account:'Conta', privacyCategory:'Privacidade', other:'Outro', categoryHelp:'Categorias e assuntos são definidos por quem envia. Sugestões frequentes exigem leitura e classificação humana.', retry:'Tentar novamente',
    retention:'Eliminar submissões expiradas', retentionHelp:'Elimina, em lotes de até 1000, as submissões mais antigas do que o prazo de conservação configurado (365 dias por omissão). Repete até a lista ficar vazia.',
    confirmRetention:'Eliminar as submissões expiradas? Esta ação não se pode anular.', retentionDone:'Submissões eliminadas neste lote'
  },
  en: {
    loading:'Loading feedback…',failed:'Could not load the data. Please try again.',unavailable:'The feedback service is not available yet.',saved:'Change saved.',
    privacy:'Private data. Access only what you need and do not copy personal information into academic documentation.',
    sample:'Voluntary submissions, not unique participants. Each average includes its valid response count; not-applicable answers are excluded.',
    empty:'No responses in this period yet.',days:'Period',plan:'Reported plan',version:'Reported version',all:'All',apply:'Apply filters',statistics:'Indicators',
    submissions:'Feedback received',evaluations:'Ratings received',global:'Global average',pending:'Feedback awaiting review',supportPending:'Pending support',
    testimonials:'Published testimonials',recommendation:'Recommendation (NPS)',recommendationHelp:'Only with at least 10 responses. Not representative of the whole market.',
    count:'Valid responses',value:'Value',timeline:'Feedback over time',ratings:'Rating distribution',categories:'Feedback categories',support:'Support status',
    dimensions:'Satisfaction by dimension',satisfaction:'Satisfaction over time',opportunities:'Improvement opportunities',noOpportunities:'Not enough responses to highlight improvements yet.',
    opportunityHelp:'Lowest-rated dimensions and their samples. These signals help guide investigation; they do not establish causes.',
    list:'Submissions',kind:'Type',feedback:'Feedback and ratings',supportKind:'Support',search:'Search',category:'Category',status:'Status',from:'From (UTC)',to:'To (UTC)',
    next:'Next',previous:'Previous',export:'Export CSV',page:'Page',total:'records',detail:'Details',open:'View',close:'Close',save:'Save status',delete:'Delete',
    publish:'Publish testimonial',withdraw:'Unpublish testimonial',name:'Name or alias',email:'Email',subject:'Subject',comment:'Comment',
    context:'User-reported context, not verified',consent:'Permission to publish the comment',nameConsent:'Permission to publish the name',yes:'Yes',no:'No',
    confirmDelete:'Delete this record? This also removes its public testimonial.',confirmPublish:'Have you reviewed this comment for publication? Check that it contains no personal or confidential information.',
    confirmWithdraw:'Remove this testimonial from the public page?',mfa:'Confirm MFA again before deleting, publishing or exporting.',noRead:'This account cannot read feedback.',
    noOperate:'Read only. This account cannot change records.',problem:'Problem',suggestion:'Suggestion',experience:'General experience',new:'New',reviewing:'Under review',resolved:'Resolved',
    usability:'Ease of use',performance:'Speed and performance',design:'Design',features:'Features',valueDimension:'Value for money',
    'value-free':'Value · free usage','value-paid':'Value · paid experience',supportDimension:'Support received',table:'View chart values',date:'Date',average:'Average',distribution:'Rating',
    noRating:'Not rated',anonymised:'No identities are shown. Aggregated data still needs care with small samples.',unknown:'Not provided',
    filterHelp:'Charts use the period, plan and version. Other filters apply to the list and export.',technical:'Technical issue',account:'Account',privacyCategory:'Privacy',other:'Other', categoryHelp:'Categories and subjects are chosen by submitters. Frequent suggestions require human review and classification.',retry:'Try again',
    retention:'Delete expired submissions', retentionHelp:'Deletes, in batches of up to 1000, submissions older than the configured retention period (365 days by default). Repeat until the list is empty.',
    confirmRetention:'Delete the expired submissions? This cannot be undone.', retentionDone:'Submissions deleted in this batch'
  }
};

function el(tag, attributes={}, children=[]) {
  const node=document.createElement(tag);
  for(const [key,value] of Object.entries(attributes)) {
    if(key==='text') node.textContent=String(value??'');
    else if(key==='on') for(const [event,handler] of Object.entries(value)) node.addEventListener(event,handler);
    else if(value!==null && value!==false && value!==undefined) node.setAttribute(key,value===true?'':String(value));
  }
  for(const child of children.flat()) node.append(child instanceof Node?child:document.createTextNode(String(child??'')));
  return node;
}
function svg(tag,attrs={}) {
  const node=document.createElementNS('http://www.w3.org/2000/svg',tag);
  for(const [k,v] of Object.entries(attrs)) node.setAttribute(k,String(v));
  return node;
}

// Os gráficos apresentam agregados calculados no servidor e incluem sempre uma tabela textual.
export function feedbackChart(title,rows,{type='bar',max=null,t=(s)=>s,format=String}={}) {
  const figure=el('figure',{class:'feedback-chart'},[el('figcaption',{text:title})]);
  const numeric=rows.filter(row=>Number.isFinite(row.value));
  if(numeric.length===0) { figure.append(el('p',{text:t('empty')}));return figure; }
  const chart=svg('svg',{viewBox:`0 0 600 ${type==='horizontal'?Math.max(220,rows.length*40+32):220}`,role:'img','aria-label':title});
  const chartTitle=svg('title');chartTitle.textContent=title;chart.append(chartTitle);
  const ceiling=Math.max(max??0,...numeric.map(row=>row.value),1),left=16,top=16,width=568,height=164;
  if(type==='bar'||type==='line')chart.append(svg('path',{d:'M16 16V180H584',class:'feedback-axis'}));
  if(type==='horizontal') {
    rows.forEach((row,index)=>{
      const label=svg('text',{x:16,y:index*40+30,class:'feedback-chart-label'});label.textContent=row.label;chart.append(label);
      if(!Number.isFinite(row.value))return;
      chart.append(svg('rect',{x:310,y:index*40+16,width:row.value/ceiling*210,height:20,rx:2,class:'feedback-bar'}));
      const value=svg('text',{x:530,y:index*40+30,class:'feedback-chart-label'});value.textContent=`${format(row.value)} (${row.count??0})`;chart.append(value);
    });
  } else if(type==='line') {
    let previous=null;
    rows.forEach((row,index)=>{
      if(!Number.isFinite(row.value)) {previous=null;return;}
      const x=left+(rows.length===1?width/2:index*width/(rows.length-1)),y=top+height-row.value/ceiling*height;
      if(previous) chart.append(svg('line',{x1:previous.x,y1:previous.y,x2:x,y2:y,class:'feedback-line'}));
      const point=svg('circle',{cx:x,cy:y,r:4,class:'feedback-point'}),tooltip=svg('title');tooltip.textContent=`${row.label}: ${format(row.value)}${row.count===undefined?'':` (n=${row.count})`}`;point.append(tooltip);chart.append(point);previous={x,y};
    });
  } else if(type==='donut') {
    const total=numeric.reduce((sum,row)=>sum+row.value,0);let offset=0;
    numeric.forEach((row,index)=>{
      if(total===0)return;
      const segment=svg('circle',{cx:300,cy:105,r:68,fill:'none','stroke-width':26,pathLength:100,'stroke-dasharray':`${row.value/total*100} ${100-row.value/total*100}`,'stroke-dashoffset':-offset,transform:'rotate(-90 300 105)',class:`feedback-segment feedback-series-${index%3}`});
      const tooltip=svg('title');tooltip.textContent=`${row.label}: ${format(row.value)}`;segment.append(tooltip);chart.append(segment);offset+=row.value/total*100;
    });
  } else {
    rows.forEach((row,index)=>{
      if(!Number.isFinite(row.value))return;
      const slot=width/Math.max(rows.length,1),h=row.value/ceiling*height;
      const bar=svg('rect',{x:left+slot*index+slot*.18,y:top+height-h,width:slot*.64,height:h,rx:2,class:'feedback-bar'});
      const tooltip=svg('title');tooltip.textContent=`${row.label}: ${format(row.value)}${row.count===undefined?'':` (n=${row.count})`}`;bar.append(tooltip);chart.append(bar);
    });
  }
  if(type==='bar'||type==='line') {
    const ticks=type==='bar'?rows:rows.filter((_,i)=>i===0||i===rows.length-1||i===Math.floor(rows.length/2));
    ticks.forEach(row=>{
      const i=rows.indexOf(row),x=type==='bar'?left+width*(i+.5)/rows.length:left+(rows.length===1?width/2:i*width/(rows.length-1));
      const label=svg('text',{x,y:208,'text-anchor':i===0&&type==='line'?'start':i===rows.length-1&&type==='line'?'end':'middle',class:'feedback-chart-label'});
      label.textContent=row.label;chart.append(label);
    });
  }
  if(type==='horizontal') {
    figure.append(el('div',{class:'feedback-dimensions'},rows.map(row=>{
      const bar=svg('svg',{viewBox:'0 0 100 12','aria-hidden':'true'});
      bar.append(svg('rect',{x:0,y:0,width:100,height:12,class:'feedback-bar-track'}));
      if(Number.isFinite(row.value))bar.append(svg('rect',{x:0,y:0,width:row.value/ceiling*100,height:12,class:'feedback-bar'}));
      return el('div',{class:'feedback-dimension'},[el('span',{text:row.label}),el('strong',{text:Number.isFinite(row.value)?`${format(row.value)} / 5 (n=${row.count??0})`:'—'}),bar]);
    })));
  } else figure.append(chart);
  if(type==='donut')figure.append(el('ul',{class:'feedback-legend'},rows.map((row,index)=>el('li',{class:`feedback-series-${index%3}`,text:`${row.label}: ${format(row.value)}`}))));
  const details=el('details',{},[el('summary',{text:t('table')})]);
  const table=el('table',{class:'admin-table'},[el('thead',{},[el('tr',{},[el('th',{scope:'col',text:title}),el('th',{scope:'col',text:t('value')}),el('th',{scope:'col',text:t('count')})])])]);
  table.append(el('tbody',{},rows.map(row=>el('tr',{},[el('th',{scope:'row',text:row.label}),el('td',{text:Number.isFinite(row.value)?format(row.value):'—'}),el('td',{text:row.count??'—'})]))));
  details.append(table);figure.append(details);return figure;
}

export function mountFeedback(root,{api,locale='pt',session,onAuthenticationFailure=()=>{},requireMfa=()=>{}}) {
  const words=labels[locale]??labels.pt,t=key=>words[key]??key;
  const number=value=>new Intl.NumberFormat(locale==='pt'?'pt-PT':'en-GB',{maximumFractionDigits:2}).format(value);
  const dimension=key=>t(key==='value'?'valueDimension':key==='support'?'supportDimension':key);
  let filters={kind:'feedback',category:'',status:'',search:'',from:'',to:'',days:'30',plan:'',version:''},offset=0,list={items:[],total:0},stats=null,selected=null,busy=false,message='',failure=false;
  const canRead=hasPermission(session,8),canOperate=hasPermission(session,16);
  const button=(text,action,disabled=false)=>el('button',{type:'button',class:'admin-button',disabled:busy||disabled,on:{click:action}},[text]);
  const field=(label,name,value,options=null)=>{
    const id=`feedback-filter-${name}`;
    const input=options?el('select',{id,name},options.map(([value,label])=>el('option',{value,selected:String(value)===String(filters[name]),text:label}))):el('input',{id,name,value,type:name==='from'||name==='to'?'date':'text',maxlength:name==='search'?100:40});
    return el('label',{class:'admin-field',for:id},[el('span',{text:label}),input]);
  };
  const query=()=>new URLSearchParams(Object.entries(filters).filter(([,value])=>value!==''));
  function listQuery() {
    const params=query();
    if(!filters.from)params.set('from',new Date(Date.now()-(Number(filters.days)-1)*86400000).toISOString().slice(0,10)+'T00:00:00Z');
    else params.set('from',filters.from+'T00:00:00Z');
    if(filters.to)params.set('to',filters.to+'T23:59:59.999Z');
    return params;
  }
  async function action(work) {
    if(busy)return;busy=true;message='';failure=false;root.setAttribute('aria-busy','true');
    root.querySelectorAll('button,input,select').forEach(control=>control.disabled=true);
    try {await work();} catch(error) {
      if(error.status===401){root.replaceChildren();onAuthenticationFailure(error);return;}
      message=error.code==='recent-mfa-required'?t('mfa'):error.status===503?t('unavailable'):t('failed');failure=true;
    } finally {busy=false;root.removeAttribute('aria-busy');if(root.isConnected)render();}
  }
  async function load() {
    const params=listQuery();params.set('offset',offset);params.set('limit',20);

    [list,stats]=await Promise.all([api.request(`/feedback?${params}`),api.request(`/feedback/statistics?${query()}`)]);
    selected=null;
  }
  function freshMfa(){if(hasRecentMfa(session))return true;message=t('mfa');requireMfa();return false;}
  const rowTitle=item=>item.subject||item.comment?.slice(0,100)||t(item.category);
  function charts() {
    if(!stats)return [];
    const chart=(title,rows,opts={})=>feedbackChart(t(title),rows,{t,format:number,...opts});
    const distribution=stats.ratingDistribution??[],dimensions=stats.dimensions??[];
    const series=(values,average=false)=>{
      const lookup=new Map(values.map(x=>[x.date.slice(0,10),x]));
      return Array.from({length:Number(filters.days)},(_,index)=>{
        const date=new Date();date.setUTCDate(date.getUTCDate()-Number(filters.days)+1+index);
        const label=date.toISOString().slice(0,10),item=lookup.get(label);
        return {label,value:average?(item?.average??null):(item?.count??0),count:item?.count??0};
      });
    };
    return [el('div',{class:'feedback-charts'},[
      chart('timeline',series(stats.feedbackTimeline??[]),{type:'line'}),
      chart('ratings',distribution.map(x=>({label:`${x.rating} / 5`,value:x.count,count:x.count}))),
      chart('categories',(stats.categories??[]).map(x=>({label:t(x.category),value:x.count,count:x.count})),{type:'donut'}),
      chart('support',(stats.supportStatuses??[]).map(x=>({label:t(x.status),value:x.count,count:x.count}))),
      chart('dimensions',dimensions.map(x=>({label:dimension(x.key),value:x.average,count:x.count})),{type:'horizontal',max:5}),
      chart('satisfaction',series(stats.satisfactionTimeline??[],true),{type:'line',max:5})
    ])];
  }
  function detail() {
    if(!selected)return [];
    const item=selected;
    const status=el('select',{'aria-label':t('status'),disabled:!canOperate},['new','reviewing','resolved'].map(value=>el('option',{value,selected:item.status===value,text:t(value)})));
    const fields=[[t('kind'),t(item.kind==='support'?'supportKind':'feedback')],[t('category'),t(item.category)],[t('name'),item.name],[t('email'),item.email],[t('subject'),item.subject],
      [t('global'),item.rating===null?t('noRating'):`${item.rating??'—'} / 5`],[t('recommendation'),item.recommendation===null?'—':`${item.recommendation??'—'} / 10`],
      [t('context'),`${item.plan??t('unknown')} · ${item.version??t('unknown')} · ${item.platform??t('unknown')}`],
      [locale === 'en' ? 'Used on' : 'Onde usou', item.usageContext],
      [locale === 'en' ? 'Help needed' : 'Onde precisou de ajuda', item.guidanceNeeded],
      [locale === 'en' ? 'Improvement priority' : 'Prioridade de melhoria', item.improvementPriority],
      [t('consent'),t(item.consentToPublish?'yes':'no')],[t('nameConsent'),t(item.consentToPublishName?'yes':'no')],
      ...Object.entries(item.ratings??{}).map(([key,value])=>[dimension(key),value===null?'—':`${value} / 5`])];
    const actions=[button(t('save'),()=>action(async()=>{await api.request(`/feedback/${item.id}/status`,'PUT',{status:status.value});await load();message=t('saved');}),!canOperate),
      button(item.published?t('withdraw'):t('publish'),()=>{
        if(!freshMfa())return;
        if(!window.confirm(t(item.published?'confirmWithdraw':'confirmPublish')))return;
        action(async()=>{await api.request(`/feedback/${item.id}/testimonial`,'POST',{published:!item.published,confirm:true});await load();message=t('saved');});
      },!canOperate||item.kind==='support'||(!item.published&&!item.consentToPublish)),
      button(t('delete'),()=>{if(!freshMfa()||!window.confirm(t('confirmDelete')))return;action(async()=>{await api.request(`/feedback/${item.id}`,'DELETE',{confirm:true});await load();message=t('saved');});},!canOperate),button(t('close'),()=>{selected=null;render();})];
    return [el('section',{class:'admin-card feedback-detail'},[el('h2',{text:t('detail')}),el('dl',{class:'admin-summary'},fields.flatMap(([label,value])=>[el('dt',{text:label}),el('dd',{text:value||'—'})])),el('h3',{text:t('comment')}),el('p',{class:'feedback-message',text:item.comment??item.message}),status,el('div',{class:'admin-editor-actions'},actions)])];
  }
  function render() {
    root.replaceChildren();
    if(!canRead){root.append(el('p',{text:t('noRead')}));return;}
    root.append(el('p',{class:'admin-muted',text:t('privacy')}));
    if(message)root.append(el('p',{class:failure?'admin-notice admin-error':'admin-notice',role:failure?'alert':'status',text:message}));
    const filterForm=el('form',{class:'feedback-filters',on:{submit:event=>{event.preventDefault();for(const [key,value] of new FormData(event.target))filters[key]=value;offset=0;action(load);}}},[
      field(t('days'),'days',filters.days,[['7',locale==='pt'?'Últimos 7 dias':'Last 7 days'],['30',locale==='pt'?'Últimos 30 dias':'Last 30 days'],['90',locale==='pt'?'Últimos 90 dias':'Last 90 days']]),
      field(t('plan'),'plan',filters.plan,[['',t('all')],['free','Free'],['lifetime-local','Lifetime Local'],['pro-cloud','Pro Cloud']]),field(t('version'),'version',filters.version),
      field(t('kind'),'kind',filters.kind,[['feedback',t('feedback')],['support',t('supportKind')]]),field(t('category'),'category',filters.category,[['',t('all')],...['problem','suggestion','experience','technical','account','privacy','other'].map(x=>[x,t(x==='privacy'?'privacyCategory':x)])]),
      field(t('status'),'status',filters.status,[['',t('all')],...['new','reviewing','resolved'].map(x=>[x,t(x)])]),field(t('search'),'search',filters.search),field(t('from'),'from',filters.from),field(t('to'),'to',filters.to),
      el('button',{type:'submit',class:'admin-button admin-button-primary',text:t('apply')})
    ]);root.append(filterForm,el('p',{class:'admin-muted',text:t('filterHelp')}));
    if(stats) {
      const metric=(label,value,count)=>el('article',{class:'admin-metric'},[el('p',{text:t(label)}),el('strong',{text:value===null||value===undefined?'—':number(value)}),el('small',{text:count===undefined?'':`${t('count')}: ${count}`})]);
      root.append(el('h2',{text:t('statistics')}),el('div',{class:'admin-metrics feedback-metrics'},[
        metric('submissions',stats.feedbackTotal),metric('evaluations',stats.evaluationCount),metric('global',stats.global?.average,stats.global?.count),metric('pending',stats.newFeedback),
        metric('supportPending',stats.pendingSupport),metric('testimonials',stats.publishedTestimonials),metric('recommendation',stats.recommendation?.score,stats.recommendation?.count)
      ]),el('p',{class:'admin-muted',text:t('sample')}),el('p',{class:'admin-muted',text:t('recommendationHelp')}),...charts());
      root.append(el('section',{class:'admin-card'},[el('h2',{text:t('opportunities')}),el('p',{text:t('opportunityHelp')}),
        (stats.opportunities??[]).length?el('ul',{},stats.opportunities.map(x=>el('li',{text:`${dimension(x.key)}: ${number(x.average)} / 5 (n=${x.count})`}))):el('p',{text:t('noOpportunities')}),el('p',{class:'admin-muted',text:t('categoryHelp')})]));
    }
    root.append(...detail(),el('h2',{text:t('list')}));
    if(!canOperate)root.append(el('p',{text:t('noOperate')}));
    root.append(button(t('export'),()=>{if(!freshMfa())return;action(async()=>{await api.downloadCsv(`/feedback/export?${listQuery()}`);});}));
    root.append(el('section',{class:'admin-card'},[el('h3',{text:t('retention')}),el('p',{class:'admin-muted',text:t('retentionHelp')}),
      button(t('retention'),()=>{if(!freshMfa()||!window.confirm(t('confirmRetention')))return;action(async()=>{const result=await api.request('/feedback/retention','POST',{confirm:true});await load();message=`${t('retentionDone')}: ${number(result?.deleted??0)}`;});},!canOperate)]));
    if(list.items.length===0)root.append(el('p',{text:t('empty')}));
    else root.append(el('div',{class:'feedback-list'},list.items.map(item=>el('article',{class:'admin-card feedback-row'},[
      el('h3',{text:rowTitle(item)}),el('p',{class:'admin-muted',text:`${t(item.status)} · ${t(item.category)} · ${item.createdUtc}`}),
      button(t('open'),()=>action(async()=>{selected=await api.request(`/feedback/${item.id}`);})),
    ]))));
    root.append(el('div',{class:'admin-editor-actions'},[button(t('previous'),()=>{offset=Math.max(0,offset-20);action(load);},offset===0),el('span',{text:`${t('page')} ${Math.floor(offset/20)+1} · ${list.total} ${t('total')}`}),button(t('next'),()=>{offset+=20;action(load);},offset+20>=list.total)]));
    if(!stats&&!busy)root.append(button(t('retry'),()=>action(load)));
  }
  if(canRead) {root.append(el('p',{role:'status',text:t('loading')}));action(load);}else render();
}
