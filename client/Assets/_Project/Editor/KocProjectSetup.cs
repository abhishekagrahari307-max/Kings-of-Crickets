// Kings of Cricket — one-click project setup for Unity 6 (URP template).
// Menu: Kings of Cricket ▸ 1. Setup Project
//   • creates Resources/Materials/KOC_Lit + KOC_Unlit (URP shaders → always included in builds)
//   • creates Scenes 01_Boot, 02_Home, 03_Match (Step 1 spec objects) and adds them to Build Settings
//   • Android: IL2CPP, ARM64, min API 26, Portrait, package id
//   • URP asset: HDR off, MSAA 2x, soft shadows, shadow distance 45 m
// Menu: Kings of Cricket ▸ 2. Build Android APK  → Builds/KingsOfCricket.apk
using System;
using System.IO;
using System.Linq;
using KingsOfCricket.Gameplay;
using KingsOfCricket.UI;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace KingsOfCricket.EditorTools
{
    public static class KocProjectSetup
    {
        const string Root = "Assets/_Project";
        const string ScenesDir = Root + "/Scenes";
        const string MatDir = Root + "/Resources/Materials";
        static readonly string[] SceneNames = { "01_Boot", "02_Home", "03_Match" };

        [MenuItem("Kings of Cricket/1. Setup Project", priority = 1)]
        public static void SetupAll()
        {
            CreateMaterials();
            ConfigureAndroid();
            ConfigureUrp();
            CreateScenes();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene($"{ScenesDir}/03_Match.unity");
            EditorUtility.DisplayDialog("Kings of Cricket", "Project ready.\n\n• Scenes 01_Boot / 02_Home / 03_Match created\n• Android: IL2CPP, ARM64, API 26, Portrait\n• URP: HDR off, MSAA 2x, shadows 45 m\n\nPress Play in 03_Match to test (1 over, 2 wickets, you bowl first) or open 01_Boot for the full flow.", "OK");
        }

        // ---------------- materials ----------------
        static void CreateMaterials()
        {
            Directory.CreateDirectory(MatDir);
            MakeMat("KOC_Lit", "Universal Render Pipeline/Lit", "Standard");
            MakeMat("KOC_Unlit", "Universal Render Pipeline/Unlit", "Unlit/Color");
        }

        static void MakeMat(string name, string shader, string fallback)
        {
            string path = $"{MatDir}/{name}.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) != null) return;
            var sh = Shader.Find(shader) ?? Shader.Find(fallback);
            if (sh == null) { Debug.LogError($"Shader {shader} not found — is URP installed?"); return; }
            var m = new Material(sh) { enableInstancing = true };
            AssetDatabase.CreateAsset(m, path);
        }

        // ---------------- Android ----------------
        [MenuItem("Kings of Cricket/Configure Android only", priority = 20)]
        public static void ConfigureAndroid()
        {
            PlayerSettings.companyName = "Kings of Cricket";
            PlayerSettings.productName = "Kings of Cricket";
            PlayerSettings.bundleVersion = Core.GameConstants.Version;
#if UNITY_2021_2_OR_NEWER
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "app.kingsofcricket.game");
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
#else
            PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "app.kingsofcricket.game");
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
#endif
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.Android.forceInternetPermission = true;
            PlayerSettings.colorSpace = ColorSpace.Linear;
            Debug.Log("[KoC] Android configured: IL2CPP, ARM64, min API 26, Portrait");
        }

        // ---------------- URP ----------------
        [MenuItem("Kings of Cricket/Configure URP only", priority = 21)]
        public static void ConfigureUrp()
        {
            var assets = new System.Collections.Generic.List<RenderPipelineAsset>();
            if (GraphicsSettings.defaultRenderPipeline != null) assets.Add(GraphicsSettings.defaultRenderPipeline);
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                var a = QualitySettings.GetRenderPipelineAssetAt(i);
                if (a != null && !assets.Contains(a)) assets.Add(a);
            }
            if (assets.Count == 0)
            {
                Debug.LogWarning("[KoC] No URP asset found. Create the project from the Unity 6 'Universal 3D' template, then run Setup again.");
                return;
            }
            foreach (var a in assets)
            {
                // Serialized names are stable across URP 14–17; set through SerializedObject so this file
                // does not need a compile-time reference to the URP assembly.
                var so = new SerializedObject(a);
                SetBool(so, "m_SupportsHDR", false);
                SetInt(so, "m_MSAA", 2);
                SetFloat(so, "m_ShadowDistance", 45f);
                SetBool(so, "m_SoftShadowsSupported", true);
                SetBool(so, "m_MainLightShadowsSupported", true);
                SetInt(so, "m_ShadowCascadeCount", 1);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(a);
                Debug.Log($"[KoC] URP asset '{a.name}': HDR off, MSAA 2x, soft shadows, 45 m");
            }
        }

        static void SetBool(SerializedObject so, string n, bool v) { var p = so.FindProperty(n); if (p != null) p.boolValue = v; else Debug.LogWarning("[KoC] URP property not found: " + n); }
        static void SetInt(SerializedObject so, string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; else Debug.LogWarning("[KoC] URP property not found: " + n); }
        static void SetFloat(SerializedObject so, string n, float v) { var p = so.FindProperty(n); if (p != null) p.floatValue = v; else Debug.LogWarning("[KoC] URP property not found: " + n); }

        // ---------------- scenes ----------------
        [MenuItem("Kings of Cricket/Recreate Scenes", priority = 22)]
        public static void CreateScenes()
        {
            Directory.CreateDirectory(ScenesDir);
            MakeScene("01_Boot", () => new GameObject("Boot").AddComponent<BootController>());
            MakeScene("02_Home", () => new GameObject("Home").AddComponent<HomeController>());
            MakeScene("03_Match", BuildMatchScene);
            EditorBuildSettings.scenes = SceneNames.Select(n => new EditorBuildSettingsScene($"{ScenesDir}/{n}.unity", true)).ToArray();
            Debug.Log("[KoC] Scenes created and added to Build Settings");
        }

        static void MakeScene(string name, Action populate)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<AudioListener>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.04f, .06f, .14f);
            populate();
            EditorSceneManager.SaveScene(scene, $"{ScenesDir}/{name}.unity");
        }

        /// <summary>Step 1 scene spec. The stadium builder replaces the placeholders with the full venue at runtime.</summary>
        static void BuildMatchScene()
        {
            var cam = Camera.main;
            cam.transform.position = Core.GameConstants.BowlingCamPos;
            cam.transform.LookAt(new Vector3(0, 0.6f, Core.GameConstants.StrikerZ));
            cam.gameObject.AddComponent<MatchCameraController>();

            var sun = new GameObject("Directional Light (editor preview)").AddComponent<Light>();
            sun.type = LightType.Directional; sun.transform.rotation = Quaternion.Euler(52, -35, 0);
            sun.gameObject.tag = "EditorOnly";

            var pitch = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pitch.name = "Pitch_Placeholder";
            pitch.transform.localScale = new Vector3(3.05f, 0.1f, 20.12f);
            pitch.transform.position = new Vector3(0, -0.05f, 0);

            foreach (var z in new[] { 10.06f, -10.06f })
            {
                var st = new GameObject(z > 0 ? "Stumps_Striker" : "Stumps_Bowler");
                st.transform.position = new Vector3(0, 0, z);
                for (int i = -1; i <= 1; i++)
                {
                    var s = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    s.transform.SetParent(st.transform, false);
                    s.transform.localPosition = new Vector3(i * 0.1f, 0.355f, 0);
                    s.transform.localScale = new Vector3(0.035f, 0.355f, 0.035f);
                }
            }

            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Ball";
            ball.transform.localScale = Vector3.one * 0.075f;
            ball.transform.position = new Vector3(0.38f, 2.15f, -8.7f);
            UnityEngine.Object.DestroyImmediate(ball.GetComponent<Collider>());
            var rb = ball.AddComponent<Rigidbody>();
            rb.isKinematic = true; rb.useGravity = false;
            var bpc = ball.AddComponent<BallPhysicsController>();

            var marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = "PitchMarker_Placeholder";
            marker.transform.localScale = new Vector3(0.4f, 0.01f, 0.4f);
            marker.transform.position = new Vector3(0, 0.02f, 3f);

            new GameObject("Stadium").AddComponent<World.StadiumBuilder>();
            var mm = new GameObject("MatchManager").AddComponent<MatchManager>();
            mm.Ball = bpc;
            mm.Cam = cam.GetComponent<MatchCameraController>();
        }

        // ---------------- build ----------------
        [MenuItem("Kings of Cricket/2. Build Android APK", priority = 2)]
        public static void BuildApk()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android))
            {
                throw new BuildFailedException("Android Build Support is not installed. Add it in Unity Hub > Installs > Add modules.");
            }
            foreach (string name in SceneNames)
                if (!File.Exists($"{ScenesDir}/{name}.unity"))
                    throw new BuildFailedException("Missing scene " + name + ". Run Kings of Cricket > 1. Setup Project first.");
            Directory.CreateDirectory("Builds");
            var opts = new BuildPlayerOptions
            {
                scenes = SceneNames.Select(n => $"{ScenesDir}/{n}.unity").ToArray(),
                locationPathName = "Builds/KingsOfCricket.apk",
                target = BuildTarget.Android,
                options = BuildOptions.None
            };
            EditorUserBuildSettings.buildAppBundle = false;
            var report = BuildPipeline.BuildPlayer(opts);
            Debug.Log($"[KoC] Build {report.summary.result}: {report.summary.outputPath} ({report.summary.totalSize / (1024 * 1024)} MB)");
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
                throw new BuildFailedException("Android build failed: " + report.summary.result);
            if (!Application.isBatchMode) EditorUtility.RevealInFinder("Builds/KingsOfCricket.apk");
        }

        /// <summary>CI entry point: Unity -batchmode -executeMethod KingsOfCricket.EditorTools.KocProjectSetup.CiBuild -quit</summary>
        public static void CiBuild() { SetupAll(); BuildApk(); }
    }
}
