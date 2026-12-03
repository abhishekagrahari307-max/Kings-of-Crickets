// Kings of Cricket — the contract between Mixamo/Blender clips, the importer, the Animator builder and gameplay.
// File name of each animation FBX = clip name below (e.g. Art/Characters/Animations/bat_cover.fbx).
using UnityEngine;

namespace KingsOfCricket.World.Animation
{
    public static class CricketerAnimIds
    {
        // ---- folders (Editor tools look here) ----
        public const string ArtRoot = "Assets/_Project/Art/Characters";
        public const string ModelsDir = ArtRoot + "/Models";            // rigged characters: Cricketer.fbx (+ optional Cricketer_Umpire.fbx, Cricketer_Keeper.fbx)
        public const string AnimationsDir = ArtRoot + "/Animations";    // one clip per FBX, "Without Skin"
        public const string ControllerPath = ArtRoot + "/Cricketer.controller";
        public const string LibraryResourcePath = "Characters/CharacterLibrary";                  // Resources.Load path
        public const string LibraryAssetPath = "Assets/_Project/Resources/Characters/CharacterLibrary.asset";

        // ---- clip names ----
        public const string Idle = "idle", Run = "run", FieldReady = "field_ready", KeeperCrouch = "keeper_crouch", BatStance = "bat_stance";
        public const string BowlRunUp = "bowl_runup", BowlDeliver = "bowl_deliver";
        public const string Dive = "dive", Celebrate = "celebrate", Dejected = "dejected";
        /// <summary>Index = (int)Rules.Shot: Defend, Straight, Cover, Pull, Hook, Sweep, Loft.</summary>
        public static readonly string[] BatShots = { "bat_defend", "bat_straight", "bat_cover", "bat_pull", "bat_hook", "bat_sweep", "bat_loft" };
        public static readonly string[] Looping = { Idle, Run, FieldReady, KeeperCrouch, BatStance, BowlRunUp };
        /// <summary>Without these the library stays disabled and the procedural rig is used.</summary>
        public static readonly string[] Required = { Idle, Run, BatStance, BowlDeliver, "bat_straight" };

        // ---- animation events (added by the importer; normalized clip time 0..1) ----
        public const string BallReleaseEvent = "OnBallRelease";
        public const string BatContactEvent = "OnBatContact";
        /// <summary>Where in bowl_deliver.fbx the ball leaves the hand. Tune per clip, then Reimport the FBX.</summary>
        public const float DeliverReleaseNormalized = 0.55f;
        /// <summary>Where in each bat_*.fbx the bat meets the ball.</summary>
        public const float BatContactNormalized = 0.42f;
        /// <summary>Speed (m/s) the run clip was authored at, so feet don't slide when RunTo speeds differ.</summary>
        public const float RunClipSpeed = 6f;

        // ---- Animator parameters ----
        public static readonly int SpeedP = Animator.StringToHash("Speed");
        public static readonly int ActionSpeedP = Animator.StringToHash("ActionSpeed");
        public static readonly int ShotTypeP = Animator.StringToHash("ShotType");
        public static readonly int BattingP = Animator.StringToHash("Batting");
        public static readonly int KeepingP = Animator.StringToHash("Keeping");
        public static readonly int FieldingP = Animator.StringToHash("Fielding");
        public static readonly int RunUpT = Animator.StringToHash("RunUp");
        public static readonly int DeliverT = Animator.StringToHash("Deliver");
        public static readonly int ShotT = Animator.StringToHash("Shot");
        public static readonly int DiveT = Animator.StringToHash("Dive");
        public static readonly int CelebrateT = Animator.StringToHash("Celebrate");
        public static readonly int DejectedT = Animator.StringToHash("Dejected");
        public static readonly int ResetT = Animator.StringToHash("Reset");
        public const string SpeedName = "Speed", ActionSpeedName = "ActionSpeed", ShotTypeName = "ShotType", BattingName = "Batting",
            KeepingName = "Keeping", FieldingName = "Fielding", RunUpName = "RunUp", DeliverName = "Deliver", ShotName = "Shot",
            DiveName = "Dive", CelebrateName = "Celebrate", DejectedName = "Dejected", ResetName = "Reset";
    }
}
