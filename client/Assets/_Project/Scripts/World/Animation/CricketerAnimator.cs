// Kings of Cricket — drives a rigged Humanoid (Mixamo/Blender) cricketer with the generated Animator Controller.
//
// Gameplay stays the authority on timing: every Play* call receives the gameplay duration, and the clip's playback
// speed is scaled so its key frame (ball release / bat contact, see CricketerAnimIds) lands exactly on that moment.
// So server/offline timing never depends on animation length.
//
// Sits on the instantiated model (the object with the Animator) so it also receives the clip's Animation Events.
using System;
using System.Collections.Generic;
using KingsOfCricket.Rules;
using UnityEngine;

namespace KingsOfCricket.World.Animation
{
    [DisallowMultipleComponent]
    public sealed class CricketerAnimator : MonoBehaviour
    {
        public Animator Animator { get; private set; }
        public RigRole Role { get; private set; }

        /// <summary>Raised by the bowl_deliver animation event (sound/VFX hooks; gameplay does not wait for it).</summary>
        public event Action BallReleased;
        /// <summary>Raised by the bat_* animation event at bat-ball contact.</summary>
        public event Action BatContact;

        readonly Dictionary<string, float> _clipLength = new Dictionary<string, float>();
        static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int LegacyColor = Shader.PropertyToID("_Color");

        /// <summary>Instantiates the library model under <paramref name="parent"/>. Returns null if anything is missing (caller falls back to procedural).</summary>
        public static CricketerAnimator Create(CharacterLibrary lib, Transform parent, RigRole role, Color shirt, Color trousers, Color helmet)
        {
            var prefab = lib.ModelFor(role);
            if (prefab == null) return null;
            var model = Instantiate(prefab, parent, false);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * lib.modelScale;

            var animator = model.GetComponentInChildren<Animator>();
            if (animator == null) animator = model.AddComponent<Animator>();
            if (animator.avatar == null || !animator.avatar.isHuman)
            {
                Debug.LogWarning($"[KoC] '{prefab.name}' has no Humanoid avatar — set Rig ▸ Animation Type = Humanoid. Using the procedural cricketer.");
                Destroy(model);
                return null;
            }
            animator.runtimeAnimatorController = lib.controller;
            animator.applyRootMotion = false;                               // gameplay moves the transform
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms; // off-screen fielders cost almost nothing

            CricketerAnimator ca;
            if (!animator.gameObject.TryGetComponent(out ca)) ca = animator.gameObject.AddComponent<CricketerAnimator>();
            ca.Animator = animator;
            ca.Role = role;
            foreach (var clip in lib.controller.animationClips)
                if (clip != null && !ca._clipLength.ContainsKey(clip.name)) ca._clipLength[clip.name] = clip.length;

            ca.Tint(lib, shirt, trousers, helmet);
            ca.AttachEquipment(lib, role, helmet);
            foreach (var smr in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                smr.quality = SkinQuality.Bone2;                             // mobile: 2 bones per vertex
                smr.updateWhenOffscreen = false;
                smr.shadowCastingMode = role == RigRole.Umpire ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            }
            ca.SetBasePose(role);
            return ca;
        }

        // ---------------- API used by CricketerRig ----------------
        public void SetBasePose(RigRole role)
        {
            if (Animator == null) return;
            Animator.SetBool(CricketerAnimIds.BattingP, role == RigRole.Batter);
            Animator.SetBool(CricketerAnimIds.KeepingP, role == RigRole.Keeper);
            Animator.SetBool(CricketerAnimIds.FieldingP, role == RigRole.Fielder);
        }

        public void ResetPose()
        {
            if (Animator == null) return;
            ClearTriggers();
            SetBasePose(Role);
            Animator.SetFloat(CricketerAnimIds.SpeedP, 0f);
            Animator.SetTrigger(CricketerAnimIds.ResetT);
        }

        public void PlayStance()
        {
            if (Animator == null) return;
            Animator.SetBool(CricketerAnimIds.BattingP, true);
            Animator.SetTrigger(CricketerAnimIds.ResetT);
        }

        /// <summary>Shot clip scaled so its contact frame arrives ~40% into the gameplay swing duration.</summary>
        public void PlayShot(Shot s, float duration)
        {
            if (Animator == null) return;
            int i = Mathf.Clamp((int)s, 0, CricketerAnimIds.BatShots.Length - 1);
            float len = Length(CricketerAnimIds.BatShots[i], Length("bat_straight", 1f));
            SetActionSpeed(len * CricketerAnimIds.BatContactNormalized, Mathf.Max(0.05f, duration * 0.4f));
            Animator.SetInteger(CricketerAnimIds.ShotTypeP, i);
            Fire(CricketerAnimIds.ShotT);
        }

        public void PlayRunUp(float duration)
        {
            if (Animator == null) return;
            Animator.SetFloat(CricketerAnimIds.ActionSpeedP, 1f);
            Fire(CricketerAnimIds.RunUpT);
        }

        /// <summary>Delivery clip scaled so its release frame lands exactly <paramref name="releaseAfter"/> seconds from now.</summary>
        public void PlayDeliver(float releaseAfter)
        {
            if (Animator == null) return;
            SetActionSpeed(Length(CricketerAnimIds.BowlDeliver, 1f) * CricketerAnimIds.DeliverReleaseNormalized, Mathf.Max(0.05f, releaseAfter));
            Fire(CricketerAnimIds.DeliverT);
        }

