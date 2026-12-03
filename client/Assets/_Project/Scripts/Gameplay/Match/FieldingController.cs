// Kings of Cricket — 11 players on the field: bowler, keeper and 9 fielders placed by field setting
// (Attack / Balanced / Defend, same three options as Phase 1). Picks the fielder for each shot and runs him to the ball.
using System.Collections.Generic;
using KingsOfCricket.Core;
using KingsOfCricket.Rules;
using KingsOfCricket.World;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public sealed class FieldingController : MonoBehaviour
    {
        public CricketerRig Bowler { get; private set; }
        public CricketerRig Keeper { get; private set; }
        public CricketerRig Striker { get; private set; }
        public CricketerRig NonStriker { get; private set; }
        readonly List<CricketerRig> _fielders = new List<CricketerRig>();
        readonly List<CricketerRig> _umpires = new List<CricketerRig>();

        // angle from "straight down the ground" (0) — positive = off side; distance from striker's stumps in metres
        static readonly Vector2[] Attack = { new Vector2(160, 17), new Vector2(150, 17), new Vector2(135, 20), new Vector2(95, 14), new Vector2(45, 24), new Vector2(18, 26), new Vector2(-20, 26), new Vector2(-75, 15), new Vector2(-150, 50) };
        static readonly Vector2[] Balanced = { new Vector2(155, 18), new Vector2(120, 48), new Vector2(90, 26), new Vector2(55, 28), new Vector2(15, 30), new Vector2(-15, 32), new Vector2(-60, 28), new Vector2(-95, 30), new Vector2(-150, 50) };
        static readonly Vector2[] Defend = { new Vector2(130, 56), new Vector2(90, 30), new Vector2(60, 58), new Vector2(20, 30), new Vector2(-5, 62), new Vector2(-25, 60), new Vector2(-65, 58), new Vector2(-100, 30), new Vector2(-145, 55) };

        public static Vector3 FieldPos(float angleDeg, float dist)
        {
            float a = angleDeg * Mathf.Deg2Rad;
            return new Vector3(GameConstants.OffSide * Mathf.Sin(a) * dist, 0, GameConstants.StrikerZ - Mathf.Cos(a) * dist);
        }

        public static float AngleOf(Vector3 worldPos)
        {
            var d = worldPos - new Vector3(0, 0, GameConstants.StrikerZ);
            return Mathf.Atan2(GameConstants.OffSide * d.x, -d.z) * Mathf.Rad2Deg;
        }

        public void Build(Color battingShirt, Color fieldingShirt, Color fieldingCap)
        {
            foreach (Transform c in transform) Destroy(c.gameObject);
            _fielders.Clear(); _umpires.Clear();
            var whites = new Color(.96f, .96f, .94f);
            Striker = CricketerRig.Create("Striker", transform, RigRole.Batter, battingShirt, whites, battingShirt * .7f);
            NonStriker = CricketerRig.Create("NonStriker", transform, RigRole.NonStriker, battingShirt, whites, battingShirt * .7f);
            Bowler = CricketerRig.Create("Bowler", transform, RigRole.Bowler, fieldingShirt, whites, fieldingCap);
            Keeper = CricketerRig.Create("Keeper", transform, RigRole.Keeper, fieldingShirt, whites, fieldingCap);
            for (int i = 0; i < 9; i++) _fielders.Add(CricketerRig.Create("Fielder" + i, transform, RigRole.Fielder, fieldingShirt, whites, fieldingCap));
            _umpires.Add(CricketerRig.Create("Umpire", transform, RigRole.Umpire, new Color(.1f, .1f, .14f), new Color(.2f, .2f, .25f), Color.white));
            _umpires.Add(CricketerRig.Create("SquareLegUmpire", transform, RigRole.Umpire, new Color(.1f, .1f, .14f), new Color(.2f, .2f, .25f), Color.white));
            ResetPositions(FieldSetting.Balanced);
        }

        public void ResetPositions(FieldSetting setting)
        {
            // batter at +Z faces -Z (yaw 180). Stands side-on via the rig stance.
            Striker.SetHome(new Vector3(0.18f, 0, GameConstants.StrikerZ - 0.9f), 180f);
            NonStriker.SetHome(new Vector3(-0.9f, 0, GameConstants.BowlerEndZ + 1.4f), 0f);
            Bowler.SetHome(new Vector3(0.6f, 0, GameConstants.BowlerEndZ - 14f), 0f);
            Keeper.SetHome(new Vector3(0.1f, 0, GameConstants.StrikerZ + 2.4f), 180f);
            _umpires[0].SetHome(new Vector3(0.25f, 0, GameConstants.BowlerEndZ - 1.6f), 0f);
            _umpires[1].SetHome(FieldPos(-90, 22), -90f);
            var layout = setting == FieldSetting.Attack ? Attack : setting == FieldSetting.Defend ? Defend : Balanced;
            for (int i = 0; i < _fielders.Count; i++)
            {
                var p = FieldPos(layout[i].x, layout[i].y);
                var face = new Vector3(0, 0, GameConstants.StrikerZ) - p;
                _fielders[i].SetHome(p, Quaternion.LookRotation(face).eulerAngles.y);
            }
        }

        public void ResetAll()
        {
            Striker.ResetToHome(); NonStriker.ResetToHome(); Bowler.ResetToHome(); Keeper.ResetToHome();
            foreach (var f in _fielders) f.ResetToHome();
        }

        /// <summary>The fielder best placed to cover a ball travelling at this angle, and how far out he is.</summary>
        public CricketerRig NearestFielder(float angleDeg, out float fielderDist)
        {
            CricketerRig best = _fielders[0]; float bestScore = float.MaxValue; fielderDist = 30f;
            foreach (var f in _fielders)
            {
                float fa = AngleOf(f.transform.position);
                float diff = Mathf.Abs(Mathf.DeltaAngle(fa, angleDeg));
                float d = Vector3.Distance(f.transform.position, new Vector3(0, 0, GameConstants.StrikerZ));
                float score = diff * 1.2f + d * 0.15f;
                if (score < bestScore) { bestScore = score; best = f; fielderDist = d; }
            }
            return best;
        }

        public IEnumerable<CricketerRig> Fielders => _fielders;
    }
}
