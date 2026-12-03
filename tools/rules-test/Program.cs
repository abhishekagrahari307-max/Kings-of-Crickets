using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingsOfCricket.Core;
using KingsOfCricket.Rules;

static class Program
{
    static int fails = 0, checks = 0;
    static void Eq(object a, object b, string what)
    {
        checks++;
        if (!Equals(a, b)) { fails++; if (fails <= 25) Console.WriteLine($"FAIL {what}: C#={a} JS={b}"); }
    }
    static PlayerRating P(string kl) { var p = kl.Split(':'); return Cards.ToPlayer(p[0], int.Parse(p[1])); }
    static Delivery Ball(Dictionary<string, object> b) => new Delivery
    {
        Line = Ids.ToLine(b.Str("line")), Length = Ids.ToLength(b.Str("length")), Pace = Ids.ToPace(b.Str("pace")),
        Variation = Ids.ToVariation(b.Str("variation")), Quality = b.Num("quality")
    };
    static void CheckOutcome(BallOutcome o, Dictionary<string, object> js, string tag)
    {
        Eq(o.Wicket, js.Bool("wicket"), tag + ".wicket");
        Eq(o.Runs, js.Int("runs"), tag + ".runs");
        Eq(Ids.Id(o.HowOut), js.Str("howOut", ""), tag + ".howOut");
        string jb = js.Str("boundary"); Eq(o.Boundary, jb == "FOUR" ? 4 : jb == "SIX" ? 6 : 0, tag + ".boundary");
    }

    static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : "../..";
        GameData.Load(File.ReadAllText(Path.Combine(root, "client/Assets/_Project/Resources/Data/gamedata.json")));
        var v = MiniJson.ParseObject(File.ReadAllText(Path.Combine(root, "tools/parity/vectors.json")));

        foreach (Dictionary<string, object> r in v.Arr("ratings"))
        {
            var p = Cards.ToPlayer(r.Str("key"), r.Int("level"));
            Eq(p.Bat, r.Int("b"), "rating.b " + r.Str("key")); Eq(p.Bowl, r.Int("bo"), "rating.bo " + r.Str("key"));
        }
        foreach (Dictionary<string, object> t in v.Arr("teams"))
        {
            var team = Cards.AiTeam(t.Int("strength"), t.Num("seed"));
            Eq(string.Join(",", team.Select(p => p.Key + ":" + p.Level)), string.Join(",", t.Arr("keys")), "aiTeam");
            Eq(string.Join(",", Cards.BattingOrder(team).Select(p => p.Key)), string.Join(",", t.Arr("order")), "battingOrder");
        }
        var kinds = new Dictionary<string, int>();
        foreach (Dictionary<string, object> c in v.Arr("cases"))
        {
            string kind = c.Str("kind"); kinds[kind] = kinds.TryGetValue(kind, out var n) ? n + 1 : 1;
            var x = c.Obj("ctx");
            var ctx = new BallContext
            {
                Striker = P(x.Str("striker")), Bowler = P(x.Str("bowler")), Field = Ids.ToField(x.Str("field")),
                FrontFoot = x.Str("foot") == "front", Power = x.Bool("power"), Difficulty = Ids.ToDifficulty(x.Str("diff")),
                Overs = x.Int("overs"), BallsBowled = x.Int("balls"), Score = x.Int("score"), Target = x.Int("target", 0)
            };
            var rng = new Mulberry32((uint)c.Num("seed"));
            string tag = kind + "#" + c.Num("seed");
            if (kind == "bat")
            {
                var b = Ball(c.Obj("ball"));
                Eq(CricketRules.ComputeQuality(b.Line, b.Length, b.Pace, b.Variation, ctx.Bowler.Bowl), b.Quality, tag + ".quality");
                CheckOutcome(CricketRules.ResolveBat(Ids.ToShot(c.Str("shot")), Ids.ToTiming(c.Str("timing")), b, ctx, rng), c.Obj("o"), tag);
            }
            else if (kind == "bowl") CheckOutcome(CricketRules.ResolveBowl(Ball(c.Obj("ball")), ctx, rng), c.Obj("o"), tag);
            else if (kind == "plan")
            {
                var b = CricketRules.PlanBallAI(ctx, rng); var js = c.Obj("plan");
                Eq(Ids.Id(b.Line), js.Str("line"), tag + ".line"); Eq(Ids.Id(b.Length), js.Str("length"), tag + ".length");
                Eq(Ids.Id(b.Pace), js.Str("pace"), tag + ".pace"); Eq(Ids.Id(b.Variation), js.Str("variation"), tag + ".var");
                Eq(b.Quality, js.Num("quality"), tag + ".quality");
                Eq(b.Extra == Extra.Wide ? "wide" : b.Extra == Extra.NoBall ? "noball" : null, js.Str("extra"), tag + ".extra");
                Eq(CricketRules.BallDurationMs(b, ctx.Difficulty), c.Num("dur"), tag + ".dur");
            }
            else if (kind == "timing")
            {
                double[] ps = { .6, .65, .7, .76, .8, .87, .9, .95, 1.0, 1.03, 1.05, 1.1, 1.12, 1.15, 1.17, 1.2 };
                var t = c.Arr("timings");
                for (int i = 0; i < ps.Length; i++) Eq(Ids.Id(CricketRules.ClassifyTiming(ps[i], ctx)), (string)t[i], tag + ".p" + ps[i]);
            }
            else if (kind == "userExtras")
            {
                var b = Ball(c.Obj("ball"));
                var e = CricketRules.RollUserExtra(b, rng);
                Eq(e == Extra.Wide ? "wide" : e == Extra.NoBall ? "noball" : null, c.Str("extra"), tag + ".extra");
            }
        }
        // full-match smoke: engine runs complete AI-vs-AI matches without exceptions
        var rngM = new Mulberry32(7); int matches = 0, totalRuns = 0;
        for (int m = 0; m < 300; m++)
        {
            var cfg = new MatchConfig
            {
                Overs = new[] { 1, 2, 5, 20 }[m % 4], UserBatsFirst = m % 2 == 0,
                User = new TeamSide { Name = "You", Players = Cards.AiTeam(60, 1000 + m) },
                Opp = new TeamSide { Name = "AI", Players = Cards.AiTeam(80, 5000 + m) }
            };
            var e = new MatchEngine(cfg); int guard = 0;
            while (!e.MatchOver && guard++ < 2000)
            {
                var ctx = e.Context(FieldSetting.Balanced);
                var d = CricketRules.PlanBallAI(ctx, rngM);
                var o = d.Extra != Extra.None ? CricketRules.ResolveExtra(d, rngM) : CricketRules.ResolveBowl(d, ctx, rngM);
                var r = e.Apply(o);
                if (r.InningsOver) e.EndInnings();
            }
            if (!e.MatchOver) { fails++; Console.WriteLine("match did not finish"); }
            matches++; totalRuns += e.Inn1.Score + (e.Inn2?.Score ?? 0);
            var pl = e.FinishPayload();
            checks++;
        }
        Console.WriteLine($"cases by kind: {string.Join(", ", kinds.Select(k => k.Key + "=" + k.Value))}");
        Console.WriteLine($"full matches simulated: {matches}, avg runs/match {totalRuns / (double)matches:F1}");
        Console.WriteLine(fails == 0 ? $"PARITY OK — {checks} checks, 0 mismatches" : $"PARITY FAILED — {fails}/{checks} mismatches");
        return fails == 0 ? 0 : 1;
    }
}
