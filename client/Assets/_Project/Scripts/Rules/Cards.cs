// Kings of Cricket — card catalog, ratings and teams (port of Phase 1 rules.js card helpers).
using System;
using System.Collections.Generic;
using System.Linq;
using KingsOfCricket.Core;

namespace KingsOfCricket.Rules
{
    public sealed class CardDef
    {
        public string Key, Name, Rarity, Country, Ability;
        public Role Role;
        public BowlStyle Style;
        public Dictionary<string, int> Attrs = new Dictionary<string, int>();
        public int Ovr;
    }

    public sealed class StadiumDef
    {
        public string Id, City, Team, Short, C1, C2;
        public string[] Sky, Grass, Pitch;
        public int Unlock, Fee, Reward, Overs, Ai;
    }

    public sealed class LeagueDef { public string Id, Name; public int Min, Fee; }

    /// <summary>Static game data loaded from Resources/Data/gamedata.json (exported from Phase 1).</summary>
    public static class GameData
    {
        public static readonly List<CardDef> Catalog = new List<CardDef>();
        public static readonly Dictionary<string, CardDef> ByKey = new Dictionary<string, CardDef>();
        public static readonly List<StadiumDef> Stadiums = new List<StadiumDef>();
        public static readonly List<LeagueDef> Leagues = new List<LeagueDef>();
        public static readonly List<string> Starters = new List<string>();
        public static string Version = "";
        public static bool Loaded => Catalog.Count > 0;

        public static void Load(string json)
        {
            Catalog.Clear(); ByKey.Clear(); Stadiums.Clear(); Leagues.Clear(); Starters.Clear();
            var root = MiniJson.ParseObject(json);
            Version = root.Str("version", "");
            foreach (var o in root.Arr("starters")) Starters.Add((string)o);
            foreach (Dictionary<string, object> c in root.Arr("catalog"))
            {
                var d = new CardDef
                {
                    Key = c.Str("key"), Name = c.Str("name"), Rarity = c.Str("rarity"), Country = c.Str("country"),
                    Ability = c.Str("ability"), Role = Ids.ToRole(c.Str("role")),
                    Style = c.Str("style") == "spin" ? BowlStyle.Spin : BowlStyle.Pace, Ovr = c.Int("ovr")
                };
                foreach (var kv in c.Obj("attrs")) d.Attrs[kv.Key] = (int)(double)kv.Value;
                Catalog.Add(d); ByKey[d.Key] = d;
            }
            foreach (Dictionary<string, object> s in root.Arr("stadiums"))
            {
                Stadiums.Add(new StadiumDef
                {
                    Id = s.Str("id"), City = s.Str("city"), Team = s.Str("team"), Short = s.Str("short"), C1 = s.Str("c1"), C2 = s.Str("c2"),
                    Sky = s.Arr("sky").Select(x => (string)x).ToArray(), Grass = s.Arr("grass").Select(x => (string)x).ToArray(),
                    Pitch = s.Arr("pitch").Select(x => (string)x).ToArray(),
                    Unlock = s.Int("unlock"), Fee = s.Int("fee"), Reward = s.Int("reward"), Overs = s.Int("overs"), Ai = s.Int("ai")
                });
            }
            foreach (Dictionary<string, object> l in root.Arr("leagues"))
                Leagues.Add(new LeagueDef { Id = l.Str("id"), Name = l.Str("name"), Min = l.Int("min"), Fee = l.Int("fee") });
        }

        public static StadiumDef Stadium(string id) => Stadiums.FirstOrDefault(s => s.Id == id) ?? Stadiums[0];
        public static LeagueDef LeagueFor(int rp) { var L = Leagues[0]; foreach (var l in Leagues) if (rp >= l.Min) L = l; return L; }
    }

    public static class Cards
    {
        /// <summary>JS Math.round (half up).</summary>
        public static int JsRound(double x) => (int)Math.Floor(x + 0.5);

        static int A(Dictionary<string, int> a, string k) => a.TryGetValue(k, out var v) ? v : 0;

