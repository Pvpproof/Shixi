// An in-memory view of saved days. A visit never rewrites a past item.
(() => {
  'use strict';

  const PAGE_SIZE = 24;
  const MIN_DATE = '1000-01-01';
  const pad = n => String(n).padStart(2, '0');
  const local = key => new Date(key + 'T12:00:00');
  const keyOf = d => [d.getFullYear(), pad(d.getMonth()+1), pad(d.getDate())].join('-');
  const time = n => pad(Math.floor(n/60)) + ':' + pad(n%60);
  const span = t => time(t.start) + '–' + time(t.start+t.mins);
  const esc = s => s.replace(/[&<>"']/g, c => ({'&':'&amp;', '<':'&lt;', '>':'&gt;', '"':'&quot;', "'":'&#39;'}[c]));

  function previous(today,n) {
    const day = local(today);
    day.setDate(day.getDate()-n);
    return day.getFullYear()<1000 ? MIN_DATE : keyOf(day);
  }

  function describe(key,today,yesterday) {
    const d = local(key), y = d.getFullYear(), m = d.getMonth()+1, n = d.getDate();
    const week = '日一二三四五六'[d.getDay()];
    const label = m+'月'+n+'日';
    const name = key===yesterday ? '昨天' : (key.slice(0,4)===today.slice(0,4) ? '' : y+'年')+label;
    const detail = (key===yesterday ? label+' ' : '')+'周'+week;
    const terms = [key,key.replaceAll('-','/'),key.replaceAll('-',''),y+'/'+m+'/'+n,
      y+'-'+m+'-'+n,y+'年'+label,m+'月'+n+'号',name,'周'+week,'星期'+week].join(' ');
    return {key,name,detail,terms};
  }

  window.shixiRecall = function({today,date,openDialog,closeModal,goDay,inspect,search,icon,initialQuery}) {
    const kit = window.shixi;
    const yesterday = previous(today,1);
    const days = [];
    for (const key of kit.keys().sort().reverse()) {
      if (key>=today || key<MIN_DATE || !/^\d{4}-\d{2}-\d{2}$/.test(key) || keyOf(local(key))!==key) continue;
      const items = kit.read(key);
      if (!items.length) continue;
      // Preserve the order of unscheduled tasks and the bridge's immutable snapshots.
      const sorted = items.slice().sort((a,b)=>(a.start??1440)-(b.start??1440));
      days.push({...describe(key,today,yesterday),items:sorted});
    }
    const controls = [['all','全部以往'],['7','近 7 天'],['30','近 30 天'],['custom','自定义']];
    openDialog(
      '<div class="modal rc-panel">'+
        '<div class="row"><h2 id="formTitle" class="grow">回顾</h2>'+
          '<button type="button" class="quiet" data-rc="search">搜索全部日程</button>'+
          '<button type="button" class="ico" data-rc="close" aria-label="关闭">'+icon('close',16)+'</button></div>'+
        '<div class="row search-field">'+icon('search',18)+
          '<input id="rc-query" aria-label="搜索以往日程" placeholder="输入事项、小待办或日期" maxlength="120" autocomplete="off" autofocus>'+
          '<button type="button" data-rc="clear" aria-label="清空搜索" hidden>'+icon('close',13,2)+'</button></div>'+
        '<div class="row spread rc-filters"><div class="rc-period row" role="group" aria-label="查询范围">'+
          controls.map(([key,label])=>'<button type="button" data-period="'+key+'">'+label+'</button>').join('')+
        '</div><label class="rc-state row"><select aria-label="完成状态">'+
          '<option value="all">全部状态</option><option value="done">已完成</option><option value="open">未完成</option>'+
          '</select>'+icon('down',13,2)+'</label></div>'+
        '<div class="rc-custom row" hidden>'+
          '<input type="date" aria-label="开始日期" min="'+MIN_DATE+'" max="'+yesterday+'" value="'+(days.at(-1)?.key||yesterday)+'">'+
          '<span>至</span><input type="date" aria-label="结束日期" min="'+MIN_DATE+'" max="'+yesterday+'" value="'+yesterday+'"></div>'+
        '<div class="rc-results" tabindex="0" role="region" aria-label="以往日程"></div>'+
        '<div class="row rc-footer"><span class="grow" role="status"></span><div class="rc-pages row">'+
          '<button type="button" class="ico" data-rc="prev" aria-label="上一页">'+icon('prev',15)+'</button>'+
          '<span class="rc-page"></span><button type="button" class="ico" data-rc="next" aria-label="下一页">'+icon('next',15)+'</button>'+
        '</div></div></div>', 'recall-dialog');

    const panel = document.querySelector('#modal .rc-panel');
    const $ = selector => panel.querySelector(selector);
    const query = $('#rc-query'), state = $('.rc-state select'), results = $('.rc-results');
    const [from,to] = panel.querySelectorAll('.rc-custom input');
    let period='all', composing=false, page=0, rows=[], dayCount=0, error='', pattern;

    function highlight(value) {
      if (!pattern) return esc(value);
      return value.split(pattern).map((part,i)=>i%2 ? '<mark>'+esc(part)+'</mark>' : esc(part)).join('');
    }

    function result({task,matched},i) {
      const parts = [task.start==null ? '待安排 · '+task.mins+' 分钟' : '计划 '+span(task)];
      if (task.actual) parts.push('实际 '+span(task.actual));
      if (task.original && (task.start==null || span(task.original)!==span(task))) parts.push('原定 '+span(task.original));
      const children = task.subtasks||[];
      const count = children.length ? children.filter(s=>s.done).length+'/'+children.length : '';
      const label = task.done ? '已完成' : '未完成';
      const hits = matched.map(child=>
        '<span class="rc-hit"><span role="img" aria-label="'+(child.done?'小待办已完成':'小待办未完成')+'">'+
          icon(child.done?'done':'circle',13)+'</span><span>'+highlight(child.title)+'</span></span>').join('');
      return '<button type="button" class="rc-item" data-view="'+i+'" title="查看事项">'+
        '<span class="rc-check'+(task.done?' is-done':'')+'" role="img" aria-label="'+label+'" title="'+label+'">'+
          (task.done?icon('check',13,2.8):'')+'</span>'+
        '<span class="rc-copy"><span class="rc-title">'+highlight(task.title)+'</span>'+
          '<span class="rc-meta">'+parts.map(label=>'<span>'+label+'</span>').join('')+'</span>'+hits+'</span>'+
        (count?'<span class="rc-progress" title="小待办已完成 '+count+'">'+icon('list',15)+' '+count+'</span>':'')+
        icon('next',14)+'</button>';
    }

    function showPage() {
      const pages = Math.ceil(rows.length/PAGE_SIZE);
      const start = page*PAGE_SIZE;
      let html='', last;
      for (let i=start; i<Math.min(rows.length,start+PAGE_SIZE); ++i) {
        const day = rows[i].day;
        if (day!==last) {
          if (last) html+='</section>';
          html+='<section class="rc-group"><h3><button type="button" data-day="'+day.key+'"'+
            (day.key===date?' aria-current="date"':'')+'><b>'+day.name+'</b><span>'+day.detail+'</span>'+
            '<span class="rc-day-link">查看当天'+icon('next',12,2)+'</span></button></h3>';
          last=day;
        }
        html+=result(rows[i],i);
      }
      if (last) html+='</section>';
      else {
        const empty=error || (days.length?'没有符合条件的事项':'还没有以往日程');
        html='<div class="rc-empty">'+icon(error?'calendar':days.length?'search':'recall',34,1.45)+
          '<b>'+empty+'</b>'+(days.length&&!error?'<button type="button" class="quiet" data-rc="reset">清除筛选</button>':'')+'</div>';
      }
      results.innerHTML=html;
      results.scrollTop=0;
      $('.rc-pages').hidden=pages<=1;
      $('[data-rc="prev"]').disabled=page===0;
      $('[data-rc="next"]').disabled=page+1>=pages;
      $('.rc-page').textContent=(page+1)+' / '+pages;
      $('[role=status]').textContent=error?'日期范围无效':dayCount+' 天 · '+rows.length+' 项'+
        (pages>1?'　'+(start+1)+'–'+Math.min(rows.length,start+PAGE_SIZE):'');
    }

    function update() {
      const text = query.value.trim();
      const needle = text.toLowerCase();
      pattern = text ? new RegExp('('+text.replace(/[.*+?^$()|[\]\\]/g,'\\$&')+')','iu') : null;
      const custom = period==='custom';
      const first = custom ? from.value : period==='all' ? MIN_DATE : previous(today,+period);
      const last = custom ? to.value : yesterday;
      error='';
      if (!first || !last) error='请填写完整的起止日期';
      else if (first>=today || last>=today) error='请选择今天以前的日期';
      else if (first<MIN_DATE || last<MIN_DATE) error='日期不能早于 1000 年';
      else if (first>last) error='开始日期不能晚于结束日期';
      $('.rc-custom').hidden=!custom;
      $('[data-rc=clear]').hidden=!query.value;
      for (const button of panel.querySelectorAll('[data-period]'))
        button.setAttribute('aria-pressed',String(period===button.dataset.period));

      rows=[]; dayCount=0; page=0;
      if (!error) for (const day of days) {
        if (day.key>last) continue;
        if (day.key<first) break;
        const dateMatch = !needle || day.terms.includes(needle);
        const before = rows.length;
        for (const task of day.items) {
          const titleMatch = dateMatch || task.title.toLowerCase().includes(needle);
          const accepts = t => state.value==='all' || t.done===(state.value==='done');
          const parent = titleMatch && accepts(task);
          // When the parent is complete, still surface outstanding checklist
          // work. A child-only match is always filtered by its own state.
          const outstanding = titleMatch && state.value==='open' && task.done;
          const matched = needle||outstanding ? (task.subtasks||[]).filter(s=>
            accepts(s) && (outstanding||s.title.toLowerCase().includes(needle))) : [];
          if (parent || matched.length) rows.push({day,task,matched});
        }
        if (rows.length>before) dayCount++;
      }
      showPage();
    }

    panel.onclick=e=>{
      const button=e.target.closest('button');
      if (!button || button.disabled) return;
      const {rc,view,day,period:range} = button.dataset;
      if (day) return goDay(day);
      if (view!==undefined) {
        const {day,task} = rows[+view];
        const scroll=results.scrollTop;
        goDay(day.key,task.start==null?null:Math.max(0,task.start-35));
        return inspect(task,()=>{
          openDialog('','recall-dialog');
          document.getElementById('modal').replaceChildren(panel);
          results.scrollTop=scroll;
          button.focus({preventScroll:true});
        });
      }
      if (range) { period=range; update(); return; }
      if (rc==='close') return closeModal();
      if (rc==='search') return search(query.value);
      if (rc==='prev'||rc==='next') {
        page+=rc==='prev'?-1:1;
        showPage();
        results.focus({preventScroll:true});
        return;
      }
      if (rc==='reset') { period='all'; state.value='all'; }
      if (rc==='clear'||rc==='reset') { query.value='';update();query.focus(); }
    };
    state.onchange=from.oninput=to.oninput=update;
    query.addEventListener('compositionstart',()=>{composing=true;});
    query.addEventListener('compositionend',()=>{composing=false;update();});
    query.oninput=e=>{if(!composing&&!e.isComposing)update();};
    panel.onkeydown=e=>{
      if (composing || e.isComposing || e.keyCode===229 || e.altKey || e.ctrlKey || e.metaKey) return;
      if (e.target!==query && !e.target.matches('.rc-item')) return;
      if (e.key==='Enter' && e.target===query) {
        e.preventDefault();
        if (!e.repeat) results.querySelector('.rc-item')?.click();
      } else if (e.key==='ArrowUp'||e.key==='ArrowDown') {
        e.preventDefault();
        const list = [query,...results.querySelectorAll('.rc-item')];
        list[list.indexOf(e.target)+(e.key==='ArrowDown'?1:-1)]?.focus();
      }
    };
    query.value=initialQuery||'';
    update();
    query.focus();
  };
})();
