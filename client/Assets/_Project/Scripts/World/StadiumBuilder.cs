// Kings of Cricket — builds a complete grey-box 3D stadium at runtime from a Phase 1 stadium definition
// (10 fictional venues: colours for sky, grass, pitch and team). Real dimensions: 20.12 m pitch,
// 62 m boundary, tiered stands with crowd texture, four floodlight towers, sightscreens and stumps.
// Art can later replace each part with Blender meshes without touching gameplay code.
using KingsOfCricket.Core;
using KingsOfCricket.Rules;
using UnityEngine;

namespace KingsOfCricket.World
{
    public sealed class StadiumBuilder : MonoBehaviour
    {
        public Transform StrikerStumps { get; private set; }
        public Transform BowlerStumps { get; private set; }
        public Transform PitchMarker { get; private set; }
        public Light Sun { get; private set; }
        public StadiumDef Def { get; private set; }

        public void Build(StadiumDef def)
        {
            Def = def;
            foreach (Transform c in transform) Destroy(c.gameObject);

            Color sky0 = MaterialLibrary.Hex(def.Sky[0], new Color(.3f, .5f, .8f));
            Color sky1 = MaterialLibrary.Hex(def.Sky.Length > 1 ? def.Sky[1] : def.Sky[0], sky0);
            Color grass0 = MaterialLibrary.Hex(def.Grass[0], new Color(.2f, .55f, .2f));
            Color grass1 = MaterialLibrary.Hex(def.Grass.Length > 1 ? def.Grass[1] : def.Grass[0], grass0);
            Color pitch0 = MaterialLibrary.Hex(def.Pitch[0], new Color(.8f, .7f, .5f));
            Color pitch1 = MaterialLibrary.Hex(def.Pitch.Length > 1 ? def.Pitch[1] : def.Pitch[0], pitch0);
            Color team1 = MaterialLibrary.Hex(def.C1, Color.blue);
            Color team2 = MaterialLibrary.Hex(def.C2, Color.yellow);

            BuildAtmosphere(sky0, sky1);
            BuildGround(grass0, grass1);
            BuildPitch(pitch0, pitch1);
            BuildBoundary(team1, team2);
            BuildStands(team1, team2);
            BuildFloodlights();
            BuildSightscreens();
        }

        void BuildAtmosphere(Color sky0, Color sky1)
        {
            var cam = Camera.main;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.Lerp(sky0, sky1, 0.35f); }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(sky0, Color.white, 0.35f);
            RenderSettings.ambientEquatorColor = Color.Lerp(sky1, Color.white, 0.25f);
            RenderSettings.ambientGroundColor = new Color(.25f, .3f, .22f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = Color.Lerp(sky0, sky1, 0.5f);
            RenderSettings.fogStartDistance = 120f;
            RenderSettings.fogEndDistance = 260f;

            var sunGo = new GameObject("Sun");
            sunGo.transform.SetParent(transform, false);
            sunGo.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
            Sun = sunGo.AddComponent<Light>();
            Sun.type = LightType.Directional;
            Sun.intensity = 1.15f;
            Sun.color = new Color(1f, .96f, .88f);
            Sun.shadows = LightShadows.Soft;
            Sun.shadowStrength = 0.75f;
            RenderSettings.sun = Sun;

            // Sky dome: inward-facing unlit cylinder with a vertical gradient look (two bands).
            MeshFactory.MeshObject("SkyTop", MeshFactory.Wall(240f, 40f, 160f, 48, true), MaterialLibrary.Glow(sky0), transform);
            MeshFactory.MeshObject("SkyLow", MeshFactory.Wall(240f, -5f, 40f, 48, true), MaterialLibrary.Glow(Color.Lerp(sky0, sky1, .7f)), transform);
        }

        void BuildGround(Color g0, Color g1)
        {
            var tex = MaterialLibrary.GrassTexture(g0, g1, 256, 8);
            var outfield = MeshFactory.MeshObject("Outfield", MeshFactory.Disc(GameConstants.BoundaryRadius + 6f, 96, 24f), MaterialLibrary.Textured(tex, Color.white, Vector2.one), transform);
            outfield.GetComponent<MeshRenderer>().receiveShadows = true;
            // 30-yard circle (dashed look via thin ring)
            MeshFactory.MeshObject("InnerCircle", MeshFactory.Ring(27.2f, 27.45f, 0.012f, 0.012f, 96), MaterialLibrary.Solid(new Color(1, 1, 1, .9f)), transform);
            // Surrounding apron beyond the rope
            MeshFactory.MeshObject("Apron", MeshFactory.Ring(GameConstants.BoundaryRadius + 6f, GameConstants.BoundaryRadius + 14f, 0f, 0f, 96), MaterialLibrary.Solid(Color.Lerp(g1, Color.black, .25f)), transform);
        }

