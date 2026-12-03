// Kings of Cricket — ball outcome rules. A line-by-line port of Phase 1 engine.js
// (computeQuality, planBallAI, ballDuration, timingWindows, classifyTiming, resolveBat,
// resolveBowl, howOut, bowlerAbility, fieldEffect, user-delivery extras).
// Every Math.random() call is made in the same order as JS, so the parity test
// (tools/parity) checks it bit-for-bit against the live web game.
using System;

namespace KingsOfCricket.Rules
{
    public static class CricketRules
    {
        // outcome table slots
        const int R0 = 0, R1 = 1, R2 = 2, R4 = 3, R6 = 4, W = 5;

        static double Clamp(double v, double a, double b) => Math.Max(a, Math.Min(b, v));

        // Phase 1 BAT_TABLE: {4,6,2,1,0,W}
        static double[] BatTable(Shot s)
        {
            switch (s)
            {
                case Shot.Defend: return new double[] { 84, 10, 2, 0, 0, 4 };
                case Shot.Straight: return new double[] { 10, 22, 14, 42, 8, 4 };
                case Shot.Cover: return new double[] { 9, 22, 15, 44, 5, 5 };
                case Shot.Pull: return new double[] { 9, 16, 8, 36, 16, 15 };
                case Shot.Hook: return new double[] { 10, 12, 6, 28, 26, 18 };
                case Shot.Sweep: return new double[] { 16, 22, 10, 30, 10, 12 };
                default: return new double[] { 3, 6, 3, 16, 52, 20 }; // Loft
            }
        }

        // ---------------- delivery quality & planning ----------------
        public static double ComputeQuality(Line line, Length len, Pace pace, Variation v, int skill)
        {
            double q;
            switch (len)
            {
                case Length.Yorker: q = .78; break;
                case Length.Good: q = .72; break;
                case Length.Full: q = .32; break;
                case Length.Short: q = .46; break;
                default: q = .55; break; // Bouncer
            }
            q += line == Line.Middle ? .08 : line == Line.Off ? .04 : -.04;
            q += pace == Pace.Fast ? .04 : pace == Pace.Medium ? 0 : -.02;
            if (v == Variation.Slower || v == Variation.Arm) q += .03;
            if (v == Variation.Swing && (len == Length.Good || len == Length.Full)) q += .05;
            q += (skill - 70) / 300.0;
            return Clamp(q, .05, .97);
        }

        public static double DifficultyQualityAdj(Difficulty d) => d == Difficulty.Easy ? -.08 : d == Difficulty.Hard ? .08 : 0;
        public static double DifficultyTimeMul(Difficulty d) => d == Difficulty.Easy ? 1.2 : d == Difficulty.Hard ? .86 : 1;

        /// <summary>AI bowler chooses a delivery (Phase 1 planBallAI).</summary>
        public static Delivery PlanBallAI(BallContext c, IRng r)
        {
            bool spin = c.Bowler.Style == BowlStyle.Spin, death = c.LastOvers;
            var b = new Delivery();
            b.Line = r.WPick((Line.Off, 45.0), (Line.Middle, 35.0), (Line.Leg, 20.0));
            b.Length = spin
                ? r.WPick((Length.Full, 30.0), (Length.Good, 50.0), (Length.Short, 15.0), (Length.Yorker, 5.0))
                : r.WPick((Length.Good, 34.0), (Length.Full, 16.0), (Length.Short, 16.0), (Length.Yorker, death ? 28.0 : 14.0), (Length.Bouncer, death ? 6.0 : 12.0));
            b.Pace = spin ? Pace.Slow : r.WPick((Pace.Fast, 45.0), (Pace.Medium, 40.0), (Pace.Slow, 15.0));
            b.Variation = spin
                ? r.WPick((Variation.OffSpin, 45.0), (Variation.LegSpin, 40.0), (Variation.Arm, 15.0))
                : r.WPick((Variation.Stock, 60.0), (Variation.Slower, death ? 25.0 : 15.0), (Variation.Swing, death ? 15.0 : 25.0));
            b.Quality = ComputeQuality(b.Line, b.Length, b.Pace, b.Variation, c.Bowler.Bowl) + DifficultyQualityAdj(c.Difficulty);
            double x = r.Next();
            b.Extra = x < .035 ? Extra.Wide : x < .06 ? Extra.NoBall : Extra.None;
            if (b.Extra == Extra.Wide) b.Line = Line.Leg;
            return b;
        }

