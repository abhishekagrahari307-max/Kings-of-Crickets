// Kings of Cricket — match HUD (portrait): scoreboard, 6-ball dots, vertical timing bar synced to the ball,
// footwork slider, shot-angle readout, 7 shot buttons + power, and the bowling panel
// (pitch map for line/length, pace, 8 deliveries, field setting). Built at runtime; listeners are attached
// only after each control exists (fixes the null-reference in the original HUD script).
using System;
using System.Collections.Generic;
using KingsOfCricket.Rules;
using KingsOfCricket.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace KingsOfCricket.UI
{
    /// <summary>One of the 8 delivery presets shown to the user.</summary>
    public struct DeliveryPreset
    {
        public string Label; public Variation Variation; public Length? ForceLength; public Pace? ForcePace; public bool Spin;
        public static readonly DeliveryPreset[] All =
        {
            new DeliveryPreset { Label = "Stock", Variation = Variation.Stock },
            new DeliveryPreset { Label = "Slower", Variation = Variation.Slower },
            new DeliveryPreset { Label = "Swing", Variation = Variation.Swing },
            new DeliveryPreset { Label = "Yorker", Variation = Variation.Stock, ForceLength = Length.Yorker, ForcePace = Pace.Fast },
            new DeliveryPreset { Label = "Bouncer", Variation = Variation.Stock, ForceLength = Length.Bouncer, ForcePace = Pace.Fast },
            new DeliveryPreset { Label = "Off Spin", Variation = Variation.OffSpin, Spin = true },
            new DeliveryPreset { Label = "Leg Spin", Variation = Variation.LegSpin, Spin = true },
            new DeliveryPreset { Label = "Arm Ball", Variation = Variation.Arm, Spin = true },
        };
    }

    public sealed class BowlSelection
    {
        public Line Line = Line.Off; public Length Length = Length.Good; public Pace Pace = Pace.Fast;
        public int Preset; public FieldSetting Field = FieldSetting.Balanced;
        public Variation Variation => DeliveryPreset.All[Preset].Variation;
        public Length EffectiveLength => DeliveryPreset.All[Preset].ForceLength ?? Length;
        public Pace EffectivePace => DeliveryPreset.All[Preset].ForcePace ?? Pace;
    }

    public sealed class MatchHUDController : MonoBehaviour
    {
        public event Action<Shot> ShotPressed;
        public event Action<BowlSelection> BowlPressed;
        public event Action<FieldSetting> FieldChanged;
        public event Action ContinuePressed, ReplayPressed, QuitPressed;

        public bool PowerOn { get; private set; }
        public bool FrontFoot => _foot == null || _foot.value >= 0.5f;
        public float ShotAngleOffset => _angle == null ? 0 : (_angle.value - 0.5f) * 60f;   // -30..+30 degrees
        public readonly BowlSelection Bowl = new BowlSelection();

        Canvas _canvas;
        Text _score, _overs, _info, _batters, _bowler, _banner, _timingLabel, _angleText, _footText, _bowlHint, _endTitle, _endBody;
        readonly List<Image> _dots = new List<Image>();
        readonly List<Text> _dotText = new List<Text>();
        RectTransform _timingBar, _timingNeedle, _batPanel, _bowlPanel, _endPanel, _pitchMap, _aim;
        readonly List<RectTransform> _zones = new List<RectTransform>();
        Slider _foot, _angle;
        Button _power, _fieldBtn, _bowlBtn, _replayBtn;
        readonly List<Button> _shotButtons = new List<Button>(), _paceButtons = new List<Button>(), _presetButtons = new List<Button>();
        float _bannerT;
        const float MeterMax = 1.25f;

        public void Build()
        {
            _canvas = UIFactory.Canvas("MatchHUD");
            var root = _canvas.transform;

            // ---------- scoreboard ----------
            var board = UIFactory.Box("Scoreboard", root, new Vector2(.5f, 1f), new Vector2(1040, 250), new Vector2(0, -24));
            UIFactory.Panel(board, UIFactory.Navy);
            _score = UIFactory.Label(UIFactory.Box("Score", board, new Vector2(0, 1), new Vector2(520, 110), new Vector2(30, -10)), "0/0", 84, UIFactory.TextC, TextAnchor.MiddleLeft);
            _overs = UIFactory.Label(UIFactory.Box("Overs", board, new Vector2(0, 1), new Vector2(300, 60), new Vector2(34, -112)), "0.0 ov", 38, UIFactory.Gold, TextAnchor.MiddleLeft);
            _info = UIFactory.Label(UIFactory.Box("Info", board, new Vector2(1, 1), new Vector2(480, 110), new Vector2(-30, -10)), "", 36, UIFactory.Muted, TextAnchor.MiddleRight, FontStyle.Normal);
            _batters = UIFactory.Label(UIFactory.Box("Batters", board, new Vector2(0, 0), new Vector2(620, 70), new Vector2(30, 6)), "", 32, UIFactory.TextC, TextAnchor.MiddleLeft, FontStyle.Normal);
            _bowler = UIFactory.Label(UIFactory.Box("Bowler", board, new Vector2(1, 0), new Vector2(380, 70), new Vector2(-30, 6)), "", 32, UIFactory.TextC, TextAnchor.MiddleRight, FontStyle.Normal);

            // ---------- this over: 6 ball dots ----------
            var dots = UIFactory.Box("OverDots", root, new Vector2(.5f, 1f), new Vector2(620, 80), new Vector2(0, -284));
            UIFactory.Panel(dots, new Color(0, 0, 0, .35f));
            for (int i = 0; i < 6; i++)
            {
                var d = UIFactory.Dot(dots, "Ball" + i, new Vector2(0, .5f), 64, new Vector2(24 + i * 98, 0), new Color(1, 1, 1, .15f));
                _dots.Add(d);
                _dotText.Add(UIFactory.Label(d.transform, "", 30, Color.white));
            }

            // ---------- result banner ----------
            var bannerRt = UIFactory.Box("Banner", root, new Vector2(.5f, .62f), new Vector2(1000, 200), Vector2.zero);
            _banner = UIFactory.Label(bannerRt, "", 120, UIFactory.Gold);
            _banner.GetComponent<Shadow>().effectDistance = new Vector2(5, -5);

            // ---------- vertical timing bar (right edge) ----------
            _timingBar = UIFactory.Box("TimingBar", root, new Vector2(1, .5f), new Vector2(64, 760), new Vector2(-28, 80));
            UIFactory.Panel(_timingBar, new Color(0, 0, 0, .55f));
            Color[] zc = { UIFactory.Red, new Color(1f, .55f, .2f), new Color(.95f, .85f, .3f), UIFactory.Green, new Color(.95f, .85f, .3f), new Color(1f, .55f, .2f), UIFactory.Red };
            for (int i = 0; i < 7; i++)
            {
                var z = UIFactory.Rect("Zone" + i, _timingBar, new Vector2(0, 0), new Vector2(1, 0), new Vector2(10, 0), new Vector2(-10, 0));
                var img = z.gameObject.AddComponent<Image>(); img.color = new Color(zc[i].r, zc[i].g, zc[i].b, .8f); img.raycastTarget = false;
                _zones.Add(z);
            }
            _timingNeedle = UIFactory.Box("Needle", _timingBar, new Vector2(.5f, 0), new Vector2(92, 14), Vector2.zero);
            _timingNeedle.pivot = new Vector2(.5f, .5f);
            UIFactory.Panel(_timingNeedle, Color.white);
            _timingLabel = UIFactory.Label(UIFactory.Box("TimingLabel", root, new Vector2(.5f, .5f), new Vector2(900, 100), new Vector2(0, 160)), "", 64, Color.white);

            // ---------- batting controls ----------
            _batPanel = UIFactory.Rect("BattingPanel", root, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 640));
            string[] shotLabels = { "DEFEND", "STRAIGHT", "COVER", "PULL", "HOOK", "SWEEP", "LOFT" };
            for (int i = 0; i < 7; i++)
            {
                int row = i < 4 ? 1 : 0, col = i < 4 ? i : i - 4;
                float w = 240, gap = 18;
                float x = row == 1 ? 30 + col * (w + gap) : 30 + col * (w + gap) + (w + gap) * 0.5f;
                var shot = (Shot)i;
                var b = UIFactory.Button(_batPanel, "Shot" + i, shotLabels[i], i == 6 ? new Color(.75f, .22f, .3f) : UIFactory.NavyLight,
                    new Vector2(0, 0), new Vector2(w, 130), new Vector2(x, 40 + row * 150), () => ShotPressed?.Invoke(shot), 38);
                _shotButtons.Add(b);
            }
            _power = UIFactory.Button(_batPanel, "Power", "POWER: OFF", new Color(.3f, .3f, .4f), new Vector2(1, 0), new Vector2(220, 130), new Vector2(-30, 40), TogglePower, 34);
            _foot = UIFactory.Slider(_batPanel, "Footwork", new Vector2(0, 0), new Vector2(560, 60), new Vector2(30, 360), false);
            _footText = UIFactory.Label(UIFactory.Box("FootText", _batPanel, new Vector2(0, 0), new Vector2(560, 50), new Vector2(30, 430)), "FOOTWORK: FRONT", 32, UIFactory.Muted);
            _foot.value = 1f;
            if (_foot != null) _foot.onValueChanged.AddListener(v => _footText.text = v >= .5f ? "FOOTWORK: FRONT" : "FOOTWORK: BACK");
            _angle = UIFactory.Slider(_batPanel, "Angle", new Vector2(1, 0), new Vector2(420, 60), new Vector2(-30, 360), false);
            _angleText = UIFactory.Label(UIFactory.Box("AngleText", _batPanel, new Vector2(1, 0), new Vector2(420, 50), new Vector2(-30, 430)), "ANGLE: 0°", 32, UIFactory.Muted);
            if (_angle != null) _angle.onValueChanged.AddListener(_ => UpdateAngleText());

            // ---------- bowling controls ----------
            _bowlPanel = UIFactory.Rect("BowlingPanel", root, new Vector2(0, 0), new Vector2(1, 0), Vector2.zero, new Vector2(0, 900));
            _pitchMap = UIFactory.Box("PitchMap", _bowlPanel, new Vector2(0, 0), new Vector2(330, 620), new Vector2(30, 40));
            UIFactory.Panel(_pitchMap, new Color(.78f, .68f, .48f, .95f));
            string[] lens = { "YORKER", "FULL", "GOOD", "SHORT", "BOUNCER" };
            for (int i = 0; i < 5; i++)
            {
                // yorker band at the top (batter's end is far away in the bowling camera)
                var band = UIFactory.Rect("Len" + i, _pitchMap, new Vector2(0, (4 - i) / 5f), new Vector2(1, (5 - i) / 5f), new Vector2(4, 2), new Vector2(-4, -2));
                var img = band.gameObject.AddComponent<Image>(); img.color = new Color(0, 0, 0, i % 2 == 0 ? .06f : .14f); img.raycastTarget = false;
                UIFactory.Label(band, lens[i], 22, new Color(0, 0, 0, .55f));
            }
            _aim = UIFactory.Box("Aim", _pitchMap, new Vector2(0, 0), new Vector2(54, 54), Vector2.zero);
            _aim.pivot = new Vector2(.5f, .5f);
            var aimImg = _aim.gameObject.AddComponent<Image>(); aimImg.sprite = UIFactory.Circle; aimImg.color = new Color(1f, .85f, .1f); aimImg.raycastTarget = false;
            var picker = _pitchMap.gameObject.AddComponent<PitchMapPicker>();
            picker.Changed += (u, v) => SetAim(u, v);
            SetAim(0.2f, 0.5f); // off stump, good length

            string[] paces = { "SLOW", "MEDIUM", "FAST" };
            for (int i = 0; i < 3; i++)
            {
                int pi = i;
                _paceButtons.Add(UIFactory.Button(_bowlPanel, "Pace" + i, paces[i], UIFactory.NavyLight, new Vector2(0, 0), new Vector2(205, 100), new Vector2(390 + i * 220, 560), () => { Bowl.Pace = (Pace)pi; RefreshBowlButtons(); }, 32));
            }
            for (int i = 0; i < 8; i++)
            {
                int pi = i; int row = i / 3, col = i % 3;
                _presetButtons.Add(UIFactory.Button(_bowlPanel, "Delivery" + i, DeliveryPreset.All[i].Label, UIFactory.NavyLight, new Vector2(0, 0), new Vector2(205, 100), new Vector2(390 + col * 220, 440 - row * 115), () => { Bowl.Preset = pi; RefreshBowlButtons(); }, 30));
            }
            _fieldBtn = UIFactory.Button(_bowlPanel, "Field", "FIELD: BALANCED", UIFactory.NavyLight, new Vector2(0, 0), new Vector2(425, 100), new Vector2(610, 210 - 115), CycleField, 30);
            _bowlBtn = UIFactory.Button(_bowlPanel, "BowlBtn", "BOWL", UIFactory.Green, new Vector2(1, 0), new Vector2(330, 130), new Vector2(-30, 40), () => BowlPressed?.Invoke(Bowl), 50);
            _bowlHint = UIFactory.Label(UIFactory.Box("BowlHint", _bowlPanel, new Vector2(0, 0), new Vector2(640, 60), new Vector2(390, 660)), "Tap the pitch map to aim", 30, UIFactory.Muted);

            // ---------- replay ----------
            _replayBtn = UIFactory.Button(root, "Replay", "REPLAY", new Color(0, 0, 0, .5f), new Vector2(0, .5f), new Vector2(200, 90), new Vector2(24, 160), () => ReplayPressed?.Invoke(), 30);
            _replayBtn.gameObject.SetActive(false);
            UIFactory.Button(root, "Quit", "X", new Color(0, 0, 0, .5f), new Vector2(0, 1), new Vector2(90, 90), new Vector2(20, -290), () => QuitPressed?.Invoke(), 40);

            // ---------- innings break / result ----------
            _endPanel = UIFactory.Box("EndPanel", root, new Vector2(.5f, .5f), new Vector2(940, 900), Vector2.zero);
            UIFactory.Panel(_endPanel, new Color(.04f, .06f, .14f, .97f));
            _endTitle = UIFactory.Label(UIFactory.Box("Title", _endPanel, new Vector2(.5f, 1), new Vector2(880, 160), new Vector2(0, -30)), "", 76, UIFactory.Gold);
            _endBody = UIFactory.Label(UIFactory.Box("Body", _endPanel, new Vector2(.5f, .5f), new Vector2(860, 520), new Vector2(0, 20)), "", 40, UIFactory.TextC, TextAnchor.UpperCenter, FontStyle.Normal);
            UIFactory.Button(_endPanel, "Continue", "CONTINUE", UIFactory.Green, new Vector2(.5f, 0), new Vector2(520, 130), new Vector2(0, 40), () => ContinuePressed?.Invoke(), 46);
            _endBody.supportRichText = false;
            _endPanel.gameObject.SetActive(false);

            RefreshBowlButtons();
            ShowBatting(false); ShowBowling(false); ShowMeter(false);
        }

        // ---------------- controls state ----------------
        public void ShowBatting(bool on) { if (_batPanel != null) _batPanel.gameObject.SetActive(on); }
        public void ShowBowling(bool on) { if (_bowlPanel != null) _bowlPanel.gameObject.SetActive(on); }
        public void SetShotsInteractable(bool on) { foreach (var b in _shotButtons) b.interactable = on; }
        public void SetBowlInteractable(bool on) { if (_bowlBtn != null) _bowlBtn.interactable = on; }
        public void ShowReplay(bool on) { if (_replayBtn != null) _replayBtn.gameObject.SetActive(on); }

        public void ConfigureBowler(bool spinner)
        {
            for (int i = 0; i < _presetButtons.Count; i++) _presetButtons[i].gameObject.SetActive(DeliveryPreset.All[i].Spin == spinner);
            foreach (var b in _paceButtons) b.gameObject.SetActive(!spinner);
            if (DeliveryPreset.All[Bowl.Preset].Spin != spinner) Bowl.Preset = spinner ? 5 : 0;
            RefreshBowlButtons();
        }

        void TogglePower()
        {
            PowerOn = !PowerOn;
            UIFactory.SetButtonText(_power, PowerOn ? "POWER: ON" : "POWER: OFF");
            _power.targetGraphic.color = PowerOn ? new Color(.9f, .45f, .1f) : new Color(.3f, .3f, .4f);
        }

        void CycleField()
        {
            Bowl.Field = (FieldSetting)(((int)Bowl.Field + 1) % 3);
            UIFactory.SetButtonText(_fieldBtn, "FIELD: " + Ids.Id(Bowl.Field).ToUpperInvariant());
            FieldChanged?.Invoke(Bowl.Field);
        }

        void SetAim(float u, float v)
        {
            // u: 0..1 across (left = off side in the bowling camera), v: 0..1 up the map (1 = batter's end)
            Bowl.Line = u < 0.36f ? Line.Off : u < 0.64f ? Line.Middle : Line.Leg;
            int band = Mathf.Clamp((int)(v * 5f), 0, 4);
            Bowl.Length = (Length)(4 - band);
            float lu = Bowl.Line == Line.Off ? 0.2f : Bowl.Line == Line.Middle ? 0.5f : 0.8f;
            if (_aim != null) _aim.anchoredPosition = new Vector2(lu * 330f, (band + .5f) / 5f * 620f);
            RefreshBowlButtons();
        }

        void RefreshBowlButtons()
        {
            for (int i = 0; i < _paceButtons.Count; i++) _paceButtons[i].targetGraphic.color = (int)Bowl.Pace == i ? UIFactory.Blue : UIFactory.NavyLight;
            for (int i = 0; i < _presetButtons.Count; i++) _presetButtons[i].targetGraphic.color = Bowl.Preset == i ? UIFactory.Blue : UIFactory.NavyLight;
            if (_bowlHint != null)
                _bowlHint.text = $"{Ids.Id(Bowl.Line).ToUpperInvariant()} · {Ids.Id(Bowl.EffectiveLength).ToUpperInvariant()} · {DeliveryPreset.All[Bowl.Preset].Label}";
        }

        void UpdateAngleText()
        {
            float a = ShotAngleOffset;
            _angleText.text = Mathf.Abs(a) < 2f ? "ANGLE: 0°" : $"ANGLE: {Mathf.Abs(a):0}° {(a > 0 ? "OFF" : "LEG")}";
        }

        // ---------------- timing meter ----------------
        public void ShowMeter(bool on) { if (_timingBar != null) _timingBar.gameObject.SetActive(on); if (!on && _timingLabel != null) _timingLabel.text = ""; }

        public void SetTimingWindows(CricketRules.TimingWindows w)
        {
            float[] edges = { 0, (float)w.VeryEarly, (float)w.Early, (float)w.PerfectStart, (float)w.PerfectEnd, (float)w.Late, (float)w.VeryLate, MeterMax };
            float h = _timingBar.rect.height > 1 ? _timingBar.rect.height : 760f;
            for (int i = 0; i < 7; i++)
            {
                // zones are anchored to the bar's bottom edge: offsets are heights from the bottom
                _zones[i].offsetMin = new Vector2(10, edges[i] / MeterMax * h);
                _zones[i].offsetMax = new Vector2(-10, edges[i + 1] / MeterMax * h);
            }
        }

        /// <summary>p = ball progress (BallPhysicsController.Progress). 1.0 = ball at the bat.</summary>
        public void SetTimingProgress(float p)
        {
            float h = _timingBar.rect.height > 1 ? _timingBar.rect.height : 760f;
            _timingNeedle.anchoredPosition = new Vector2(0, Mathf.Clamp(p, 0, MeterMax) / MeterMax * h);
        }

        public void ShowTiming(Timing t)
        {
            _timingLabel.text = Ids.TimingLabels[(int)t];
            _timingLabel.color = t == Timing.Perfect ? UIFactory.Green : t == Timing.Good ? new Color(.95f, .85f, .3f) : t == Timing.Leave ? UIFactory.Muted : UIFactory.Red;
        }

        // ---------------- score ----------------
        public void SetScore(MatchEngine e)
        {
            var c = e.Cur;
            _score.text = $"{c.Bat.Short ?? c.Bat.Name} {c.Score}/{c.Wkts}";
            _overs.text = $"{c.Balls / 6}.{c.Balls % 6} / {e.Cfg.Overs} ov";
            if (e.Target > 0)
            {
                int need = Math.Max(0, e.Target - c.Score);
                _info.text = $"Target {e.Target}\nNeed {need} off {e.BallsLeft}";
            }
            else _info.text = $"Innings {e.InningsNo}\nRR {(c.Balls > 0 ? c.Score * 6f / c.Balls : 0):0.00}";
            _batters.text = $"★ {Short(e.Striker.P.Name)} {e.Striker.Runs}({e.Striker.Balls})   {Short(e.NonStriker.P.Name)} {e.NonStriker.Runs}({e.NonStriker.Balls})";
            c.Bowling.TryGetValue(e.Bowler.Key, out var bl);
            _bowler.text = $"{Short(e.Bowler.Name)} {(bl != null ? bl.Wkts : 0)}-{(bl != null ? bl.Runs : 0)}";
            for (int i = 0; i < 6; i++)
            {
                // show the last up-to-6 entries of this over (extras included)
                int start = Math.Max(0, c.ThisOver.Count - 6);
                string s = start + i < c.ThisOver.Count ? c.ThisOver[start + i] : "";
                _dotText[i].text = s;
                _dots[i].color = s == "" ? new Color(1, 1, 1, .15f) : s == "W" ? UIFactory.Red : s == "4" ? UIFactory.Blue : s == "6" ? new Color(.6f, .3f, .9f) : s == "wd" || s == "nb" ? new Color(.9f, .6f, .1f) : new Color(.25f, .3f, .45f);
            }
        }

        // Canonical server snapshots drive the online scoreboard; never run a local reward simulation.
        public void SetServerScore(Dictionary<string, object> snapshot, int mySide)
        {
            int balls = snapshot.Int("balls"), score = snapshot.Int("score"), target = snapshot.Int("target"), overs = snapshot.Int("overs", 2);
            _score.text = (snapshot.Int("batSide") == mySide ? "YOU " : "OPP ") + score + "/" + snapshot.Int("wkts");
            _overs.text = $"{balls / 6}.{balls % 6} / {overs} ov";
            _info.text = target > 0 ? $"Target {target}\nNeed {Math.Max(0, target - score)} off {Math.Max(0, overs * 6 - balls)}" : "Innings " + snapshot.Int("innings");
            var striker = snapshot.Obj("striker"); var non = snapshot.Obj("nonStriker");
            _batters.text = Short(striker.Str("name")) + " " + striker.Int("runs") + "(" + striker.Int("balls") + ")  " + Short(non.Str("name"));
            _bowler.text = Short(snapshot.Obj("bowler").Str("name"));
            _batters.supportRichText = false; _bowler.supportRichText = false;
            var dots = snapshot.Arr("thisOver") ?? new List<object>();
            for (int i = 0; i < 6; i++)
            {
                int index = Math.Max(0, dots.Count - 6) + i;
                string dot = index < dots.Count ? dots[index].ToString() : "";
                _dotText[i].text = dot;
                _dots[i].color = dot == "W" ? UIFactory.Red : dot == "4" || dot == "6" ? UIFactory.Blue : UIFactory.NavyLight;
            }
        }

        static string Short(string n) { if (string.IsNullOrEmpty(n)) return ""; var p = n.Split(' '); return p.Length > 1 ? p[p.Length - 1] : n; }

        public void ShowBanner(string text, Color c, float seconds = 1.4f) { _banner.text = text; _banner.color = c; _bannerT = seconds; _banner.transform.localScale = Vector3.one * 1.4f; }

        public void ShowEnd(string title, string body)
        {
            _endTitle.text = title; _endBody.text = body;
            _endPanel.gameObject.SetActive(true);
        }
        public void HideEnd() { if (_endPanel != null) _endPanel.gameObject.SetActive(false); }

        void Update()
        {
            if (_banner == null) return;
            if (_bannerT > 0)
            {
                _bannerT -= Time.unscaledDeltaTime;
                _banner.transform.localScale = Vector3.Lerp(_banner.transform.localScale, Vector3.one, Time.unscaledDeltaTime * 10f);
                if (_bannerT <= 0) _banner.text = "";
            }
        }
    }

    /// <summary>Tap/drag on the mini pitch to choose line and length (works with either input backend via EventSystem).</summary>
    public sealed class PitchMapPicker : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        public event Action<float, float> Changed;
        public void OnPointerDown(PointerEventData e) => Pick(e);
        public void OnDrag(PointerEventData e) => Pick(e);
        void Pick(PointerEventData e)
        {
            var rt = (RectTransform)transform;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, e.position, e.pressEventCamera, out var local)) return;
            var r = rt.rect;
            Changed?.Invoke(Mathf.Clamp01((local.x - r.xMin) / r.width), Mathf.Clamp01((local.y - r.yMin) / r.height));
        }
    }
}
