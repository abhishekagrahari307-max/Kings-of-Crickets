// Kings of Cricket — runs a full 3D match. All cricket decisions come from the shared rules port
// (CricketRules + MatchEngine, verified bit-for-bit against Phase 1); this class only sequences presentation:
// run-up → ball flight (meter synced to the ball) → shot/outcome → fielders/camera → scoreboard → next ball.
// Uses real card ratings for both XIs. Signed-in online games are delegated to ServerMatchController.
// This local simulation never submits rewards. Playing the 03_Match scene directly uses the Step 1 test defaults:
// 1 over, 2 wickets, the user bowls first.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using KingsOfCricket.Core;
using KingsOfCricket.Networking;
using KingsOfCricket.Rules;
using KingsOfCricket.UI;
using KingsOfCricket.World;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public sealed class MatchManager : MonoBehaviour
    {
        [Header("Step 1 test defaults (used when 03_Match is played directly)")]
        public int TestOvers = 1;
        public int TestMaxWickets = 2;
        public bool TestUserBowlsFirst = true;
        public string TestStadium = "mumbai";
        public Difficulty TestDifficulty = Difficulty.Normal;

        [Header("Optional scene references (created at runtime when empty)")]
        public BallPhysicsController Ball;
        public MatchCameraController Cam;

        StadiumBuilder _stadium;
        FieldingController _field;
        BowlingController _bowling;
        BattingController _batting;
        MatchHUDController _hud;
        SfxPlayer _sfx;
        MatchEngine _engine;
        readonly MatchStateMachine _fsm = new MatchStateMachine();
        MatchRequest _req;
        bool _fromHome;

        IRng _rng;                       // outcome randomness (Mulberry32, seeded per match → reproducible)
        System.Random _vis;              // presentation-only randomness (never affects results)
        uint _seed;

        // per-ball state
        bool _userBowlPressed, _continuePressed;
        Shot? _pendingShot;
        Delivery _lastBall; BallOutcome _lastOutcome; Shot _lastShot; Timing _lastTiming; bool _hasReplay, _replaying;

        void Awake()
        {
            if (!GameData.Loaded)
            {
                var ta = Resources.Load<TextAsset>("Data/gamedata");
                if (ta != null) GameData.Load(ta.text);
                else Debug.LogError("Resources/Data/gamedata.json missing — run tools/export_data.js");
            }
            Application.targetFrameRate = GameConstants.TargetFps;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        void Start()
        {
            _fromHome = GameSession.Profile != null;
            _req = _fromHome ? GameSession.NextMatch : new MatchRequest { Mode = "quick", StadiumId = TestStadium, Overs = TestOvers, Difficulty = TestDifficulty };
            if (_req.Online)
            {
                gameObject.AddComponent<ServerMatchController>();
                enabled = false;
                return;
            }
            _seed = (uint)System.DateTime.UtcNow.Ticks ^ 0x9E3779B9u;
            _rng = new Mulberry32(_seed);
            _vis = new System.Random((int)_seed);
            BuildWorld();
            BuildMatch();
            StartCoroutine(MatchLoop());
        }

        // ---------------- setup ----------------
        void BuildWorld()
        {
            var def = GameData.Stadium(_req.StadiumId);
            var stadiumGo = GameObject.Find("Stadium");
            if (stadiumGo == null) stadiumGo = new GameObject("Stadium");
            // note: never use ?? with GetComponent — Unity returns a "fake null" in the editor
            if (!stadiumGo.TryGetComponent(out _stadium)) _stadium = stadiumGo.AddComponent<StadiumBuilder>();
            if (Camera.main == null) { var c = new GameObject("Main Camera"); c.tag = "MainCamera"; c.AddComponent<Camera>(); }
            _stadium.Build(def);

            // remove Step-1 placeholder geometry if the scene still has it (the builder makes the real pitch)
            foreach (var n in new[] { "Pitch_Placeholder", "Stumps_Striker", "Stumps_Bowler", "PitchMarker_Placeholder" })
            { var g = GameObject.Find(n); if (g != null) Destroy(g); }

            if (Ball == null) Ball = FindFirstObjectByType<BallPhysicsController>();
            if (Ball == null)
            {
                var b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                b.name = "Ball";
                b.transform.localScale = Vector3.one * 0.075f;
                Destroy(b.GetComponent<Collider>());
                b.AddComponent<Rigidbody>();
                Ball = b.AddComponent<BallPhysicsController>();
            }
            Ball.GetComponent<MeshRenderer>().sharedMaterial = MaterialLibrary.Solid(new Color(.78f, .08f, .1f), .7f);
            Ball.Hide();

            if (Cam == null && !Camera.main.TryGetComponent(out Cam)) Cam = Camera.main.gameObject.AddComponent<MatchCameraController>();
            Cam.Ball = Ball.transform;

            var fieldGo = new GameObject("Players");
            _field = fieldGo.AddComponent<FieldingController>();
            _bowling = gameObject.AddComponent<BowlingController>();
            _bowling.enabled = false;
            _bowling.Ball = Ball; _bowling.PitchMarker = _stadium.PitchMarker; _bowling.Field = _field;
            _bowling.enabled = true; // OnEnable subscribes to Ball.Bounced now that Ball is set
            _batting = gameObject.AddComponent<BattingController>();
            _batting.Ball = Ball; _batting.Field = _field;
            _sfx = gameObject.AddComponent<SfxPlayer>();

            _hud = gameObject.AddComponent<MatchHUDController>();
            _hud.Build();
            _hud.ShotPressed += s => { if (_engine != null && _engine.UserBatting) _pendingShot = s; };
            _hud.BowlPressed += _ => _userBowlPressed = true;
            _hud.FieldChanged += f => { if (_engine != null && !_engine.UserBatting) _field.ResetPositions(f); };
            _hud.ContinuePressed += () => _continuePressed = true;
            _hud.ReplayPressed += () => { if (_hasReplay && !_replaying) StartCoroutine(Replay()); };
            _hud.QuitPressed += Quit;
        }

        void BuildMatch()
        {
            var def = GameData.Stadium(_req.StadiumId);
            TeamSide user, opp;
            if (GameSession.Profile != null && GameSession.Profile.Cards.Count > 0)
                user = new TeamSide { Name = GameSession.Profile.Username + " XI", Short = Abbrev(GameSession.Profile.Username), Players = Cards.UserTeam(GameSession.Profile.Cards, GameSession.Profile.Lineup) };
            else
                user = new TeamSide { Name = "Kings XI", Short = "KXI", Players = Cards.UserTeam(GameData.Starters.ToDictionary(k => k, k => 1), null) };

            int strength = _req.Difficulty == Difficulty.Easy ? 58 : _req.Difficulty == Difficulty.Hard ? 76 : 66;
            if (_req.Mode == "tour" || _req.Mode == "practice")
            {
                opp = new TeamSide { Name = _req.Mode == "practice" ? "Practice Nets" : def.Team, Short = _req.Mode == "practice" ? "NET" : def.Short, Players = Cards.AiTeam(def.Ai, _vis.Next(1, int.MaxValue)) };
            }
            else
            {
                var others = GameData.Stadiums.Where(s => s.Id != def.Id).ToList();
                var o = others[_vis.Next(others.Count)];
                opp = new TeamSide { Name = o.Team, Short = o.Short, Players = Cards.AiTeam(strength, _vis.Next(1, int.MaxValue)) };
            }

            var cfg = new MatchConfig
            {
                Mode = _req.Mode, StadiumId = def.Id, Overs = Mathf.Max(1, _req.Overs), User = user, Opp = opp,
                UserBatsFirst = _fromHome ? _vis.NextDouble() < 0.5 : !TestUserBowlsFirst,
                BattingOnly = _req.Mode == "practice", Difficulty = _req.Difficulty,
                MaxWicketsOverride = _fromHome ? 0 : TestMaxWickets
            };
            _engine = new MatchEngine(cfg);

            Color userC = new Color(.43f, .16f, .85f), oppC = MaterialLibrary.Hex(_req.Mode == "tour" ? def.C1 : "#0ea5e9", Color.cyan);
            BuildRigs(userC, oppC);
        }

        void BuildRigs(Color userC, Color oppC)
        {
            bool userBat = _engine.UserBatting;
            Color batC = userBat ? userC : oppC, fieldC = userBat ? oppC : userC;
            _field.Build(batC, fieldC, fieldC * 0.8f);
            _field.ResetPositions(userBat ? FieldSetting.Balanced : _hud.Bowl.Field);
        }

        static string Abbrev(string s) => string.IsNullOrEmpty(s) ? "YOU" : s.Substring(0, Mathf.Min(3, s.Length)).ToUpperInvariant();

        // ---------------- match loop ----------------
        IEnumerator MatchLoop()
        {
            _fsm.Go(MatchState.Innings1);
            yield return InningsIntro();
            while (true)
            {
                yield return PlayBall();
                if (_engine.InningsOver)
                {
                    bool done = _engine.EndInnings();
                    if (done) break;
                    _fsm.Go(MatchState.InningsBreak);
                    yield return InningsBreak();
                    _fsm.Go(MatchState.Innings2);
                    var userC = new Color(.43f, .16f, .85f);
                    var def = GameData.Stadium(_req.StadiumId);
                    BuildRigs(userC, MaterialLibrary.Hex(_req.Mode == "tour" ? def.C1 : "#0ea5e9", Color.cyan));
                    yield return InningsIntro();
                }
            }
            _fsm.Go(MatchState.Completed);
            yield return Finish();
        }

        IEnumerator InningsIntro()
        {
            _hud.SetScore(_engine);
            _hud.ShowBatting(false); _hud.ShowBowling(false);
            Cam.SetMode(_engine.UserBatting ? CamMode.Batting : CamMode.Bowling, true);
            string msg = _engine.UserBatting ? "YOU ARE BATTING" : "YOU ARE BOWLING";
            if (_engine.Target > 0) msg += $"\nTarget {_engine.Target}";
            _hud.ShowBanner(msg, UIFactory.Gold, 1.8f);
            _sfx.Crowd(0.6f);
            yield return new WaitForSeconds(1.8f);
        }

        IEnumerator PlayBall()
        {
            while (_replaying) yield return null;
            _field.ResetAll();
            Ball.Hide();
            if (_engine.UserBatting) _hud.ShowReplay(false);   // when bowling, replay stays available until BOWL
            _pendingShot = null; _userBowlPressed = false;
            bool userBat = _engine.UserBatting;
            var bowler = _engine.Bowler;
            bool spinner = bowler.Style == BowlStyle.Spin;
            Delivery d;
            FieldSetting field;

            if (userBat)
            {
                // AI field: same policy as Phase 1 nextBall() (changes at the start of each over)
                if (_engine.Cur.Balls % 6 == 0)
                    _aiField = _engine.Context(FieldSetting.Balanced).LastOvers ? FieldSetting.Defend
                        : _rng.WPick((FieldSetting.Balanced, 60.0), (FieldSetting.Attack, 25.0), (FieldSetting.Defend, 15.0));
                field = _aiField;
                _field.ResetPositions(field);
                var ctx0 = _engine.Context(field, _hud.FrontFoot, _hud.PowerOn);
                d = _bowling.FromAI(ctx0, _rng);
                Cam.SetMode(CamMode.Batting);
                _hud.ShowBowling(false); _hud.ShowBatting(true); _hud.SetShotsInteractable(true);
                _hud.ShowMeter(true); _hud.SetTimingWindows(CricketRules.Windows(ctx0)); _hud.SetTimingProgress(0);
            }
            else
            {
                Cam.SetMode(CamMode.Bowling);
                _hud.ShowBatting(false); _hud.ShowBowling(true); _hud.SetBowlInteractable(true);
                _hud.ConfigureBowler(spinner);
                _hud.ShowMeter(false);
                while (!_userBowlPressed) { _bowling.PreviewAim(_hud.Bowl); yield return null; }
                while (_replaying) yield return null;
                _hud.ShowReplay(false);
                _hud.SetBowlInteractable(false);
                field = _hud.Bowl.Field;
                _field.ResetPositions(field);
                d = _bowling.FromUser(_hud.Bowl, bowler, _rng);
                _hud.ShowBowling(false);
            }

            float dur = (float)(CricketRules.BallDurationMs(d, _engine.Cfg.Difficulty) / 1000.0);
            yield return _bowling.Deliver(d, dur, spinner, () => _batting.Arm());
            _sfx.Whoosh();

            BallOutcome o; Shot shot = Shot.Defend; Timing timing = Timing.Leave;
            if (d.Extra != Extra.None)
            {
                // Phase 1: wides/no-balls are decided at release; the batter has no shot.
                _batting.MarkAutoSwing();
                o = CricketRules.ResolveExtra(d, _rng);
                yield return new WaitForSeconds(dur * 0.9f);
                _hud.ShowBanner(d.Extra == Extra.Wide ? "WIDE" : "NO BALL", new Color(.4f, .65f, 1f));
                Ball.ContinuePast(_field.Keeper.transform.position + Vector3.up * 0.6f, 0.4f);
                if (d.Extra == Extra.NoBall && o.Runs > 0) yield return RunBetweenWickets(o.Runs);
            }
            else if (userBat)
            {
                // wait for the user's tap or the auto-leave; the meter follows the real ball progress
                var ctx = _engine.Context(field, _hud.FrontFoot, _hud.PowerOn);
                bool decided = false;
                while (!decided)
                {
                    _hud.SetTimingProgress(_batting.Progress);
                    if (_pendingShot.HasValue)
                    {
                        ctx = _engine.Context(field, _hud.FrontFoot, _hud.PowerOn);
                        if (_batting.TrySwing(_pendingShot.Value, ctx, out timing)) { shot = _pendingShot.Value; decided = true; }
                        _pendingShot = null;
                    }
                    else if (_batting.ShouldAutoLeave) { _batting.MarkAutoSwing(); timing = Timing.Leave; shot = Shot.Defend; decided = true; }
                    if (!decided) yield return null;
                }
                _hud.SetShotsInteractable(false);
                _hud.ShowTiming(timing);
                // ONE resolution per ball (fixes the double-counted missed swing in the original script)
                o = timing == Timing.Leave ? CricketRules.ResolveBat(Shot.Defend, Timing.Leave, d, ctx, _rng)
                                           : CricketRules.ResolveBat(shot, timing, d, ctx, _rng);
                yield return ShowOutcome(o, shot, timing, d, _hud.ShotAngleOffset);
            }
            else
            {
                var ctx = _engine.Context(field);
                while (!_batting.AiShouldSwing) yield return null;
                _batting.MarkAutoSwing();
                o = CricketRules.ResolveBowl(d, ctx, _rng);
                shot = CricketRules.AiShotFor(o, d, _rng);
                timing = o.Runs >= 4 ? Timing.Perfect : o.Wicket ? Timing.Late : Timing.Good;
                if (!(o.Wicket && (o.HowOut == HowOut.Bowled || o.HowOut == HowOut.Lbw))) _field.Striker.PlayShot(shot, 0.4f);
                yield return ShowOutcome(o, shot, timing, d, 0f);
            }

            _lastBall = d; _lastOutcome = o; _lastShot = shot; _lastTiming = timing; _hasReplay = d.Extra == Extra.None;

            var res = _engine.Apply(o);
            _hud.SetScore(_engine);
            _hud.ShowMeter(false);
            if (res.Hundred) _hud.ShowBanner("HUNDRED!", UIFactory.Gold, 2f);
            else if (res.Fifty) _hud.ShowBanner("FIFTY!", UIFactory.Gold, 1.8f);
            _hud.ShowReplay(_hasReplay);
            yield return new WaitForSeconds(GameConstants.ResultPause);
            if (res.OverComplete && !res.InningsOver) { _hud.ShowBanner("END OF OVER", UIFactory.Muted, 1f); yield return new WaitForSeconds(0.8f); }
        }

        FieldSetting _aiField = FieldSetting.Balanced;

        /// <summary>Animates the ball, batters, fielders and stumps for a decided outcome.</summary>
        IEnumerator ShowOutcome(BallOutcome o, Shot shot, Timing timing, Delivery d, float angleOffset)
        {
            bool missed = timing == Timing.Leave || (o.Wicket && (o.HowOut == HowOut.Bowled || o.HowOut == HowOut.Lbw));
            // wait for the ball to reach the bat (the swing may have started early)
            while (Ball.InDelivery && Ball.Progress < 1f) yield return null;

            if (missed)
            {
                if (o.Wicket && o.HowOut == HowOut.Bowled)
                {
                    Ball.ContinuePast(_stadium.StrikerStumps.position + new Vector3(0, 0.35f, 0), 0.12f);
                    yield return new WaitForSeconds(0.12f);
                    foreach (var p in _stadium.StrikerStumps.GetComponentsInChildren<StumpPiece>()) p.Scatter(new Vector3(0, 1.5f, 3.5f));
                    _sfx.Stumps(); Cam.Shake(0.08f);
                }
                else if (o.Wicket && o.HowOut == HowOut.Lbw)
                {
                    Ball.ContinuePast(_field.Striker.transform.position + new Vector3(0, 0.4f, -0.3f), 0.08f);
                    _sfx.Pad();
                }
                else
                {
                    Ball.ContinuePast(_field.Keeper.transform.position + Vector3.up * 0.7f, 0.35f);
                }
                yield return new WaitForSeconds(0.5f);
                if (o.Wicket) yield return Wicket(o);
                else _hud.ShowBanner(o.Runs > 0 ? o.Runs.ToString() : "DOT", UIFactory.Muted, 0.8f);
                if (!o.Wicket && o.Runs > 0) yield return RunBetweenWickets(o.Runs);
                yield break;
            }

            _sfx.Bat(timing == Timing.Perfect ? 1.3f : 0.9f);
            var plan = _batting.PlanHit(o, shot, timing, angleOffset, _vis);
            var from = Ball.Position;
            Ball.PlayHit(from, plan.To, plan.Time, plan.Apex, plan.Rolls);
            Cam.SetMode(o.Boundary == 6 ? CamMode.Wide : CamMode.FollowBall);
            if (plan.Fielder != null)
            {
                var chase = new Vector3(plan.To.x, 0, plan.To.z);
                float maxRun = 7f * plan.Time;
                var fpos = plan.Fielder.transform.position;
                var target = Vector3.MoveTowards(fpos, chase, Mathf.Min(maxRun, Vector3.Distance(fpos, chase)));
                plan.Fielder.RunTo(target, 7f);
            }
            int runs = o.Wicket ? 0 : o.Runs;
            if (runs > 0 && o.Boundary == 0) StartCoroutine(RunBetweenWickets(runs));
            yield return new WaitForSeconds(plan.Time);

            if (o.Wicket && o.HowOut == HowOut.Caught) { Ball.Hold(plan.Fielder != null ? plan.Fielder.transform.position + Vector3.up * 1.3f : plan.To); yield return Wicket(o); }
            else if (o.Boundary == 6) { _hud.ShowBanner("SIX!", new Color(.75f, .45f, 1f), 1.6f); _sfx.Crowd(1f); _field.Striker.PlayCelebrate(); Cam.Shake(0.05f); }
            else if (o.Boundary == 4) { _hud.ShowBanner("FOUR!", UIFactory.Blue, 1.4f); _sfx.Crowd(0.8f); }
            else
            {
                _hud.ShowBanner(o.Runs == 0 ? "DOT" : o.Runs == 1 ? "1 RUN" : $"{o.Runs} RUNS", UIFactory.TextC, 0.9f);
                if (plan.Fielder != null) Ball.Hold(plan.Fielder.transform.position + Vector3.up * 0.9f);
            }
            yield return new WaitForSeconds(0.4f);
        }

        IEnumerator Wicket(BallOutcome o)
        {
            string how = o.HowOut == HowOut.Bowled ? "BOWLED!" : o.HowOut == HowOut.Lbw ? "LBW!" : "CAUGHT!";
            _hud.ShowBanner("OUT! " + how, UIFactory.Red, 1.8f);
            _sfx.Crowd(_engine.UserBatting ? 0.4f : 1f);
            _field.Striker.PlayDejected();
            _field.Bowler.PlayCelebrate();
            foreach (var f in _field.Fielders) f.PlayCelebrate();
            yield return new WaitForSeconds(1.2f);
            foreach (var p in _stadium.StrikerStumps.GetComponentsInChildren<StumpPiece>()) p.ResetPiece();
        }

        IEnumerator RunBetweenWickets(int runs)
        {
            var s = _field.Striker; var n = _field.NonStriker;
            Vector3 a = new Vector3(0.6f, 0, GameConstants.StrikerZ - 1.4f), b = new Vector3(-0.6f, 0, GameConstants.BowlerEndZ + 1.4f);
            for (int i = 0; i < Mathf.Min(runs, 3); i++)
            {
                bool even = i % 2 == 0;
                s.RunTo(even ? b : a, 6.5f); n.RunTo(even ? a : b, 6.5f);
                yield return new WaitForSeconds(Vector3.Distance(a, b) / 6.5f);
            }
        }

        IEnumerator Replay()
        {
            _replaying = true;
            _hud.ShowReplay(false);
            Time.timeScale = 0.45f;
            _field.ResetAll();
            Cam.SetMode(CamMode.Batting, true);
            float dur = (float)(CricketRules.BallDurationMs(_lastBall, _engine.Cfg.Difficulty) / 1000.0);
            _batting.Arm();
            Ball.BeginDelivery(_lastBall, dur, new Vector3(0.38f, GameConstants.ReleaseHeight, GameConstants.ReleaseZ));
            if (_lastTiming != Timing.Leave)
            {
                float swingAt = _lastTiming == Timing.VeryEarly ? .6f : _lastTiming == Timing.Early ? .72f : _lastTiming == Timing.Late ? 1.12f : _lastTiming == Timing.VeryLate ? 1.18f : .95f;
                while (Ball.Progress < swingAt - 0.1f) yield return null;
                _field.Striker.PlayShot(_lastShot, 0.42f);
            }
            _batting.MarkAutoSwing();
            yield return ShowOutcome(_lastOutcome, _lastShot, _lastTiming, _lastBall, 0f);
            Time.timeScale = 1f;
            foreach (var p in _stadium.StrikerStumps.GetComponentsInChildren<StumpPiece>()) p.ResetPiece();
            Cam.SetMode(_engine.UserBatting ? CamMode.Batting : CamMode.Bowling);
            _replaying = false;
        }

        IEnumerator InningsBreak()
        {
            var i1 = _engine.Inn1;
            _hud.ShowBatting(false); _hud.ShowBowling(false);
            _continuePressed = false;
            _hud.ShowEnd("INNINGS BREAK", $"{i1.Bat.Name}\n{i1.Score}/{i1.Wkts} ({i1.Balls / 6}.{i1.Balls % 6} ov)\n\nFours {i1.Fours}  ·  Sixes {i1.Sixes}  ·  Extras {i1.Wides + i1.NoBalls}\n\nTarget: {i1.Score + 1}");
            while (!_continuePressed) yield return null;
            _hud.HideEnd();
        }

        IEnumerator Finish()
        {
            _hud.ShowBatting(false); _hud.ShowBowling(false);
            string result = _engine.Result;
            string title = result == "win" ? "YOU WON!" : result == "loss" ? "YOU LOST" : result == "tie" ? "TIE!" : "INNINGS COMPLETE";
            var u = _engine.UserInnings; var op = _engine.OppInnings;
            string body = $"{_engine.Cfg.User.Name}: {u?.Score ?? 0}/{u?.Wkts ?? 0}\n{_engine.Cfg.Opp.Name}: {(op != null ? op.Score + "/" + op.Wkts : "-")}\n";
            if (u != null) { var top = u.Order.OrderByDescending(b => b.Runs).First(); body += $"\nTop scorer: {top.P.Name} {top.Runs}({top.Balls})"; }
            if (op != null && op.Bowling.Count > 0) { var bb = op.Bowling.Values.OrderByDescending(b => b.Wkts).ThenBy(b => b.Runs).First(); body += $"\nBest bowling: {bb.P.Name} {bb.Wkts}-{bb.Runs}"; }

            body += "\n\nOffline match — no account rewards.";
            _fsm.Go(MatchState.Finished);
            _sfx.Crowd(result == "win" ? 1f : 0.4f);
            _continuePressed = false;
            _hud.ShowEnd(title, body);
            GameSession.LastResultText = title;
            while (!_continuePressed) yield return null;
            Quit();
        }

        void Quit()
        {
            Time.timeScale = 1f;
            if (Application.CanStreamedLevelBeLoaded(GameConstants.SceneHome)) SceneFlow.Home();
            else UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex);
        }
    }
}
