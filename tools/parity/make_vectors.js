// Generates rules parity vectors from the REAL Phase 1 engine.js (source of truth).
// Usage: node tools/parity/make_vectors.js <path-to-kings-of-cricket/js> > tools/parity/vectors.json
const fs=require('fs'),path=require('path');
const dir=process.argv[2]||path.join(__dirname,'../../../kings-of-cricket/js');
global.localStorage={getItem:()=>null,setItem(){}};global.document={querySelector:()=>null,querySelectorAll:()=>[],getElementById:()=>null};global.window=global;
const load=f=>fs.readFileSync(path.join(dir,f),'utf8').replace(/^const /gm,'var ').replace(/^let /gm,'var ');
eval(load('catalog-data.js'));eval(load('rules.js'));
eval(load('util.js').split('/* ---------- sound')[0]);
const eng=load('engine.js');eval(eng.slice(0,eng.indexOf('/* ---------- match flow')));
function mulberry32(a){return function(){a|=0;a=a+0x6D2B79F5|0;let t=Math.imul(a^a>>>15,1|a);t=t+Math.imul(t^t>>>7,61|t)^t;return((t^t>>>14)>>>0)/4294967296;}}
const gen=mulberry32(20261202);const gp=a=>a[Math.floor(gen()*a.length)];
const SH=["defend","straight","cover","pull","hook","sweep","loft"],TM=["vearly","early","good","perfect","late","vlate","leave"];
const LI=["off","middle","leg"],LE=["yorker","full","good","short","bouncer"],PA=["slow","medium","fast"],VA=["stock","slower","swing","offspin","legspin","arm"],FI=["attack","balanced","defend"],DI=["easy","normal","hard"];
const out={ratings:[],teams:[],cases:[]};
for(const c of CARD_CATALOG)for(const lv of [1,5,10]){const p=cardToPlayer(c.key,lv);out.ratings.push({key:c.key,level:lv,b:p.b,bo:p.bo});}
for(const [s,seed] of [[58,1],[72,99],[88,123456]])out.teams.push({strength:s,seed,keys:aiTeam(s,seed).map(p=>p.key+":"+p.level),order:battingOrder(aiTeam(s,seed)).map(p=>p.key)});
for(let i=0;i<4000;i++){
 const kind=["bat","bowl","plan","timing","userExtras"][i%5];
 const st=cardToPlayer(gp(CARD_CATALOG).key,1+Math.floor(gen()*10)), bw=cardToPlayer(gp(CARD_CATALOG).key,1+Math.floor(gen()*10));
 const overs=gp([1,2,3,5,10]), balls=Math.floor(gen()*overs*6), score=Math.floor(gen()*80);
 const target=gen()<.5?null:score+1+Math.floor(gen()*40);
 const ctx={striker:st.key+":"+st.level,bowler:bw.key+":"+bw.level,field:gp(FI),foot:gen()<.5?"front":"back",power:gen()<.3,diff:gp(DI),overs,balls,score,target};
 Game.striker=st;Game.bowler=bw;Game.field=ctx.field;Game.sel.field=ctx.field;Game.sel.foot=ctx.foot;Game.sel.power=ctx.power;Settings.diff=ctx.diff;
 Game.cfg={overs};Game.balls=balls;Game.score=score;Game.target=target;
 const ball={line:gp(LI),length:gp(LE),pace:gp(PA),variation:gp(VA)};ball.quality=computeQuality(ball,bw.bo);
 const seed=Math.floor(gen()*4294967295);const saved=Math.random;Math.random=mulberry32(seed);
 let res;
 if(kind==="bat"){const shot=gp(SH),timing=gp(TM);res={shot,timing,ball,o:resolveBat(shot,timing,ball)};}
 else if(kind==="bowl"){res={ball,o:resolveBowl(ball)};}
 else if(kind==="plan"){const b=planBallAI();res={plan:b,dur:ballDuration(b)};}
 else if(kind==="timing"){const p=.5+gen()*0;const ps=[.6,.65,.7,.76,.8,.87,.9,.95,1.0,1.03,1.05,1.1,1.12,1.15,1.17,1.2];res={timings:ps.map(classifyTiming)};}
 else {const b={line:ball.line,length:ball.length,pace:ball.pace,variation:ball.variation};let wideP=.02+(b.length==="bouncer"?.04:0)+(b.variation==="swing"?.03:0)+(b.line==="leg"?.02:0);let nbP=.015+(b.length==="yorker"?.025:0)+(b.pace==="fast"?.01:0);const r=Math.random();res={ball:b,extra:r<wideP?"wide":r<wideP+nbP?"noball":null};}
 Math.random=saved;
 out.cases.push({kind,seed,ctx,...res});
}
process.stdout.write(JSON.stringify(out));
