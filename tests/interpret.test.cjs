'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const parse = require('../ui/interpret.js');

// Monday, looking at a different day. "Tomorrow" and "in 30 minutes" must be
// relative to the local clock, while undated drafts belong to the selected day.
const today = '2026-12-21', selected = '2026-12-24', tomorrow = '2026-12-22';
const ctx = Object.freeze({today, date:selected, now:920});
const cases = [
  // The 20 utterances used to exercise the offline recognizer.
  // Text, title, explicit date, start in minutes, explicit duration, optional warning.
  ['明天下午三点半和老师通话四十五分钟','和老师通话',tomorrow,930,45],
  ['帮我记一下后天早上九点半去医院做检查','去医院做检查','2026-12-23',570],
  ['今晚八点去跑步半小时','去跑步',today,1200,30],
  ['给妈妈打电话','给妈妈打电话',null,null],
  ['下周一上午十点开项目会','开项目会','2026-12-28',600],
  ['下午四点三十五分修改毕业设计演示文稿','修改毕业设计演示文稿',null,995],
  ['明天上午九点到十点去图书馆','去图书馆',tomorrow,540,60],
  ['半小时后提醒我取快递','取快递',today,950],
  ['周五晚上七点跟小王一起吃饭','跟小王一起吃饭','2026-12-25',1140],
  ['下午三点半开始复习英语一个半小时','复习英语',null,930,90],
  ['今天晚上十点读书二十分钟','读书',today,1320,20],
  ['明天早上七点起床','起床',tomorrow,420],
  ['帮我安排一下明天上午十点半开会一个小时','开会',tomorrow,630,60],
  ['周六下午两点修电脑','修电脑','2026-12-26',840],
  ['中午十二点拿外卖','拿外卖',null,720],
  ['明天下午三点做PPT','做 PPT',tomorrow,900],
  ['六点四十五出门遛狗','出门遛狗',null,405,null,/上下午/],
  ['明天下午两点开组会','开组会',tomorrow,840],
  ['整理一下会议纪要','整理一下会议纪要',null,null],
  ['晚上十点半睡觉','睡觉',null,1350],

  ['我想记一笔，明天下午三点开会','开会',tomorrow,900],
  ['明天下午三点前往医院','前往医院',tomorrow,900],
  ['给我加一条日程，明天下午三点开会','开会',tomorrow,900],
  ['帮我把明天下午三点到五点留给论文','论文',tomorrow,900,120],
  ['今天晚上八点喝茶半小时左右','喝茶',today,1200,30],
  ['明天一早八点出门','出门',tomorrow,480],
  ['周三 1 3 : 3 0 跟 老 师 通 话 4 5 分 钟','跟老师通话','2026-12-23',810,45],
  ['上午九点十去买菜','去买菜',null,550],
  ['12/25 下午三点买东西','买东西','2026-12-25',900],
  ['听课一点五个小时','听课',null,null,90],
  ['明天下午三点做 ppt','做 PPT',tomorrow,900],
  ['明天下午三点做 P P T','做 PPT',tomorrow,900],
  ['请帮我记一下，明天下午三点半跟老师通话，四十五分钟。','跟老师通话',tomorrow,930,45],
  ['明 天 下 午 3 ： 30 跟 老 师 通 话 ，四 十 五 分 钟','跟老师通话',tomorrow,930,45],
  ['明天下午３点半做演示４５分钟','做演示',tomorrow,930,45],
  ['后天下午两点一刻到四点看书','看书','2026-12-23',855,105],
  ['下周三早上九点十五分整理会议纪要','整理会议纪要','2026-12-30',555],
  ['下个星期五晚上七点四十五分和朋友吃饭，大概一个半小时','和朋友吃饭','2027-01-01',1185,90],
  ['下周一开会','开会','2026-12-28',null],
  ['周五下午开会','下午开会','2026-12-25',null,null,/具体时间/],
  ['下星期天晚上七点半吃饭','吃饭','2027-01-03',1170],
  ['周一下午二点半散步','散步',today,870],
  ['三天后验收','验收','2026-12-24',null],
  ['上周日读书','读书','2026-12-20',null],
  ['明早六点三刻出门','出门',tomorrow,405],
  ['周五晚8点吃饭','吃饭','2026-12-25',1200],
  ['早9点到晚6点值班','值班',null,540,540],
  ['一月三号上午九点开会','开会','2027-01-03',540],
  ['12月31日上午八点半做早操一个半小时','做早操','2026-12-31',510,90],
  ['二零二七年一月三号上午九点开会','开会','2027-01-03',540],
  ['2027-01-03 09:30 开会','开会','2027-01-03',570],
  ['2028/02/29 17:20开会','开会','2028-02-29',1040],
  ['2月29号休假','休假','2028-02-29',null],
  ['明年1月3日零点睡觉','睡觉','2027-01-03',0],
  ['下个月15号交租','交租','2027-01-15',null],
  ['16号交租','交租','2027-01-16',null],
  ['现在开始写作业半小时','写作业',today,920,30],
  ['过一刻钟取快递','取快递',today,935],
  ['一小时三十分钟后开始学英语','学英语',today,1010],
  ['两小时十五分钟后开会一小时','开会',today,1055,60],
  ['三十分钟后提醒我开会，持续45分钟','开会',today,950,45],
  ['48小时后看邮件','看邮件','2026-12-23',920],
  ['三刻钟后去接孩子','去接孩子',today,965],
  ['25分钟读第2章','读第2章',null,null,25],
  ['下午3点开一个45分钟的会','开会',null,900,45],
  ['明天下午三点半去取快递，预计用时十五分钟。','去取快递',tomorrow,930,15],
  ['改论文1.5小时','改论文',null,null,90],
  ['改论文1h30m','改论文',null,null,90],
  ['今天下午3:20复习PPT 45min','复习 PPT',today,920,45],
  ['读书一小时半','读书',null,null,90],
  ['午睡半个小时','午睡',null,null,30],
  ['项目讨论一刻钟','项目讨论',null,null,15],
  ['看电影两个半小时','看电影',null,null,150],
  ['上午十点三十写作业三刻钟','写作业',null,630,45],
  ['早上六点零四分去打球','去打球',null,364],
  ['15:20-16:25 写周报','写周报',null,920,65],
  ['周五15:30–16:15 练钢琴','练钢琴','2026-12-25',930,45],
  ['下午三到四点开会','开会',null,900,60],
  ['下午三点开会到四点半','开会',null,900,90],
  ['上午9点30到10点半讨论设计','讨论设计',null,570,60],
  ['明天上午9点开会，11点结束','开会',tomorrow,540,120],
  ['上午十一点到下午一点吃饭','吃饭',null,660,120],
  ['中午十二点到一点吃饭','吃饭',null,720,60],
  ['23:00到00:00加班','加班',null,1380,60],
  ['23:00-24:00加班','加班',null,1380,60],
  ['明天下午三点四十五分开会','开会',tomorrow,945],
  ['明天下午三点开会四十五分钟','开会',tomorrow,900,45],
  ['明天和小明早上八点吃早饭','和小明吃早饭',tomorrow,480],
  ['下午三点修改第3章','修改第3章',null,900],
  ['下午3点15个人开会','15个人开会',null,900],
  // Additional unscripted wording, including fragments from the separate
  // speech holdout. Clauses can be reordered or run together without pauses.
  ['我明天要去一趟银行大概上午十点左右吧','去一趟银行',tomorrow,600],
  ['过二十分钟把洗衣机里的衣服晾了','把洗衣机里的衣服晾了',today,940],
  ['跟老刘视频聊一下明晚九点聊个四十分钟吧','跟老刘视频聊一下',tomorrow,1260,40],
  ['在后天早上八点半帮我安排个体检','体检','2026-12-23',510],
  ['下星期二早上八点一刻去接小朋友','去接小朋友','2026-12-29',495],
  ['把会议纪要发到群里今天四点半','把会议纪要发到群里',today,270,null,/上下午/],
  ['记一下周日中午十二点半跟家里人吃饭','跟家里人吃饭','2026-12-27',750],
  ['明儿早上六点叫我起来跑步','起来跑步',tomorrow,360],
  ['大概过一个半小时去收衣服','去收衣服',today,1010],
  ['我想明天早上先去游个泳八点到九点','先去游个泳',tomorrow,480,60],
  ['晚上八点半呢记得帮我打个电话给小林','打个电话给小林',null,1230],
  ['现在开始学法语学四十五分钟','学法语',today,920,45],
  ['礼拜三上午九点半我要去办护照','去办护照','2026-12-23',570],
  ['二十五号下午两点钟到三点半去排练','去排练','2026-12-25',840,90],
  ['下个月五号上午十点去拿报告','去拿报告','2027-01-05',600],
  ['我周六下午想去逛书店','下午想去逛书店','2026-12-26',null,null,/具体时间/],
  ['今晚十点一刻给奶奶打个电话','给奶奶打个电话',today,1335],
  ['下午五点开个会吧差不多得四十分钟','开个会',null,1020,40],
  ['去楼下拿外卖十分钟以后','去楼下拿外卖',today,930],
  ['帮我排个时间今天晚上八点到九点整理书架','整理书架',today,1200,60],
  ['后天晚上七点四十五分和阿哲打羽毛球一个半小时','和阿哲打羽毛球','2026-12-23',1185,90],
  ['把读书笔记整理一下大约需要一个钟头','把读书笔记整理一下',null,null,60],
  ['记得明天带身份证和雨伞','带身份证和雨伞',tomorrow,null],
  ['记得明天下午三点半给我妈打电话','给我妈打电话',tomorrow,930],
  ['提醒爸爸明天下午三点接我','提醒爸爸接我',tomorrow,900],
  ['给妈妈打电话明早七点','给妈妈打电话',tomorrow,420],
  ['给妈打个电话今晚七点','给妈打个电话',today,1140],
  ['跟李明晚上七点散步','跟李明散步',null,1140],
  ['别忘了明儿个晚上八点半去拿衣服','去拿衣服',tomorrow,1230],
  ['先给我记一笔啊，下周二下午三点和小罗聊聊方案，大概四十分钟吧','和小罗聊聊方案','2026-12-29',900,40],
  ['嗯，麻烦你帮我记一下，明天下午三点半，王老师视频会议，差不多四十五分钟吧。','王老师视频会议',tomorrow,930,45],
  ['请你帮我安排一下今天下午大概三点半去取快递，花个十五分钟','去取快递',today,930,15],
  ['跟小李聊项目，放在周五早上九点到十点吧','跟小李聊项目','2026-12-25',540,60],
  ['去一趟超市吧，时间放在今晚七点半，差不多半小时','去一趟超市',today,1170,30],
  ['一个半小时写开题报告，就明天上午九点吧','写开题报告',tomorrow,540,90],
  ['找张老师聊聊，明天，差不多下午三点左右，留半个小时','找张老师聊聊',tomorrow,900,30],
  ['明天啊那个上午十点钟，我想去剪头发，半小时应该够了','去剪头发',tomorrow,600,30],
  ['听课半小时，开始时间是明天下午3点','听课',tomorrow,900,30],
  ['下周三，那个，下午两点一刻开会，持续到三点','开会','2026-12-30',855,45],
  ['明天帮我安排一个小时的时间，下午两点半开始读书','读书',tomorrow,870,60],
  ['三十分钟，明天下午两点复盘','复盘',tomorrow,840,30],
  ['过大约二十分钟记得洗衣服','洗衣服',today,940],
  ['再过一刻钟去接小朋友','去接小朋友',today,935],
  ['过一刻给我妈打电话','给我妈打电话',today,935],
  ['等半小时再给老师打个电话','给老师打个电话',today,950],
  ['提醒我半个小时以后把衣服晾了','把衣服晾了',today,950],
  ['十分钟以后给老师打电话，一刻钟','给老师打电话',today,930,15],
  ['一会儿，大概半个小时以后提醒我倒水','倒水',today,950],
  ['下午三点把第5章改成 PDF','把第5章改成 PDF',null,900],
  ['那个项目明天下午三点讨论','那个项目讨论',tomorrow,900],
  ['晚上七点去酒吧','去酒吧',null,1140],
  ['记一下多买一点水果','多买一点水果',null,null],
  ['明天给爸妈带一点礼物','给爸妈带一点礼物',tomorrow,null],
  ['周六中午一点去买一点水果','去买一点水果','2026-12-26',780],
  ['给我妈买一点水果明晚八点','给我妈买一点水果',tomorrow,1200],
  ['明天中午一点到两点开会','开会',tomorrow,780,60],
  ['一点钟去图书馆','去图书馆',null,60,null,/上下午/],
  ['给我安排一个小时吃晚饭','吃晚饭',null,null,60],
  ['差一刻六点开会','开会',null,345,null,/上下午/],
  ['差一刻六点到七点开会','开会',null,345,75,/上下午/],
  ['下午差一刻六点开会','开会',null,1065],
  ['下午六点差一刻开会','开会',null,1065],
  ['下午六点差五分去买菜','去买菜',null,1075],
  ['差一刻到晚上八点打电话','打电话',null,1185],
  ['七点过一刻运动','运动',null,435,null,/上下午/],
  ['早上七点过一刻钟运动','运动',null,435],
  ['十点一刻出门，预留四十分钟','出门',null,615,40,/上下午/],
  ['明天下午三点叫我一声去收衣服','去收衣服',tomorrow,900],
  ['下午3点半','',null,930,null,/事项名称/]
];
for (const [raw,title,date,start,mins,warning] of cases) {
  const draft = parse(raw,ctx);
  assert.deepEqual([draft.title,draft.date,draft.start,draft.mins], [title,date||selected,start,mins??30],raw);
  assert.deepEqual([draft.hasDate,draft.hasTime,draft.hasDuration],[!!date,start!=null,mins!=null],raw);
  assert.match(draft.warning,warning||/^$/,raw);
}

