// Kings of Cricket — automatic import settings for Mixamo / Blender FBX files under Assets/_Project/Art/Characters.
//
//  Models/*.fbx      → Humanoid rig, avatar created from the model, materials extracted-ready, no animation import.
//  Animations/*.fbx  → Humanoid rig that COPIES the avatar of Models/Cricketer.fbx (one shared skeleton),
//                      one clip named after the file (Mixamo's "mixamo.com" take renamed), root motion baked into
//                      the pose (gameplay moves the characters), looping for idle/run/stance clips, and the
//                      OnBallRelease / OnBatContact Animation Events at the times in CricketerAnimIds.
//
// Drop files in, wait for import, then run "Kings of Cricket ▸ 3. Build Cricketer Animator".
// Changed a release/contact time in CricketerAnimIds? Right-click the FBX ▸ Reimport.
using System;
using System.IO;
using System.Linq;
using KingsOfCricket.World.Animation;
using UnityEditor;
using UnityEngine;

namespace KingsOfCricket.EditorTools
{
    public sealed class MixamoImportProcessor : AssetPostprocessor
    {
        public const string BaseModelPath = CricketerAnimIds.ModelsDir + "/Cricketer.fbx";

        static bool IsModel(string p) => p.StartsWith(CricketerAnimIds.ModelsDir + "/", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);
        static bool IsAnim(string p) => p.StartsWith(CricketerAnimIds.AnimationsDir + "/", StringComparison.OrdinalIgnoreCase) && p.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase);

        void OnPreprocessModel()
        {
            if (!IsModel(assetPath) && !IsAnim(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            mi.animationType = ModelImporterAnimationType.Human;
            mi.importBlendShapes = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.meshCompression = ModelImporterMeshCompression.Medium;
            mi.isReadable = false;
            mi.optimizeMeshPolygons = true;
            mi.optimizeMeshVertices = true;

            if (IsModel(assetPath))
            {
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.importAnimation = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                // Mixamo/Blender characters usually carry many bones we don't animate — keep the hierarchy small on mobile
                mi.optimizeGameObjects = false;   // keep bones visible so the bat/helmet can attach to RightHand/Head
            }
            else
            {
                mi.importAnimation = true;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                mi.importVisibility = false;
                var baseAvatar = AssetDatabase.LoadAllAssetsAtPath(BaseModelPath).OfType<Avatar>().FirstOrDefault();
                if (baseAvatar != null)
                {
                    mi.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    mi.sourceAvatar = baseAvatar;
                }
                else
                {
                    mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    Debug.LogWarning($"[KoC] {Path.GetFileName(assetPath)}: {BaseModelPath} not imported yet — using its own avatar. Import the model first, then Reimport animations.");
                }
                mi.animationCompression = ModelImporterAnimationCompression.Optimal;
            }
        }

        void OnPreprocessAnimation()
        {
            if (!IsAnim(assetPath)) return;
            var mi = (ModelImporter)assetImporter;
            var defaults = mi.defaultClipAnimations;
            if (defaults == null || defaults.Length == 0) return;

            string clipName = Path.GetFileNameWithoutExtension(assetPath).Trim().ToLowerInvariant();
            var src = defaults[0];                       // Mixamo exports exactly one take ("mixamo.com")
            bool loop = CricketerAnimIds.Looping.Contains(clipName);
            var clip = new ModelImporterClipAnimation
            {
                name = clipName,
                takeName = src.takeName,
                firstFrame = src.firstFrame,
                lastFrame = src.lastFrame,
                loopTime = loop,
                loopPose = loop,
                // bake root motion into the pose: the character stays where gameplay puts it
                lockRootRotation = true, keepOriginalOrientation = true,
                lockRootHeightY = true, keepOriginalPositionY = true,
                lockRootPositionXZ = true, keepOriginalPositionXZ = true,
                events = EventsFor(clipName),
            };
            mi.clipAnimations = new[] { clip };
        }

        static AnimationEvent[] EventsFor(string clip)
        {
            if (clip == CricketerAnimIds.BowlDeliver)
                return new[] { new AnimationEvent { time = CricketerAnimIds.DeliverReleaseNormalized, functionName = CricketerAnimIds.BallReleaseEvent } };
            if (Array.IndexOf(CricketerAnimIds.BatShots, clip) >= 0)
                return new[] { new AnimationEvent { time = CricketerAnimIds.BatContactNormalized, functionName = CricketerAnimIds.BatContactEvent } };
            return new AnimationEvent[0];
        }

        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            // when the base model (re)imports, animations must re-copy its avatar
            if (imported.Any(p => string.Equals(p, BaseModelPath, StringComparison.OrdinalIgnoreCase)) && AssetDatabase.IsValidFolder(CricketerAnimIds.AnimationsDir))
            {
                var anims = AssetDatabase.FindAssets("t:Model", new[] { CricketerAnimIds.AnimationsDir }).Select(AssetDatabase.GUIDToAssetPath).ToArray();
                if (anims.Length > 0)
                    EditorApplication.delayCall += () =>
                    {
                        foreach (var a in anims) AssetDatabase.ImportAsset(a, ImportAssetOptions.ForceUpdate);
                        Debug.Log($"[KoC] Re-imported {anims.Length} animation(s) against the new Cricketer avatar.");
                    };
            }
        }
    }
}