        public void PlayDive() { if (Animator != null) { Animator.SetFloat(CricketerAnimIds.ActionSpeedP, 1.3f); Fire(CricketerAnimIds.DiveT); } }
        public void PlayCelebrate() { if (Animator != null) { Animator.SetFloat(CricketerAnimIds.ActionSpeedP, 1f); Fire(CricketerAnimIds.CelebrateT); } }
        public void PlayDejected() { if (Animator != null) { Animator.SetFloat(CricketerAnimIds.ActionSpeedP, 1f); Fire(CricketerAnimIds.DejectedT); } }

        /// <summary>Locomotion blend: 0 = idle, 1 = the run clip (authored at RunClipSpeed m/s).</summary>
        public void SetMoveSpeed(float metresPerSecond)
        {
            if (Animator == null) return;
            float n = metresPerSecond / CricketerAnimIds.RunClipSpeed;
            Animator.SetFloat(CricketerAnimIds.SpeedP, Mathf.Clamp01(n), 0.08f, Time.deltaTime);
        }

        // ---------------- Animation Event receivers (names must match CricketerAnimIds) ----------------
        public void OnBallRelease() => BallReleased?.Invoke();
        public void OnBatContact() => BatContact?.Invoke();

        // ---------------- helpers ----------------
        float Length(string clip, float fallback) => _clipLength.TryGetValue(clip, out var l) && l > 0.01f ? l : fallback;

        void SetActionSpeed(float clipSecondsToKeyFrame, float gameplaySecondsToKeyFrame)
            => Animator.SetFloat(CricketerAnimIds.ActionSpeedP, Mathf.Clamp(clipSecondsToKeyFrame / gameplaySecondsToKeyFrame, 0.35f, 4f));

        void Fire(int trigger) { ClearTriggers(); Animator.SetTrigger(trigger); }

        void ClearTriggers()
        {
            Animator.ResetTrigger(CricketerAnimIds.RunUpT); Animator.ResetTrigger(CricketerAnimIds.DeliverT);
            Animator.ResetTrigger(CricketerAnimIds.ShotT); Animator.ResetTrigger(CricketerAnimIds.DiveT);
            Animator.ResetTrigger(CricketerAnimIds.CelebrateT); Animator.ResetTrigger(CricketerAnimIds.DejectedT);
            Animator.ResetTrigger(CricketerAnimIds.ResetT);
        }

        void Tint(CharacterLibrary lib, Color shirt, Color trousers, Color helmet)
        {
            var block = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                var mats = r.sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    string key = (r.name + " " + (mats[m] != null ? mats[m].name : "")).ToLowerInvariant();
                    Color? c = Matches(key, lib.shirtSlots) ? shirt : Matches(key, lib.trouserSlots) ? trousers : Matches(key, lib.helmetSlots) ? helmet : (Color?)null;
                    if (c == null) continue;
                    r.GetPropertyBlock(block, m);
                    block.SetColor(BaseColor, c.Value);   // URP Lit
                    block.SetColor(LegacyColor, c.Value); // Built-in/Mixamo default materials
                    r.SetPropertyBlock(block, m);
                }
            }
        }

        static bool Matches(string key, string[] words)
        {
            if (words == null) return false;
            foreach (var w in words) if (!string.IsNullOrEmpty(w) && key.Contains(w.ToLowerInvariant())) return true;
            return false;
        }

        void AttachEquipment(CharacterLibrary lib, RigRole role, Color helmet)
        {
            if (role == RigRole.Batter || role == RigRole.NonStriker)
            {
                var hand = Animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (hand != null)
                {
                    var bat = new GameObject("Bat").transform;
                    bat.SetParent(hand, false);
                    bat.localPosition = lib.batLocalPosition;
                    bat.localRotation = Quaternion.Euler(lib.batLocalEuler);
                    // world-size bat regardless of bone scale
                    float s = 1f / Mathf.Max(0.0001f, hand.lossyScale.y);
                    bat.localScale = Vector3.one * s;
                    var wood = MaterialLibrary.Solid(new Color(.88f, .78f, .55f), .3f);
                    MeshFactory.Prim(PrimitiveType.Cylinder, "Handle", bat, new Vector3(0, -0.13f, 0), new Vector3(0.035f, 0.13f, 0.035f), MaterialLibrary.Solid(new Color(.1f, .1f, .12f)));
                    MeshFactory.Prim(PrimitiveType.Cube, "Blade", bat, new Vector3(0, -0.56f, 0), new Vector3(0.108f, 0.56f, 0.05f), wood);
                }
            }
            bool padded = role == RigRole.Batter || role == RigRole.NonStriker || role == RigRole.Keeper;
            if (padded && lib.addHelmetToBatters)
            {
                var head = Animator.GetBoneTransform(HumanBodyBones.Head);
                if (head != null)
                {
                    var h = new GameObject("Helmet").transform;
                    h.SetParent(head, false);
                    h.localScale = Vector3.one / Mathf.Max(0.0001f, head.lossyScale.y);
                    MeshFactory.Prim(PrimitiveType.Sphere, "Shell", h, new Vector3(0, 0.1f, 0.01f), new Vector3(0.25f, 0.22f, 0.26f), MaterialLibrary.Solid(helmet, .6f));
                }
            }
        }
    }
}