        /// <summary>User-bowled delivery: spinners are forced to slow + spin variations, then extras roll (Phase 1 bowlNow).</summary>
        public static Delivery MakeUserDelivery(Line line, Length len, Pace pace, Variation v, PlayerRating bowler, IRng r)
        {
            bool spin = bowler.Style == BowlStyle.Spin;
            var b = new Delivery { Line = line, Length = len };
            b.Pace = spin ? Pace.Slow : pace;
            bool isSpinVar = v == Variation.OffSpin || v == Variation.LegSpin || v == Variation.Arm;
            b.Variation = spin ? (isSpinVar ? v : Variation.OffSpin) : (isSpinVar ? Variation.Stock : v);
            b.Quality = ComputeQuality(b.Line, b.Length, b.Pace, b.Variation, bowler.Bowl);
            b.Extra = RollUserExtra(b, r);
            return b;
        }

        public static Extra RollUserExtra(Delivery b, IRng r)
        {
            double wideP = .02 + (b.Length == Length.Bouncer ? .04 : 0) + (b.Variation == Variation.Swing ? .03 : 0) + (b.Line == Line.Leg ? .02 : 0);
            double nbP = .015 + (b.Length == Length.Yorker ? .025 : 0) + (b.Pace == Pace.Fast ? .01 : 0);
            double x = r.Next();
            return x < wideP ? Extra.Wide : x < wideP + nbP ? Extra.NoBall : Extra.None;
        }

        /// <summary>Ball travel time from release to the bat, in milliseconds (Phase 1 ballDuration).</summary>
        public static double BallDurationMs(Delivery b, Difficulty d)
        {
            double t = b.Pace == Pace.Fast ? 680 : b.Pace == Pace.Slow ? 1080 : 860;
            if (b.Variation == Variation.Slower) t *= 1.22;
            return t * DifficultyTimeMul(d);
        }

        // ---------------- timing ----------------
        public struct TimingWindows { public double VeryEarly, Early, PerfectStart, PerfectEnd, Late, VeryLate; }

        public static TimingWindows Windows(BallContext c)
        {
            double a = .88, b = 1.02;
            if (c.Striker != null && c.Striker.Ability == "Timing Master") { a -= .03; b += .03; }
            if (c.Bowler != null && c.Bowler.Ability == "Mystery Spin" && c.Bowler.Style == BowlStyle.Spin) { a += .02; b -= .02; }
            if (c.Difficulty == Difficulty.Hard) { a += .015; b -= .015; }
            if (c.Difficulty == Difficulty.Easy) { a -= .02; b += .02; }
            return new TimingWindows { VeryEarly = .64, Early = .77, PerfectStart = a, PerfectEnd = b, Late = 1.10, VeryLate = 1.16 };
        }

        /// <summary>p = time since ball release / ball duration (1.0 = ball at the bat).</summary>
        public static Timing ClassifyTiming(double p, BallContext c)
        {
            var w = Windows(c);
            if (p < w.VeryEarly) return Timing.VeryEarly;
            if (p < w.Early) return Timing.Early;
            if (p < w.PerfectStart) return Timing.Good;
            if (p <= w.PerfectEnd) return Timing.Perfect;
            if (p <= w.Late) return Timing.Good;
            if (p <= w.VeryLate) return Timing.Late;
            return Timing.VeryLate;
        }

        /// <summary>The batter automatically leaves the ball after this progress (Phase 1: p &gt; 1.2).</summary>
        public const double AutoLeaveP = 1.2;
        /// <summary>The AI batter plays its shot at this progress (Phase 1: p &gt;= .96).</summary>
        public const double AiSwingP = .96;

