// Exports Phase 1 game data (catalog, stadiums, leagues, starters) to JSON for Unity Resources + server.
const fs=require('fs'),path=require('path');
const dir=process.argv[2]||path.join(__dirname,'../../kings-of-cricket/js');
global.localStorage={getItem:()=>null,setItem(){}};
const load=f=>fs.readFileSync(path.join(dir,f),'utf8').replace(/^const /gm,'var ').replace(/^let /gm,'var ');
eval(load('catalog-data.js'));eval(load('rules.js'));
const data={version:GAME_VERSION,starters:STARTER_KEYS,catalog:CARD_CATALOG,
 stadiums:STADIUMS.map(s=>({id:s.id,city:s.city,unlock:s.unlock,fee:s.fee,reward:s.reward,overs:s.overs,ai:s.ai,team:s.team,short:s.short,c1:s.c1,c2:s.c2,sky:s.sky,grass:s.grass,pitch:s.pitch})),
 leagues:LEAGUES.map(l=>({id:l.id,name:l.name,min:l.min,fee:l.fee}))};
const outs=[path.join(__dirname,'../client/Assets/_Project/Resources/Data/gamedata.json'),path.join(__dirname,'../server/src/data/gamedata.json')];
for(const o of outs){fs.mkdirSync(path.dirname(o),{recursive:true});fs.writeFileSync(o,JSON.stringify(data));}
console.log('catalog',data.catalog.length,'stadiums',data.stadiums.length,'leagues',data.leagues.length,'starters',data.starters.length);
