// Kings of Cricket — 02_Home: profile/wallet top bar, login/sign-up (same accounts as the web game),
// Quick Match (format + difficulty), Practice, and the 10 Stadium Tours with lock/fee/reward.
// Online matches charge fees and pay rewards on the Phase 2 authoritative server.
// Clubs/chat, Kings Cup and league screens are implemented in HomeSocialController.cs.
using System.Collections.Generic;
using KingsOfCricket.Core;
using KingsOfCricket.Networking;
using KingsOfCricket.Rules;
using UnityEngine;
using UnityEngine.UI;

namespace KingsOfCricket.UI
{
    public sealed partial class HomeController : MonoBehaviour
    {
        Transform _root;
        Text _name, _level, _coins, _gems, _toast;
        RectTransform _page;
        InputField _user, _pass;
        int _overs = 2;
        Difficulty _diff = Difficulty.Normal;
        float _toastT;
        bool _busy;

        void Start()
        {
            if (!GameData.Loaded) { var ta = Resources.Load<TextAsset>("Data/gamedata"); if (ta != null) GameData.Load(ta.text); }
            if (GameSession.Profile == null) GameSession.Profile = Profile.Guest();
            var cam = Camera.main;
            if (cam != null) { cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(.04f, .06f, .14f); }
            _root = UIFactory.Canvas("HomeUI").transform;
            var bg = UIFactory.Rect("BG", _root, Vector2.zero, Vector2.one); UIFactory.Panel(bg, new Color(.04f, .06f, .14f), false);

            // top bar
            var top = UIFactory.Box("TopBar", _root, new Vector2(.5f, 1), new Vector2(1040, 170), new Vector2(0, -24));
            UIFactory.Panel(top, UIFactory.Navy);
            _name = UIFactory.Label(UIFactory.Box("Name", top, new Vector2(0, 1), new Vector2(520, 80), new Vector2(30, -12)), "", 46, UIFactory.TextC, TextAnchor.MiddleLeft);
            _level = UIFactory.Label(UIFactory.Box("Level", top, new Vector2(0, 0), new Vector2(520, 60), new Vector2(30, 14)), "", 32, UIFactory.Gold, TextAnchor.MiddleLeft, FontStyle.Normal);
            _coins = UIFactory.Label(UIFactory.Box("Coins", top, new Vector2(1, 1), new Vector2(420, 70), new Vector2(-30, -14)), "", 40, UIFactory.Gold, TextAnchor.MiddleRight);
            _gems = UIFactory.Label(UIFactory.Box("Gems", top, new Vector2(1, 0), new Vector2(420, 70), new Vector2(-30, 14)), "", 40, new Color(.5f, .85f, 1f), TextAnchor.MiddleRight);

            _page = UIFactory.Rect("Page", _root, Vector2.zero, Vector2.one, new Vector2(20, 20), new Vector2(-20, -214));
            _toast = UIFactory.Label(UIFactory.Box("Toast", _root, new Vector2(.5f, 0), new Vector2(1000, 90), new Vector2(0, 40)), "", 36, UIFactory.TextC);
            ShowMain();
            RefreshTop();
            StartSocial();
            if (!string.IsNullOrEmpty(GameSession.LastResultText)) { Toast(GameSession.LastResultText); GameSession.LastResultText = null; }
        }

        void Update() { if (_toastT > 0 && (_toastT -= Time.deltaTime) <= 0) _toast.text = ""; }
        void Toast(string s) { _toast.text = s; _toastT = 3f; }

        void RefreshTop()
        {
            var p = GameSession.Profile;
            _name.text = (GameSession.IsGuest ? "Guest" : p.Username);
            _name.supportRichText = false;
            _level.text = GameSession.IsGuest ? "Offline practice · log in to earn" : $"Level {p.Level} · {GameData.LeagueFor(p.Rp).Name} · {p.Rp} RP";
            _coins.text = $"● {p.Coins:N0}";
            _gems.text = $"◆ {p.Gems:N0}";
        }

        int _pageVersion;
        void Clear() { _pageVersion++; _socialTab = ""; foreach (Transform t in _page) { t.gameObject.SetActive(false); Destroy(t.gameObject); } }