        // ---------------- outcomes ----------------
        static BallOutcome FinalizeTable(double[] t, IRng r)
        {
            for (int i = 0; i < 6; i++) t[i] = Math.Max(.5, t[i]);
            int k = r.WPick((4, t[R4]), (6, t[R6]), (2, t[R2]), (1, t[R1]), (0, t[R0]), (-1, t[W]));
            if (k == -1) return new BallOutcome { Wicket = true };
            return BallOutcome.FromRuns(k);
        }

        static HowOut HowOutFor(Delivery ball, Shot shot, IRng r)
        {
            if (shot == Shot.Loft || shot == Shot.Hook || shot == Shot.Pull) return r.WPick((HowOut.Caught, 80.0), (HowOut.Bowled, 10.0), (HowOut.Lbw, 10.0));
            if (ball.Length == Length.Yorker) return r.WPick((HowOut.Bowled, 55.0), (HowOut.Lbw, 35.0), (HowOut.Caught, 10.0));
            if (ball.Line == Line.Leg) return r.WPick((HowOut.Caught, 75.0), (HowOut.Bowled, 25.0));
            return r.WPick((HowOut.Caught, 55.0), (HowOut.Bowled, 28.0), (HowOut.Lbw, 17.0));
        }

        /// <summary>Outcome of a delivery that was a wide/no-ball (decided before the shot, Phase 1 update()).</summary>
        public static BallOutcome ResolveExtra(Delivery ball, IRng r)
        {
            if (ball.Extra == Extra.Wide) return new BallOutcome { Extra = Extra.Wide };
            int runs = r.WPick((0, 55.0), (1, 35.0), (2, 10.0));
            return new BallOutcome { Runs = runs, Extra = Extra.NoBall };
        }

