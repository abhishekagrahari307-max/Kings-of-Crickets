// Kings of Cricket — procedural low-poly cricketer with a joint hierarchy and code-driven poses.
// Batting (7 shots), bowling (run-up + delivery stride), fielding run/dive, keeper crouch, celebrate, walk-off.
// If a CharacterLibrary with a Humanoid model is configured (Kings of Cricket ▸ 3. Build Cricketer Animator), the same
// public API drives a rigged Mixamo/Blender character through CricketerAnimator instead; otherwise this procedural rig is used.
using KingsOfCricket.Rules;
using KingsOfCricket.World.Animation;
using UnityEngine;

namespace KingsOfCricket.World
{
    public enum RigRole { Batter, NonStriker, Bowler, Fielder, Keeper, Umpire }
    enum Pose { Idle, Stance, Swing, RunUp, Deliver, Run, Dive, Keeper, Celebrate, Dejected, Walk }

    public sealed class CricketerRig : MonoBehaviour
    {
        Transform _hips, _torso, _head, _lUpper, _lFore, _rUpper, _rFore, _lThigh, _lShin, _rThigh, _rShin, _bat;
        Pose _pose = Pose.Idle;
        float _t, _dur = 1f;
        Shot _shot;
        Vector3 _runTarget, _home;
        float _runSpeed;
        public RigRole Role { get; private set; }
        CricketerAnimator _anim;
        /// <summary>The rigged character driver, or null when the procedural rig is used.</summary>
        public CricketerAnimator Animated => _anim;
        public bool IsRunning => _pose == Pose.Run && (transform.position - _runTarget).sqrMagnitude > 0.04f;

        public static CricketerRig Create(string name, Transform parent, RigRole role, Color shirt, Color trousers, Color helmet)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rig = go.AddComponent<CricketerRig>();
            var lib = CharacterLibrary.Active;
            if (lib != null) rig._anim = CricketerAnimator.Create(lib, go.transform, role, shirt, trousers, helmet);
            if (rig._anim != null) { rig.Role = role; rig._home = go.transform.position; rig.SetPose(role == RigRole.Batter ? Pose.Stance : role == RigRole.Keeper ? Pose.Keeper : Pose.Idle, 1f); }
            else rig.Build(role, shirt, trousers, helmet);
            return rig;
        }

        Transform Joint(string n, Transform parent, Vector3 pos)
        {
            var t = new GameObject(n).transform;
            t.SetParent(parent, false);
            t.localPosition = pos;
            return t;
        }

        void Limb(Transform joint, float length, float thick, Material m, PrimitiveType type = PrimitiveType.Capsule)
        {
            MeshFactory.Prim(type, joint.name + "Mesh", joint, new Vector3(0, -length / 2f, 0), new Vector3(thick, length / 2f, thick), m);
        }