const ordinary = ['给我爸买生日礼物','提醒小王交报告','记录三点建议','那个项目的收据',
  '给阳台那盆柠檬树换土','把猫粮和猫砂买了吧',
  '多一点耐心','少一点糖','存一点零花钱','加一点盐','放一点胡椒粉','吃一点晚饭','帮小明儿子买一点礼物','取快递','第3章英语','准备三点建议','讨论第一点注意事项','考试目标90分',
  '4号线回家','读书会第2期','让小明早点回来','三点式安全带','整理 PowerPoint 3.0 版'];
for (const raw of ordinary) {
  assert.deepEqual(parse(raw,ctx),{title:raw,date:selected,start:null,mins:30,warning:'',
    hasTime:false,hasDate:false,hasDuration:false},raw);
}

const uncertain = [
  ['帮我记一下明天下午三点不对四点开会',/改口/],
  ['明天下午三点，哦不，是四点开会',/改口/],
  ['明天中午十二点不对应该是下午一点去吃饭',/改口/],
  ['明天下午三点改成四点半开会',/改口/],
  ['明天下午三点不对改到下周一',/改口/],
  ['明天下午三点开会，算了，不开了',/改口/],
  ['明天上午9点先打电话，再做四十分钟笔记',/多个时间/],
  ['下午三点先开会然后四点半去接孩子',/多个时间/],
  ['先给家里打电话，再给班主任打电话，下午三点',/多个时间/],
  ['下午三点开会，然后四点到五点健身',/多个时间/],
  ['给小王打个电话，再去买水',/多个时间/],
  ['明天先给你打电话，然后下午两点开始写报告',/多个时间/],
  ['半小时后先完成报告再吃午饭',/多个时间/],
  ['晚上七点遛狗八点钟去超市',/多个时间/],
  ['周六或周日去看电影',/多个时间/],
  ['每三天早上七点跑步',/一天/],
  ['周末晚上六点去咖啡店',/具体日期/],
  ['过一会记得拿快递',/具体时间/],
  ['过一会儿提醒我下楼拿外卖',/具体时间/],
  ['等一下去楼下取快递',/具体时间/],
  ['一会儿去跑步半小时',/具体时间/],
  ['稍后给王老师回个电话',/具体时间/],
  ['今天下班之后买束花',/具体时间/],
  ['周五抽空把眼镜修一下',/具体时间/],
  ['明天下午三点多去练球',/具体开始时间/],
  ['周五下午三点提前十分钟提醒我去开会',/提前提醒/],
  ['一小时之前打电话',/时间差/],
  ['复习第三章到下午三点钟',/截止/],
  ['今天晚上九点到十一点之间抽半个小时散步',/具体开始时间/],
  ['七点到晚上八点开会',/上午还是下午/],
  ['晚一点睡觉',/具体时间/],
  ['早一点去公司',/具体时间/],
  ['明天提前一点去车站',/具体时间/],
  ['差一刻零点睡觉',/无效/],
  ['差一刻五点差十分开会',/无效/],
  ['明天下午三点叫我一声',/不会主动提醒/],
  ['明天9点开会，10点跑步',/多个时间/],
  ['半小时后复习15分钟然后散步15分钟',/多个时间/],
  ['明天和后天开会',/多个时间/],
  ['明天下午3点前交作业',/截止/],
  ['明天下午3点到4点开会45分钟',/不一致/],
  ['每天上午八点打卡',/一天/],
  ['2月30号回家',/日期/],
  ['2027年2月29号去公园',/日期/],
  ['明天25点开会',/无效/],
  ['明天15点60分开会',/无效/],
  ['24:00起床',/无效/],
  ['凌晨00:01开会24小时',/午夜/],
  ['23:45看书30分钟',/午夜/],
  ['晚上十一点到凌晨一点复盘',/午夜/],
  ['打球0分钟',/时长/],
  ['值班25小时',/时长/]
];
for (const [raw,warning] of uncertain) {
  const draft = parse(raw,ctx);
  assert.match(draft.warning,warning,raw);
  assert.equal(draft.start,null,raw);
  assert.equal(draft.title,raw,raw);
  assert.equal(draft.hasTime,false,raw);
  assert.equal(draft.ambiguousClock,undefined,raw);
}

