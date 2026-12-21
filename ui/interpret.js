// Parse a single short dictation or keyboard entry. This module receives text only.
// A caller must show the draft (including warning) before saving it.
(() => {
  'use strict';
  const DAY = 1440;
  const pad = n => String(n).padStart(2, '0');
  const key = d => d.getFullYear() + '-' + pad(d.getMonth()+1) + '-' + pad(d.getDate());
  const asDate = s => new Date(s+'T12:00:00');
  const validDay = s => typeof s === 'string' && /^[1-9]\d{3}-\d\d-\d\d$/.test(s) && key(asDate(s))===s;
  function offset(day, days) {
    const d = asDate(day);
    d.setDate(d.getDate()+days);
    return key(d);
  }

  // Support both ASR forms (零九、三十五) and mixed forms (二十5).
  const digit = '零一二三四五六七八九';
  const numbers = '[0-9零〇一二两三四五六七八九十百千]{1,8}';
  function integer(text) {
    const s = text.replace(/[零〇一二两三四五六七八九]/g,
      v => String(v==='〇'?0:v==='两'?2:digit.indexOf(v)));
    if (/^\d+$/.test(s)) return Number(s);
    const m = /^(?:(\d)千)?0?(?:(\d)百)?0?(?:(\d?)十)?0?(\d)?$/.exec(s);
    if (!m) return NaN;
    return (m[1]||0)*1000 + (m[2]||0)*100 + (m[3]===''?1:m[3]||0)*10 + Number(m[4]||0);
  }

  // A span is masked before looking for the next kind of token. In particular
  // the 30 in 9点30分 must never become a separate duration.
  const DATE = '\x01', TIME = '\x02', DURATION = '\x03';
  const trimPunctuation = s => s.replace(/^[\s,，。.!！、:：;；?？]+|[\s,，。.!！、:：;；?？]+$/g,'');
  // Keep commands at clause boundaries. “提醒我” is a request to save an
  // entry. “提醒小王” and “记录三点建议” are actions in their own right.
  function stripRequest(s) {
    return trimPunctuation(s
      .replace(/^(?:[嗯呃唉诶]+[,。 ]*|那个[,。 ]+|那个(?=麻烦|我想|请|帮我|给我)|那就)+/,'')
      .replace(/^(?:先|顺便)?(?:麻烦你?|请你?)?(?:你?帮我|替我|给我|我要|我想要?|你)?(?:记一笔|记个事儿?|记一下子?|记下来|记下|记住|记得|别忘了?|记录一下|提醒我(?:一下)?|提醒一下我|(?:新建|添加|加|记录|安排|排|设|设置)(?:一?[个条笔])?(?:日程|事项|安排|计划|提醒|时间)|安排一下)[啊呀吧]?[,。: ]*/,'')
      .replace(/^(?:麻烦你?|请你?)?(?:你?帮我|给我(?=记|安排|添加|加|留|排)|替我|我要|我想要?|我打算)(?:记录|安排|添加|记)?(?:一?[个条](?!半?(?:小时|钟头)))?[,。: ]*/,''));
  }
  function normalise(text) {
    return stripRequest(trimPunctuation(text.normalize('NFKC')
      .replace(/[\x00-\x1f]/g,' ').replace(/\s+/g,' ')
      .replace(/(?<=[\u3400-\u9fff]) (?=[\u3400-\u9fff])/g,'')
      .replace(/(?<=[0-9]) (?=[年月日号天点时分刻秒:])/g,'')
      .replace(/(?<=[点年月周时:]) (?=\d)/g,'')
      .replace(/(?<=[0-9]) (?=个?半?小时|个?钟头|min\b|[hm]\b)/gi,'')
      .replace(/(\d) (\d)(?=[:点分]|分钟)/g,'$1$2')
      .replace(/(\d:\d) (\d)(?!\d)/g,'$1$2')
      .replace(/\bp\s*p\s*t\b/gi,'PPT')
      .replace(/([\u3400-\u9fff])(?=PPT\b)/g,'$1 ').replace(/\bPPT(?=[\u3400-\u9fff])/g,'PPT ')
      .replace(/(?<![早晚上午晨里夜时\d零一二三四五六七八九十])([零一两二三四五六七八九])点五(?=个?小时)/g,'$1.5')
      .replace(/(?<![小大晓阿])([今明昨后前])儿个?(?!子|女|童|科|歌)/g,'$1天')
      // Short days also occur after the title with no pause in ASR text.
      // Protect names such as 小明 in “跟小明晚上七点吃饭”.
      .replace(/(?<![小大阿晓说证照声发])(?<![跟和让与请叫找问给][\u3400-\u9fff])([今明昨])(早上?|晚上?|晨)(?!点|餐|饭)/g,
        (_,day,part) => day+'天'+(part[0]==='晚'?'晚上':'早上'))));
  }

  const relativeDays = {大前天:-3,前天:-2,昨天:-1,今天:0,明天:1,后天:2,大后天:3,今日:0,明日:1,后日:2};
  const days = new RegExp([
    '(?<relative>'+Object.keys(relativeDays).join('|')+')',
    '(?<delta>'+numbers+')天(?:以|之)?(?<direction>后|前)',
    '(?<week>上上|上|下下|下|这|本)?个?(?:周|星期|礼拜)(?<weekday>[一二三四五六日天1-7])',
    '(?:(?<year>'+numbers+')年|(?<yearWord>今年|明年|后年))?(?<month>'+numbers+')月(?<day>'+numbers+')(?:日|号)?',
    '(?<!\\d)(?<isoYear>\\d{4})[-/.](?<isoMonth>\\d{1,2})[-/.](?<isoDay>\\d{1,2})(?!\\d)',
    '^(?<slashMonth>\\d{1,2})/(?<slashDay>\\d{1,2})(?=\\s|$)',
    '(?<monthWord>这个月|本月|下个月|下月)(?<ordinal>'+numbers+')(?:日|号)',
    '^(?<numberedDay>'+numbers+')号(?!线|楼|馆|门|车|柜|房|桌|窗|台|票|机|店|院|公路|地铁)'
  ].join('|'),'g');
  function dateValue(g, today) {
    const ref = asDate(today);
    if (g.relative) return offset(today,relativeDays[g.relative]);
    if (g.delta) return offset(today,integer(g.delta)*(g.direction==='后'?1:-1));
    if (g.weekday) {
      const wd = Number(g.weekday) || (g.weekday==='天'?7:'一二三四五六日'.indexOf(g.weekday)+1);
      const distance = wd-(ref.getDay()||7);
      return offset(today, g.week ? distance + 7*({上上:-2,上:-1,本:0,这:0,下:1,下下:2})[g.week] :
        (distance+7)%7);
    }
    if (g.isoYear) return g.isoYear+'-'+pad(g.isoMonth)+'-'+pad(g.isoDay);
    if (g.numberedDay) {
      const n = pad(integer(g.numberedDay));
      ref.setDate(1);
      for (let i=0; i<3; i++) {
        const day = key(ref).slice(0,-2)+n;
        if (day>=today && validDay(day)) return day;
        ref.setMonth(ref.getMonth()+1);
      }
      return null;
    }
    if (g.monthWord) {
      ref.setDate(1);
      if (g.monthWord.startsWith('下')) ref.setMonth(ref.getMonth()+1);
      return key(ref).slice(0,-2)+pad(integer(g.ordinal));
    }
    const suffix = '-'+pad(integer(g.month||g.slashMonth))+'-'+pad(integer(g.day||g.slashDay));
    if (g.year) return integer(g.year)+suffix;
    if (g.yearWord) return (ref.getFullYear()+({今年:0,明年:1,后年:2})[g.yearWord])+suffix;
    // Bare month/day means the next occurrence, including a possible leap day.
    for (let i=0; i<=8; i++) {
      const value = (ref.getFullYear()+i)+suffix;
      if (value>=today && validDay(value)) return value;
    }
    return null;
  }

  const period = '凌晨|清晨|一早|早上|早晨|上午|中午|午后|下午|傍晚|晚上|夜里|夜间|深夜';
  const join = '(?:一直)?(?:到|至|~|—|–|-{1,2})';
  // “下午三到四点” omits 点 after the first hour. Don't add 点 to the
  // minutes in “15:20-16:30” or “三点二十到四点”.
  const shortRange = new RegExp('(?<![0-9零〇一二两三四五六七八九十:点时])('+numbers+')\\s*('+join+')\\s*(?=(?:'+period+')?\\s*'+numbers+'(?:点|时|:))','g');
  const clocks = new RegExp('(?:(?<period>'+period+'|早|晚)[,、 ]*(?:(?:大致|大约|大概|差不多|估计|约)[,、 ]*)?)?(?<![第0-9零〇一二两三四五六七八九十])(?<hour>'+numbers+')'+
    '(?::(?<digital>'+numbers+')(?:分)?|(?:点|时)(?!间|候)'+
    '(?:(?:过(?=[一三]刻))?(?<fraction>半(?!个?小时|钟头)|一刻|三刻)(?:钟)?|钟|(?:过)?(?<minute>'+numbers+')分(?!钟)|'+
    '(?<bare>[0-9零〇一二两三四五六七八九十]{2,3}|十)(?![0-9零〇一二两三四五六七八九十分个小人号页章公米名元]))?)'+
    '(?:整(?!理|修|顿|改|合|数|体|形|装))?','g');
  function isClock(token, text) {
    const {period, hour, digital} = token.groups;
    const before = text.slice(0,token.index), after = text.slice(token.index+token[0].length);
    // 一点 can indicate quantity (“多买一点水果”) or a slight change (“晚一点”).
    // A clock qualifier such as 中午、一点钟 or 一点半 should still win.
    if (/^[一1]$/.test(hour) && token[0].endsWith('点') &&
        (/^[早晚]$/.test(period) || (!period &&
          /(?:[买多少存加放吃喝带备留拿早点来学读写做省慢快轻重补]|提前|延后|推迟)$/.test(before)))) return false;
    return period || digital ||
      !/^(?:建议|想法|意见|要求|原因|说明|内容|小结|注意|区别|几|多|点|式|小事|东西)/.test(after);
  }
  const minus = '(?:还)?差(?:([一三])刻钟?|('+numbers+')分钟?)';
  const beforeHour = new RegExp(minus+'(?:到)?\\s*$');
  const afterHour = new RegExp('^\\s*'+minus);

  function clockValue(g, inherited, isEnd) {
    const part = g.period || inherited;
    let h = integer(g.hour);
    const m = ({半:30,一刻:15,三刻:45})[g.fraction] || integer(g.digital || g.minute || g.bare || '0');
    const night = /^(晚|晚上|夜里|夜间|深夜)$/.test(part);
    if (h===12 && part==='凌晨') h=0;
    else if (h===12 && night) h=24;
    else if (h>0 && h<12 && (/^(午后|下午|傍晚)$/.test(part) ||
        (night && h>=5) || (part==='中午' && h<=5))) h+=12;
    if (!Number.isInteger(h+m) || m>59 || h*60+m>DAY || (!isEnd && h===24)) return null;
    return h*60+m;
  }

  const hours = '(?:(?<half>半)个?|(?<hours>'+numbers+')(?:\\.(?<decimal>\\d{1,2}))?个?(?<andHalf>半)?)'+
    '(?:小时|钟头|钟(?!表|声|点|楼)|h(?:rs?)?\\b|h(?=\\d))(?<tailHalf>半)?';
  const minutes = numbers+'(?:刻钟|刻(?=(?:之|以)?后)|分钟|分(?![数值队组析配享类区散])|min(?:utes?)?s?\\b|m\\b)';
  const durations = new RegExp('(?<!第)(?:'+hours+'(?:\\s*(?<extra>'+minutes+'))?|(?<only>'+minutes+'))','gi');
  function durationValue(g) {
    let amount = g.hours ? integer(g.hours) : 0;
    if (g.decimal) amount += Number('0.'+g.decimal);
    if (g.half || g.andHalf || g.tailHalf) amount+=.5;
    const m = g.extra || g.only;
    const tail = m ? integer(new RegExp('^'+numbers).exec(m)[0]) * (/刻钟?$/.test(m)?15:1) : 0;
    return Math.round(amount*60)+tail;
  }

  const vague = /过一会儿?|过会儿?|等一?会儿?|等一下|一会儿|稍后|晚点儿?(?!名)|(?:[早晚]|提前|推迟|延后)[一1]点|改天|有空时|抽空|(?:上班|下班|放学|起床|回家|到家)(?:之|以)?后|点(?:多|几分)|吃完饭|饭后/;
  const revision = /说错了?|改口|算了[,。 ]|[,。 ]算了$|不对(?:了|[,。 ]|改|是|应该)|[啊哦呃]不[,。 ]|(?:改到|推迟到|延到|换到|改成|不对|还是|不是|[啊哦呃]不)(?:了|应该是|是)?[,。 ]*(?:[\x01\x02]|[早晚]|凌晨|上午|下午|中午|下周|明天|今天|后天|[0-9零一两二三四五六七八九十]+[点时分:])/;
  const sequence = /然后(?!结束|到)|接着再?|另外再?|之后再|顺便再|先.+?(?:再(?!过)|[,。 ]后去)|[,。 ]再(?!过)/;

  function clean(s) {
    // Temporal tokens may appear in any order. Only remove connecting words
    // attached to a token, so names and ordinary numbers survive in the title.
    const timed = /[\x01-\x03]/.test(s);
    let title = stripRequest(s
      .replace(/^把[\x01\x02\s]+(?:留给|用来|用在|留作|空出来)/,'')
      .replace(/^(?:请)?(?:计划|安排|提醒我|记下|记录|添加|新建)(?:在|到)?\s*(?=[\x01\x02])/,'')
      .replace(/^(?:我得|我)(?=在?[\x01\x02])/,'')
      .replace(/(?:[啊呀呢][, ]*(?:那个[, ]*)?|那个[, ]+)(?=[\x01\x02])/g,'')
      .replace(/(?:就)?(?:(?:开始)?时间)?(?:放在|放到|排在|排到|安排在|安排到|定在|定到|是|为|从|在)\s*(?=[\x01\x02])/g,'')
      .replace(/(?:就|大概|差不多|大约|大致|估计|约|时间)\s*(?=[\x01\x02])/g,'')
      .replace(/(?:一会儿|稍后)[, ]*(?=\x02)/g,'')
      .replace(/\x02\s*(?:开始|的时候|左右|再(?!见|次|生|版))/g,TIME)
      .replace(/\x03\s*(?:的?时间|左右|应该够了|就够了|就好|就行了?)/g,DURATION)
      .replace(/(?:就|时间)?(?:(?:持续时间|时长|差不多|预计|估计|大概|大约|持续|需要|用时|共计|耗时|总共|为期|共|约|安排|大致|得|花个?|预?留[个出]?|抽[个出]?)(?:是|为|用|有)?\s*){1,3}(?=\x03)/g,'')
      .replace(/(?:安排)?一?个\s*\x03的?会(议)?/g,'会$1')
      // Spoken Chinese often repeats the verb before a duration.
      .replace(/([学读看聊写练跑开做讲谈玩听])([^,\x03]{1,20}?)(?:[, ](?:大概|估计|差不多)?)?\1个?\s*(?=\x03)/g,'$1$2')
      .replace(/[\x01-\x03]\s*的/g,'')
      .replace(/[\s,，。:;、]*[\x01-\x03][\s,，。:;、]*/g,' ')
      .trim().replace(/\s+/g,' ').replace(/(?<=[\u3400-\u9fff]) (?=[\u3400-\u9fff])/g,''));
    if (timed) title = stripRequest(title
      .replace(/^[呢呀啊][, ]*/,'')
      .replace(/^(?:叫我(?:一声|一下)?(?=起来|起床|去|把|来|做|给|买|带|出门)|要(?=去|跟|和|给|交|开|做|买|写|把|找|回))/,'')
      .replace(/(?:[啊呀呢]|(?<![网酒贴书清茶餐])吧)$/,''));
    return title;
  }

  function interpretPlan(raw, context={}) {
    const clock = new Date();
    const today = validDay(context.today) ? context.today : key(clock);
    const date = validDay(context.date) ? context.date : today;
    const now = Number.isInteger(context.now) && context.now>=0 && context.now<DAY ?
      context.now : clock.getHours()*60+clock.getMinutes();
    const spoken = String(raw??'').trim();
    const source = normalise(spoken);
    const draft = {title:source, date, start:null, mins:30, warning:'',
      hasDate:false, hasTime:false, hasDuration:false};
    // Keep all the words for manual editing instead of silently dropping a
    // second request, an invalid date or a time that crosses midnight.
    const uncertain = warning => ({...draft, date:validDay(draft.date)?draft.date:date,
      title:spoken, start:null, hasTime:false, warning});
    const multiple = () => uncertain('可能有多个时间或事项，请一次只添加一件事。');
    const crossing = () => uncertain('时段跨过了午夜，请分两天安排。');
    const badClock = () => uncertain('这个时间无效，请核对起止时间。');
    if (!source) return draft;
    if (source.length>512) return uncertain('内容过长，请简短描述一件事。');
    if (/每(?:隔?[0-9零一两二三四五六七八九十]*个?)?(?:天|周|星期|礼拜|月|日|年|工作日)/.test(source))
      return uncertain('一次只能添加一天，请选择具体日期。');

    let s = source;
    const dateTokens = [...s.matchAll(days)];
    if (dateTokens.length>1) return revision.test(source) ? uncertain('可能有改口，请确认最终日期和时间。') : multiple();
    if (dateTokens.length) {
      const value = dateValue(dateTokens[0].groups,today);
      if (!validDay(value)) return uncertain('这个日期无效，请重新选择。');
      draft.date = value;
      draft.hasDate = true;
      s = s.replace(days, DATE);
    }

    if (revision.test(s)) return uncertain('可能有改口，请确认最终时间。');
    if (sequence.test(s)) return multiple();
    if (!draft.hasDate && /(?:下周|本周|星期|周末|下个月|下月|改天)/.test(s))
      return uncertain('没有具体日期，请核对日期。');
    if (/(?:提前|提早).*(?:提醒|通知|叫我)|(?:提醒|通知).*(?:提前|提早)/.test(s))
      return uncertain('这里只记录日程，不能提前提醒。请确认开始时间。');

    // Treat ranges as one time token so a following duration cannot silently
    // override the stated end time.
    s = s.replace(shortRange,'$1点$2');
    const stamps = [...s.matchAll(clocks)].filter(token => isClock(token,s));
    if (stamps.length>2) return multiple();
    let ambiguousClock = false;
    if (stamps.length) {
      const [first,last] = stamps;
      // “明天早上游泳八点到九点” has a separate part of day. Use it only
      // if there is a single unambiguous modifier before the clock.
      const prefix = s.slice(0,first.index);
      const modifiers = prefix.match(new RegExp('(?:'+period+')(?!茶|好)','g'));
      let before = prefix;
      if (!first.groups.period && modifiers?.length===1) {
        first.groups.period = modifiers[0];
        before = prefix.replace(modifiers[0],'');
      }
      let start = clockValue(first.groups,'',false);
      if (start==null) return badClock();
      let stop = first.index+first[0].length;
      // The offset in “差一刻六点” or “六点差十分” belongs to the
      // clock, not to the duration of the activity.
      const lead = beforeHour.exec(before), tail = afterHour.exec(s.slice(stop));
      const adjustment = lead || tail;
      if (adjustment) {
        const n = integer(adjustment[1] || adjustment[2]) * (adjustment[1]?15:1);
        if ((lead && tail) || start%60 || !Number.isInteger(n) || n<1 || n>=60 || n>start)
          return badClock();
        start-=n;
        if (lead) before=before.slice(0,lead.index);
        if (tail) stop+=tail[0].length;
      }
      let between = '';
      if (last) {
        // “三点开会到四点” and “三点开会，四点结束” describe one event.
        const middle = s.slice(stop,last.index);
        const connector = new RegExp('\\s*(?:开始|持续)?\\s*'+join+'\\s*$').exec(middle);
        stop = last.index+last[0].length;
        const finish = /^\s*(?:左右)?(?:结束|为止)/.exec(s.slice(stop));
        if (!connector && !finish) return multiple();
        if (start<720 && !first.groups.period && !first.groups.digital && last.groups.period)
          return uncertain('请确认开始时间是上午还是下午。');
        between = trimPunctuation(middle.slice(0,connector?.index));
        if (finish) stop+=finish[0].length;
        let end = clockValue(last.groups,first.groups.period,true);
        if (end==null || end===start) return badClock();
        if (start && end===0) end=DAY;
        if (start>=600 && start<780 && end>=60 && end<360 &&
            !last.groups.period && !last.groups.digital) {
          end+=720;
          draft.warning='按下午结束计算，请核对结束时间。';
        }
        if (end<start) return crossing();
        draft.mins = end-start;
        draft.hasDuration = true;
      }
      if (/^\s*(?:之前|以前|前(?!往|去|进|台|门|端|期))/.test(s.slice(stop)) ||
          (!last && /(?:截至|截止|直到|持续到|(?<!排|定|放)到)$/.test(before)))
        return uncertain('听到的是截止时间，请指定开始时间。');
      if (afterHour.test(s.slice(stop)) ||
          /^\s*(?:多(?!人)|出头|前后|以后|之后|之间|后(?!勤|台|续|期|院|门|天))/.test(s.slice(stop)))
        return uncertain('没有具体开始时间，请确认后再安排。');
      ambiguousClock = !first.groups.period && !first.groups.digital &&
        integer(first.groups.hour)>=1 && integer(first.groups.hour)<12 &&
        !last?.groups.period && !last?.groups.digital;
      draft.start = start;
      draft.hasTime = true;
      s = before+TIME+between+s.slice(stop);
    }

    const relative = delta => {
      if (draft.hasTime || (draft.hasDate && draft.date!==today)) return false;
      const t = now+delta;
      draft.date = offset(today,Math.floor(t/DAY));
      draft.hasDate = true;
      draft.start = t%DAY;
      draft.hasTime = true;
      return true;
    };
    // Colloquial “过一刻” omits 钟. Clock fractions are already masked.
    s = s.replace(/过([一三])刻(?!钟)/g,'过$1刻钟');
    let statedDuration = false;
    // Read right to left so removing a token never shifts a later index.
    for (const token of [...s.matchAll(durations)].reverse()) {
      const n = durationValue(token.groups);
      const left = s.slice(0,token.index);
      const right = s.slice(token.index+token[0].length);
      const fromNow = /^\s*(?:之后|以后|后)/.exec(right);
      const after = /(?:^|[ ,\x01]|大概|差不多|大约|大致)(?:再?过|等)(?:大概|大约|差不多)?\s*$/.exec(left);
      if (/(?:提前|提早)$/.test(left) || /^(?:之前|以前)/.test(right))
        return uncertain('只听到了时间差，请确认开始时间。');
      if (token[0].endsWith('分') && /(?:打|考|得|满|拿到|目标|成绩|均|达到)$/.test(left)) continue;
      if (!Number.isInteger(n) || n<1 || (n>DAY && !fromNow && !after))
        return uncertain('时长应为 1 至 1440 分钟，请核对。');
      if (fromNow || after) {
        if (!relative(n)) return multiple();
        s = (after?left.slice(0,after.index):left)+TIME+right.slice(fromNow?.[0].length||0);
      } else {
        if (statedDuration) return multiple();
        statedDuration = true;
        if (draft.hasDuration && draft.mins!==n) return uncertain('时长不一致，请核对。');
        draft.mins = n;
        draft.hasDuration = true;
        s = left+DURATION+right;
      }
    }
    const immediate = /^(?:\x01[, ]*)?(?:现在|马上)/;
    if (immediate.test(s)) {
      if (!relative(0)) return multiple();
      s = s.replace(immediate,TIME);
    }

    if (!validDay(draft.date)) return uncertain('日期超出可用范围。');
    if (draft.hasTime && draft.start+draft.mins>DAY) return crossing();
    if (!draft.hasTime && vague.test(s)) return uncertain('没有具体时间，先放到待安排。');
    if (!draft.hasTime && new RegExp(period).test(s))
      draft.warning='没有具体时间，先放到待安排。';
    draft.title = clean(s);
    if (new RegExp('^(?:'+period+')$').test(draft.title)) draft.title='';
    if (/^(?:你)?叫我(?:一声|一下)?$/.test(draft.title))
      return uncertain('这里只记录日程，不会主动提醒。请补充具体事项。');
    if (!draft.title) draft.warning='还缺一个事项名称。';
    if (draft.title.length>120) draft.warning='标题过长，请缩短到 120 个字以内。';
    if (ambiguousClock && !draft.warning && draft.start+720+draft.mins<=DAY) {
      draft.ambiguousClock = true;
      draft.warning='没有说明上下午，请核对开始时间。';
    }
    return draft;
  }

  if (typeof window!=='undefined') window.interpretPlan = interpretPlan;
  if (typeof module!=='undefined' && module.exports) module.exports = interpretPlan;
})();
