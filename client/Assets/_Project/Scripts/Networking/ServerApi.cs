// Kings of Cricket — REST client for the Phase 2 server's Stage 2.6 routes (clubs + chat, Kings Cup, league seasons).
// Base URL is derived from AppConfig.MatchServerWs (ws://host:8090/v1/ws → http://host:8090, wss → https), so only one
// URL has to change when you deploy. Auth = the Phase 1 access token (SupabaseClient), same as the WebSocket.
// Live chat lines / season ends arrive on GameServerClient.OnMessage as CLUB_MESSAGE / SEASON_ENDED.
// Docs: docs/API_STAGE_2_6.md
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using KingsOfCricket.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace KingsOfCricket.Networking
{
    public static class ServerApi
    {
        public static string BaseUrl
        {
            get
            {
                string u = AppConfig.MatchServerWs;
                if (u.StartsWith("wss://")) u = "https://" + u.Substring(6);
                else if (u.StartsWith("ws://")) u = "http://" + u.Substring(5);
                int i = u.IndexOf("/v1/ws", StringComparison.Ordinal);
                return i > 0 ? u.Substring(0, i) : u.TrimEnd('/');
            }
        }

        // ---------------- wake-up (free hosting) ----------------
        /// <summary>True once /v1/health answered ok in this session.</summary>
        public static bool ServerAwake { get; private set; }
        static bool _waking;

        /// <summary>
        /// Free Render instances sleep after 15 idle minutes and take ~1 minute to start again. Call this at boot
        /// (fire-and-forget): it polls /v1/health until the server answers, so it is warm before the player starts
        /// an online match. <paramref name="cb"/> gets true when awake, false after <paramref name="maxSeconds"/>.
        /// </summary>
        public static void WakeUp(Action<bool> cb = null, float maxSeconds = 90f)
        {
            if (ServerAwake) { cb?.Invoke(true); return; }
            if (_waking) { if (cb != null) SupabaseClient.I.StartCoroutine(WaitAwake(cb, maxSeconds)); return; }
            SupabaseClient.I.StartCoroutine(Wake(cb, maxSeconds));
        }

        static IEnumerator Wake(Action<bool> cb, float maxSeconds)
        {
            _waking = true;
            float start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < maxSeconds)
            {
                using (var req = UnityWebRequest.Get(BaseUrl + "/v1/health"))
                {
                    req.timeout = 30;                                      // the first request is held while the instance boots
                    yield return req.SendWebRequest();
                    string text = req.downloadHandler != null ? req.downloadHandler.text : "";
                    if (req.responseCode == 200 && text != null && text.Contains("\"ok\":true")) { ServerAwake = true; break; }
                }
                yield return new WaitForSecondsRealtime(3f);
            }
            _waking = false;
            Debug.Log("[KoC] Game server " + (ServerAwake ? "awake" : "not reachable") + " (" + BaseUrl + ", " + Mathf.RoundToInt(Time.realtimeSinceStartup - start) + " s)");
            cb?.Invoke(ServerAwake);
        }

        static IEnumerator WaitAwake(Action<bool> cb, float maxSeconds)
        {
            float start = Time.realtimeSinceStartup;
            while (_waking && Time.realtimeSinceStartup - start < maxSeconds) yield return null;
            cb(ServerAwake);
        }

        // Phase 2 is the source of truth after the one-time Phase 1 import.
        public static void RefreshProfile(Action<ApiResult> cb)
        {
            int session = SupabaseClient.I.SessionVersion;
            Send("GET", "/v1/me", null, r =>
            {
                // Ignore responses from a previous account/session.
                if (session != SupabaseClient.I.SessionVersion) return;
                if (r.Ok && r.Obj != null) GameSession.Profile = Profile.FromServerJson(r.Obj);
                cb?.Invoke(r);
            });
        }

        // ---------------- clubs ----------------
        public static void Clubs(string query, Action<ApiResult> cb) => Send("GET", "/v1/clubs?q=" + UnityWebRequest.EscapeURL(query ?? ""), null, cb);
        public static void MyClub(Action<ApiResult> cb) => Send("GET", "/v1/clubs/mine", null, cb);          // 404 not_in_club = no club
        public static void Club(string clubId, Action<ApiResult> cb) => Send("GET", "/v1/clubs/" + Esc(clubId), null, cb);
        public static void CreateClub(string name, string tag, string logo, string description, Action<ApiResult> cb)
            => Send("POST", "/v1/clubs", new Dictionary<string, object> { ["name"] = name, ["tag"] = tag, ["logo"] = logo, ["description"] = description }, cb);
        public static void UpdateClub(Dictionary<string, object> changes, Action<ApiResult> cb) => Send("PATCH", "/v1/clubs/mine", changes, cb);
        public static void JoinClub(string clubId, Action<ApiResult> cb) => Send("POST", "/v1/clubs/" + Esc(clubId) + "/join", null, cb);
        public static void LeaveClub(Action<ApiResult> cb) => Send("POST", "/v1/clubs/leave", null, cb);
        public static void SetRole(string userId, string role, Action<ApiResult> cb)
            => Send("POST", "/v1/clubs/members/" + Esc(userId) + "/role", new Dictionary<string, object> { ["role"] = role }, cb);
        public static void Kick(string userId, Action<ApiResult> cb) => Send("POST", "/v1/clubs/members/" + Esc(userId) + "/kick", null, cb);
        /// <summary>Latest messages, oldest → newest. Pass the oldest loaded message id as <paramref name="beforeId"/> to page back.</summary>
        public static void ClubMessages(long beforeId, int limit, Action<ApiResult> cb)
            => Send("GET", "/v1/clubs/mine/messages?limit=" + limit + (beforeId > 0 ? "&before=" + beforeId : ""), null, cb);
        public static void SendClubMessage(string body, Action<ApiResult> cb)       // 429 slow_down = more than 3 per 10 s
            => Send("POST", "/v1/clubs/mine/messages", new Dictionary<string, object> { ["body"] = body }, cb);

        // ---------------- Kings Cup ----------------
        public static void Cup(Action<ApiResult> cb) => Send("GET", "/v1/cup", null, cb);
        public static void CupNext(Action<ApiResult> cb) => Send("GET", "/v1/cup/next", null, cb);
        public static void StartCup(Action<ApiResult> cb) => Send("POST", "/v1/cup/start", null, cb);
        public static void ForfeitCup(Action<ApiResult> cb) => Send("POST", "/v1/cup/forfeit", null, cb);
        /// <summary>Plays the next cup round on the authoritative server (opponent + stadium chosen server-side).</summary>
        public static void PlayCupRound() => GameServerClient.I.JoinMatch("cup", null, 2);

        // ---------------- league ----------------
        public static void League(Action<ApiResult> cb) => Send("GET", "/v1/league", null, cb);
        public static void LeagueHistory(Action<ApiResult> cb) => Send("GET", "/v1/league/history", null, cb);
        public static void PlayRanked() => GameServerClient.I.JoinMatch("ranked", null, 3);

        public static string ErrorText(string code)
        {
            switch (code)
            {
                case "not_in_club": return "You are not in a club.";
                case "already_in_club": return "Leave your current club first.";
                case "club_full": return "This club is full (30 members).";
                case "club_closed": return "This club is invite-only.";
                case "level_too_low": return "Your level is too low for this club.";
                case "club_name_taken": return "That club name is taken.";
                case "invalid_club_name": return "Name: 3-24 letters, numbers, space, _ or -.";
                case "not_allowed": return "You don't have permission to do that.";
                case "slow_down": return "Slow down — max 3 messages per 10 seconds.";
                case "cup_active": return "You already have a Kings Cup running.";
                case "no_active_cup": return "Start a Kings Cup first.";
                case "cup_match_in_progress": return "Finish your cup match first.";
                default: return KocApi.ErrorText(code);
            }
        }

        // ---------------- transport ----------------
        static string Esc(string s) => UnityWebRequest.EscapeURL(s ?? "");

        static void Send(string method, string path, Dictionary<string, object> body, Action<ApiResult> cb)
            => SupabaseClient.I.StartCoroutine(Run(method, path, body, cb));

        static IEnumerator Run(string method, string path, Dictionary<string, object> body, Action<ApiResult> cb)
        {
            if (!ServerAwake)
            {
                bool awakeDone = false;
                WakeUp(_ => awakeDone = true);
                while (!awakeDone) yield return null;
                if (!ServerAwake) { cb?.Invoke(new ApiResult { Error = "network" }); yield break; }
            }
            bool ready = false, valid = false;
            SupabaseClient.I.EnsureSession(ok => { valid = ok; ready = true; });
            while (!ready) yield return null;
            if (!valid) { cb?.Invoke(new ApiResult { Error = "unauthenticated", Status = 401 }); yield break; }
            using (var req = new UnityWebRequest(BaseUrl + path, method))
            {
                if (method != "GET") req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body != null ? MiniJson.Serialize(body) : "{}"));
                req.SetRequestHeader("Content-Type", "application/json");
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = AppConfig.RequestTimeoutSec;
                string token = SupabaseClient.I.AccessToken;
                if (!string.IsNullOrEmpty(token)) req.SetRequestHeader("Authorization", "Bearer " + token);
                yield return req.SendWebRequest();

                var res = new ApiResult { Status = req.responseCode };
                string text = req.downloadHandler != null ? req.downloadHandler.text : null;
                object parsed = null;
                if (!string.IsNullOrEmpty(text)) { try { parsed = MiniJson.Parse(text); } catch (Exception) { parsed = text; } }
                if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
                    res.Error = "network";
                else if (req.responseCode >= 200 && req.responseCode < 300) { res.Ok = true; res.Data = parsed; }
                else
                {
                    var o = parsed as Dictionary<string, object>;
                    res.Error = o.Str("error") ?? ("http_" + req.responseCode);
                    res.Data = parsed;
                }
                if (res.Error == "network") ServerAwake = false;
                if (res.Error == "network") Debug.LogWarning("[KoC] ServerApi " + method + " " + path + " → network error (" + BaseUrl + ")");
                cb?.Invoke(res);
            }
        }
    }
}