        // ---------------- main menu ----------------
        void ShowMain()
        {
            Clear();
            var big = UIFactory.Button(_page, "Play", "▶  QUICK MATCH", UIFactory.Green, new Vector2(.5f, 1), new Vector2(1000, 200), new Vector2(0, -20), ShowQuick, 64);
            UIFactory.Button(_page, "Tours", "STADIUM TOURS", UIFactory.Blue, new Vector2(.5f, 1), new Vector2(1000, 170), new Vector2(0, -250), ShowTours, 52);
            UIFactory.Button(_page, "Practice", "PRACTICE NETS", UIFactory.NavyLight, new Vector2(.5f, 1), new Vector2(1000, 150), new Vector2(0, -450), () => Play("practice", "mumbai", 2), 46);
            string[] later = { "Team & Cards", "Kings Cup", "Clubs", "League", "Friends", "Challenges" };
            for (int i = 0; i < later.Length; i++)
            {
                int row = i / 2, col = i % 2;
                int tab = i;
                UIFactory.Button(_page, "Later" + i, later[i], new Color(.12f, .14f, .22f), new Vector2(.5f, 1), new Vector2(490, 130), new Vector2(col == 0 ? -255 : 255, -640 - row * 150),
                    () => { if (tab == 1) OpenCup(); else if (tab == 2) OpenClubs(); else if (tab == 3) OpenLeague(); else Toast("This feature remains available in the Phase 1 web app."); }, 38);
            }
            if (GameSession.IsGuest)
                UIFactory.Button(_page, "Login", "LOG IN / SIGN UP", new Color(.75f, .55f, .1f), new Vector2(.5f, 0), new Vector2(1000, 140), new Vector2(0, 120), ShowLogin, 46);
            else
                UIFactory.Button(_page, "Logout", "Log out", new Color(.2f, .2f, .28f), new Vector2(.5f, 0), new Vector2(400, 110), new Vector2(0, 120), () =>
                {
                    SupabaseClient.I.Logout(); GameSession.Profile = Profile.Guest(); RefreshTop(); ShowMain();
                }, 36);
        }

        // ---------------- quick match ----------------
        void ShowQuick()
        {
            Clear();
            UIFactory.Label(UIFactory.Box("H", _page, new Vector2(.5f, 1), new Vector2(1000, 100), new Vector2(0, -10)), "QUICK MATCH", 60, UIFactory.Gold);
            UIFactory.Label(UIFactory.Box("F", _page, new Vector2(.5f, 1), new Vector2(1000, 70), new Vector2(0, -130)), "Format", 40, UIFactory.Muted);
            int[] overs = { 2, 5, 10 };
            var oBtns = new List<Button>();
            for (int i = 0; i < 3; i++)
            {
                int ov = overs[i];
                oBtns.Add(UIFactory.Button(_page, "O" + ov, ov + " OVERS", UIFactory.NavyLight, new Vector2(.5f, 1), new Vector2(310, 130), new Vector2(-330 + i * 330, -210), null, 40));
            }
            UIFactory.Label(UIFactory.Box("D", _page, new Vector2(.5f, 1), new Vector2(1000, 70), new Vector2(0, -380)), "Opponent", 40, UIFactory.Muted);
            var dBtns = new List<Button>();
            string[] dn = { "EASY", "NORMAL", "HARD" };
            for (int i = 0; i < 3; i++) dBtns.Add(UIFactory.Button(_page, "D" + i, dn[i], UIFactory.NavyLight, new Vector2(.5f, 1), new Vector2(310, 130), new Vector2(-330 + i * 330, -460), null, 40));
            void Paint()
            {
                for (int i = 0; i < 3; i++) oBtns[i].targetGraphic.color = overs[i] == _overs ? UIFactory.Blue : UIFactory.NavyLight;
                for (int i = 0; i < 3; i++) dBtns[i].targetGraphic.color = (int)_diff == i ? UIFactory.Blue : UIFactory.NavyLight;
            }
            for (int i = 0; i < 3; i++) { int k = i; oBtns[i].onClick.AddListener(() => { _overs = overs[k]; Paint(); }); dBtns[i].onClick.AddListener(() => { _diff = (Difficulty)k; Paint(); }); }
            Paint();
            UIFactory.Button(_page, "Go", "PLAY", UIFactory.Green, new Vector2(.5f, 1), new Vector2(1000, 180), new Vector2(0, -660), () => Play("quick", GameData.Stadiums[0].Id, _overs), 60);
            UIFactory.Button(_page, "Back", "← BACK", new Color(.2f, .2f, .28f), new Vector2(.5f, 0), new Vector2(400, 110), new Vector2(0, 120), ShowMain, 36);
        }

