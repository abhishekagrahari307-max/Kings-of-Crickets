// Source-level integration guards. These are NOT a Unity compilation or runtime UI test.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const root = path.resolve(__dirname, '..');
const read = p => fs.readFileSync(path.join(root, p), 'utf8');
const scripts = 'client/Assets/_Project/Scripts/';
const api = read(scripts + 'Networking/ServerApi.cs');
const home = read(scripts + 'UI/HomeController.cs');
const social = read(scripts + 'UI/HomeSocialController.cs');
const online = read(scripts + 'Gameplay/Match/ServerMatchController.cs');
const offline = read(scripts + 'Gameplay/Match/MatchManager.cs');
const ws = read(scripts + 'Networking/GameServerClient.cs');
let checks = 0;
function check(value, message) { assert.ok(value, message); checks++; }
check(read(scripts + 'Core/AppConfig.cs').includes('wss://kings-of-cricket-server.onrender.com/v1/ws'), 'Live TLS endpoint is configured');
for (const source of [home, social, online, offline, read(scripts + 'UI/BootController.cs')]) {
  check(!/KocApi\.(StartMatch|FinishMatch|RefreshProfile)\(/.test(source), 'No Phase 1 rewards/profile calls in active flows');
}
for (const method of ['MyClub', 'Clubs', 'CreateClub', 'JoinClub', 'LeaveClub', 'UpdateClub', 'SetRole', 'Kick', 'ClubMessages', 'SendClubMessage', 'Cup', 'CupNext', 'StartCup', 'ForfeitCup', 'League', 'LeagueHistory', 'RefreshProfile']) {
  check(new RegExp(`public static void ${method}\\(`).test(api), 'ServerApi defines ' + method);
  check(new RegExp(`ServerApi\\.${method}(?:\\(|[,;)])`).test(home + social + online), 'Client uses ' + method);
}
for (const [name, methods] of Object.entries({ clubs: ['MyClub', 'ClubMessages', 'SendClubMessage'], cup: ['Cup', 'StartCup', 'ForfeitCup'], league: ['League', 'LeagueHistory'] })) {
  const controller = read(`server/src/modules/${name}/${name}.controller.ts`);
  for (const method of methods) {
    const match = api.match(new RegExp(`public static void ${method}\\([^]*?=> Send\\("(GET|POST)", "(/v1/[^"?]+)`));
    check(match, method + ' has a REST transport');
    const verb = match[1].toLowerCase();
    const route = match[2].slice(('/v1/' + name).length) || '/';
    check(controller.includes(`r.${verb}("${route}"`), method + ' matches actual server route');
  }
}
check(offline.includes('if (_req.Online)') && offline.includes('AddComponent<ServerMatchController>'), 'Online scenes bypass the local engine');
for (const event of ['MATCH_STARTED', 'RESUMED', 'AWAIT_BOWL', 'BALL_RELEASED', 'CANONICAL_EVENT', 'INNINGS_BREAK', 'MATCH_END', 'ERROR']) {
  check(online.includes(`case "${event}"`), 'Online presenter handles ' + event);
}
check(social.includes('"CLUB_MESSAGE"') && social.includes('"SEASON_ENDED"'), 'Realtime social events are wired');
check(social.includes('page != _pageVersion') && social.includes('SessionVersion'), 'Stale UI responses are guarded');
check(ws.includes('Encoding.UTF8.GetString(message.ToArray())'), 'WebSocket text is decoded after frame reassembly');
check(ws.includes('generation == _generation'), 'Stale socket callbacks are guarded');
check(read('server/src/modules/match/ws.gateway.ts').includes('case "ABANDON"'), 'Server supports confirmed abandon');
const serverData = JSON.parse(read('server/src/data/gamedata.json'));
assert.deepEqual(JSON.parse(read('client/Assets/_Project/Resources/Data/gamedata.json')), serverData);
checks++;
console.log(`${checks} client/server source contract checks passed (not a Unity compile).`);
