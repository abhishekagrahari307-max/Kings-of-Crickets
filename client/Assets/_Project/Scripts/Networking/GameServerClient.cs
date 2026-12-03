// Authoritative WebSocket transport. All Unity callbacks run on the main thread.
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using KingsOfCricket.Core;
using UnityEngine;

namespace KingsOfCricket.Networking
{
    public sealed class GameServerClient : MonoBehaviour
    {
        static GameServerClient _i;
        public static GameServerClient I
        {
            get
            {
                if (_i == null)
                {
                    var go = new GameObject("GameServerClient");
                    DontDestroyOnLoad(go); _i = go.AddComponent<GameServerClient>();
                }
                return _i;
            }
        }

        public event Action<Dictionary<string, object>> OnMessage;
        public event Action<string> OnDisconnected;
        public bool Connected => _ws != null && _ws.State == WebSocketState.Open;
        public bool Connecting { get; private set; }
        public bool Authenticated { get; private set; }
        public string ActiveMatchId { get; private set; }
        public int MySide { get; private set; }
        public double RttMs { get; private set; }
        public Dictionary<string, object> LastMatchState { get; private set; }
        public event Action<Dictionary<string, object>> OnSnapshot;

        ClientWebSocket _ws;
        CancellationTokenSource _cts;
        readonly ConcurrentQueue<Action> _main = new ConcurrentQueue<Action>();
        readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        string _url;
        int _generation, _attempts;
        bool _stopped = true, _retryPending;
        float _nextPing, _authDeadline;

        public void Connect(string accessToken, string url = null)
        {
            if (Connected || Connecting || _retryPending) return;
            if (string.IsNullOrEmpty(accessToken)) { OnDisconnected?.Invoke("unauthenticated"); return; }
            _stopped = false; _attempts = 0; _url = url ?? AppConfig.MatchServerWs;
            _ = Open();
        }

        async Task Open()
        {
            if (_stopped || Connecting) return;
            Connecting = true;
            int generation = ++_generation;
            DisposeSocket();
            bool ready = false, valid = false;
            SupabaseClient.I.EnsureSession(ok => { valid = ok; ready = true; });
            // Await with Task.Yield on Unity's synchronization context.
            while (!ready && generation == _generation && !_stopped) await Task.Yield();
            if (generation != _generation || _stopped) return;
            if (!valid) { Connecting = false; _stopped = true; OnDisconnected?.Invoke("unauthenticated"); return; }
            var ws = new ClientWebSocket(); var cts = new CancellationTokenSource();
            _ws = ws; _cts = cts;
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            try
            {
                await ws.ConnectAsync(new Uri(_url), cts.Token);
                if (generation != _generation || _stopped) return;
                cts.CancelAfter(Timeout.Infinite);
                Connecting = false; _authDeadline = Time.unscaledTime + 15f;
                await SendRaw(ws, cts.Token, new Dictionary<string, object> { ["type"] = "AUTH", ["token"] = SupabaseClient.I.AccessToken });
                _ = ReceiveLoop(ws, cts.Token, generation);
            }
            catch (Exception)
            {
                // Do not log connection URLs, tokens or raw server close reasons.
                _main.Enqueue(() => Drop(generation, "connect_failed"));
            }
        }

        void DisposeSocket()
        {
            Authenticated = false;
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
            try { _ws?.Abort(); } catch (Exception) { }
            _ws?.Dispose(); _cts?.Dispose(); _ws = null; _cts = null;
        }

        public void Close()
        {
            _stopped = true; _generation++; Connecting = false; _retryPending = false;
            StopAllCoroutines(); DisposeSocket();
            ActiveMatchId = null; LastMatchState = null; MySide = 0;
        }
        void OnDestroy() => Close();
        void OnApplicationQuit() => Close();

        public void JoinMatch(string mode, string stadium, int overs, string difficulty = "normal", string roomCode = null)
        {
            var msg = new Dictionary<string, object> { ["type"] = "JOIN_MATCH", ["mode"] = mode, ["stadium"] = stadium, ["overs"] = overs, ["difficulty"] = difficulty };
            if (!string.IsNullOrEmpty(roomCode)) msg["roomCode"] = roomCode;
            Send(msg);
        }
        public void Bowl(string line, string length, string pace, string variation, string field)
            => Send(new Dictionary<string, object> { ["type"] = "BOWL_ACTION", ["matchId"] = ActiveMatchId, ["line"] = line, ["length"] = length, ["pace"] = pace, ["variation"] = variation, ["field"] = field });
        public void Bat(string shot, double p, bool frontFoot, bool power)
            => Send(new Dictionary<string, object> { ["type"] = "BAT_ACTION", ["matchId"] = ActiveMatchId, ["shot"] = shot, ["p"] = Math.Round(p, 4), ["frontFoot"] = frontFoot, ["power"] = power });
        public void Resume() => Send(new Dictionary<string, object> { ["type"] = "RESUME" });
        public void Leave() => Send(new Dictionary<string, object> { ["type"] = "LEAVE" });