        void Build(RigRole role, Color shirt, Color trousers, Color helmetC)
        {
            Role = role;
            var mShirt = MaterialLibrary.Solid(shirt, .25f);
            var mTrou = MaterialLibrary.Solid(trousers, .2f);
            var mSkin = MaterialLibrary.Solid(new Color(.72f, .52f, .38f), .3f);
            var mHelm = MaterialLibrary.Solid(helmetC, .6f);
            var mPad = MaterialLibrary.Solid(new Color(.96f, .96f, .94f), .2f);
            bool padded = role == RigRole.Batter || role == RigRole.NonStriker || role == RigRole.Keeper;

            _hips = Joint("Hips", transform, new Vector3(0, 0.98f, 0));
            MeshFactory.Prim(PrimitiveType.Cube, "Pelvis", _hips, new Vector3(0, 0, 0), new Vector3(0.34f, 0.18f, 0.2f), mTrou);
            _torso = Joint("Torso", _hips, new Vector3(0, 0.08f, 0));
            MeshFactory.Prim(PrimitiveType.Capsule, "Chest", _torso, new Vector3(0, 0.3f, 0), new Vector3(0.4f, 0.3f, 0.24f), mShirt);
            _head = Joint("Head", _torso, new Vector3(0, 0.66f, 0));
            MeshFactory.Prim(PrimitiveType.Sphere, "Face", _head, new Vector3(0, 0.1f, 0), new Vector3(0.21f, 0.24f, 0.22f), mSkin);
            if (role == RigRole.Batter || role == RigRole.NonStriker || role == RigRole.Keeper)
            {
                MeshFactory.Prim(PrimitiveType.Sphere, "Helmet", _head, new Vector3(0, 0.15f, 0.01f), new Vector3(0.25f, 0.22f, 0.26f), mHelm);
                MeshFactory.Prim(PrimitiveType.Cube, "Grille", _head, new Vector3(0, 0.06f, -0.12f), new Vector3(0.18f, 0.1f, 0.02f), MaterialLibrary.Solid(new Color(.3f, .3f, .32f), .7f));
            }
            else if (role == RigRole.Umpire)
                MeshFactory.Prim(PrimitiveType.Cylinder, "Hat", _head, new Vector3(0, 0.22f, 0), new Vector3(0.3f, 0.03f, 0.3f), MaterialLibrary.Solid(Color.white));
            else
                MeshFactory.Prim(PrimitiveType.Sphere, "Cap", _head, new Vector3(0, 0.19f, 0), new Vector3(0.22f, 0.11f, 0.23f), mHelm);

            _lUpper = Joint("LUpperArm", _torso, new Vector3(-0.24f, 0.52f, 0)); Limb(_lUpper, 0.3f, 0.1f, mShirt);
            _lFore = Joint("LForeArm", _lUpper, new Vector3(0, -0.3f, 0)); Limb(_lFore, 0.28f, 0.085f, mSkin);
            _rUpper = Joint("RUpperArm", _torso, new Vector3(0.24f, 0.52f, 0)); Limb(_rUpper, 0.3f, 0.1f, mShirt);
            _rFore = Joint("RForeArm", _rUpper, new Vector3(0, -0.3f, 0)); Limb(_rFore, 0.28f, 0.085f, mSkin);

            _lThigh = Joint("LThigh", _hips, new Vector3(-0.1f, -0.05f, 0)); Limb(_lThigh, 0.45f, 0.15f, mTrou);
            _lShin = Joint("LShin", _lThigh, new Vector3(0, -0.45f, 0)); Limb(_lShin, 0.46f, padded ? 0.16f : 0.12f, padded ? mPad : mTrou);
            _rThigh = Joint("RThigh", _hips, new Vector3(0.1f, -0.05f, 0)); Limb(_rThigh, 0.45f, 0.15f, mTrou);
            _rShin = Joint("RShin", _rThigh, new Vector3(0, -0.45f, 0)); Limb(_rShin, 0.46f, padded ? 0.16f : 0.12f, padded ? mPad : mTrou);
            foreach (var shin in new[] { _lShin, _rShin })
                MeshFactory.Prim(PrimitiveType.Cube, "Shoe", shin, new Vector3(0, -0.47f, -0.04f), new Vector3(0.11f, 0.06f, 0.24f), MaterialLibrary.Solid(Color.white, .3f));

            if (role == RigRole.Batter || role == RigRole.NonStriker)
            {
                _bat = Joint("Bat", _rFore, new Vector3(0, -0.28f, 0));
                var wood = MaterialLibrary.Solid(new Color(.88f, .78f, .55f), .3f);
                MeshFactory.Prim(PrimitiveType.Cylinder, "Handle", _bat, new Vector3(0, -0.13f, 0), new Vector3(0.035f, 0.13f, 0.035f), MaterialLibrary.Solid(new Color(.1f, .1f, .12f)));
                MeshFactory.Prim(PrimitiveType.Cube, "Blade", _bat, new Vector3(0, -0.56f, 0), new Vector3(0.108f, 0.56f, 0.05f), wood);
            }
            if (role == RigRole.Keeper)
                foreach (var f in new[] { _lFore, _rFore })
                    MeshFactory.Prim(PrimitiveType.Sphere, "Glove", f, new Vector3(0, -0.3f, 0), new Vector3(0.14f, 0.12f, 0.1f), MaterialLibrary.Solid(new Color(.95f, .95f, .9f)));

            _home = transform.position;
            if (role == RigRole.Batter) SetPose(Pose.Stance, 1f);
            else if (role == RigRole.Keeper) SetPose(Pose.Keeper, 1f);
            else SetPose(Pose.Idle, 1f);
        }

