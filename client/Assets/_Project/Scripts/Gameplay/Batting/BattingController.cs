// Kings of Cricket — batting: the timing meter is driven by the ball itself (p = t / ballDuration) and the
// tap is classified with CricketRules.ClassifyTiming — the same 6 timing bands as Phase 1
// (very early, early, good, perfect, late, very late) + auto-leave after p > 1.2.
// Also maps every outcome (decided by the rules) to a believable 3D ball path and shot animation.
using KingsOfCricket.Core;
using KingsOfCricket.Rules;
using KingsOfCricket.World;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public struct HitPlan
    {
        public Vector3 To; public float Time, Apex; public bool Rolls; public CricketerRig Fielder; public bool OverRope;
    }

    public sealed class BattingController : MonoBehaviour
    {
        public BallPhysicsController Ball;
        public FieldingController Field;

        bool _armed, _swung;
        public bool Swung => _swung;
        public float Progress => Ball != null ? Ball.Progress : 0f;

        /// <summary>Called at release: allows exactly one swing for this ball.</summary>
        public void Arm() { _armed = true; _swung = false; }
        public void Disarm() { _armed = false; }

        /// <summary>User tapped a shot. Returns false if no swing is allowed now (before release / already swung).</summary>
        public bool TrySwing(Shot shot, BallContext ctx, out Timing timing)
        {
            timing = Timing.Leave;
            if (!_armed || _swung || Ball == null || !Ball.InDelivery) return false;
            _swung = true; _armed = false;
            timing = CricketRules.ClassifyTiming(Ball.Progress, ctx);
            Field.Striker.PlayShot(shot, 0.42f);
            return true;
        }

        /// <summary>True once the batter should automatically leave the ball (Phase 1: p &gt; 1.2).</summary>
        public bool ShouldAutoLeave => _armed && !_swung && Ball != null && Ball.Progress > CricketRules.AutoLeaveP;

        /// <summary>True when the AI batter plays (Phase 1: p &gt;= .96).</summary>
        public bool AiShouldSwing => _armed && !_swung && Ball != null && Ball.Progress >= CricketRules.AiSwingP;

        public void MarkAutoSwing() { _swung = true; _armed = false; }

        // ---------------- outcome → 3D path ----------------
        static float BaseAngle(Shot s)
        {
            switch (s)
            {
                case Shot.Straight: return 0f;
                case Shot.Cover: return 55f;
                case Shot.Pull: return -80f;
                case Shot.Hook: return -115f;
                case Shot.Sweep: return -100f;
                case Shot.Loft: return -10f;
                default: return 10f;
            }
        }

        static float TimingShift(Timing t)
        {
            switch (t)
            {
                case Timing.VeryEarly: return -35f;
                case Timing.Early: return -18f;
                case Timing.Late: return 22f;
                case Timing.VeryLate: return 40f;
                default: return 0f;
            }
        }

        public HitPlan PlanHit(BallOutcome o, Shot shot, Timing timing, float userAngleOffset, System.Random vis)
        {
            var plan = new HitPlan();
            float angle = BaseAngle(shot) + TimingShift(timing) + userAngleOffset + (float)(vis.NextDouble() * 16 - 8);
            float R = GameConstants.BoundaryRadius;
            var fielder = Field.NearestFielder(angle, out float fd);
            plan.Fielder = fielder;

            if (o.Boundary == 6)
            {
                float dist = R + 8f + (float)vis.NextDouble() * 22f;
                plan.To = FieldingController.FieldPos(angle, dist) + Vector3.up * 6f;
                plan.Time = 2.0f; plan.Apex = 22f + (float)vis.NextDouble() * 8f; plan.OverRope = true;
                plan.Fielder = null;
            }
            else if (o.Boundary == 4)
            {
                plan.To = FieldingController.FieldPos(angle, R + 2.5f);
                plan.Time = 1.6f; plan.Apex = shot == Shot.Loft ? 6f : 0.4f; plan.Rolls = shot != Shot.Loft;
            }
            else if (o.Wicket && o.HowOut == HowOut.Caught)
            {
                var catchPos = fielder.transform.position + Vector3.up * 1.4f;
                plan.To = catchPos; plan.Time = Mathf.Clamp(fd / 22f, 0.8f, 2.4f); plan.Apex = Mathf.Clamp(fd * 0.35f, 4f, 20f);
            }
            else
            {
                float dist = o.Runs == 0 ? (shot == Shot.Defend ? 4f + (float)vis.NextDouble() * 6f : Mathf.Min(fd, 12f + (float)vis.NextDouble() * 10f))
                           : o.Runs == 1 ? 18f + (float)vis.NextDouble() * 10f
                           : o.Runs == 2 ? 34f + (float)vis.NextDouble() * 10f
                           : 48f + (float)vis.NextDouble() * 8f;
                plan.To = FieldingController.FieldPos(angle, dist);
                plan.Time = 0.6f + dist / 26f; plan.Rolls = true; plan.Apex = 0.3f;
            }
            plan.To.y = Mathf.Max(plan.To.y, GameConstants.BallRadius);
            return plan;
        }
    }
}
