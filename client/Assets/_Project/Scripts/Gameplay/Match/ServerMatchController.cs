// Online presentation only: the Node server controls toss, deliveries, score, innings and rewards.
// Never calls start_match/finish_match or applies the local MatchEngine to a signed-in match.
using System.Collections;
using System.Collections.Generic;
using System.Text;
using KingsOfCricket.Core;
using KingsOfCricket.Networking;
using KingsOfCricket.Rules;
using KingsOfCricket.UI;
using KingsOfCricket.World;
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public sealed class ServerMatchController : MonoBehaviour
    {
        GameServerClient _client;
        MatchHUDController _hud;
        BallPhysicsController _ball;
        FieldingController _field;
        MatchCameraController _camera;
        StadiumBuilder _stadium;
        Dictionary<string, object> _snapshot;
        bool _batting, _inFlight, _swung, _ended, _quitConfirm, _started, _bowlingTurn;
        bool _abandonPending, _destroying;
        float _releaseTime, _duration = 1;
        int _lastSequence = -1;

        void Start()
        {
            _client = GameServerClient.I;
            BuildPresentation();
            _client.OnMessage += Message; _client.OnDisconnected += Disconnected;
            _hud.ShotPressed += Swing; _hud.BowlPressed += Bowl;
            _hud.ContinuePressed += Continue;
            _hud.QuitPressed += Quit;
            StartCoroutine(Join());
        }

        void BuildPresentation()
        {
            var stadiumObject = GameObject.Find("Stadium");
            if (stadiumObject == null) stadiumObject = new GameObject("Stadium");
            if (!stadiumObject.TryGetComponent(out _stadium)) _stadium = stadiumObject.AddComponent<StadiumBuilder>();
            _stadium.Build(GameData.Stadium(GameSession.NextMatch.StadiumId ?? "mumbai"));
            foreach (string name in new[] { "Pitch_Placeholder", "Stumps_Striker", "Stumps_Bowler", "PitchMarker_Placeholder" })
            { var obj = GameObject.Find(name); if (obj != null) Destroy(obj); }
            if (Camera.main == null) { var go = new GameObject("Main Camera"); go.tag = "MainCamera"; go.AddComponent<Camera>(); }
            if (!Camera.main.TryGetComponent(out _camera)) _camera = Camera.main.gameObject.AddComponent<MatchCameraController>();
            _ball = FindFirstObjectByType<BallPhysicsController>();
            if (_ball == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Sphere); go.name = "OnlineBall";
                go.transform.localScale = Vector3.one * .075f; Destroy(go.GetComponent<Collider>());
                go.AddComponent<Rigidbody>(); _ball = go.AddComponent<BallPhysicsController>();
            }
            _ball.GetComponent<MeshRenderer>().sharedMaterial = MaterialLibrary.Solid(new Color(.78f, .08f, .1f), .7f);
            _ball.Hide(); _camera.Ball = _ball.transform;
            _field = new GameObject("OnlinePlayers").AddComponent<FieldingController>();
            _field.Build(UIFactory.Blue, UIFactory.Red, UIFactory.Red);
            _hud = gameObject.AddComponent<MatchHUDController>(); _hud.Build();
            _hud.ShowReplay(false); _hud.ShowMeter(false); DisableActions();
            _hud.ShowBanner("Connecting to match server…", UIFactory.Gold, 90f);
            // Neutral guide; the server classifies the actual timing using the current batter/context.
            _hud.SetTimingWindows(new CricketRules.TimingWindows { VeryEarly = .64, Early = .77, PerfectStart = .88, PerfectEnd = 1.02, Late = 1.10, VeryLate = 1.16 });
        }

        IEnumerator Join()
        {
            bool done = false, valid = false;
            SupabaseClient.I.EnsureSession(ok => { valid = ok; done = true; });
            while (!done) yield return null;
            if (!valid) { Fail("Log in again to play online."); yield break; }
            if (!_client.Connected && !_client.Connecting) _client.Connect(SupabaseClient.I.AccessToken);
            float deadline = Time.realtimeSinceStartup + 120;
            while (!_client.Authenticated && Time.realtimeSinceStartup < deadline) yield return null;
            if (!_client.Authenticated) { Fail("Could not connect. Free hosting may be waking up. Try again from Home."); yield break; }
            if (!string.IsNullOrEmpty(_client.ActiveMatchId)) _client.Resume();
            else
            {
                var req = GameSession.NextMatch;
                _client.JoinMatch(req.Mode, req.StadiumId, req.Overs, req.Difficulty.ToString().ToLowerInvariant());
            }
            deadline = Time.realtimeSinceStartup + 45;
            while (!_started && !_ended && Time.realtimeSinceStartup < deadline) yield return null;
            if (!_started && !_ended) Fail("Match start timed out. Return Home and reconnect to check for an existing match.");
        }

        void Update()
        {
            if (_inFlight && _batting) _hud.SetTimingProgress((Time.realtimeSinceStartup - _releaseTime) / _duration);
        }

        void DisableActions()
        {
            _inFlight = false; _bowlingTurn = false;
            _hud.SetShotsInteractable(false); _hud.SetBowlInteractable(false);
            _hud.ShowBatting(false); _hud.ShowBowling(false); _hud.ShowMeter(false);
        }

        void Snapshot(Dictionary<string, object> snapshot)
        {
            if (snapshot == null) return;
            bool batting = snapshot.Int("batSide") == _client.MySide;
            if (_snapshot == null || batting != _batting)
            {
                _field.Build(batting ? UIFactory.Blue : UIFactory.Red, batting ? UIFactory.Red : UIFactory.Blue, UIFactory.Gold);
                _camera.SetMode(batting ? CamMode.Batting : CamMode.Bowling, true);
            }
            _snapshot = snapshot; _batting = batting;
            _hud.SetServerScore(snapshot, _client.MySide);
        }

        void Message(Dictionary<string, object> m)
        {
            string type = m.Str("type");
            if (m.Str("matchId") != null && _client.ActiveMatchId != null && m.Str("matchId") != _client.ActiveMatchId) return;
            if (type == "CANONICAL_EVENT" && m.Int("seq", -1) <= _lastSequence) return;
            if (m.Obj("snapshot") != null) Snapshot(m.Obj("snapshot"));
            switch (type)
            {
                case "MATCH_STARTED":
                    _started = true; _hud.HideEnd();
                    _stadium.Build(GameData.Stadium(m.Str("stadium", "mumbai")));
                    _hud.ShowBanner(_batting ? "YOU ARE BATTING" : "YOU ARE BOWLING", UIFactory.Gold);
                    break;
                case "RESUMED":
                    _started = true; _hud.HideEnd(); DisableActions();
                    if (m.Str("stadium") != null) _stadium.Build(GameData.Stadium(m.Str("stadium")));
                    _hud.ShowBanner("Match reconnected", UIFactory.Green);
                    if (m.Str("phase") == "await_bowl") AwaitBowl();
                    if (m.Str("phase") == "in_flight" && m.Obj("ball") != null) Release(m.Obj("ball"), true);
                    if (m.Str("phase") == "ended") Fail("This match has ended. Return Home to refresh your profile.");
                    break;
                case "AWAIT_BOWL": DisableActions(); AwaitBowl(); break;
                case "RUNUP":
                    DisableActions(); _field.ResetAll();
                    _field.ResetPositions(Ids.ToField(m.Str("field", "balanced")));
                    _field.Bowler.PlayRunUp(1.1f);
                    _hud.ShowBanner("Bowler running in…", UIFactory.Muted);
                    break;
                case "BALL_RELEASED": Release(m, false); break;
                case "CANONICAL_EVENT":
                    if (m.Int("seq", -1) <= _lastSequence) return;
                    _lastSequence = m.Int("seq");
                    DisableActions();
                    var outcome = m.Obj("outcome");
                    if (!_batting && m.Str("shot") != null) _field.Striker.PlayShot(Ids.ToShot(m.Str("shot")), .35f);
                    if (outcome.Bool("wicket")) foreach (var fielder in _field.Fielders) fielder.PlayCelebrate();
                    string label = outcome.Bool("wicket") ? "WICKET!" : outcome.Int("runs") + " RUNS";
                    _hud.ShowBanner(label, outcome.Bool("wicket") ? UIFactory.Red : UIFactory.Gold);
                    if (m.Str("timing") != null) _hud.ShowTiming(Ids.ToTiming(m.Str("timing")));
                    if (outcome.Int("runs") > 0)
                    {
                        // Cosmetic trajectory only. The canonical outcome has already been persisted.
                        Vector3 target = FieldingController.FieldPos(35f, outcome.Int("runs") >= 4 ? 65 : 25);
                        _ball.PlayHit(_ball.Position, target, 1.1f, outcome.Str("boundary") == "SIX" ? 16 : 2, outcome.Str("boundary") != "SIX");
                    }
                    else _ball.ContinuePast(new Vector3(0, .5f, GameConstants.StrikerZ + 2), .4f);
                    break;
                case "INNINGS_BREAK":
                    DisableActions(); _hud.ShowBanner("INNINGS BREAK · TARGET " + m.Int("target"), UIFactory.Gold, 3f); break;
                case "MATCH_END":
                    _ended = true; _abandonPending = false; _quitConfirm = false; DisableActions();
                    var rewards = m.Obj("rewards");
                    var body = new StringBuilder();
                    foreach (var item in m.Obj("snapshot").Arr("scores") ?? new List<object>())
                    {
                        var score = item as Dictionary<string, object>;
                        body.AppendLine((score.Int("batSide") == _client.MySide ? "You: " : "Opponent: ") + score.Int("score") + "/" + score.Int("wkts"));
                    }
                    body.AppendLine("\nServer rewards: " + rewards.Int("coins") + " coins · " + rewards.Int("gems") + " gems · " + rewards.Int("xp") + " XP");
                    body.AppendLine("RP change: " + rewards.Int("rpDelta"));
                    GameSession.LastResultText = "Match: " + m.Str("result");
                    _hud.ShowEnd(m.Str("abandonedBy") != null ? "MATCH ABANDONED" : m.Str("result", "completed").ToUpperInvariant(), body.ToString());
                    ServerApi.RefreshProfile(_ => { });
                    break;
                case "ERROR":
                    if (!_started || m.Str("code") == "no_active_match") Fail(ServerApi.ErrorText(m.Str("code")));
                    else { _abandonPending = false; _hud.ShowBanner(ServerApi.ErrorText(m.Str("code")), UIFactory.Red, 4); }
                    break;
            }
        }

        void AwaitBowl()
        {
            if (_snapshot == null || _batting) return;
            _bowlingTurn = true;
            _hud.ShowBowling(true); _hud.SetBowlInteractable(true);
            _hud.ConfigureBowler(_snapshot.Obj("bowler").Str("style") == "spin");
        }

        void Release(Dictionary<string, object> m, bool resumed)
        {
            var d = m.Obj("delivery"); if (d == null) return;
            _duration = Mathf.Max(.2f, (float)m.Num("durationMs", 1000) / 1000f);
            _releaseTime = Time.realtimeSinceStartup - (float)m.Num("elapsedMs") / 1000f;
            _inFlight = true; _swung = false;
            _field.Bowler.PlayDeliver();
            var windows = m.Obj("timingWindows");
            if (windows != null) _hud.SetTimingWindows(new CricketRules.TimingWindows {
                VeryEarly = windows.Num("vearly", .64), Early = windows.Num("early", .77),
                PerfectStart = windows.Num("perfectStart", .88), PerfectEnd = windows.Num("perfectEnd", 1.02),
                Late = windows.Num("late", 1.10), VeryLate = windows.Num("vlate", 1.16) });
            var delivery = new Delivery { Line = Ids.ToLine(d.Str("line", "off")), Length = Ids.ToLength(d.Str("length", "good")), Pace = Ids.ToPace(d.Str("pace", "medium")), Variation = Ids.ToVariation(d.Str("variation", "stock")), Extra = d.Str("extra") == "wide" ? Extra.Wide : d.Str("extra") == "noball" ? Extra.NoBall : Extra.None };
            if (!resumed) _ball.BeginDelivery(delivery, _duration, new Vector3(.38f, GameConstants.ReleaseHeight, GameConstants.ReleaseZ));
            bool canHit = _batting && d.Str("extra") == null && Time.realtimeSinceStartup - _releaseTime <= _duration * 1.2f;
            _hud.ShowBatting(_batting); _hud.ShowBowling(false); _hud.SetShotsInteractable(canHit); _hud.ShowMeter(canHit);
        }

        void Swing(Shot shot)
        {
            if (!_inFlight || !_batting || _swung || !_client.Authenticated || _quitConfirm) return;
            _swung = true; _hud.SetShotsInteractable(false);
            _field.Striker.PlayShot(shot, .35f);
            _client.Bat(Ids.Id(shot), (Time.realtimeSinceStartup - _releaseTime) / _duration, _hud.FrontFoot, _hud.PowerOn);
        }
        void Bowl(BowlSelection selection)
        {
            if (!_bowlingTurn || !_client.Authenticated || _quitConfirm) return;
            _bowlingTurn = false; _hud.SetBowlInteractable(false);
            _client.Bowl(Ids.Id(selection.Line), Ids.Id(selection.EffectiveLength), Ids.Id(selection.EffectivePace), Ids.Id(selection.Variation), Ids.Id(selection.Field));
        }
        void Disconnected(string reason)
        {
            DisableActions();
            _hud.ShowBanner(reason == "unauthenticated" ? "Session expired. Return Home and log in again." : "Connection lost. Reconnecting…", UIFactory.Red, 120);
        }
        void Fail(string error)
        {
            DisableActions(); _ended = true; _hud.ShowEnd("MATCH UNAVAILABLE", error);
        }
        void Quit()
        {
            if (_ended) { ReturnHome(); return; }
            if (_quitConfirm) { _quitConfirm = false; _hud.HideEnd(); return; }
            _quitConfirm = true;
            _hud.ShowEnd("ABANDON MATCH?", "Continue confirms abandoning this match. No match rewards will be paid; a cup exit eliminates you.\n\nTap Quit again to cancel. The live match clock does not pause.");
            // Quit is also available on the HUD behind the result panel; Continue is the explicit confirmation.
        }
        void Continue()
        {
            if (_ended) { ReturnHome(); return; }
            if (!_quitConfirm || _abandonPending) return;
            if (!_client.Authenticated) { _hud.ShowBanner("Reconnect before abandoning, or close the app and wait for the disconnect timeout.", UIFactory.Red); return; }
            _abandonPending = true; _quitConfirm = false;
            _client.Send(new Dictionary<string, object> { ["type"] = "ABANDON" });
            _hud.HideEnd();
        }
        void ReturnHome()
        {
            _destroying = true;
            if (_client.Authenticated) _client.Leave();
            SceneFlow.Home();
        }
        void OnDestroy()
        {
            if (_client != null) { _client.OnMessage -= Message; _client.OnDisconnected -= Disconnected; }
            // Do not close the shared socket on normal scene transitions: club chat also uses it.
            if (!_destroying && !_ended && _client != null) _client.Close();
        }
    }
}
