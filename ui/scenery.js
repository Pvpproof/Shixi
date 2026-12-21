// A local, clock-driven landscape. The light moves with the hour, not a
// location or a weather feed. Keep the left side clear for the time.
(() => {
  'use strict';
  const palettes=[
    ['#a9b6e6','#e0e1f7','#f9efe6','#a2acce','#7f8dbb','#6577ab','#394e87','#fffbee'],
    ['#b8d5f8','#f6e0de','#ffe6bf','#cca9be','#9d9fc5','#777fb5','#46578e','#fffde9'],
    ['#a3cdf9','#dceefd','#fcfafd','#a8cae8','#75a8da','#5f85c4','#3a5692','#fffbee'],
    ['#a7c6fa','#dfebfe','#fff5e7','#adbce2','#7b9ed8','#557fbb','#324f87','#fffde9'],
    ['#c3b6ef','#ffddd4','#ffe2ac','#d1abc1','#b0809f','#7a6da7','#464779','#fff2be'],
    ['#919ddb','#c1c7f3','#ffe7dc','#a09dce','#7680bc','#56629e','#353f78','#fef8e4']
  ];
  const cache=new Map();
  const w=420;
  function scenery(minute) {
    const h=minute/60;
    const index=h<5?0:h<8?1:h<12?2:h<17?3:h<19?4:5;
    const moon=index===0||index===5;
    const cx=319+Math.round(20*Math.sin((h-12)/5));
    const cy=moon?43:Math.round(34+Math.min(1,Math.abs(h-12)/6)*39);
    const key=[index,cx,cy].join('-');
    if(cache.has(key))return cache.get(key);
    const [sky,mist,rim,far,mid,near,shore,sun]=palettes[index];
    let seed=51;
    function random(){seed=seed*16807%2147483647;return seed/2147483647;}
    let stars='',trees='',glints='',streaks='';
    for(let i=0;i<34;i++){
      const x=165+random()*250,y=6+random()*71;
      const r=i%6?.4+random()*.65:1.2;
      stars+=`<circle cx="${x|0}" cy="${y|0}" r="${r.toFixed(1)}" opacity="${(.4+random()*.5).toFixed(1)}"/>`;
    }
    for(let i=0;i<44;i++){
      const x=295+random()*135;
      const base=153-Math.pow((x-295)/135,1.15)*45;
      const size=(3+random()*13)*(x-225)/154;
      trees+=`<path transform="translate(${x.toFixed(1)} ${base.toFixed(1)}) scale(${(size/14).toFixed(2)})" d="M0-15l-2.3 6h1.2l-2.3 4.2H-2L-4.5 2h9L2-5h1.5L1-9h1.5z"/>`;
    }
    for(let i=0;i<43;i++){
      const y=random()*31;
      glints+=`M${Math.round(cx+(random()-.65)*(16+y*2))} ${(115+y).toFixed(1)}h${(3+random()*14).toFixed(0)}`;
    }
    for(let i=0;i<29;i++)streaks+=`M${(115+random()*305)|0} ${(116+random()*41)|0}h${(6+random()*17)|0}`;
    // An intentionally shallow viewBox keeps the lake visible in a slim window.
    const art=`<svg class="scenery" viewBox="0 0 420 162" preserveAspectRatio="none" aria-hidden="true">
      <defs>
        <linearGradient id="sky" x2="0" y2="1"><stop stop-color="${sky}"/><stop offset=".45" stop-color="${mist}"/><stop offset=".7" stop-color="${rim}"/><stop offset=".72" stop-color="${mist}"/><stop offset="1" stop-color="${mid}"/></linearGradient>
        <linearGradient id="veil" x2="1" y2=".2"><stop stop-color="#f5f8ff"/><stop offset=".36" stop-color="#f5f8ff" stop-opacity=".9"/><stop offset=".81" stop-color="#fafaff" stop-opacity="0"/></linearGradient>
        <radialGradient id="glow"><stop stop-color="${sun}" stop-opacity=".85"/><stop offset="1" stop-color="${sun}" stop-opacity="0"/></radialGradient>
      </defs>
      <path fill="url(#sky)" d="M0 0H420V162H0z"/>
      <circle cx="${cx}" cy="${cy}" r="78" fill="url(#glow)" opacity="${moon?.48:1}"/>
      <g fill="${sun}">${moon?stars:''}${moon?
        `<path transform="translate(${cx},${cy}) rotate(-21)" d="M-3-15a16 16 0 1 0 18 18A15 15 0 0 1-3-15Z"/>`:
        `<circle cx="${cx}" cy="${cy}" r="17"/>`}</g>
      <path fill="#fff" opacity="${moon?.14:.48}" d="M148 43q47-3 78-5 16-8 31-2 18 0 26 3l28 2zm121 26 30-4 21-1 7-3 15-2q12-3 19 1 18-1 22 3l43 3z"/>
      <path fill="${far}" d="M0 86l103 4 46-9 12 1 25-6 18 8 22 4 18 8 33-13 14 3 25-6 14-9 9 1 29-18 7 5 10 5 18 10 17 4v35H0Z"/>
      <path fill="#fff" opacity=".51" d="m324 75 15-3 29-18 7 5 10 5-11-3-3 2-6-4-14 11 1-4-10 8-7 1-10 5z"/>
      <path fill="${mid}" d="M0 74l75-6 50 7 17-3 34 5 15 6 27 7 21 9 13 2 25 5 25 8H0zm237 39 30-5 23-8 11-1 24-7 17-2 29-12 14-1 35-12v48z"/>
      <path fill="${near}" d="M277 114c36-3 46-11 63-12s28-12 42-12l38-9v33zM0 82l116 6 36 5 24 9 16 2 47 12H0z"/>
      <path stroke="${mid}" d="${streaks}" stroke-width=".75" opacity=".5"/>
      <path stroke="${sun}" d="${glints}" stroke-linecap="round" stroke-width="1.2" opacity=".8"/>
      <g fill="${shore}"><path d="M0 132q34-5 81 3t105 18l43 9H0zm420-24-12 2-21 10-18 7-22 9-18 6-17 8-34 5-15 7h157z"/>${trees}</g>
      <path stroke="${shore}" d="M247 64q4-1 7 2 2-4 6-4m-27-7q3 0 5 2 1-3 5-4" fill="none" stroke-width="1.35" stroke-linecap="round" opacity=".85"/>
      <path fill="url(#veil)" d="M0 0H420V162H0z"/>
    </svg>`;
    if(cache.size>=6)cache.clear();
    cache.set(key,art);
    return art;
  }
  window.scenery=scenery;
})();