        public async void Send(Dictionary<string, object> msg)
        {
            int generation = _generation;
            if (!Connected) { Drop(generation, "not_connected"); return; }
            var ws = _ws; var ct = _cts.Token;
            try { await SendRaw(ws, ct, msg); }
            catch (Exception) { Drop(generation, "send_failed"); }
        }
        async Task SendRaw(ClientWebSocket ws, CancellationToken ct, Dictionary<string, object> msg)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(MiniJson.Serialize(msg));
            await _sendLock.WaitAsync(ct);
            try { await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct); }
            finally { _sendLock.Release(); }
        }

        async Task ReceiveLoop(ClientWebSocket ws, CancellationToken ct, int generation)
        {
            var buffer = new byte[8192];
            using (var message = new MemoryStream())
            {
                try
                {
                    while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        var r = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (r.MessageType == WebSocketMessageType.Close) { _main.Enqueue(() => Drop(generation, "connection_closed")); return; }
                        if (r.MessageType != WebSocketMessageType.Text) throw new InvalidDataException();
                        message.Write(buffer, 0, r.Count);
                        if (message.Length > 1024 * 1024) throw new InvalidDataException();
                        if (!r.EndOfMessage) continue;
                        // Decode only after reassembly: UTF-8 characters may span frames.
                        string text = Encoding.UTF8.GetString(message.ToArray()); message.SetLength(0);
                        _main.Enqueue(() => { if (generation == _generation && !_stopped) Dispatch(text); });
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception) { _main.Enqueue(() => Drop(generation, "receive_failed")); }
            }
        }

        void Update()
        {
            while (_main.TryDequeue(out var action)) action();
            if (Connected && !Authenticated && !Connecting && Time.unscaledTime > _authDeadline) Drop(_generation, "auth_timeout");
            if (Authenticated && Time.unscaledTime >= _nextPing)
            {
                _nextPing = Time.unscaledTime + 5f;
                Send(new Dictionary<string, object> { ["type"] = "PING", ["t"] = NowMs() });
            }
        }
        void Dispatch(string text)
        {
            Dictionary<string, object> m;
            try { m = MiniJson.ParseObject(text); } catch (Exception) { return; }
            if (m == null) return;
            string type = m.Str("type");
            switch (type)
            {
                case "AUTH_OK":
                    Authenticated = true; _attempts = 0;
                    ActiveMatchId = m.Str("activeMatchId");
                    if (!string.IsNullOrEmpty(ActiveMatchId)) Resume();
                    break;
                case "MATCH_STARTED":
                case "RESUMED":
                    ActiveMatchId = m.Str("matchId"); MySide = m.Int("you"); LastMatchState = m;
                    break;
                case "WAITING_FOR_OPPONENT": ActiveMatchId = m.Str("matchId"); break;
                case "PONG":
                    RttMs = Math.Max(0, NowMs() - m.Num("t"));
                    Send(new Dictionary<string, object> { ["type"] = "RTT", ["rttMs"] = Math.Round(RttMs) });
                    break;
                case "MATCH_END": ActiveMatchId = null; LastMatchState = null; break;
                case "ERROR":
                    if (m.Str("code") == "invalid_token" || m.Str("code") == "unauthenticated" || m.Str("code") == "auth_timeout")
                    { Close(); OnDisconnected?.Invoke("unauthenticated"); }
                    if (m.Str("code") == "no_active_match") { ActiveMatchId = null; LastMatchState = null; }
                    break;
            }
            if (m.Obj("snapshot") != null) OnSnapshot?.Invoke(m.Obj("snapshot"));
            OnMessage?.Invoke(m);
        }
        void Drop(int generation, string reason)
        {
            if (_stopped || generation != _generation || _retryPending) return;
            Connecting = false; DisposeSocket();
            OnDisconnected?.Invoke(reason);
            if (_attempts++ >= 9) { _stopped = true; return; }
            _retryPending = true;
            StartCoroutine(Retry(generation));
        }
        IEnumerator Retry(int generation)
        {
            yield return new WaitForSecondsRealtime(string.IsNullOrEmpty(ActiveMatchId) ? 10f : 3f);
            if (_stopped || generation != _generation) yield break;
            _retryPending = false; _ = Open();
        }
        static double NowMs() => (DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
    }
}