        void BuildPitch(Color p0, Color p1)
        {
            // Spec: pitch cube 3.05 x 0.1 x 20.12, top surface at y = 0.01
            var pitch = MeshFactory.Prim(PrimitiveType.Cube, "Pitch", transform, new Vector3(0, -0.04f, 0),
                new Vector3(GameConstants.PitchWidth, 0.1f, GameConstants.PitchLength + 4f),
                MaterialLibrary.Textured(MaterialLibrary.PitchTexture(p0, p1), Color.white, Vector2.one), false);
            pitch.GetComponent<MeshRenderer>().receiveShadows = true;

            var white = MaterialLibrary.Solid(Color.white, 0.3f);
            foreach (float end in new[] { GameConstants.StrikerZ, GameConstants.BowlerEndZ })
            {
                float dir = Mathf.Sign(end);
                float popping = end - dir * GameConstants.PoppingCreaseOffset;
                MeshFactory.Prim(PrimitiveType.Cube, "BowlingCrease", transform, new Vector3(0, 0.012f, end), new Vector3(2.64f, 0.004f, 0.05f), white, false);
                MeshFactory.Prim(PrimitiveType.Cube, "PoppingCrease", transform, new Vector3(0, 0.012f, popping), new Vector3(3.66f, 0.004f, 0.05f), white, false);
                foreach (float x in new[] { -1.32f, 1.32f })
                    MeshFactory.Prim(PrimitiveType.Cube, "ReturnCrease", transform, new Vector3(x, 0.012f, end - dir * 0.2f), new Vector3(0.05f, 0.004f, 2.84f), white, false);
                var stumps = BuildStumps(end > 0 ? "StrikerStumps" : "BowlerStumps", end);
                if (end > 0) StrikerStumps = stumps; else BowlerStumps = stumps;
            }

            // Spec: PitchMarker cylinder 0.4 x 0.01 x 0.4 (shows where the user is aiming / where the ball pitched)
            var marker = MeshFactory.Prim(PrimitiveType.Cylinder, "PitchMarker", transform, new Vector3(0, 0.02f, 3f), new Vector3(0.4f, 0.005f, 0.4f), MaterialLibrary.Glow(new Color(1f, .85f, .1f, 1f)), false);
            PitchMarker = marker.transform;
            marker.SetActive(false);
        }

        Transform BuildStumps(string name, float z)
        {
            var root = new GameObject(name).transform;
            root.SetParent(transform, false);
            root.localPosition = new Vector3(0, 0, z);
            var wood = MaterialLibrary.Solid(new Color(.93f, .86f, .7f), .35f);
            float h = GameConstants.StumpHeight;
            for (int i = -1; i <= 1; i++)
            {
                var s = MeshFactory.Prim(PrimitiveType.Cylinder, "Stump" + (i + 1), root, new Vector3(i * 0.1f, h / 2f, 0), new Vector3(0.035f, h / 2f, 0.035f), wood);
                s.AddComponent<StumpPiece>();
            }
            for (int i = 0; i < 2; i++)
            {
                var b = MeshFactory.Prim(PrimitiveType.Cylinder, "Bail" + i, root, new Vector3(-0.05f + i * 0.1f, h + 0.012f, 0), new Vector3(0.018f, 0.055f, 0.018f), wood);
                b.transform.localRotation = Quaternion.Euler(0, 0, 90);
                b.AddComponent<StumpPiece>();
            }
            return root;
        }

        void BuildBoundary(Color t1, Color t2)
        {
            float r = GameConstants.BoundaryRadius;
            // Rope
            MeshFactory.MeshObject("Rope", MeshFactory.Ring(r - 0.12f, r + 0.12f, 0.06f, 0.06f, 128), MaterialLibrary.Solid(Color.white, .4f), transform);
            // LED advertising boards (fictional sponsor colours): alternating team colours
            var boards = MeshFactory.MeshObject("AdBoards", MeshFactory.Wall(r + 4f, 0f, 1.1f, 64, true, 16f), MaterialLibrary.Glow(Color.Lerp(t1, Color.white, .1f)), transform);
            var tex = new Texture2D(2, 1) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Repeat };
            tex.SetPixel(0, 0, t1); tex.SetPixel(1, 0, t2); tex.Apply();
            boards.GetComponent<MeshRenderer>().sharedMaterial.mainTexture = tex;
        }

