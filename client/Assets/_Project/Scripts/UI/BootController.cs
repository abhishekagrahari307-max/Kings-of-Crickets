// Kings of Cricket — 01_Boot: splash with logo, loading bar, version, server + network status.
// Loads game data, restores the saved Supabase session (same accounts as the web game), then opens Home.
using System.Collections;
using KingsOfCricket.Core;
using KingsOfCricket.Networking;
using KingsOfCricket.Rules;
using UnityEngine;
using UnityEngine.UI;

namespace KingsOfCricket.UI
{
    public sealed class BootController : MonoBehaviour
    {
        RectTransform _barFill;
        Text _status, _server, _net;

        void Awake()
        {
            Application.targetFrameRate = GameConstants.TargetFps;
            Screen.orientation = ScreenOrientation.Portrait;
        }

        IEnumerator Start()
        {
            var cam = Camera.main;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.03f, .05f, .12f); }
            var c = UIFactory.Canvas("BootUI").transform;
            var bg = UIFactory.Rect("BG", c, Vector2.zero, Vector2.one); UIFactory.Panel(bg, new Color(.03f, .05f, .12f), false);
            var crown = UIFactory.Box("Crown", c, new Vector2(.5f, .62f), new Vector2(900, 200), Vector2.zero);
            UIFactory.Label(crown, "★ ★ ★", 120, UIFactory.Gold);
            var title = UIFactory.Box("Title", c, new Vector2(.5f, .52f), new Vector2(1000, 200), Vector2.zero);
            UIFactory.Label(title, "KINGS OF CRICKET", 96, UIFactory.TextC);
            UIFactory.Label(UIFactory.Box("Tag", c, new Vector2(.5f, .47f), new Vector2(1000, 80), Vector2.zero), "3D · Phase 2", 40, UIFactory.Gold, TextAnchor.MiddleCenter, FontStyle.Normal);

            var bar = UIFactory.Box("Bar", c, new Vector2(.5f, .25f), new Vector2(760, 34), Vector2.zero);
            UIFactory.Panel(bar, new Color(1, 1, 1, .12f));
            _barFill = UIFactory.Rect("Fill", bar, Vector2.zero, new Vector2(0, 1));
            UIFactory.Panel(_barFill, UIFactory.Gold);
            _status = UIFactory.Label(UIFactory.Box("Status", c, new Vector2(.5f, .25f), new Vector2(900, 60), new Vector2(0, -60)), "Loading…", 36, UIFactory.Muted, TextAnchor.MiddleCenter, FontStyle.Normal);
            _server = UIFactory.Label(UIFactory.Box("Server", c, new Vector2(0, 0), new Vector2(520, 60), new Vector2(30, 30)), "Server: …", 30, UIFactory.Muted, TextAnchor.MiddleLeft, FontStyle.Normal);
            _net = UIFactory.Label(UIFactory.Box("Net", c, new Vector2(.5f, 0), new Vector2(400, 60), new Vector2(0, 30)), "", 30, UIFactory.Muted, TextAnchor.MiddleCenter, FontStyle.Normal);
            UIFactory.Label(UIFactory.Box("Version", c, new Vector2(1, 0), new Vector2(400, 60), new Vector2(-30, 30)), "v" + GameConstants.Version, 30, UIFactory.Muted, TextAnchor.MiddleRight, FontStyle.Normal);

            yield return Progress(0.15f, "Loading game data…");
            var ta = Resources.Load<TextAsset>("Data/gamedata");
            if (ta != null && !GameData.Loaded) GameData.Load(ta.text);
            yield return Progress(0.35f, $"{GameData.Catalog.Count} player cards · {GameData.Stadiums.Count} stadiums");

            bool online = Application.internetReachability != NetworkReachability.NotReachable;
            _net.text = online ? (Application.internetReachability == NetworkReachability.ReachableViaLocalAreaNetwork ? "Wi-Fi" : "Mobile data") : "Offline";
            bool healthy = false, healthDone = !online;
            if (online) SupabaseClient.I.Health(ok => { healthy = ok; healthDone = true; });
            if (online) ServerApi.WakeUp();     // warms the Phase 2 game server (free hosting sleeps); does not block boot
            float t = 0; while (!healthDone && t < 8f) { t += Time.deltaTime; yield return null; }
            _server.text = healthy ? "Server: Online" : "Server: Offline";
            _server.color = healthy ? UIFactory.Green : UIFactory.Red;
            yield return Progress(0.6f, "Checking account…");

            if (healthy)
            {
                bool done = false, restored = false;
                SupabaseClient.I.TryRestore(ok => { restored = ok; done = true; });
                while (!done) yield return null;
                if (restored)
                {
                    done = false;
                    ServerApi.RefreshProfile(_ => done = true);
                    while (!done) yield return null;
                }
            }
            if (GameSession.Profile == null) GameSession.Profile = Profile.Guest();
            yield return Progress(1f, GameSession.IsGuest ? "Welcome!" : $"Welcome back, {GameSession.Profile.Username}!");
            yield return new WaitForSeconds(0.4f);
            SceneFlow.Home();
        }

        IEnumerator Progress(float to, string msg)
        {
            _status.text = msg;
            float from = _barFill.anchorMax.x;
            for (float t = 0; t < 0.35f; t += Time.deltaTime)
            {
                _barFill.anchorMax = new Vector2(Mathf.Lerp(from, to, t / 0.35f), 1);
                yield return null;
            }
            _barFill.anchorMax = new Vector2(to, 1);
        }
    }
}
