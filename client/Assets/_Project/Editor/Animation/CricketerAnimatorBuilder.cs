// Kings of Cricket — builds the cricketer Animator Controller from the imported Mixamo clips and wires the
// CharacterLibrary that the game reads at runtime.
//
// Menu: Kings of Cricket ▸ 3. Build Cricketer Animator     (safe to re-run after adding/replacing clips)
//       Kings of Cricket ▸ Animated Characters On/Off       (toggle without deleting anything)
//
// Graph (Base Layer, all clips Humanoid, root motion off):
//   Locomotion (blend idle↔run by Speed)  ⇄  BatStance (Batting)  ⇄  Keeper (Keeping)  ⇄  FieldReady (Fielding)
//   Any State → RunUp (trigger RunUp) → Deliver (trigger Deliver) → back to Locomotion
//   Any State → Shot_<n> (trigger Shot + ShotType == n), Dive, Celebrate, Dejected   (speed × ActionSpeed)
//   Any State → Locomotion (trigger Reset)
using System.Collections.Generic;
using System.IO;
using System.Linq;
using KingsOfCricket.World.Animation;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace KingsOfCricket.EditorTools
{
    public static class CricketerAnimatorBuilder
    {
        [MenuItem("Kings of Cricket/3. Build Cricketer Animator", priority = 3)]
        public static void Build()
        {
            EnsureFolders();
            var clips = FindClips();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(MixamoImportProcessor.BaseModelPath);
            var missingRequired = CricketerAnimIds.Required.Where(n => !clips.ContainsKey(n)).ToList();

            var report = new List<string>();
            if (model == null) report.Add($"Missing model: {MixamoImportProcessor.BaseModelPath} (Mixamo character, FBX for Unity, With Skin).");
            if (missingRequired.Count > 0) report.Add("Missing required clips: " + string.Join(", ", missingRequired));

            var controller = BuildController(clips, out var fallbacks);
            var lib = LoadOrCreateLibrary();
            lib.controller = controller;
            lib.defaultModel = model;
            var keeper = AssetDatabase.LoadAssetAtPath<GameObject>(CricketerAnimIds.ModelsDir + "/Cricketer_Keeper.fbx");
            var umpire = AssetDatabase.LoadAssetAtPath<GameObject>(CricketerAnimIds.ModelsDir + "/Cricketer_Umpire.fbx");
            if (keeper != null) lib.keeperModel = keeper;
            if (umpire != null) lib.umpireModel = umpire;
            lib.missingClips = fallbacks;
            bool ready = model != null && missingRequired.Count == 0;
            lib.useAnimatedCharacters = ready;
            EditorUtility.SetDirty(lib);
            AssetDatabase.SaveAssets();
            CharacterLibrary.ClearCache();

            string msg = ready
                ? $"Animated cricketers ON.\n\n{clips.Count} clips wired into {CricketerAnimIds.ControllerPath}." + (fallbacks.Count > 0 ? "\n\nUsing stand-ins for: " + string.Join(", ", fallbacks) : "")
                : "Animator built, but animated cricketers stay OFF (the procedural rig is used):\n\n• " + string.Join("\n• ", report) + "\n\nSee docs/ANIMATION_MIXAMO.md.";
            Debug.Log("[KoC] " + msg.Replace("\n", " "));
            if (!Application.isBatchMode) EditorUtility.DisplayDialog("Kings of Cricket — Animator", msg, "OK");
            Selection.activeObject = lib;
        }

        [MenuItem("Kings of Cricket/Animated Characters On-Off", priority = 23)]
        public static void Toggle()
        {
            var lib = AssetDatabase.LoadAssetAtPath<CharacterLibrary>(CricketerAnimIds.LibraryAssetPath);
            if (lib == null) { EditorUtility.DisplayDialog("Kings of Cricket", "Run '3. Build Cricketer Animator' first.", "OK"); return; }
            lib.useAnimatedCharacters = !lib.useAnimatedCharacters;
            EditorUtility.SetDirty(lib); AssetDatabase.SaveAssets(); CharacterLibrary.ClearCache();
            Debug.Log("[KoC] Animated characters " + (lib.useAnimatedCharacters ? "ON" : "OFF (procedural rig)"));
        }

        // ---------------------------------------------------------------- clips
        static Dictionary<string, AnimationClip> FindClips()
        {
            var map = new Dictionary<string, AnimationClip>();
            if (!AssetDatabase.IsValidFolder(CricketerAnimIds.AnimationsDir)) return map;
            foreach (var guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { CricketerAnimIds.AnimationsDir }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var clip in AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>())
                {
                    if (clip.name.StartsWith("__preview__")) continue;
                    string key = clip.name.ToLowerInvariant();
                    if (key == "mixamo.com") key = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();   // not processed yet
                    if (!map.ContainsKey(key)) map[key] = clip;
                }
            }
            return map;
        }

        static AnimationClip Pick(Dictionary<string, AnimationClip> clips, List<string> fallbacks, string name, params string[] standIns)
        {
            if (clips.TryGetValue(name, out var c)) return c;
            foreach (var s in standIns) if (clips.TryGetValue(s, out c)) { fallbacks.Add($"{name}→{s}"); return c; }
            fallbacks.Add(name + "→(none)");
            return null;
        }

        // ---------------------------------------------------------------- controller
        static AnimatorController BuildController(Dictionary<string, AnimationClip> clips, out List<string> fallbacks)
        {
            fallbacks = new List<string>();
            AssetDatabase.DeleteAsset(CricketerAnimIds.ControllerPath);           // rebuild from scratch: idempotent
            var ac = AnimatorController.CreateAnimatorControllerAtPath(CricketerAnimIds.ControllerPath);
            ac.AddParameter(CricketerAnimIds.SpeedName, AnimatorControllerParameterType.Float);
            ac.AddParameter(CricketerAnimIds.ActionSpeedName, AnimatorControllerParameterType.Float);
            ac.AddParameter(CricketerAnimIds.ShotTypeName, AnimatorControllerParameterType.Int);
            foreach (var b in new[] { CricketerAnimIds.BattingName, CricketerAnimIds.KeepingName, CricketerAnimIds.FieldingName })
                ac.AddParameter(b, AnimatorControllerParameterType.Bool);
            foreach (var t in new[] { CricketerAnimIds.RunUpName, CricketerAnimIds.DeliverName, CricketerAnimIds.ShotName, CricketerAnimIds.DiveName,
                                      CricketerAnimIds.CelebrateName, CricketerAnimIds.DejectedName, CricketerAnimIds.ResetName })
                ac.AddParameter(t, AnimatorControllerParameterType.Trigger);
            var ps = ac.parameters;                                         // ActionSpeed must default to 1
            foreach (var p in ps) if (p.name == CricketerAnimIds.ActionSpeedName) p.defaultFloat = 1f;
            ac.parameters = ps;

            var sm = ac.layers[0].stateMachine;
            sm.anyStatePosition = new Vector3(20, 260, 0);
            sm.entryPosition = new Vector3(20, 120, 0);

            var idle = Pick(clips, fallbacks, CricketerAnimIds.Idle);
            var run = Pick(clips, fallbacks, CricketerAnimIds.Run);

            // Locomotion blend tree
            var loco = ac.CreateBlendTreeInController("Locomotion", out var tree, 0);
            tree.blendType = BlendTreeType.Simple1D;
            tree.blendParameter = CricketerAnimIds.SpeedName;
            tree.useAutomaticThresholds = false;
            if (idle != null) tree.AddChild(idle, 0f);
            if (run != null) tree.AddChild(run, 1f);
            // Locomotion keeps its own speed (ActionSpeed is only for one-shot actions, so a fast shot can't speed up walking)
            loco.writeDefaultValues = true;
            sm.defaultState = loco;
            Place(sm, loco, 300, 120);

            var stance = State(sm, "BatStance", Pick(clips, fallbacks, CricketerAnimIds.BatStance, CricketerAnimIds.Idle), 560, 0, false);
            var keeper = State(sm, "Keeper", Pick(clips, fallbacks, CricketerAnimIds.KeeperCrouch, CricketerAnimIds.BatStance, CricketerAnimIds.Idle), 560, 120, false);
            var field = State(sm, "FieldReady", Pick(clips, fallbacks, CricketerAnimIds.FieldReady, CricketerAnimIds.Idle), 560, 240, false);
            Posture(loco, stance, CricketerAnimIds.BattingName);
            Posture(loco, keeper, CricketerAnimIds.KeepingName);
            Posture(loco, field, CricketerAnimIds.FieldingName);

            // bowling
            var runUp = State(sm, "RunUp", Pick(clips, fallbacks, CricketerAnimIds.BowlRunUp, CricketerAnimIds.Run), 300, 380, false);
            var deliver = State(sm, "Deliver", Pick(clips, fallbacks, CricketerAnimIds.BowlDeliver), 560, 380, true);
            AnyTo(sm, runUp, CricketerAnimIds.RunUpName, 0.1f);
            AnyTo(sm, deliver, CricketerAnimIds.DeliverName, 0.05f);
            Back(deliver, loco);

            // batting shots
            for (int i = 0; i < CricketerAnimIds.BatShots.Length; i++)
            {
                var clip = Pick(clips, fallbacks, CricketerAnimIds.BatShots[i], "bat_straight", "bat_cover", "bat_defend");
                var s = State(sm, "Shot_" + CricketerAnimIds.BatShots[i].Substring(4), clip, 820, i * 70, true);
                var t = sm.AddAnyStateTransition(s);
                t.AddCondition(AnimatorConditionMode.If, 0, CricketerAnimIds.ShotName);
                t.AddCondition(AnimatorConditionMode.Equals, i, CricketerAnimIds.ShotTypeName);
                Quick(t, 0.04f);
                Back(s, loco);          // returns to Locomotion → BatStance (Batting is still true)
            }

            // reactions
            var dive = State(sm, "Dive", Pick(clips, fallbacks, CricketerAnimIds.Dive, CricketerAnimIds.FieldReady, CricketerAnimIds.Idle), 300, 520, true);
            var cele = State(sm, "Celebrate", Pick(clips, fallbacks, CricketerAnimIds.Celebrate, CricketerAnimIds.Idle), 560, 520, true);
            var dej = State(sm, "Dejected", Pick(clips, fallbacks, CricketerAnimIds.Dejected, CricketerAnimIds.Idle), 820, 520, true);
            AnyTo(sm, dive, CricketerAnimIds.DiveName, 0.05f); Back(dive, loco);
            AnyTo(sm, cele, CricketerAnimIds.CelebrateName, 0.15f); Back(cele, loco);
            AnyTo(sm, dej, CricketerAnimIds.DejectedName, 0.2f);       // holds the pose until Reset

            AnyTo(sm, loco, CricketerAnimIds.ResetName, 0.15f);
            AssetDatabase.SaveAssets();
            return ac;
        }

        static AnimatorState State(AnimatorStateMachine sm, string name, AnimationClip clip, float x, float y, bool action)
        {
            var s = sm.AddState(name, new Vector3(x, y, 0));
            s.motion = clip;
            s.writeDefaultValues = true;
            if (action) { s.speedParameterActive = true; s.speedParameter = CricketerAnimIds.ActionSpeedName; }
            return s;
        }

        static void Place(AnimatorStateMachine sm, AnimatorState state, float x, float y)
        {
            var states = sm.states;
            for (int i = 0; i < states.Length; i++) if (states[i].state == state) states[i].position = new Vector3(x, y, 0);
            sm.states = states;
        }

        static void Posture(AnimatorState loco, AnimatorState pose, string flag)
        {
            var into = loco.AddTransition(pose);
            into.AddCondition(AnimatorConditionMode.If, 0, flag);
            into.AddCondition(AnimatorConditionMode.Less, 0.1f, CricketerAnimIds.SpeedName);
            Quick(into, 0.2f);
            var outFlag = pose.AddTransition(loco);
            outFlag.AddCondition(AnimatorConditionMode.IfNot, 0, flag);
            Quick(outFlag, 0.2f);
            var outMove = pose.AddTransition(loco);
            outMove.AddCondition(AnimatorConditionMode.Greater, 0.1f, CricketerAnimIds.SpeedName);
            Quick(outMove, 0.15f);
        }

        static void AnyTo(AnimatorStateMachine sm, AnimatorState to, string trigger, float blend)
        {
            var t = sm.AddAnyStateTransition(to);
            t.AddCondition(AnimatorConditionMode.If, 0, trigger);
            Quick(t, blend);
        }

        static void Back(AnimatorState from, AnimatorState to)
        {
            var t = from.AddTransition(to);
            t.hasExitTime = true; t.exitTime = 0.95f; t.duration = 0.15f; t.hasFixedDuration = true;
        }

        static void Quick(AnimatorStateTransition t, float blend)
        {
            t.hasExitTime = false; t.duration = blend; t.hasFixedDuration = true;
            t.canTransitionToSelf = false;
            t.interruptionSource = TransitionInterruptionSource.None;
        }

        // ---------------------------------------------------------------- assets
        static void EnsureFolders()
        {
            Make("Assets/_Project", "Art"); Make("Assets/_Project/Art", "Characters");
            Make(CricketerAnimIds.ArtRoot, "Models"); Make(CricketerAnimIds.ArtRoot, "Animations");
            Make("Assets/_Project", "Resources"); Make("Assets/_Project/Resources", "Characters");
        }

        static void Make(string parent, string child)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + child)) AssetDatabase.CreateFolder(parent, child);
        }

        static CharacterLibrary LoadOrCreateLibrary()
        {
            var lib = AssetDatabase.LoadAssetAtPath<CharacterLibrary>(CricketerAnimIds.LibraryAssetPath);
            if (lib != null) return lib;
            lib = ScriptableObject.CreateInstance<CharacterLibrary>();
            AssetDatabase.CreateAsset(lib, CricketerAnimIds.LibraryAssetPath);
            return lib;
        }
    }
}
