// Kings of Cricket — ball movement. The Rigidbody is KINEMATIC and moved with MovePosition in FixedUpdate
// along analytic paths: the result of each ball is decided by CricketRules (or the server), and the ball
// only has to show it convincingly. This keeps the 3D view in sync with the authoritative outcome and keeps
// the batting meter exact: Progress = t / ballDuration, so p = 1.0 is the moment the ball reaches the bat.
using System;
using KingsOfCricket.Core;
using KingsOfCricket.Rules;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class BallPhysicsController : MonoBehaviour
    {
        enum Phase { Idle, Delivery, Hit, Held }

        Rigidbody _rb;
        TrailRenderer _trail;
        Phase _phase = Phase.Idle;
        float _t;
        Vector3 _pos;

        // delivery path
        Vector3 _release, _bounce, _bat, _beyond;
        float _duration, _bounceFrac, _swingX, _spinX;

        // hit path
        Vector3 _hitFrom, _hitTo;
        float _hitTime, _apex;
        bool _rolls;

        public event Action Bounced;
        public event Action ArrivedAtBat;
        public event Action HitLanded;
        bool _bouncedFired, _batFired, _landFired;

        /// <summary>0 at release, 1 when the ball reaches the batter (drives the timing meter and ClassifyTiming).</summary>
        public float Progress => _phase == Phase.Delivery ? _t / _duration : 0f;
        public float DurationSec => _duration;
        public bool InDelivery => _phase == Phase.Delivery;
        public Vector3 Position => _pos;
        public Vector3 BouncePoint => _bounce;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.useGravity = false;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            _trail = GetComponent<TrailRenderer>();
            if (_trail == null)
            {
                _trail = gameObject.AddComponent<TrailRenderer>();
                _trail.time = 0.18f;
                _trail.startWidth = 0.06f; _trail.endWidth = 0f;
                _trail.sharedMaterial = World.MaterialLibrary.Glow(new Color(1f, 1f, 1f, 0.5f));
                _trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            _pos = transform.position;
        }

        /// <summary>Starts a delivery. durationSec = CricketRules.BallDurationMs / 1000.</summary>
        public void BeginDelivery(Delivery d, float durationSec, Vector3 release)
        {
            _release = release;
            float lineX = GameConstants.LineX(d.Line, d.Extra);
            _bat = new Vector3(lineX, GameConstants.BatHeight, GameConstants.BatZ);
            _bounceFrac = GameConstants.BounceFraction(d.Length);
            if (d.Length == Length.Bouncer) _bat.y = 1.55f;
            else if (d.Length == Length.Short) _bat.y = 1.05f;
            else if (d.Length == Length.Yorker) _bat.y = 0.12f;
            if (d.Extra == Extra.Wide && d.Length == Length.Bouncer) _bat.y = 2.3f;

            // Swing moves in the air (late), spin deviates after pitching. Arm ball goes straight on.
            _swingX = d.Variation == Variation.Swing ? GameConstants.OffSide * -0.28f : 0f;   // in-swinger to a right-hander
            _spinX = d.Variation == Variation.OffSpin ? -GameConstants.OffSide * 0.22f
                   : d.Variation == Variation.LegSpin ? GameConstants.OffSide * 0.26f : 0f;
            float preX = lineX - _spinX - _swingX;   // aim so it finishes on the requested line
            _bounce = new Vector3(Mathf.Lerp(_release.x, preX, _bounceFrac), GameConstants.BallRadius, Mathf.Lerp(_release.z, _bat.z, _bounceFrac));
            _beyond = new Vector3(_bat.x + _spinX * 0.4f, Mathf.Max(0.35f, _bat.y + 0.15f), GameConstants.StrikerZ + 1.6f);

            _duration = Mathf.Max(0.2f, durationSec);
            _t = 0; _phase = Phase.Delivery;
            _bouncedFired = _batFired = false;
            Teleport(_release);
        }

        /// <summary>Send the ball from the bat to a target. rolls = along the ground, otherwise in the air with an apex.</summary>
        public void PlayHit(Vector3 from, Vector3 to, float time, float apex, bool rolls)
        {
            _hitFrom = from; _hitTo = to; _hitTime = Mathf.Max(0.15f, time); _apex = apex; _rolls = rolls;
            _t = 0; _phase = Phase.Hit; _landFired = false;
        }

        /// <summary>Ball continues past the batter (leave / miss / bowled / lbw). Returns where it ends.</summary>
        public void ContinuePast(Vector3 target, float time)
        {
            PlayHit(_pos, target, time, 0.25f, false);
        }

        public void Hold(Vector3 worldPos) { _phase = Phase.Held; Teleport(worldPos); }
        public void Hide() { _phase = Phase.Idle; Teleport(new Vector3(0, -5, 0)); }

        void Teleport(Vector3 p)
        {
            _pos = p;
            if (_trail != null) _trail.Clear();
            transform.position = p;
            _rb.position = p;
        }

        Vector3 DeliveryPos(float p)
        {
            if (p <= _bounceFrac)
            {
                float k = p / _bounceFrac;
                var a = Vector3.Lerp(_release, _bounce, k);
                a.y = Mathf.Lerp(_release.y, _bounce.y, k) + Mathf.Sin(k * Mathf.PI) * 0.35f * (1f - _bounceFrac); // slight loop
                a.x += _swingX * k * k * (1f - k) * 2.2f;
                return a;
            }
            if (p <= 1f)
            {
                float k = (p - _bounceFrac) / (1f - _bounceFrac);
                var a = Vector3.Lerp(_bounce, _bat, k);
                float rise = _bat.y - _bounce.y;
                a.y = _bounce.y + rise * Mathf.Sin(k * Mathf.PI * 0.5f);
                a.x = Mathf.Lerp(_bounce.x, _bat.x, k);
                return a;
            }
            float j = Mathf.Clamp01((p - 1f) / 0.3f);
            return Vector3.Lerp(_bat, _beyond, j);
        }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            switch (_phase)
            {
                case Phase.Delivery:
                {
                    _t += dt;
                    float p = _t / _duration;
                    _pos = DeliveryPos(Mathf.Min(p, 1.3f));
                    if (!_bouncedFired && p >= _bounceFrac) { _bouncedFired = true; Bounced?.Invoke(); }
                    if (!_batFired && p >= 1f) { _batFired = true; ArrivedAtBat?.Invoke(); }
                    break;
                }
                case Phase.Hit:
                {
                    _t += dt;
                    float k = Mathf.Clamp01(_t / _hitTime);
                    if (_rolls)
                    {
                        float e = 1f - (1f - k) * (1f - k);  // decelerating roll
                        _pos = Vector3.Lerp(_hitFrom, _hitTo, e);
                        _pos.y = GameConstants.BallRadius + Mathf.Abs(Mathf.Sin(e * Mathf.PI * 3f)) * 0.25f * (1f - e) + Mathf.Max(0, _hitFrom.y - GameConstants.BallRadius) * (1f - Mathf.Clamp01(e * 6f));
                    }
                    else
                    {
                        _pos = Vector3.Lerp(_hitFrom, _hitTo, k);
                        _pos.y = Mathf.Lerp(_hitFrom.y, _hitTo.y, k) + 4f * _apex * k * (1f - k);
                    }
                    if (!_landFired && k >= 1f) { _landFired = true; HitLanded?.Invoke(); }
                    break;
                }
            }
            _rb.MovePosition(_pos);
        }
    }
}
