// Kings of Cricket — rules data types (pure C#). Mirrors Phase 1 engine.js ids exactly,
// so Unity, the Node.js server and the live web game share one rule set.
using System;

namespace KingsOfCricket.Rules
{
    public enum Shot { Defend, Straight, Cover, Pull, Hook, Sweep, Loft }
    public enum Timing { VeryEarly, Early, Good, Perfect, Late, VeryLate, Leave }
    public enum Line { Off, Middle, Leg }
    public enum Length { Yorker, Full, Good, Short, Bouncer }
    public enum Pace { Slow, Medium, Fast }
    public enum Variation { Stock, Slower, Swing, OffSpin, LegSpin, Arm }
    public enum FieldSetting { Attack, Balanced, Defend }
    public enum Extra { None, Wide, NoBall }
    public enum HowOut { None, Bowled, Caught, Lbw }
    public enum Difficulty { Easy, Normal, Hard }
    public enum Role { Bat, Bowl, AllRounder }
    public enum BowlStyle { Pace, Spin }

    /// <summary>Engine view of a player card (Phase 1 cardToPlayer()).</summary>
    public sealed class PlayerRating
    {
        public string Key;
        public string Name;
        public int Bat;      // "b"
        public int Bowl;     // "bo"
        public Role Role;
        public BowlStyle Style;
        public string Ability; // may be null
        public string Rarity;
        public int Level;
        public string Country;
        public override string ToString() => $"{Name} ({Key} L{Level}) bat {Bat} bowl {Bowl}";
    }

    public struct Delivery
    {
        public Line Line;
        public Length Length;
        public Pace Pace;
        public Variation Variation;
        public double Quality;
        public Extra Extra;
    }

    public struct BallOutcome
    {
        public int Runs;
        public bool Wicket;
        public HowOut HowOut;
        public int Boundary; // 0, 4 or 6
        public Extra Extra;

        public static BallOutcome FromRuns(int r) => new BallOutcome { Runs = r, Boundary = r == 4 ? 4 : r == 6 ? 6 : 0 };
        public static BallOutcome Out(HowOut h) => new BallOutcome { Wicket = true, HowOut = h };

        public string Label =>
            Wicket ? "W" : Extra == Extra.Wide ? "wd" : Extra == Extra.NoBall ? "nb" : Runs.ToString();
    }

    /// <summary>Everything the outcome tables read from the match (Phase 1 globals Game.* / Settings.diff).</summary>
    public sealed class BallContext
    {
        public PlayerRating Striker;
        public PlayerRating Bowler;
        public FieldSetting Field = FieldSetting.Balanced;
        public bool FrontFoot = true;
        public bool Power;
        public Difficulty Difficulty = Difficulty.Normal;
        public int Overs = 2;
        public int BallsBowled;     // legal balls so far this innings
        public int Score;
        public int Target;          // 0 = no target (first innings)
        public bool LastOvers => BallsBowled >= (Overs - 2) * 6;
    }

    /// <summary>Conversions to/from the Phase 1 string ids (used by APIs, parity tests and the server).</summary>
    public static class Ids
    {
        static readonly string[] ShotIds = { "defend", "straight", "cover", "pull", "hook", "sweep", "loft" };
        static readonly string[] TimingIds = { "vearly", "early", "good", "perfect", "late", "vlate", "leave" };
        static readonly string[] LineIds = { "off", "middle", "leg" };
        static readonly string[] LengthIds = { "yorker", "full", "good", "short", "bouncer" };
        static readonly string[] PaceIds = { "slow", "medium", "fast" };
        static readonly string[] VarIds = { "stock", "slower", "swing", "offspin", "legspin", "arm" };
        static readonly string[] FieldIds = { "attack", "balanced", "defend" };
        static readonly string[] HowIds = { "", "bowled", "caught", "lbw" };

        public static readonly string[] ShotLabels = { "Defend", "Straight Drive", "Cover Drive", "Pull", "Hook", "Sweep", "Lofted" };
        public static readonly string[] TimingLabels = { "VERY EARLY", "EARLY", "GOOD", "PERFECT!", "LATE", "VERY LATE", "LEFT" };

        public static string Id(Shot v) => ShotIds[(int)v];
        public static string Id(Timing v) => TimingIds[(int)v];
        public static string Id(Line v) => LineIds[(int)v];
        public static string Id(Length v) => LengthIds[(int)v];
        public static string Id(Pace v) => PaceIds[(int)v];
        public static string Id(Variation v) => VarIds[(int)v];
        public static string Id(FieldSetting v) => FieldIds[(int)v];
        public static string Id(HowOut v) => HowIds[(int)v];

        static int Find(string[] a, string s) { int i = Array.IndexOf(a, s); if (i < 0) throw new ArgumentException("Unknown id " + s); return i; }
        public static Shot ToShot(string s) => (Shot)Find(ShotIds, s);
        public static Timing ToTiming(string s) => (Timing)Find(TimingIds, s);
        public static Line ToLine(string s) => (Line)Find(LineIds, s);
        public static Length ToLength(string s) => (Length)Find(LengthIds, s);
        public static Pace ToPace(string s) => (Pace)Find(PaceIds, s);
        public static Variation ToVariation(string s) => (Variation)Find(VarIds, s);
        public static FieldSetting ToField(string s) => (FieldSetting)Find(FieldIds, s);
        public static Difficulty ToDifficulty(string s) => s == "easy" ? Difficulty.Easy : s == "hard" ? Difficulty.Hard : Difficulty.Normal;
        public static Role ToRole(string s) => s == "bat" ? Role.Bat : s == "bowl" ? Role.Bowl : Role.AllRounder;
    }
}
