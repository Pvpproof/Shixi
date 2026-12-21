// Only the packaged, local page can talk to this host. No browser storage fallback.
(() => {
  'use strict';
  const host = window.chrome?.webview;
  const panel = document.createElement('dialog');
  panel.id = 'sx-options';
  panel.setAttribute('aria-label','时汐设置');
  document.body.append(panel);
  const css = document.createElement('link');
  css.rel = 'stylesheet';
  css.href = 'options.css';
  document.head.append(css);
  const $ = selector => panel.querySelector(selector);
  const pending = new Map();
  let writing=false, transfer=0, cancelling=false;
  let nextId = 0, data = {}, prefs = {}, lastChange = Promise.resolve(), selectedDate = '', busy = false;
  function call(op,params={}) {
    return new Promise((resolve,reject)=>{
      const id = ++nextId;
      if (!host) return reject(Error('请从时汐桌面程序启动。'));
      pending.set(id,{resolve,reject,op});
      try {host.postMessage({id,op,...params});}
      catch(err){pending.delete(id);reject(err);}
    });
  }
  host?.addEventListener('message',async ({data:m})=>{
    if (m.op === 'update-progress') {
      if(pending.get(m.id)?.op==='download'&&!cancelling)updateProgress(m);
      return;
    }
    if (m.op === 'visible') {
      window.dispatchEvent(new CustomEvent('shixi:visible',{detail:m.visible}));
      return;
    }
    if (m.op === 'voice') {
      window.dispatchEvent(new CustomEvent('shixi:voice',{detail:m}));
      return;
    }
    if (m.op === 'beforeExit') {
      await lastChange;
      const editing=!!window.shixiHasSubDraft?.()||!!document.querySelector('#modal[open] #editor,#modal[open] #capture[data-dirty],#modal[open] #capture:is([data-phase="listening"],[data-phase="decoding"],[data-phase="stopping"])');
      host.postMessage({op:'closing',id:++nextId,saved:!writing&&!busy,editing});
      return;
    }
    const p=pending.get(m.id);
    if (!p) return;
    pending.delete(m.id);
    if(m.ok)p.resolve(m.result);else p.reject(Error(m.error||'操作未能完成。'));
  });

  // Publish new in-memory day snapshots only AFTER SQLite has committed.
  // Rejects leave the previous snapshot and any open editor intact.
  function write(changes) {
    if(writing)throw Error('正在保存上一项修改，请稍后再试。');
    const keys=Object.keys(changes);
    const [date,other]=keys;
    const args={date,items:JSON.stringify(changes[date])};
    if(other){args.other=other;args.more=JSON.stringify(changes[other]);}
    writing=true;
    const change=call(other?'pair':'save',args).then(()=>{
      for(const key of keys)data[key]=changes[key];
    }).finally(()=>{writing=false;});
    lastChange=change.catch(()=>{});
    return change;
  }
  function reload(){window.dispatchEvent(new Event('shixi:reload'));}
  function showStatus(msg,error=false){
    const node=$('#sx-feedback');if(node){node.textContent=msg;node.classList.toggle('negative',error);}
  }
  function downloadSize(bytes){
    const kib=bytes/1024;
    if(kib>=1024)return (kib/1024).toFixed(1)+' MiB';
    if(!kib)return '0 KiB';
    if(kib<1)return (kib<0.01?'< 0.01':Number(kib.toFixed(2)))+' KiB';
    return kib.toFixed(1)+' KiB';
  }
  function showRelease({version,size,notes}){
    // Only a standalone first line in the signed notes identifies an incremental installer.
    const lines=notes.split(/\r?\n/);
    const incremental=lines[0]==='增量更新';
    if(incremental)lines.shift();
    $('#sx-release b').textContent='可用版本 '+version;
    $('#sx-incremental').hidden=$('#sx-reuse').hidden=!incremental;
    $('#sx-size').textContent=downloadSize(size);
    $('#sx-size').title=size.toLocaleString('zh-CN')+' 字节';
    const body=$('#sx-notes');
    body.textContent=incremental?lines.join('\n').trim():notes;
    body.hidden=!body.textContent.trim();
    $('#sx-release').hidden=false;
    showStatus('更新清单签名已验证。');
    $('#sx-release').scrollIntoView({block:'nearest'});
  }
  function updateProgress({id,received,total}){
    const start=!transfer;
    transfer=id;
    const line=$('#sx-progress'), button=$('#sx-stop');
    $('#sx-install').hidden=true;
    line.hidden=false;
    const meter=$('#sx-meter');
    meter.max=total;meter.value=received;
    const amount=downloadSize(received)+' / '+downloadSize(total);
    const percent=Math.floor(100*received/total)+'%';
    $('#sx-amount').textContent=amount;
    $('#sx-percent').textContent=percent;
    meter.setAttribute('aria-valuetext',percent+'，'+amount);
    if(start){
      button.disabled=false;
      button.focus({preventScroll:true});
      showStatus('正在下载安装包…');
      $('#sx-release').scrollIntoView({block:'start'});
    }
    if(received===total)showStatus('正在校验安装包…');
  }
  async function cancelDownload(){
    if(!transfer||cancelling)return;
    const download=transfer;
    cancelling=true;$('#sx-stop').disabled=true;
    showStatus('正在取消下载…');
    try{await call('download-cancel',{download});}
    catch(e){
      if(download!==transfer)return;
      cancelling=false;$('#sx-stop').disabled=false;
      showStatus(e.message,true);
    }
  }
  function setBusy(flag) {
    busy=flag;
    for(const b of panel.querySelectorAll('button:not([data-locked]),input'))b.disabled=flag;
    panel.setAttribute('aria-busy',String(flag));
    if(!flag)syncFeed();
  }

  const scenes=[['auto','随时间'],['dawn','晨雾'],['day','晴昼'],['dusk','晚霞'],['night','星夜']];
  const pauses=[3,6,10];
  const sceneOf=value=>scenes.some(([id])=>id===value)?value:'auto';
  const pauseOf=value=>pauses.includes(value)?value:6;
  function applyScene(){
    prefs.scene=sceneOf(prefs.scene);
    prefs.motion=prefs.motion!==false;
    window.setLakeScene?.(prefs.scene,prefs.motion);
  }
  function bindGeneral(){
    const general=$('#sx-general');
    function reflect(){
      for(const name of ['pin','tray'])$('#sx-'+name).checked=!!prefs[name];
      $('#sx-motion').checked=prefs.motion!==false;
      $('#sx-scene-'+sceneOf(prefs.scene)).checked=true;
      $('#sx-pause-'+pauseOf(prefs.pauseSeconds)).checked=true;
    }
    reflect();
    general.onchange=async e=>{
      const input=e.target;
      if(busy||!input.matches('input'))return;
      const lake=input.name==='sx-scene'||input.id==='sx-motion';
      const voice=input.name==='sx-pause';
      // Never commit an edited update address from a different settings tab.
      const changes={feed:prefs.feed,pin:$('#sx-pin').checked,tray:$('#sx-tray').checked};
      if(lake){
        changes.scene=$('[name=sx-scene]:checked').value;
        changes.motion=$('#sx-motion').checked;
      }
      if(voice)changes.pauseSeconds=Number(input.value);
      try{
        setBusy(true);
        prefs=await call('prefs',changes);
        if(lake)applyScene();
        $('#sx-release').hidden=true;
        showStatus(lake?'时间背景已保存。':voice?'停顿时长已保存。':'窗口偏好已保存。');
      }catch(err){showStatus(err.message,true);}
      finally{
        reflect();
        setBusy(false);
        const focus=input.type==='radio'?$('input[name="'+input.name+'"]:checked'):input;
        focus.focus({preventScroll:true});
      }
    };
  }
  const shortcuts = [
    ['快速记录','N'],['语音记事','V'],['新建并选时间','Ctrl + N'],['搜索日程','Ctrl + K'],
    ['回到今天','T'],['全天总览','A'],['撤销','Ctrl + Z'],['重做','Ctrl + Y']
  ];
  function optionsView(){
    const sections = [['general','通用'],['data','日程与备份'],['updates','软件更新']];
    const tabButtons = sections.map(([key,label],i) =>
      `<button type="button" role="tab" id="sx-tab-${key}" aria-controls="sx-${key}"
        aria-selected="${i===0}" tabindex="${i===0?0:-1}" ${i===0?'autofocus':''}>${label}</button>`).join('');
    const keys = shortcuts.map(([label,key]) =>
      `<div><span>${label}</span><kbd>${key}</kbd></div>`).join('');

    const skies = scenes.map(([id,label]) =>
      `<label><input type="radio" name="sx-scene" id="sx-scene-${id}" value="${id}">
        <span aria-hidden="true" class="sx-sky-thumb ${id==='auto'?'sx-sky-auto':'lake-'+id}"></span>
        <span>${label}</span></label>`).join('');
    const delays = pauses.map(n =>
      `<label><input type="radio" name="sx-pause" id="sx-pause-${n}" value="${n}">
        <span>${n} 秒</span></label>`).join('');
    return `<header class="sx-head">
      <h2>设置</h2><span id="sx-ver"></span>
      <button id="sx-close" type="button" title="关闭" aria-label="关闭">
        <svg width="15" height="15" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true"><path d="M6 6l12 12M18 6L6 18"/></svg>
      </button>
    </header>
    <nav role="tablist" aria-label="设置分类" class="sx-tabs">${tabButtons}</nav>
    <div class="sx-scroll">
      <section id="sx-general" role="tabpanel" aria-labelledby="sx-tab-general">
        <h3>窗口</h3>
        <div class="sx-group">
          <label class="sx-setting"><span>迷你窗始终置顶</span><input type="checkbox" role="switch" id="sx-pin"></label>
          <label class="sx-setting"><span>关闭窗口时保留在系统托盘</span><input type="checkbox" role="switch" id="sx-tray"></label>
        </div>
        <h3 id="sx-sky-title">时间背景</h3>
        <div class="sx-group sx-landscape">
          <div class="sx-skies" role="radiogroup" aria-labelledby="sx-sky-title">${skies}</div>
          <label class="sx-setting"><span>动态效果 <small>遵循系统的减少动画设置</small></span>
            <input type="checkbox" role="switch" id="sx-motion"></label>
        </div>
        <h3>语音记事</h3>
        <div class="sx-group sx-speech">
          <div class="sx-setting"><span id="sx-pause-title">停顿后自动结束</span>
            <div class="sx-delays" role="radiogroup" aria-labelledby="sx-pause-title">${delays}</div>
          </div>
          <p>按 V 或点麦克风后，12 秒内开始说话，最长可录 45 秒。</p>
          <p>按 Enter 或点停止可提前结束。本机识别普通话，不保存录音。</p>
        </div>
        <h3>快捷键</h3>
        <div class="sx-group sx-keys" tabindex="0" role="group" aria-label="快捷键">${keys}</div>
      </section>
      <section id="sx-data" role="tabpanel" aria-labelledby="sx-tab-data" hidden>
        <h3>修改记录</h3>
        <div class="sx-group">
          <button type="button" id="sx-history" aria-controls="sx-versions" aria-expanded="false"></button>
          <div id="sx-versions" hidden></div>
        </div>
        <p class="sx-note">每天最多保留 20 个历史版本。恢复某天的记录不会影响其他日期。</p>
        <h3>日程备份</h3>
        <div class="sx-group">
          <div class="sx-setting"><span>另存全部日程与修改记录</span><button id="sx-export">导出备份</button></div>
          <div class="sx-setting"><span>从文件恢复全部日期</span><button id="sx-import">恢复备份</button></div>
          <div class="sx-setting"><span>本机数据与自动备份</span><button id="sx-folder">打开数据目录</button></div>
        </div>
        <p class="sx-note">备份是明文 JSON 文件，请妥善保管。恢复前会自动备份现有日程。</p>
      </section>
      <section id="sx-updates" role="tabpanel" aria-labelledby="sx-tab-updates" hidden>
        <div class="row spread sx-feed-head">
          <h3><label for="sx-feed">更新地址</label></h3>
          <button type="button" id="sx-restore-feed" hidden>恢复官方地址</button>
        </div>
        <div class="sx-group sx-source">
          <input type="url" id="sx-feed" aria-describedby="sx-feed-note" placeholder="https://example.com/shixi/" autocomplete="off" spellcheck="false">
          <p id="sx-feed-note"></p>
          <div class="sx-controls"><button id="sx-set" hidden>保存地址</button><button class="action" id="sx-check">检查更新</button></div>
        </div>
        <p class="sx-note">仅在点「检查更新」时获取版本信息，不发送日程。确认后才会下载并安装。</p>
        <section class="sx-group" id="sx-release" hidden>
          <div class="sx-release-info">
            <b></b><span id="sx-incremental" hidden>增量更新</span>
            <span class="sx-download">下载量 <span id="sx-size"></span></span>
          </div>
          <div id="sx-progress" hidden>
            <progress id="sx-meter" aria-label="安装包下载进度" value="0" max="1"></progress>
            <div class="sx-transfer">
              <span id="sx-amount"></span><strong id="sx-percent"></strong>
              <button id="sx-stop" type="button" disabled data-locked>取消下载</button>
            </div>
          </div>
          <p id="sx-notes" hidden></p>
          <div id="sx-reuse" hidden>语音模型完整时直接复用。若有缺失，会单独询问是否下载修复。</div>
          <button class="action" id="sx-install">下载并安装</button>
        </section>
      </section>
    </div>
    <div id="sx-feedback" role="status" aria-atomic="true"></div>`;
  }
  function bindTabs(){
    const list = $('.sx-tabs');
    const tabs = [...list.querySelectorAll('[role=tab]')];
    function activate(tab){
      if (busy || tab.getAttribute('aria-selected')==='true') return;
      for (const button of tabs){
        const chosen = button===tab;
        button.tabIndex = chosen ? 0 : -1;
        button.setAttribute('aria-selected',String(chosen));
        $('#'+button.getAttribute('aria-controls')).hidden = !chosen;
      }
      $('.sx-scroll').scrollTop = 0;
      showStatus('');
      tab.focus();
    }
    for (const button of tabs) button.onclick=()=>activate(button);
    list.onkeydown=e=>{
      const i = tabs.indexOf(e.target);
      if (i<0 || e.altKey || e.ctrlKey || e.metaKey) return;
      const n = tabs.length;
      const index = {ArrowLeft:(i+n-1)%n,ArrowRight:(i+1)%n,Home:0,End:n-1}[e.key];
      if (!Number.isInteger(index)) return;
      e.preventDefault();
      activate(tabs[index]);
    };
  }
  function displayHistory(show){
    $('#sx-versions').hidden=!show;
    $('#sx-history').setAttribute('aria-expanded',String(show));
  }
  function syncFeed(){
    const input=$('#sx-feed'), feed=input.value.trim(), official=prefs.officialFeed;
    const dirty=feed!==prefs.feed, unavailable=prefs.canUpdate===false;
    input.disabled=unavailable;
    $('#sx-check').disabled=!prefs.canUpdate||!feed;
    $('#sx-set').hidden=unavailable||!dirty;
    $('#sx-restore-feed').hidden=unavailable||!official||(!dirty&&feed===official);
    $('#sx-updates .sx-note').hidden=unavailable;
    $('#sx-feed-note').textContent=unavailable?'此版本不支持在线更新。'
      :dirty?(feed?'请保存新的 HTTPS 目录。':'保存空地址将关闭更新。')
      :!feed?'更新已关闭。可填写 HTTPS 目录。'
      :feed===official?'正在使用官方地址。清空并保存可关闭更新。'
      :'填写 HTTPS 目录。清空并保存可关闭更新。';
  }
  function bindFeed(){
    const input=$('#sx-feed'), save=$('#sx-set'), restore=$('#sx-restore-feed'), check=$('#sx-check');
    input.value=prefs.feed;
    syncFeed();
    input.oninput=()=>{$('#sx-release').hidden=true;showStatus('');syncFeed();};
    input.onkeydown=e=>{
      if(e.key==='Enter'&&!e.isComposing&&!e.repeat&&!save.hidden){e.preventDefault();save.click();}
    };
    async function commitPrefs(feed){
      prefs=await call('prefs',{feed,pin:$('#sx-pin').checked,tray:$('#sx-tray').checked});
      input.value=prefs.feed;
      $('#sx-release').hidden=true;
    }
    for(const button of [save,restore])button.onclick=()=>run(async()=>{
      await commitPrefs(button===restore?prefs.officialFeed:input.value.trim());
      showStatus(button===restore?'已恢复官方地址。':prefs.feed?'已保存更新地址。':'已关闭更新源。');
    }).then(()=>{
      if(panel.open)(!button.hidden?button:!check.disabled?check:!restore.hidden?restore:input).focus();
    });
    check.onclick=()=>run(async()=>{
      const feed=input.value.trim();
      if(!prefs.canUpdate||!feed)return;
      $('#sx-release').hidden=true;
      if(feed!==prefs.feed)await commitPrefs(feed);
      showStatus('正在检查签名清单…');
      const offer=await call('check');
      if(!offer)return showStatus('当前已是最新版本。');
      showRelease(offer);
    }).then(()=>{
      if(panel.open)($('#sx-release').hidden?check:$('#sx-install')).focus();
    });
  }
  const today=()=>new Date().toLocaleDateString('sv-SE');
  function settings(dateKey){
    if(panel.open||busy||writing||document.querySelector('#modal[open]'))return;
    selectedDate=dateKey||document.querySelector('[data-date-key]')?.dataset.dateKey||today();
    panel.innerHTML=optionsView();
    bindTabs();
    $('#sx-ver').textContent='时汐 '+prefs.version;
    bindGeneral();
    bindFeed();
    $('#sx-history').textContent='查看 '+selectedDate+' 的修改记录';
    $('#sx-close').onclick=()=>panel.close();
    $('#sx-install').onclick=()=>run(async()=>{
      await saved();
      if(window.shixiHasSubDraft?.())throw Error('有未保存的小待办。请先返回清单，按 Enter 保存后再更新。');
      showStatus('请确认是否下载更新。');
      try{
        const result=await call('download');
        if(result?.recheck)$('#sx-release').hidden=true;
        showStatus(result?.cancelled?'已取消下载。':'未开始下载。');
      }finally{
        transfer=0;cancelling=false;
        $('#sx-stop').disabled=true;
        $('#sx-progress').hidden=true;
        $('#sx-install').hidden=false;
      }
    }).then(()=>{
      if(panel.open)$($('#sx-release').hidden?'#sx-check':'#sx-install').focus();
    });
    $('#sx-stop').onclick=cancelDownload;
    $('#sx-folder').onclick=()=>run(()=>call('folder'));
    $('#sx-export').onclick=()=>run(async()=>{await saved();showStatus(await call('export')?'已导出本机备份。':'');});
    $('#sx-import').onclick=()=>run(async()=>{
      await saved();
      if(window.shixiHasSubDraft?.())throw Error('请先确认或取消小待办草稿，再恢复备份。');
      const answer=await call('import');
      if(!answer)return;
      data=JSON.parse(answer.days);reload();displayHistory(false);
      showStatus('已恢复 '+answer.count+' 天的日程，原数据已备份。');
    });
    $('#sx-history').onclick=()=>run(showHistory);
    panel.showModal();
  }
  async function saved(){
    await lastChange;
    if(writing)throw Error('请等待当前修改保存。');
  }
  async function run(fn){
    if(busy)return;
    setBusy(true);showStatus('');
    try{await fn();}catch(e){showStatus(e.message,true);}
    finally{setBusy(false);}
  }
  async function showHistory(){
    const container=$('#sx-versions');
    if(!container.hidden){displayHistory(false);return;}
    await saved();
    const history=JSON.parse(await call('history',{date:selectedDate}));
    container.replaceChildren();displayHistory(true);
    if(!history.length)container.textContent='这天还没有可恢复的版本。';
    for(const snapshot of history){
      const row=document.createElement('details'),head=document.createElement('summary');
      const list=document.createElement('div'),button=document.createElement('button');
      head.textContent=snapshot.at+' · '+snapshot.items.length+' 件事';
      const hm=n=>String(Math.floor(n/60)).padStart(2,'0')+':'+String(n%60).padStart(2,'0');
      for(const item of snapshot.items){
        const line=document.createElement('p');
        line.textContent=(item.start==null?'待安排':hm(item.start))+'　'+item.title+' · '+item.mins+' 分钟'+(item.done?' ✓':'');
        if(item.subtasks?.length){
          const children=item.subtasks,summary=document.createElement('small');
          const labels=children.map(s=>(s.done?'✓ ':'○ ')+s.title);
          const preview=Array.from(labels.slice(0,3).join('　'));
          summary.textContent='小待办 '+children.filter(s=>s.done).length+'/'+children.length+'　'+
            preview.slice(0,48).join('')+(children.length>3||preview.length>48?'…':'');
          summary.title=labels.join('\n');
          line.append(document.createElement('br'),summary);
        }
        list.append(line);
      }
      button.textContent='恢复这一天';
      button.onclick=()=>run(async()=>{
        if(window.shixiHasSubDraft?.())throw Error('请先确认或取消小待办草稿，再恢复日程。');
        if(!confirm('用这个版本替换 '+selectedDate+' 的安排？'))return;
        await write({[selectedDate]:snapshot.items});
        reload();displayHistory(false);showStatus('已恢复这一天。');
      });
      row.append(head,list,button);container.append(row);
    }
  }
  panel.addEventListener('cancel',e=>{if(busy){e.preventDefault();cancelDownload();}});
  panel.addEventListener('click',e=>{
    if(e.target===panel&&!busy){
      const r=panel.getBoundingClientRect();
      if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)panel.close();
    }
  });
  const validSideSplit=n=>Number.isInteger(n)&&(n===0||(n>=20&&n<=80));
  async function setView(zoom,overview,sideDay,sideSplit){
    const changes={zoom,overview};
    if(sideDay!==undefined){
      if(typeof sideDay!=='boolean')throw Error('无效的全天栏状态。');
      changes.sideDay=sideDay;
    }
    if(sideSplit!==undefined){
      if(!validSideSplit(sideSplit))throw Error('无效的侧栏比例。');
      changes.sideSplit=sideSplit;
    }
    await call('view',changes);
    Object.assign(prefs,changes);
  }
  const ready=call('init').then(reply=>{
    data=JSON.parse(reply.days);
    prefs=reply.prefs;
    applyScene();
  });
  ready.catch(e=>{
    const error=document.createElement('p');
    error.textContent='日程加载失败，未覆盖原数据。'+e.message;
    error.style.padding='32px';document.body.replaceChildren(error);
  });
  window.shixi={
    ready,read:key=>data[key]||[],keys:()=>Object.keys(data),write,settings,
    get view(){return {zoom:prefs.zoom||100,overview:!!prefs.overview,
      sideDay:prefs.sideDay!==false,sideSplit:validSideSplit(prefs.sideSplit)?prefs.sideSplit:42};},
    setView,
    voice:(action,session)=>call('voice-'+action,{session}),
    get pauseSeconds(){return pauseOf(prefs.pauseSeconds);},
    get open(){return panel.open;},
    async toggleMini(){try{prefs=await call('mini');}catch(e){alert(e.message);}}
  };
})();