        void SetPose(Pose p, float dur) { _pose = p; _t = 0; _dur = Mathf.Max(0.01f, dur); }

        // ---------------- public API ----------------
        public void SetHome(Vector3 worldPos, float yaw) { _home = worldPos; transform.position = worldPos; transform.rotation = Quaternion.Euler(0, yaw, 0); }
        public void ResetToHome()
        {
            transform.position = _home;
            SetPose(Role == RigRole.Batter ? Pose.Stance : Role == RigRole.Keeper ? Pose.Keeper : Pose.Idle, 1f);
            if (_anim != null) _anim.ResetPose();
        }
        public void PlayStance() { SetPose(Pose.Stance, 1f); if (_anim != null) _anim.PlayStance(); }
        public void PlayShot(Shot s, float dur = 0.45f) { _shot = s; SetPose(Pose.Swing, dur); if (_anim != null) _anim.PlayShot(s, dur); }
        public void PlayRunUp(float dur) { SetPose(Pose.RunUp, dur); if (_anim != null) _anim.PlayRunUp(dur); }
        /// <summary><paramref name="releaseAfter"/> = seconds until the ball leaves the hand (the animated release frame is synced to it).</summary>
        public void PlayDeliver(float dur = 0.35f, float releaseAfter = -1f)
        {
            SetPose(Pose.Deliver, dur);
            if (_anim != null) _anim.PlayDeliver(releaseAfter > 0f ? releaseAfter : dur * 0.56f);
        }
        public void PlayCelebrate() { SetPose(Pose.Celebrate, 1.6f); if (_anim != null) _anim.PlayCelebrate(); }
        public void PlayDejected() { SetPose(Pose.Dejected, 1.6f); if (_anim != null) _anim.PlayDejected(); }
        public void PlayDive(Vector3 dir)
        {
            transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0, dir.z));
            SetPose(Pose.Dive, 0.6f);
            if (_anim != null) _anim.PlayDive();
        }

        public void RunTo(Vector3 target, float speed)
        {
            _runTarget = new Vector3(target.x, 0, target.z); _runSpeed = speed;
            SetPose(Pose.Run, 999f);
        }

        // ---------------- animation ----------------
        static Quaternion E(float x, float y, float z) => Quaternion.Euler(x, y, z);

        void Update()
        {
            if (_anim != null) { AnimatedUpdate(); return; }
            _t += Time.deltaTime;
            float k = Mathf.Clamp01(_t / _dur);
            float breathe = Mathf.Sin(Time.time * 2.2f) * 2f;
            // defaults
            Quaternion hips = Quaternion.identity, torso = E(breathe * .5f, 0, 0), head = Quaternion.identity;
            Quaternion lu = E(0, 0, -8), lf = E(-10, 0, 0), ru = E(0, 0, 8), rf = E(-10, 0, 0);
            Quaternion lt = Quaternion.identity, ls = Quaternion.identity, rt = Quaternion.identity, rs = Quaternion.identity;
            float hipY = 0.98f;

            switch (_pose)
            {
                case Pose.Stance:
                {
                    // side-on stance: chest towards off side, bat grounded behind the back foot
                    hips = E(0, 90, 0); torso = E(18 + breathe * .4f, -15, 0); head = E(-10, -70, 0);
                    lu = E(-35, 0, -25); lf = E(-50, 0, 0); ru = E(-40, 0, 20); rf = E(-45, 0, 0);
                    lt = E(-12, 0, -4); ls = E(20, 0, 0); rt = E(-8, 0, 4); rs = E(16, 0, 0); hipY = 0.93f;
                    break;
                }
                case Pose.Swing:
                {
                    float back = Mathf.Clamp01(k / 0.35f), fwd = Mathf.Clamp01((k - 0.35f) / 0.45f);
                    hips = E(0, 90, 0); head = E(-10, -70, 0); hipY = 0.92f;
                    // backlift
                    Quaternion armsBack = E(-150, 0, -10);
                    // follow-through target per shot (arm pitch/yaw/roll in torso space)
                    Quaternion armsThrough, torsoThrough = E(15, -45, 0);
                    switch (_shot)
                    {
                        case Shot.Defend: armsBack = E(-70, 0, 0); armsThrough = E(-35, 0, 0); torsoThrough = E(25, -20, 0); break;
                        case Shot.Straight: armsThrough = E(-170, -10, 0); torsoThrough = E(20, -60, 0); break;
                        case Shot.Cover: armsThrough = E(-160, 40, 0); torsoThrough = E(25, -30, 10); break;
                        case Shot.Pull: armsThrough = E(-110, -90, 0); torsoThrough = E(0, -110, 0); break;
                        case Shot.Hook: armsThrough = E(-140, -110, 0); torsoThrough = E(-15, -120, 0); break;
                        case Shot.Sweep: armsThrough = E(-60, -100, 0); torsoThrough = E(45, -90, 0); hipY = 0.6f; break;
                        default: armsThrough = E(-200, -30, 0); torsoThrough = E(-10, -70, 0); break; // Loft
                    }
                    var arms = fwd <= 0 ? Quaternion.Slerp(E(-40, 0, 15), armsBack, Ease(back)) : Quaternion.Slerp(armsBack, armsThrough, Ease(fwd));
                    lu = arms * E(0, 0, -10); ru = arms * E(0, 0, 10); lf = E(-20, 0, 0); rf = E(-15, 0, 0);
                    torso = Quaternion.Slerp(E(18, -15, 0), torsoThrough, Ease(fwd));
                    lt = Quaternion.Slerp(E(-12, 0, 0), E(-35, 0, 0), fwd); ls = E(25, 0, 0); rt = E(10, 0, 0); rs = E(20, 0, 0);
                    if (k >= 1f) { /* hold follow-through */ }
                    break;
                }
                case Pose.RunUp:
                {
                    float cyc = Time.time * 11f;
                    lt = E(Mathf.Sin(cyc) * 45, 0, 0); rt = E(-Mathf.Sin(cyc) * 45, 0, 0);
                    ls = E(Mathf.Max(0, -Mathf.Cos(cyc)) * 70, 0, 0); rs = E(Mathf.Max(0, Mathf.Cos(cyc)) * 70, 0, 0);
                    lu = E(-Mathf.Sin(cyc) * 40, 0, -8); ru = E(Mathf.Sin(cyc) * 40, 0, 8); lf = rf = E(-60, 0, 0);
                    torso = E(12, 0, 0); hipY = 0.98f + Mathf.Abs(Mathf.Sin(cyc)) * 0.05f;
                    break;
                }
                case Pose.Deliver:
                {
                    // bowling arm windmills over the top, front arm pulls down
                    float a = Ease(k);
                    ru = E(Mathf.Lerp(30, -330, a), 0, 8); rf = E(-5, 0, 0);
                    lu = E(Mathf.Lerp(-170, 20, a), 0, -10); lf = E(-20, 0, 0);
                    torso = E(Mathf.Lerp(-15, 40, a), Mathf.Lerp(-30, 10, a), 0);
                    lt = E(Mathf.Lerp(-40, -10, a), 0, 0); ls = E(10, 0, 0); rt = E(Mathf.Lerp(20, -60, a), 0, 0); rs = E(Mathf.Lerp(20, 60, a), 0, 0);
                    break;
                }
                case Pose.Run:
                {
                    var to = _runTarget - new Vector3(transform.position.x, 0, transform.position.z);
                    if (to.sqrMagnitude > 0.04f)
                    {
                        var step = to.normalized * Mathf.Min(_runSpeed * Time.deltaTime, to.magnitude);
                        transform.position += step;
                        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), 12f * Time.deltaTime);
                        float cyc = Time.time * 13f;
                        lt = E(Mathf.Sin(cyc) * 50, 0, 0); rt = E(-Mathf.Sin(cyc) * 50, 0, 0);
                        ls = E(Mathf.Max(0, -Mathf.Cos(cyc)) * 80, 0, 0); rs = E(Mathf.Max(0, Mathf.Cos(cyc)) * 80, 0, 0);
                        lu = E(-Mathf.Sin(cyc) * 50, 0, -8); ru = E(Mathf.Sin(cyc) * 50, 0, 8); lf = rf = E(-70, 0, 0);
                        torso = E(15, 0, 0);
                    }
                    break;
                }
                case Pose.Dive:
                {
                    float a = Ease(Mathf.Clamp01(k * 1.6f));
                    torso = E(Mathf.Lerp(0, 75, a), 0, 0); hipY = Mathf.Lerp(0.98f, 0.25f, a);
                    lu = ru = E(Mathf.Lerp(0, -170, a), 0, 0); lt = rt = E(Mathf.Lerp(0, 60, a), 0, 0);
                    break;
                }
                case Pose.Keeper:
                    hipY = 0.55f; torso = E(35, 0, 0); lt = rt = E(-80, 0, 0); ls = rs = E(110, 0, 0);
                    lu = E(-60, 0, 10); ru = E(-60, 0, -10); lf = rf = E(-30, 0, 0); head = E(-30, 0, 0);
                    break;
                case Pose.Celebrate:
                {
                    float j = Mathf.Abs(Mathf.Sin(_t * 9f));
                    lu = E(-170, 0, -20); ru = E(-170, 0, 20); lf = rf = E(0, 0, 0);
                    hipY = 0.98f + j * 0.25f; torso = E(-10, Mathf.Sin(_t * 5f) * 15, 0);
                    if (k >= 1f) SetPose(Role == RigRole.Batter ? Pose.Stance : Role == RigRole.Keeper ? Pose.Keeper : Pose.Idle, 1f);
                    break;
                }
                case Pose.Dejected:
                    torso = E(25, 0, 0); head = E(35, 0, 0); lu = E(0, 0, -3); ru = E(0, 0, 3);
                    break;
                case Pose.Idle:
                default:
                    if (Role == RigRole.Fielder) { torso = E(20, 0, 0); hipY = 0.88f; lt = rt = E(-25, 0, 0); ls = rs = E(35, 0, 0); lu = E(-40, 0, -10); ru = E(-40, 0, 10); }
                    break;
            }

            float s = 18f * Time.deltaTime;
            _hips.localPosition = new Vector3(0, Mathf.Lerp(_hips.localPosition.y, hipY, s), 0);
            Lerp(_hips, hips, s); Lerp(_torso, torso, s); Lerp(_head, head, s);
            float armS = _pose == Pose.Swing || _pose == Pose.Deliver ? 40f * Time.deltaTime : s;
            Lerp(_lUpper, lu, armS); Lerp(_lFore, lf, armS); Lerp(_rUpper, ru, armS); Lerp(_rFore, rf, armS);
            Lerp(_lThigh, lt, s); Lerp(_lShin, ls, s); Lerp(_rThigh, rt, s); Lerp(_rShin, rs, s);
        }

        /// <summary>Rigged character: gameplay still owns position (RunTo); the Animator owns the pose.</summary>
        void AnimatedUpdate()
        {
            _t += Time.deltaTime;
            float speed = 0f;
            if (_pose == Pose.Run)
            {
                var to = _runTarget - new Vector3(transform.position.x, 0, transform.position.z);
                if (to.sqrMagnitude > 0.04f)
                {
                    var step = to.normalized * Mathf.Min(_runSpeed * Time.deltaTime, to.magnitude);
                    transform.position += step;
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), 12f * Time.deltaTime);
                    speed = _runSpeed;
                }
            }
            else if (_pose == Pose.Celebrate && _t >= _dur)
                SetPose(Role == RigRole.Batter ? Pose.Stance : Role == RigRole.Keeper ? Pose.Keeper : Pose.Idle, 1f);
            if (_pose != Pose.RunUp) _anim.SetMoveSpeed(speed);
        }

        static void Lerp(Transform t, Quaternion q, float s) { t.localRotation = Quaternion.Slerp(t.localRotation, q, Mathf.Clamp01(s)); }
        static float Ease(float x) => x * x * (3f - 2f * x);
    }
}