// Date, clock, duration and action should be independent of word order,
// with or without punctuation from the recognizer.
function* permutations(parts) {
  if (parts.length===0) yield [];
  for (const [index,part] of parts.entries()) {
    const rest = parts.filter((_,i)=>i!==index);
    for (const more of permutations(rest)) yield [part,...more];
  }
}
let orderings=0;
for (const parts of permutations(['明天','下午两点一刻','四十五分钟','修自行车'])) {
  for (const sep of ['', '，']) {
    const raw = parts.join(sep);
    const draft = parse(raw,ctx);
    assert.deepEqual([draft.title,draft.date,draft.start,draft.mins,draft.warning],
      ['修自行车',tomorrow,855,45,''],raw);
    orderings++;
  }
}

// Changing the visible day must never shift relative dates or reuse a
// previous duration. “提醒我” is still just an entry, with no alarm attached.
for (const date of [selected,'2027-01-01',today,selected]) {
  const day = {...ctx,date};
  const undated = parse('提醒我晚上七点去上课',day);
  assert.deepEqual(undated,{title:'去上课',date,start:1140,mins:30,warning:'',
    hasDate:false,hasTime:true,hasDuration:false});
  assert.equal(parse('记得明天回电话',day).date,tomorrow);
  assert.equal(parse('再过一个小时去买票',day).date,today);
  assert.equal(parse('整理资料一个半小时',day).mins,90);
  assert.equal(parse('给爸妈打电话',day).mins,30);
}