        /// <summary>User (or remote player) batting against a delivery (Phase 1 resolveBat).</summary>
        public static BallOutcome ResolveBat(Shot shot, Timing timing, Delivery ball, BallContext c, IRng r)
        {
            var bat = c.Striker; var bowl = c.Bowler;
            if (timing == Timing.Leave)
            {
                double bw = 0;
                if (ball.Line == Line.Middle && (ball.Length == Length.Good || ball.Length == Length.Full)) bw = .22;
                if (ball.Length == Length.Yorker) bw = .32;
                if (ball.Line == Line.Off && ball.Length == Length.Good) bw = .06;
                if (r.Chance(bw)) return BallOutcome.Out(ball.Length == Length.Yorker ? HowOut.Bowled : r.WPick((HowOut.Bowled, 60.0), (HowOut.Lbw, 40.0)));
                return BallOutcome.FromRuns(0);
            }
            if (timing == Timing.VeryLate)
            {
                if (ball.Line != Line.Leg && (ball.Length == Length.Good || ball.Length == Length.Yorker || ball.Length == Length.Full) && r.Chance(.55))
                    return BallOutcome.Out(r.WPick((HowOut.Bowled, 60.0), (HowOut.Lbw, 40.0)));
                if (r.Chance(.12)) return BallOutcome.Out(HowOut.Caught);
                return BallOutcome.FromRuns(0);
            }
            if (timing == Timing.VeryEarly)
            {
                int x = r.WPick((0, 70.0), (1, 14.0), (-1, bat.Ability == "Anchor" ? 9.0 : 13.0), (2, 3.0));
                if (x == -1) return BallOutcome.Out(r.WPick((HowOut.Caught, 70.0), (HowOut.Bowled, 30.0)));
                return new BallOutcome { Runs = x };
            }

            double[] t = BatTable(shot);
            void Add(int k, double v) { t[k] = Math.Max(0, t[k] + v); }
            void Mul(int k, double v) { t[k] *= v; }

            if (timing == Timing.Good) { Add(R4, -12); Add(R6, -5); Add(R2, 4); Add(R1, 8); Add(R0, 2); Add(W, 2); }
            if (timing == Timing.Early || timing == Timing.Late) { Mul(R4, .4); Mul(R6, .3); Mul(R2, .6); Mul(R1, .85); Add(R0, 10); Mul(W, 2.1); }
            var L = ball.Length;
            if (L == Length.Full) { Add(R4, 8); Add(R6, 6); Add(W, -2); if (shot == Shot.Pull || shot == Shot.Hook) Add(W, 7); }
            if (L == Length.Yorker) { Add(R4, -10); Add(R6, -7); Add(W, 4); if (shot == Shot.Straight) Add(R1, 6); }
            if (L == Length.Short || L == Length.Bouncer)
            {
                if (shot == Shot.Pull || shot == Shot.Hook) { Add(R4, 7); Add(R6, L == Length.Bouncer && shot == Shot.Hook ? 12 : 7); }
                if (shot == Shot.Straight || shot == Shot.Cover || shot == Shot.Sweep) { Add(R4, -8); Add(R0, 8); Add(W, 6); }
            }
            if (L == Length.Good && shot == Shot.Loft) Add(W, 5);
            if (ball.Line == Line.Off && shot == Shot.Cover) Add(R4, 6);
            if (ball.Line == Line.Leg && (shot == Shot.Pull || shot == Shot.Sweep)) Add(R4, 6);
            if (ball.Line == Line.Middle && shot == Shot.Straight) Add(R4, 6);
            if (ball.Line == Line.Off && (shot == Shot.Pull || shot == Shot.Sweep)) Add(W, 4);
            if (bowl.Style == BowlStyle.Spin)
            {
                if (shot == Shot.Sweep) Add(R4, 6);
                if (shot == Shot.Loft) Add(R6, 4);
                if (ball.Variation == Variation.LegSpin) Add(W, 2);
            }
            if (ball.Variation == Variation.Slower && timing != Timing.Perfect) { Add(R0, 6); Add(W, 3); }
            if (ball.Variation == Variation.Swing && (L == Length.Good || L == Length.Full)) Add(W, 3);
            bool wantFront = L == Length.Yorker || L == Length.Full || L == Length.Good;
            if (c.FrontFoot != wantFront) { Add(W, 3); Mul(R4, .8); Mul(R6, .8); } else { Mul(R4, 1.08); }
            if (c.Power && shot != Shot.Defend) { Mul(R6, 1.45); Mul(R4, 1.15); Mul(W, 1.5); Mul(R1, .7); }
            if (ball.Quality > .8) { Add(W, 4); Add(R4, -6); }
            {
                double g = Clamp((bowl.Bowl - bat.Bat) / 100.0, -.35, .45);
                Mul(W, Clamp(1 + g * 2.6, .45, 2.4)); Mul(R4, Clamp(1 - g * 1.6, .45, 1.5)); Mul(R6, Clamp(1 - g * 1.9, .4, 1.6)); Mul(R0, 1 + Math.Max(0, g));
            }
            if (bat.Ability == "Six Machine" && shot == Shot.Loft) Mul(R6, 1.35);
            if (bat.Ability == "Anchor") Mul(W, .75);
            if (bat.Ability == "Finisher" && c.LastOvers) { Mul(R4, 1.25); Mul(R6, 1.25); }
            if (bat.Ability == "Gap Finder" && shot != Shot.Loft) { Mul(R2, 1.2); Mul(R4, 1.2); }
            BowlerAbility(t, ball, c);
            FieldEffect(t, c.Field);
            var o = FinalizeTable(t, r);
            if (o.Wicket) o.HowOut = HowOutFor(ball, shot, r);
            return o;
        }

        static void BowlerAbility(double[] t, Delivery ball, BallContext c)
        {
            string ab = c.Bowler.Ability;
            if (ab == "Yorker King" && ball.Length == Length.Yorker) t[W] *= 1.4;
            if (ab == "Swing Wizard" && ball.Length == Length.Good) t[W] *= 1.25;
            if (ab == "Bouncer Beast" && ball.Length == Length.Bouncer) t[W] *= 1.35;
            if (ab == "Death Specialist" && c.LastOvers) { t[R4] *= .8; t[R6] *= .8; }
        }

