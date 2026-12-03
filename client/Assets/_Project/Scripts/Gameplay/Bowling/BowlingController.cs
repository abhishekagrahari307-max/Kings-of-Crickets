// Kings of Cricket — bowling: turns a user selection (line, length, pace, one of 8 deliveries) or the AI plan into a
// Delivery via CricketRules (quality, wide/no-ball roll), plays the bowler's run-up and release, and launches the ball.
// The pitch marker previews the user's aim before release and then marks where the ball actually pitched.
using System;
using System.Collections;
using KingsOfCricket.Core;
using KingsOfCricket.Rules;
using KingsOfCricket.UI;
using KingsOfCricket.World;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public sealed class BowlingController : MonoBehaviour
    {
        public BallPhysicsController Ball;
        public Transform PitchMarker;
        public FieldingController Field;

        public bool Delivering { get; private set; }

        /// <summary>User bowling — identical maths to Phase 1 bowlNow() (spinners are always slow; extras rolled here).</summary>
        public Delivery FromUser(BowlSelection s, PlayerRating bowler, IRng rng)
        {
            return CricketRules.MakeUserDelivery(s.Line, s.EffectiveLength, s.EffectivePace, s.Variation, bowler, rng);
        }

        /// <summary>AI bowling — Phase 1 planBallAI (death-over yorkers, AI wides/no-balls).</summary>
        public Delivery FromAI(BallContext ctx, IRng rng) => CricketRules.PlanBallAI(ctx, rng);

        /// <summary>World position of a line/length aim on the pitch (for the marker).</summary>
        public static Vector3 AimPoint(Line line, Length length, Extra extra = Extra.None)
        {
            float frac = GameConstants.BounceFraction(length);
            float x = GameConstants.LineX(line, extra) * 0.9f;
            float z = Mathf.Lerp(GameConstants.ReleaseZ, GameConstants.BatZ, frac);
            return new Vector3(x, 0.02f, z);
        }

        public void PreviewAim(BowlSelection s)
        {
            if (PitchMarker == null) return;
            PitchMarker.gameObject.SetActive(true);
            PitchMarker.position = AimPoint(s.Line, s.EffectiveLength);
        }

        public void HideMarker() { if (PitchMarker != null) PitchMarker.gameObject.SetActive(false); }

        /// <summary>Run-up → delivery stride → release. onRelease fires at the instant the ball leaves the hand.</summary>
        public IEnumerator Deliver(Delivery d, float durationSec, bool spinner, Action onRelease)
        {
            Delivering = true;
            var bowler = Field.Bowler;
            float runUp = spinner ? GameConstants.RunUpTime * 0.6f : GameConstants.RunUpTime;
            Vector3 start = new Vector3(0.6f, 0, GameConstants.BowlerEndZ - (spinner ? 6f : 14f));
            Vector3 crease = new Vector3(0.45f, 0, GameConstants.ReleaseZ - 0.9f);
            bowler.transform.position = start;
            bowler.transform.rotation = Quaternion.identity;
            bowler.PlayRunUp(runUp);
            float t = 0;
            while (t < runUp)
            {
                t += Time.deltaTime;
                bowler.transform.position = Vector3.Lerp(start, crease, t / runUp);
                yield return null;
            }
            const float releaseDelay = 0.18f;               // animated characters sync their release frame to this
            bowler.PlayDeliver(0.32f, releaseDelay);
            yield return new WaitForSeconds(releaseDelay);
            Ball.BeginDelivery(d, durationSec, new Vector3(0.38f, GameConstants.ReleaseHeight, GameConstants.ReleaseZ));
            onRelease?.Invoke();
            HideMarker();
            yield return new WaitForSeconds(0.25f);
            // follow-through
            Vector3 ft = crease + new Vector3(0.6f, 0, 3.5f);
            bowler.RunTo(ft, 4f);
            Delivering = false;
        }

        void OnEnable() { if (Ball != null) Ball.Bounced += ShowBounce; }
        void OnDisable() { if (Ball != null) Ball.Bounced -= ShowBounce; }

        void ShowBounce()
        {
            if (PitchMarker == null || Ball == null) return;
            PitchMarker.gameObject.SetActive(true);
            var p = Ball.BouncePoint; p.y = 0.02f;
            PitchMarker.position = p;
        }
    }
}
