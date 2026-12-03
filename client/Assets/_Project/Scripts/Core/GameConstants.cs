// Kings of Cricket — global constants (real cricket dimensions in metres, scene names, version).
namespace KingsOfCricket.Core
{
    public static class GameConstants
    {
        public const string Version = "2.1.0-alpha";        // Phase 2 Unity client
        public const int TargetFps = 60;

        // Scenes (must match Build Settings — created by Kings of Cricket ▸ Setup Project)
        public const string SceneBoot = "01_Boot";
        public const string SceneHome = "02_Home";
        public const string SceneMatch = "03_Match";

        // Pitch geometry (matches the Step 1 scene spec): pitch centre at origin, long axis = Z.
        // Striker's stumps at +Z (batting camera Z +14.5 behind them), bowler runs in from -Z (bowling camera Z -16).
        public const float PitchLength = 20.12f;
        public const float PitchWidth = 3.05f;
        public const float StumpsZ = 10.06f;               // each set of stumps is ±10.06 from centre
        public const float PoppingCreaseOffset = 1.22f;    // popping crease is 1.22 m in front of the stumps
        public const float StumpHeight = 0.711f;
        public const float StumpsWidth = 0.2286f;
        public const float BallRadius = 0.036f;
        public const float BoundaryRadius = 62f;

        // Delivery path
        public const float StrikerZ = StumpsZ;              // +10.06
        public const float BowlerEndZ = -StumpsZ;           // -10.06
        public const float ReleaseZ = -8.7f;                // bowler releases at the far popping crease
        public const float ReleaseHeight = 2.15f;
        public const float BatZ = 8.95f;                    // contact point just in front of the striker
        public const float BatHeight = 0.55f;
        public const float OffSide = -1f;                   // right-hander facing -Z: off side is -X

        // Camera anchors from the Step 1 spec
        public static readonly UnityEngine.Vector3 BowlingCamPos = new UnityEngine.Vector3(0f, 5.5f, -16f);
        public static readonly UnityEngine.Vector3 BattingCamPos = new UnityEngine.Vector3(0f, 3.2f, 14.5f);

        // Phase 1 bounce points as a fraction of release→bat travel (engine.js BOUNCE_AT)
        public static float BounceFraction(Rules.Length l)
        {
            switch (l)
            {
                case Rules.Length.Yorker: return .90f;
                case Rules.Length.Full: return .78f;
                case Rules.Length.Good: return .60f;
                case Rules.Length.Short: return .42f;
                default: return .32f; // bouncer
            }
        }

        // Lateral line at the batter (off side = -X)
        public static float LineX(Rules.Line l, Rules.Extra e)
        {
            if (e == Rules.Extra.Wide) return l == Rules.Line.Leg ? -OffSide * 1.0f : OffSide * 1.05f;
            switch (l)
            {
                case Rules.Line.Off: return OffSide * 0.20f;
                case Rules.Line.Middle: return 0.0f;
                default: return -OffSide * 0.16f;
            }
        }

        // Run-up and between-ball timings (seconds). Keep ≥ 2 s per ball: the server rejects faster results.
        public const float RunUpTime = 0.95f;
        public const float ResultPause = 1.4f;
    }

    public enum MatchState { Created, Toss, Innings1, InningsBreak, Innings2, Completed, Submitting, Finished }
}