        static void FieldEffect(double[] t, FieldSetting f)
        {
            if (f == FieldSetting.Attack) { t[W] *= 1.25; t[R4] *= 1.15; t[R1] *= .85; }
            if (f == FieldSetting.Defend) { t[W] *= .8; t[R4] *= .75; t[R6] *= .9; t[R1] *= 1.25; t[R2] *= 1.2; }
        }

        /// <summary>AI batting against the user's (or remote player's) delivery (Phase 1 resolveBowl).</summary>
        public static BallOutcome ResolveBowl(Delivery ball, BallContext c, IRng r)
        {
            var bat = c.Striker; var bowl = c.Bowler; double q = ball.Quality;
            double[] t = new double[6];
            t[R0] = 20 + q * 30; t[R1] = 26; t[R2] = 8; t[R4] = 16 - q * 10; t[R6] = 8 - q * 5; t[W] = 6 + q * 12;
            {
                double g = Clamp((bat.Bat - bowl.Bowl) / 100.0, -.4, .45);
                t[R4] *= Clamp(1 + g * 2.4, .4, 2.1); t[R6] *= Clamp(1 + g * 2.8, .35, 2.3); t[W] *= Clamp(1 - g * 1.9, .4, 1.8); t[R0] *= Clamp(1 - g, .6, 1.4);
            }
            var L = ball.Length;
            if (L == Length.Full) { t[R4] += 10; t[R6] += 8; t[R0] -= 8; }
            if (L == Length.Short && ball.Line == Line.Leg) { t[R4] += 6; t[R6] += 6; }
            if (L == Length.Bouncer) { t[R0] += 6; t[W] += 2; t[R6] += 3; }
            if (L == Length.Yorker) { t[R0] += 8; t[W] += 3; t[R4] -= 8; }
            if (L == Length.Short && ball.Line == Line.Off) { t[R0] += 4; }
            if (ball.Variation == Variation.Slower) { if (r.Chance(.25)) { t[R4] += 6; } else { t[W] += 3; t[R0] += 5; } }
            if (ball.Variation == Variation.Swing && (L == Length.Good || L == Length.Full)) t[W] += 3;
            if (ball.Variation == Variation.LegSpin) { t[W] += 3; t[R4] += 2; }
            if (ball.Variation == Variation.Arm && ball.Line != Line.Leg) t[W] += 2;
            if (c.Target > 0)
            {
                int need = c.Target - c.Score, left = c.Overs * 6 - c.BallsBowled;
                double rr = (double)need / Math.Max(1, left);
                if (rr > 1.5) { t[R4] += 8; t[R6] += 8; t[W] += 5; }
                else if (rr < .7) { t[W] -= 2; t[R1] += 6; }
            }
            if (c.LastOvers && c.Target <= 0) { t[R4] += 4; t[R6] += 4; t[W] += 2; }
            if (bat.Ability == "Anchor") t[W] *= .75;
            if (bat.Ability == "Finisher" && c.LastOvers) { t[R4] *= 1.25; t[R6] *= 1.25; }
            BowlerAbility(t, ball, c);
            FieldEffect(t, c.Field);
            var o = FinalizeTable(t, r);
            if (o.Wicket)
            {
                o.HowOut = r.WPick((HowOut.Bowled, 40.0), (HowOut.Caught, 42.0), (HowOut.Lbw, 18.0));
                if (o.HowOut == HowOut.Lbw && ball.Line == Line.Leg) o.HowOut = HowOut.Caught;
            }
            return o;
        }

        /// <summary>Presentation only: which shot the AI batter "played" for an outcome (Phase 1 aiShotFor).</summary>
        public static Shot AiShotFor(BallOutcome o, Delivery ball, IRng r)
        {
            if (o.Boundary == 6) return r.Pick(new[] { Shot.Loft, Shot.Hook, Shot.Pull });
            if (o.Boundary == 4) return ball.Line == Line.Off ? Shot.Cover : ball.Line == Line.Leg ? r.Pick(new[] { Shot.Pull, Shot.Sweep }) : Shot.Straight;
            if (o.Runs > 0) return r.Pick(new[] { Shot.Cover, Shot.Straight, Shot.Pull, Shot.Sweep });
            return Shot.Defend;
        }
    }
}