        // ---------------- tours ----------------
        void ShowTours()
        {
            Clear();
            UIFactory.Label(UIFactory.Box("H", _page, new Vector2(.5f, 1), new Vector2(1000, 100), new Vector2(0, -10)), "STADIUM TOURS", 60, UIFactory.Gold);
            var p = GameSession.Profile;
            for (int i = 0; i < GameData.Stadiums.Count; i++)
            {
                var s = GameData.Stadiums[i];
                bool locked = !GameSession.IsGuest && p.Level < s.Unlock;
                p.Tours.TryGetValue(s.Id, out int wins);
                int row = i / 2, col = i % 2;
                var b = UIFactory.Button(_page, "T" + s.Id, "", locked ? new Color(.15f, .15f, .2f) : MaterialLibraryHex(s.C1) * 0.8f,
                    new Vector2(.5f, 1), new Vector2(490, 230), new Vector2(col == 0 ? -255 : 255, -130 - row * 250),
                    () => { if (locked) Toast($"Unlocks at level {s.Unlock}"); else Play("tour", s.Id, s.Overs); }, 30);
                var t = b.GetComponentInChildren<Text>();
                t.alignment = TextAnchor.MiddleCenter;
                t.text = $"<b>{s.City}</b>\n{s.Team}\n{(locked ? "LOCKED · Level " + s.Unlock : $"{s.Overs} ov · fee {s.Fee} · win {s.Reward}")}\n{(wins > 0 ? $"★ {Mathf.Min(wins, 3)}/3" : "")}";
            }
            UIFactory.Button(_page, "Back", "← BACK", new Color(.2f, .2f, .28f), new Vector2(.5f, 0), new Vector2(400, 110), new Vector2(0, 40), ShowMain, 36);
        }

        static Color MaterialLibraryHex(string hex) => ColorUtility.TryParseHtmlString(hex, out var c) ? c : Color.gray;

        // ---------------- login ----------------
        void ShowLogin()
        {
            Clear();
            UIFactory.Label(UIFactory.Box("H", _page, new Vector2(.5f, 1), new Vector2(1000, 100), new Vector2(0, -40)), "YOUR KINGS ACCOUNT", 56, UIFactory.Gold);
            UIFactory.Label(UIFactory.Box("S", _page, new Vector2(.5f, 1), new Vector2(1000, 120), new Vector2(0, -150)), "Same account as the web game. First login imports\nyour data once; Phase 2 progress is separate.", 34, UIFactory.Muted, TextAnchor.MiddleCenter, FontStyle.Normal);
            _user = UIFactory.Input(_page, "User", "Username", new Vector2(.5f, 1), new Vector2(900, 130), new Vector2(0, -320));
            _pass = UIFactory.Input(_page, "Pass", "Password", new Vector2(.5f, 1), new Vector2(900, 130), new Vector2(0, -480), true);
            UIFactory.Button(_page, "LoginBtn", "LOG IN", UIFactory.Green, new Vector2(.5f, 1), new Vector2(900, 150), new Vector2(0, -660), () => Auth(false), 50);
            UIFactory.Button(_page, "SignupBtn", "CREATE ACCOUNT", UIFactory.Blue, new Vector2(.5f, 1), new Vector2(900, 150), new Vector2(0, -830), () => Auth(true), 46);
            UIFactory.Button(_page, "Back", "← BACK", new Color(.2f, .2f, .28f), new Vector2(.5f, 0), new Vector2(400, 110), new Vector2(0, 120), ShowMain, 36);
        }

        void Auth(bool signup)
        {
            if (_busy) return;
            string u = _user.text.Trim(), pw = _pass.text;
            if (u.Length < 3 || u.Length > 16) { Toast("Username: 3–16 letters, numbers or _"); return; }
            if (pw.Length < 6) { Toast(KocApi.ErrorText("weak_password")); return; }
            _busy = true; Toast(signup ? "Creating account…" : "Logging in…");
            System.Action<ApiResult> after = r =>
            {
                if (!r.Ok) { _busy = false; Toast(KocApi.ErrorText(r.Error)); return; }
                ServerApi.RefreshProfile(pr =>
                {
                    _busy = false;
                    if (!pr.Ok) { Toast(KocApi.ErrorText(pr.Error)); return; }
                    RefreshTop(); ShowMain(); EnsureSocialConnection(); Toast($"Welcome, {GameSession.Profile.Username}!");
                });
            };
            if (signup) SupabaseClient.I.Signup(u, pw, "IN", after);
            else SupabaseClient.I.Login(u, pw, after);
        }

        // ---------------- start a match ----------------
        void Play(string mode, string stadium, int overs)
        {
            if (_busy) return;
            var req = new MatchRequest { Mode = mode, StadiumId = stadium, Overs = overs, Difficulty = _diff };
            GameSession.NextMatch = req;
            if (GameSession.IsGuest) { SceneFlow.Match(); return; }
            _busy = true;
            req.Online = true;
            SceneFlow.Match();
        }
    }
}
