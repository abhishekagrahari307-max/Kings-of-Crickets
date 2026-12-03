// Kings of Cricket — match state (port of Phase 1 Engine.startInnings/chooseBowler/apply/finish).
// Pure C#: the Unity MatchManager drives it ball by ball; the Node.js server runs the same logic.
using System;
using System.Collections.Generic;
using System.Linq;

namespace KingsOfCricket.Rules
{
    public sealed class TeamSide
    {
        public string Name, Short;
        public List<PlayerRating> Players = new List<PlayerRating>();
    }

    public sealed class BatterLine
    {
        public PlayerRating P; public int Runs, Balls, Fours, Sixes; public bool Out; public HowOut How; public string Bowler;
    }

    public sealed class BowlerLine { public PlayerRating P; public int Balls, Runs, Wkts; }

    public sealed class InningsState
    {
        public bool UserBatting;
        public TeamSide Bat, Bowl;
        public int Score, Wkts, Balls, Wides, NoBalls, Fours, Sixes;
        public List<BatterLine> Order = new List<BatterLine>();
        public Dictionary<string, BowlerLine> Bowling = new Dictionary<string, BowlerLine>();
        public List<string> ThisOver = new List<string>();
        public int TopScore => Order.Count == 0 ? 0 : Order.Max(b => b.Runs);
    }

    public sealed class MatchConfig
    {
        public string Mode = "quick";       // quick | practice | tour | ranked | challenge
        public string StadiumId = "mumbai";
        public int Overs = 2;
        public TeamSide User, Opp;
        public bool UserBatsFirst = true;
        public bool BattingOnly;            // practice / challenge creation
        public int ChaseTarget;             // accepted challenge: user must reach this
        public Difficulty Difficulty = Difficulty.Normal;
        public int MaxWicketsOverride;      // 0 = normal (10, or squad-1); the Step 1 test scene uses 2
    }

    public struct ApplyResult { public bool OverComplete, InningsOver, Fifty, Hundred; public BatterLine Dismissed; }

    public sealed class MatchEngine
    {
        public MatchConfig Cfg { get; private set; }
        public InningsState Inn1, Inn2, Cur;
        public int InningsNo { get; private set; }
        public int Target { get; private set; }   // 0 when not chasing
        public BatterLine Striker, NonStriker;
        public PlayerRating Bowler, LastBowler;
        public bool InningsOver { get; private set; }
        public bool MatchOver { get; private set; }
        int _nextIn;

        public MatchEngine(MatchConfig cfg)
        {
            Cfg = cfg;
            if (cfg.BattingOnly || cfg.ChaseTarget > 0) cfg.UserBatsFirst = true;
            StartInnings(1);
        }

        public bool UserBatting => Cur.UserBatting;
        public int MaxWickets => Cfg.MaxWicketsOverride > 0 ? Math.Min(Cfg.MaxWicketsOverride, Cur.Order.Count - 1) : Math.Min(10, Cur.Order.Count - 1);
        public int BallsLeft => Cfg.Overs * 6 - Cur.Balls;

        public void StartInnings(int n)
        {
            InningsNo = n;
            bool userBats = n == 1 ? Cfg.UserBatsFirst : !Cfg.UserBatsFirst;
            var inn = new InningsState { UserBatting = userBats, Bat = userBats ? Cfg.User : Cfg.Opp, Bowl = userBats ? Cfg.Opp : Cfg.User };
            inn.Order = Cards.BattingOrder(inn.Bat.Players).Select(p => new BatterLine { P = p }).ToList();
            Cur = inn;
            if (n == 1) { Inn1 = inn; Target = Cfg.ChaseTarget > 0 ? Cfg.ChaseTarget : 0; }
            else Inn2 = inn;
            Striker = inn.Order[0]; NonStriker = inn.Order[1]; _nextIn = 2;
            LastBowler = null; Bowler = ChooseBowler();
            InningsOver = false;
        }

        public PlayerRating ChooseBowler()
        {
            var squad = Cur.Bowl.Players;
            int maxOv = Math.Max(1, (int)Math.Ceiling(Cfg.Overs / 5.0));
            int Bc(PlayerRating p) => Cur.Bowling.TryGetValue(p.Key, out var l) ? l.Balls : 0;
            var c = squad.Where(p => p.Role != Role.Bat && Bc(p) < maxOv * 6 && p != LastBowler).ToList();
            if (c.Count == 0) c = squad.Where(p => p != LastBowler).ToList();
            return c.OrderBy(Bc).ThenByDescending(p => p.Bowl).First();
        }

        public BallContext Context(FieldSetting field, bool frontFoot = true, bool power = false) => new BallContext
        {
            Striker = Striker.P, Bowler = Bowler, Field = field, FrontFoot = frontFoot, Power = power,
            Difficulty = Cfg.Difficulty, Overs = Cfg.Overs, BallsBowled = Cur.Balls, Score = Cur.Score, Target = Target
        };