        public static (int bat, int bowl, int ovr) Ratings(CardDef card, int level)
        {
            var a = new Dictionary<string, int>();
            int b = level - 1;
            foreach (var kv in card.Attrs) a[kv.Key] = Math.Min(99, kv.Value + b);
            int bat = card.Role == Role.Bowl
                ? 32 + JsRound(((a.ContainsKey("acc2") && a["acc2"] != 0 ? a["acc2"] : 50) - 50) / 5.0)
                : JsRound(.35 * A(a, "bat") + .2 * A(a, "pow") + .3 * A(a, "tim") + .15 * A(a, "acc"));
            int bowl = card.Role == Role.Bat
                ? 30
                : JsRound(.4 * A(a, "bwl") + .2 * (card.Style == BowlStyle.Spin ? A(a, "spn") : A(a, "pace")) + .15 * A(a, "swg") + .25 * A(a, "acc2"));
            return (bat, bowl, JsRound(card.Ovr + (level - 1)));
        }

        public static PlayerRating ToPlayer(string key, int level = 1)
        {
            if (!GameData.ByKey.TryGetValue(key, out var c)) return null;
            var r = Ratings(c, level);
            return new PlayerRating
            {
                Key = key, Name = c.Name, Bat = r.bat, Bowl = r.bowl, Role = c.Role, Style = c.Style,
                Ability = c.Ability, Rarity = c.Rarity, Level = level, Country = c.Country
            };
        }

        /// <summary>Batters, then all-rounders, then bowlers; best batting first within a group (stable).</summary>
        public static List<PlayerRating> BattingOrder(IEnumerable<PlayerRating> players)
        {
            int Wt(Role r) => r == Role.Bat ? 0 : r == Role.AllRounder ? 1 : 2;
            return players.OrderBy(p => Wt(p.Role)).ThenByDescending(p => p.Bat).ToList();
        }

        /// <summary>AI team around a strength (Phase 1 aiTeam, same LCG in double precision).</summary>
        public static List<PlayerRating> AiTeam(int strength, double seed)
        {
            double s = seed;
            double Rand() { s = (s * 1103515245.0 + 12345.0) % 2147483648.0; return s / 2147483648.0; }
            var pool = GameData.Catalog.OrderBy(c => Math.Abs(c.Ovr - strength)).Take(32).ToList();
            List<CardDef> PickRole(Role[] roles, int n)
            {
                var outL = new List<CardDef>();
                var cand = pool.Where(c => roles.Contains(c.Role)).ToList();
                while (outL.Count < n && cand.Count > 0)
                {
                    int i = (int)Math.Floor(Rand() * cand.Count);
                    outL.Add(cand[i]); cand.RemoveAt(i);
                }
                return outL;
            }
            var cards = new List<CardDef>();
            cards.AddRange(PickRole(new[] { Role.Bat }, 6));
            cards.AddRange(PickRole(new[] { Role.AllRounder }, 1));
            cards.AddRange(PickRole(new[] { Role.Bowl }, 4));
            while (cards.Count < 11)
            {
                var c = pool[(int)Math.Floor(Rand() * pool.Count)];
                if (!cards.Contains(c)) cards.Add(c);
            }
            return cards.Select(c =>
            {
                int lv = Math.Max(1, Math.Min(10, 1 + JsRound((strength - c.Ovr) / 2.0)));
                return ToPlayer(c.Key, lv);
            }).ToList();
        }

        /// <summary>User XI from owned cards (key → level) and a saved lineup; falls back to the best owned cards.</summary>
        public static List<PlayerRating> UserTeam(IDictionary<string, int> owned, IList<string> lineup)
        {
            var keys = new List<string>();
            if (lineup != null) foreach (var k in lineup) if (owned.ContainsKey(k) && !keys.Contains(k)) keys.Add(k);
            if (keys.Count < 11)
            {
                foreach (var k in owned.Keys.OrderByDescending(k => GameData.ByKey.TryGetValue(k, out var c) ? c.Ovr + owned[k] : 0))
                {
                    if (keys.Count >= 11) break;
                    if (!keys.Contains(k)) keys.Add(k);
                }
            }
            if (keys.Count < 11) foreach (var k in GameData.Starters) { if (keys.Count >= 11) break; if (!keys.Contains(k)) keys.Add(k); }
            return keys.Take(11).Select(k => ToPlayer(k, owned.TryGetValue(k, out var lv) ? lv : 1)).Where(p => p != null).ToList();
        }
    }
}