        void BuildStands(Color t1, Color t2)
        {
            float r0 = GameConstants.BoundaryRadius + 8f;
            var crowd = MaterialLibrary.CrowdTexture(t1, t2);
            var tier1 = MaterialLibrary.Textured(crowd, Color.white, Vector2.one);
            var tier2 = MaterialLibrary.Textured(crowd, new Color(.85f, .85f, .9f), Vector2.one);
            MeshFactory.MeshObject("StandFront", MeshFactory.Wall(r0, 0f, 2.4f, 96, true, 12f), MaterialLibrary.Solid(new Color(.18f, .18f, .22f)), transform);
            MeshFactory.MeshObject("Tier1", MeshFactory.Ring(r0, r0 + 22f, 2.4f, 14f, 96, 24f, 4f), tier1, transform);
            MeshFactory.MeshObject("Tier1Fascia", MeshFactory.Wall(r0 + 22f, 14f, 17f, 96, true, 12f), MaterialLibrary.Solid(t1, .4f), transform);
            MeshFactory.MeshObject("Tier2", MeshFactory.Ring(r0 + 22f, r0 + 42f, 17f, 31f, 96, 28f, 4f), tier2, transform);
            MeshFactory.MeshObject("RoofEdge", MeshFactory.Ring(r0 + 46f, r0 + 30f, 38f, 37f, 96) /* inner>outer flips winding so the roof faces down, visible from the field */, MaterialLibrary.Solid(new Color(.9f, .9f, .93f), .5f), transform);
            MeshFactory.MeshObject("BackWall", MeshFactory.Wall(r0 + 42f, 31f, 38f, 96, true, 8f), MaterialLibrary.Solid(Color.Lerp(t2, Color.black, .3f)), transform);
        }

        void BuildFloodlights()
        {
            float r = GameConstants.BoundaryRadius + 40f;
            var steel = MaterialLibrary.Solid(new Color(.6f, .62f, .66f), .6f);
            var lamp = MaterialLibrary.Glow(new Color(1f, .98f, .85f));
            for (int i = 0; i < 4; i++)
            {
                float a = (45f + i * 90f) * Mathf.Deg2Rad;
                var basePos = new Vector3(Mathf.Sin(a) * r, 0, Mathf.Cos(a) * r);
                var tower = new GameObject("Floodlight" + i).transform;
                tower.SetParent(transform, false);
                tower.localPosition = basePos;
                tower.LookAt(new Vector3(0, 0, 0));
                MeshFactory.Prim(PrimitiveType.Cylinder, "Mast", tower, new Vector3(0, 30f, 0), new Vector3(1.2f, 30f, 1.2f), steel, false);
                var head = MeshFactory.Prim(PrimitiveType.Cube, "Head", tower, new Vector3(0, 61f, 1f), new Vector3(10f, 5f, 0.8f), lamp, false);
                head.transform.localRotation = Quaternion.Euler(-25f, 0, 0);
            }
        }

        void BuildSightscreens()
        {
            var mat = MaterialLibrary.Solid(new Color(.92f, .93f, .95f), .2f);
            foreach (float z in new[] { 1f, -1f })
                MeshFactory.Prim(PrimitiveType.Cube, "Sightscreen", transform, new Vector3(0, 4f, z * (GameConstants.BoundaryRadius + 2.5f)), new Vector3(14f, 8f, 0.3f), mat, false);
        }
    }

    /// <summary>Marks a stump/bail so a bowled dismissal can scatter it.</summary>
    public sealed class StumpPiece : MonoBehaviour
    {
        Vector3 _pos; Quaternion _rot; Vector3 _vel, _spin; bool _flying; float _t;

        void Awake() { _pos = transform.localPosition; _rot = transform.localRotation; }

        public void Scatter(Vector3 impulse)
        {
            _flying = true; _t = 0;
            _vel = impulse + new Vector3(Random.Range(-.6f, .6f), Random.Range(.5f, 1.5f), 0);
            _spin = new Vector3(Random.Range(-720f, 720f), Random.Range(-360f, 360f), Random.Range(-720f, 720f));
        }

        public void ResetPiece() { _flying = false; transform.localPosition = _pos; transform.localRotation = _rot; }

        void Update()
        {
            if (!_flying) return;
            _t += Time.deltaTime;
            _vel += Physics.gravity * Time.deltaTime;
            var p = transform.localPosition + _vel * Time.deltaTime;
            if (p.y < 0.03f) { p.y = 0.03f; _vel *= 0.4f; _vel.y = Mathf.Abs(_vel.y) * 0.3f; _spin *= 0.5f; }
            transform.localPosition = p;
            transform.localRotation *= Quaternion.Euler(_spin * Time.deltaTime);
            if (_t > 2.5f) _flying = false;
        }
    }
}