        public ApplyResult Apply(BallOutcome o)
        {
            var res = new ApplyResult();
            var bat = Striker;
            if (!Cur.Bowling.TryGetValue(Bowler.Key, out var bc)) { bc = new BowlerLine { P = Bowler }; Cur.Bowling[Bowler.Key] = bc; }
            bool legal = true;
            if (o.Extra == Extra.Wide) { Cur.Wides++; Cur.Score += 1; bc.Runs += 1; legal = false; }
            else if (o.Extra == Extra.NoBall) { Cur.NoBalls++; Cur.Score += 1 + o.Runs; bc.Runs += 1 + o.Runs; bat.Runs += o.Runs; bat.Balls++; legal = false; }
            else { Cur.Score += o.Runs; bat.Runs += o.Runs; bat.Balls++; bc.Runs += o.Runs; Cur.Balls++; bc.Balls++; }
            if (o.Boundary == 4) { Cur.Fours++; bat.Fours++; }
            if (o.Boundary == 6) { Cur.Sixes++; bat.Sixes++; }
            if (o.Wicket)
            {
                bat.Out = true; bat.How = o.HowOut; bat.Bowler = Bowler.Name; Cur.Wkts++; bc.Wkts++; res.Dismissed = bat;
            }
            int total = o.Extra == Extra.Wide ? 1 : o.Extra == Extra.NoBall ? 1 + o.Runs : o.Runs;
            Cur.ThisOver.Add(o.Label);
            if (total % 2 == 1) Swap();
            if (o.Wicket && Cur.Wkts < MaxWickets && _nextIn < Cur.Order.Count)
            {
                if (Striker.Out) Striker = Cur.Order[_nextIn++]; else NonStriker = Cur.Order[_nextIn++];
            }
            if (bat.Runs >= 50 && bat.Runs - Math.Max(0, o.Runs) < 50) res.Fifty = true;
            if (bat.Runs >= 100 && bat.Runs - Math.Max(0, o.Runs) < 100) res.Hundred = true;
            if (legal && Cur.Balls % 6 == 0 && Cur.Balls > 0)
            {
                res.OverComplete = true; Swap(); Cur.ThisOver.Clear();
                LastBowler = Bowler; Bowler = ChooseBowler();
            }
            InningsOver = Cur.Wkts >= MaxWickets || Cur.Balls >= Cfg.Overs * 6 || (Target > 0 && Cur.Score >= Target);
            res.InningsOver = InningsOver;
            return res;
        }

        void Swap() { var t = Striker; Striker = NonStriker; NonStriker = t; }

        /// <summary>Call when InningsOver. Returns true if the match is finished.</summary>
        public bool EndInnings()
        {
            if (InningsNo == 1 && !Cfg.BattingOnly && Cfg.ChaseTarget <= 0)
            {
                Target = Inn1.Score + 1;
                StartInnings(2);
                return false;
            }
            MatchOver = true;
            return true;
        }

        public InningsState UserInnings => Inn1 != null && Inn1.UserBatting ? Inn1 : Inn2 != null && Inn2.UserBatting ? Inn2 : null;
        public InningsState OppInnings => Inn1 != null && !Inn1.UserBatting ? Inn1 : Inn2 != null && !Inn2.UserBatting ? Inn2 : null;

        /// <summary>"win" | "loss" | "tie" | "none" (practice / challenge creation).</summary>
        public string Result
        {
            get
            {
                if (Cfg.BattingOnly) return "none";
                int u = UserInnings?.Score ?? 0;
                int o = Cfg.ChaseTarget > 0 ? Cfg.ChaseTarget - 1 : OppInnings?.Score ?? 0;
                return u > o ? "win" : u < o ? "loss" : "tie";
            }
        }

        /// <summary>Payload for the Phase 1 Supabase RPC finish_match (server re-validates everything).</summary>
        public Dictionary<string, object> FinishPayload()
        {
            var u = UserInnings; var o = OppInnings;
            var d = new Dictionary<string, object>
            {
                ["user_runs"] = u?.Score ?? 0, ["user_wkts"] = u?.Wkts ?? 0, ["user_balls"] = u?.Balls ?? 0,
                ["opp_runs"] = o?.Score ?? 0, ["opp_wkts"] = o?.Wkts ?? 0, ["opp_balls"] = o?.Balls ?? 0,
                ["sixes"] = u?.Sixes ?? 0, ["fours"] = u?.Fours ?? 0, ["wickets"] = o?.Wkts ?? 0,
                ["top_score"] = Math.Min(u?.TopScore ?? 0, u?.Score ?? 0), ["opponent"] = Cfg.Opp?.Name ?? ""
            };
            if (Cfg.ChaseTarget > 0) d["opp_runs"] = Cfg.ChaseTarget - 1;
            return d;
        }
    }
}
