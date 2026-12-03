// Kings of Cricket — which rigged model + Animator each cricketer uses. Created/filled by
// "Kings of Cricket ▸ 3. Build Cricketer Animator". If it is missing or incomplete, the procedural rig is used,
// so the game always runs (and the APK builds) with or without Mixamo art.
using System.Collections.Generic;
using UnityEngine;

namespace KingsOfCricket.World.Animation
{
    [CreateAssetMenu(menuName = "Kings of Cricket/Character Library", fileName = "CharacterLibrary")]
    public sealed class CharacterLibrary : ScriptableObject
    {
        [Tooltip("Master switch. Off = procedural low-poly cricketers.")]
        public bool useAnimatedCharacters = true;
        public RuntimeAnimatorController controller;
        [Tooltip("Humanoid model used for every role unless overridden.")]
        public GameObject defaultModel;
        public GameObject keeperModel, umpireModel;
        [Tooltip("Mixamo models are ~1.8 m at scale 1. Adjust if your Blender export differs.")]
        public float modelScale = 1f;

        [Header("Equipment attached to bones")]
        public Vector3 batLocalPosition = new Vector3(0.02f, -0.06f, 0.03f);
        public Vector3 batLocalEuler = new Vector3(0f, 0f, -90f);
        public bool addHelmetToBatters = true;

        [Header("Kit tinting: renderer/material names containing these words get the team colour")]
        public string[] shirtSlots = { "shirt", "top", "body", "torso", "jersey" };
        public string[] trouserSlots = { "trouser", "pant", "bottom", "legs" };
        public string[] helmetSlots = { "helmet", "cap", "hat" };

        [Tooltip("Filled by the builder: clips it could not find (they fall back to a similar clip).")]
        public List<string> missingClips = new List<string>();

        static CharacterLibrary _cached;
        static bool _loaded;

        /// <summary>The library if animated characters are configured and enabled, otherwise null.</summary>
        public static CharacterLibrary Active
        {
            get
            {
                if (!_loaded) { _cached = Resources.Load<CharacterLibrary>(CricketerAnimIds.LibraryResourcePath); _loaded = true; }
                if (_cached == null || !_cached.useAnimatedCharacters || _cached.controller == null || _cached.defaultModel == null) return null;
                return _cached;
            }
        }

        /// <summary>Editor tools call this after changing the asset.</summary>
        public static void ClearCache() { _cached = null; _loaded = false; }

        public GameObject ModelFor(RigRole role)
        {
            if (role == RigRole.Keeper && keeperModel != null) return keeperModel;
            if (role == RigRole.Umpire && umpireModel != null) return umpireModel;
            return defaultModel;
        }
    }
}