// Show a second clock choice only for a valid single draft where a shift
// by twelve hours still fits within the day.
for (const raw of ['明天九点去银行','三点到五点复习','六点四十五出门遛狗','十点半开会一个半小时']) {
  const draft = parse(raw,ctx);
  assert.equal(draft.ambiguousClock,true,raw);
  assert.match(draft.warning,/没有说明上下午/,raw);
  assert.ok(draft.start!==null && draft.start+720+draft.mins<=1440,raw);
}
for (const raw of ['上午九点去银行','下午三点开会','03:00 听课','十五点上课','十二点午饭',
  '十一点四十五开会半小时','明天三点到四点开会45分钟','半小时后去买菜','下午买花','三点半']) {
  assert.equal(parse(raw,ctx).ambiguousClock,undefined,raw);
}

const atYearEnd = {...ctx,today:'2026-12-31',now:1430};
const afterMidnight = parse('半小时后开会一小时',atYearEnd);
assert.deepEqual([afterMidnight.date,afterMidnight.start,afterMidnight.mins],['2027-01-01',20,60]);
assert.equal(parse('周一开会',atYearEnd).date,'2027-01-04');
assert.equal(parse('本周一开会',atYearEnd).date,'2026-12-28');
assert.equal(parse('明天休息',{...ctx,today:'2028-02-28'}).date,'2028-02-29');
assert.equal(parse('明天休息',{...ctx,today:'2026-03-08'}).date,'2026-03-09');
assert.equal(parse('半小时后开会',{...atYearEnd,today:'9999-12-31'}).date,selected);
assert.equal(parse('',ctx).title,'');

for (let n=0;n<1440;n++) {
  const hm = String(Math.floor(n/60)).padStart(2,'0')+':'+String(n%60).padStart(2,'0');
  const draft = parse(hm+' 写随笔1分钟',ctx);
  assert.deepEqual([draft.title,draft.start,draft.mins,draft.warning],['写随笔',n,1,''],hm);
}

// Same bundled source in a browser without CommonJS or any service calls.
const sandbox = {window:{}};
vm.runInNewContext(fs.readFileSync(require.resolve('../ui/interpret.js'),'utf8'),sandbox);
assert.equal(sandbox.window.interpretPlan(cases[0][0],ctx).start,930);
console.log('PASS interpreter: '+cases.length+' drafts, '+ordinary.length+' ordinary titles, '+
  uncertain.length+' ambiguous/invalid inputs, '+orderings+' clause orders, 1440 clock minutes and calendar boundaries');
