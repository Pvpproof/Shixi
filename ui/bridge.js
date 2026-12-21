// Only the packaged, local page can talk to this host. No browser storage fallback.
(() => {
  'use strict';
  const host = window.chrome?.webview;
  const panel = document.createElement('dialog');
  panel.id = 'sx-options';
  panel.setAttribute('aria-label','时隙设置');
  document.body.append(panel);
  const css = document.createElement('link');
  css.rel = 'stylesheet';
  css.href = 'options.css';
  document.head.append(css);
  const $ = selector => panel.querySelector(selector);
  const copy = value => JSON.parse(JSON.stringify(value));
  const pending = new Map();
  const unsaved = new Map();
  let nextId = 0, data = {}, prefs = {}, lastChange = Promise.resolve(), selectedDate = '', busy = false;
  function call(op,params={}) {
    return new Promise((resolve,reject)=>{
      const id = ++nextId;
      if (!host) return reject(Error('请从时隙桌面程序启动。'));
      pending.set(id,{resolve,reject});
      try {host.postMessage({id,op,...params});}
      catch(err){pending.delete(id);reject(err);}
    });
  }
  host?.addEventListener('message',async ({data:m})=>{
    if (m.op === 'beforeExit') {
      await lastChange;
      host.postMessage({op:'closing',id:++nextId,saved:unsaved.size===0&&!busy,editing:!!document.querySelector('#modal[open] #editor')});
      if (unsaved.size) warnSave();
      return;
    }
    const p=pending.get(m.id);
    if (!p) return;
    pending.delete(m.id);
    if(m.ok)p.resolve(m.result);else p.reject(Error(m.error||'操作未能完成。'));
  });

  const banner=document.createElement('aside');
  banner.id='sx-failure';
  banner.hidden=true;
  banner.innerHTML='<span></span><button>重试保存</button><button>放弃未保存的修改</button>';
  document.body.append(banner);
  const [retry,discard]=banner.querySelectorAll('button');
  function warnSave(err) {
    banner.hidden=false;
    if(err) banner.querySelector('span').textContent='尚未保存，退出前请先重试。'+err.message;
  }
  function persist(date,items) {
    const json=JSON.stringify(items);
    data[date]=copy(items);
    const token = {};
    unsaved.set(date,token);
    // Post immediately, preserving WebView2 message order even on fast successive edits.
    const write=call('save',{date,items:json}).then(()=>{
      if(unsaved.get(date)===token) unsaved.delete(date);
      if(!unsaved.size)banner.hidden=true;
    }).catch(e=>{if(unsaved.get(date)===token)warnSave(e);});
    lastChange=Promise.all([lastChange,write]).then(()=>{});
    return lastChange;
  }
  retry.onclick=()=>{for(const key of Array.from(unsaved.keys()))persist(key,data[key]);};
  discard.onclick=async()=>{
    if(!confirm('放弃未能写入磁盘的修改，重新打开已保存的日程？'))return;
    try{
      await lastChange;
      data=JSON.parse((await call('init')).days);unsaved.clear();banner.hidden=true;reload();
    }catch(e){warnSave(e);}
  };
  function reload(){window.dispatchEvent(new Event('shixi:reload'));}
  function showStatus(msg,error=false){
    const node=$('#sx-feedback');if(node){node.textContent=msg;node.classList.toggle('negative',error);}
  }
  function setBusy(flag) {
    busy=flag;
    for(const b of panel.querySelectorAll('button:not([data-locked]),input'))b.disabled=flag;
    panel.setAttribute('aria-busy',String(flag));
  }
  function setting(text,rest){
    return '<div class="sx-setting"><span>'+text+'</span>'+rest+'</div>';
  }
  async function commitPrefs(){
    const feed=$('#sx-feed').value.trim();
    prefs=await call('prefs',{feed,pin:$('#sx-pin').checked,tray:$('#sx-tray').checked});
    $('#sx-feed').value=prefs.feed;
    $('#sx-release').hidden=true;
  }
  const today=()=>new Date().toLocaleDateString('sv-SE');
  function settings(dateKey){
    if(panel.open||busy||document.querySelector('#modal[open]'))return;
    selectedDate=dateKey||document.querySelector('[data-date-key]')?.dataset.dateKey||today();
    panel.innerHTML=[
      '<div class="sx-head"><h2>设置</h2><span id="sx-ver"></span><button id="sx-close" type="button" title="关闭" aria-label="关闭">×</button></div>',
      '<div class="sx-scroll">',
      '<h3>窗口</h3>',
      setting('<label for="sx-pin">迷你窗始终置顶</label>','<input type="checkbox" id="sx-pin">'),
      setting('<label for="sx-tray">关闭窗口时保留在系统托盘</label>','<input type="checkbox" id="sx-tray">'),
      '<h3>本机日程</h3>',
      '<p>日程和修改记录仅保存在本机。导出的备份为明文文件，请妥善保管。</p>',
      '<div class="sx-controls"><button id="sx-export">导出备份</button><button id="sx-import">恢复备份</button><button id="sx-folder">打开数据目录</button></div>',
      '<button id="sx-history"></button><div id="sx-versions" hidden></div>',
      '<h3>软件更新</h3>',
      '<p>留空时不检查更新。手动检查仅请求版本清单，确认后才下载安装包。日程内容不参与请求。</p>',
      '<label for="sx-feed">更新服务器目录</label><input type="url" id="sx-feed" placeholder="https://example.com/shixi/" autocomplete="off" spellcheck="false">',
      '<div class="sx-controls"><button id="sx-set">保存地址</button><button id="sx-check">检查更新</button></div>',
      '<section id="sx-release" hidden><b></b><p></p><button id="sx-install">下载并安装</button></section>',
      '</div><div id="sx-feedback" role="status"></div>'
    ].join('');
    $('#sx-ver').textContent='时隙 '+prefs.version;
    $('#sx-pin').checked=prefs.pin;
    $('#sx-tray').checked=prefs.tray;
    $('#sx-feed').value=prefs.feed;
    $('#sx-history').textContent='查看 '+selectedDate+' 的修改记录';
    $('#sx-close').onclick=()=>panel.close();
    for (const name of ['pin','tray']){
      $('#sx-'+name).onchange=async()=>{
        try{
          setBusy(true);
          prefs=await call('prefs',{feed:prefs.feed,pin:$('#sx-pin').checked,tray:$('#sx-tray').checked});
          $('#sx-release').hidden=true;showStatus('窗口偏好已保存。');
        }catch(e){$('#sx-'+name).checked=prefs[name];showStatus(e.message,true);}
        finally{setBusy(false);}
      };
    }
    $('#sx-feed').oninput=()=>{$('#sx-release').hidden=true;showStatus('地址修改后请点「保存地址」。');};
    $('#sx-set').onclick=()=>run(async()=>{await commitPrefs();showStatus(prefs.feed?'已保存更新地址。':'已关闭更新源。');});
    $('#sx-check').onclick=()=>run(async()=>{
      if(!$('#sx-feed').value.trim())throw Error('请先填写 HTTPS 更新目录。');
      if(!prefs.canUpdate)throw Error('此版本未配置更新公钥。');
      await commitPrefs();showStatus('正在检查签名清单…');
      const offer=await call('check');
      if(!offer)return showStatus('当前已是最新版本。');
      $('#sx-release b').textContent='可用版本 '+offer.version;
      $('#sx-release p').textContent=offer.notes;
      $('#sx-release').hidden=false;
      $('#sx-release').scrollIntoView({block:'nearest'});showStatus('更新清单签名已验证。');
    });
    $('#sx-install').onclick=()=>run(async()=>{
      await saved();showStatus('请确认更新，下载完成后将校验安装包…');
      await call('download');showStatus('已取消。');
    });
    $('#sx-folder').onclick=()=>run(()=>call('folder'));
    $('#sx-export').onclick=()=>run(async()=>{await saved();showStatus(await call('export')?'已导出本机备份。':'');});
    $('#sx-import').onclick=()=>run(async()=>{
      await saved();
      const answer=await call('import');
      if(!answer)return;
      data=JSON.parse(answer.days);reload();$('#sx-versions').hidden=true;
      showStatus('已恢复 '+answer.count+' 天的日程，原数据已备份。');
    });
    $('#sx-history').onclick=()=>run(showHistory);
    panel.showModal();
  }
  async function saved(){
    await lastChange;
    if(unsaved.size)throw Error('仍有未写入磁盘的修改。请关闭设置，重试保存。');
  }
  async function run(fn){
    if(busy)return;
    setBusy(true);showStatus('');
    try{await fn();}catch(e){showStatus(e.message,true);}
    finally{setBusy(false);}
  }
  async function showHistory(){
    const container=$('#sx-versions');
    if(!container.hidden){container.hidden=true;return;}
    await saved();
    const history=JSON.parse(await call('history',{date:selectedDate}));
    container.replaceChildren();container.hidden=false;
    if(!history.length)container.textContent='这天还没有可恢复的版本。';
    for(const snapshot of history){
      const row=document.createElement('details'),head=document.createElement('summary');
      const list=document.createElement('div'),button=document.createElement('button');
      head.textContent=snapshot.at+' · '+snapshot.items.length+' 件事';
      const hm=n=>String(Math.floor(n/60)).padStart(2,'0')+':'+String(n%60).padStart(2,'0');
      for(const item of snapshot.items){
        const line=document.createElement('p');
        line.textContent=(item.start==null?'待安排':hm(item.start))+'　'+item.title+' · '+item.mins+' 分钟'+(item.done?' ✓':'');
        list.append(line);
      }
      button.textContent='恢复这一天';
      button.onclick=()=>run(async()=>{
        if(!confirm('用这个版本替换 '+selectedDate+' 的安排？'))return;
        await persist(selectedDate,snapshot.items);await saved();
        reload();container.hidden=true;showStatus('已恢复这一天。');
      });
      row.append(head,list,button);container.append(row);
    }
  }
  panel.addEventListener('cancel',e=>{if(busy)e.preventDefault();});
  panel.addEventListener('click',e=>{
    if(e.target===panel&&!busy){
      const r=panel.getBoundingClientRect();
      if(e.clientX<r.left||e.clientX>r.right||e.clientY<r.top||e.clientY>r.bottom)panel.close();
    }
  });
  const ready=call('init').then(reply=>{data=JSON.parse(reply.days);prefs=reply.prefs;});
  ready.catch(e=>{
    const error=document.createElement('p');
    error.textContent='日程加载失败，未覆盖原数据。'+e.message;
    error.style.padding='32px';document.body.replaceChildren(error);
  });
  window.shixi={
    ready,read:key=>copy(data[key]||[]),save:persist,settings,
    get open(){return panel.open;},
    async toggleMini(){try{prefs=await call('mini');}catch(e){alert(e.message);}}
  };
})();
