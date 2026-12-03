// Kings of Cricket — minimal Supabase client for Unity (Auth + PostgREST RPC) using UnityWebRequest.
// Talks to the SAME live Phase 1 backend, so existing accounts, coins, gems and cards work in Unity.
// Only the publishable key is used. Every coin/gem/card change happens inside server RPCs.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using KingsOfCricket.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace KingsOfCricket.Networking
{
    public sealed class ApiResult
    {
        public bool Ok;
        public long Status;
        public string Error;        // server error code, e.g. "insufficient_coins", "invalid_credentials", "network"
        public object Data;
        public Dictionary<string, object> Obj => Data as Dictionary<string, object>;
    }

    public sealed class SupabaseClient : MonoBehaviour
    {
        const string PrefRefresh = "koc_refresh_token";
        static SupabaseClient _i;

        public static SupabaseClient I
        {
            get
            {
                if (_i == null)
                {
                    var go = new GameObject("[SupabaseClient]");
                    DontDestroyOnLoad(go);
                    _i = go.AddComponent<SupabaseClient>();
                }
                return _i;
            }
        }

        string _access, _refresh;
        float _expiresAt;
        public bool LoggedIn => !string.IsNullOrEmpty(_access);
        /// <summary>Phase 1 access token; the Phase 2 match server verifies it with Supabase Auth.</summary>
        public string AccessToken => _access;
        public string UserId { get; private set; }
        public int SessionVersion { get; private set; }

        public static string EmailFor(string username) => username.Trim().ToLowerInvariant() + "@" + AppConfig.PlayerEmailDomain;

        // ---------------- low level ----------------
        IEnumerator Send(string method, string path, object body, bool auth, Action<ApiResult> cb)
        {
            using (var req = new UnityWebRequest(AppConfig.SupabaseUrl + path, method))
            {
                if (body != null)
                {
                    req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(MiniJson.Serialize(body)));
                    req.SetRequestHeader("Content-Type", "application/json");
                }
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = AppConfig.RequestTimeoutSec;
                req.SetRequestHeader("apikey", AppConfig.SupabasePublishableKey);
                req.SetRequestHeader("Authorization", "Bearer " + (auth && LoggedIn ? _access : AppConfig.SupabasePublishableKey));
                yield return req.SendWebRequest();

                var res = new ApiResult { Status = req.responseCode };
                string text = req.downloadHandler != null ? req.downloadHandler.text : null;
                object parsed = null;
                if (!string.IsNullOrEmpty(text)) { try { parsed = MiniJson.Parse(text); } catch (Exception) { parsed = text; } }
                if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
                {
                    res.Error = "network";
                }
                else if (req.responseCode >= 200 && req.responseCode < 300)
                {
                    res.Ok = true; res.Data = parsed;
                }
                else
                {
                    var o = parsed as Dictionary<string, object>;
                    res.Error = o.Str("error_code") ?? o.Str("message") ?? o.Str("error_description") ?? o.Str("msg") ?? o.Str("error") ?? ("http_" + req.responseCode);
                    res.Data = parsed;
                }
                cb?.Invoke(res);
            }
        }

        void TakeSession(Dictionary<string, object> s)
        {
            _access = s.Str("access_token");
            _refresh = s.Str("refresh_token");
            _expiresAt = Time.realtimeSinceStartup + s.Int("expires_in", 3600) - 60;
            string nextUser = s.Obj("user").Str("id");
            if (nextUser != UserId) SessionVersion++;
            UserId = nextUser;
            PlayerPrefs.SetString(PrefRefresh, _refresh ?? "");
            PlayerPrefs.Save();
        }

        // ---------------- auth ----------------
        public void Health(Action<bool> cb) => StartCoroutine(Send("GET", "/auth/v1/health", null, false, r => cb(r.Ok)));

        public void Login(string username, string password, Action<ApiResult> cb)
        {
            var body = new Dictionary<string, object> { ["email"] = EmailFor(username), ["password"] = password };
            StartCoroutine(Send("POST", "/auth/v1/token?grant_type=password", body, false, r =>
            {
                if (r.Ok) TakeSession(r.Obj);
                else if (r.Error == "invalid_grant" || r.Error == "Invalid login credentials") r.Error = "invalid_credentials";
                cb(r);
            }));
        }

        public void Signup(string username, string password, string country, Action<ApiResult> cb)
        {
            // Same flow as the web game: check the name, then sign up (autoconfirm is on), then sign in if needed.
            Rpc("username_available", new Dictionary<string, object> { ["p_name"] = username }, avail =>
            {
                if (avail.Ok && avail.Data is bool ok && !ok) { cb(new ApiResult { Error = "username_taken" }); return; }
                var body = new Dictionary<string, object>
                {
                    ["email"] = EmailFor(username), ["password"] = password,
                    ["data"] = new Dictionary<string, object> { ["username"] = username, ["country"] = country ?? "IN", ["ref"] = "" }
                };
                StartCoroutine(Send("POST", "/auth/v1/signup", body, false, r =>
                {
                    if (r.Ok && r.Obj.Str("access_token") != null) { TakeSession(r.Obj); cb(r); }
                    else if (r.Ok) Login(username, password, cb);
                    else cb(r);
                }));
            });
        }

        public void TryRestore(Action<bool> cb)
        {
            string rt = PlayerPrefs.GetString(PrefRefresh, "");
            if (string.IsNullOrEmpty(rt)) { cb(false); return; }
            Refresh(rt, cb);
        }

        void Refresh(string rt, Action<bool> cb)
        {
            var body = new Dictionary<string, object> { ["refresh_token"] = rt };
            StartCoroutine(Send("POST", "/auth/v1/token?grant_type=refresh_token", body, false, r =>
            {
                if (r.Ok) TakeSession(r.Obj);
                else if (r.Status >= 400 && r.Status < 500) Logout();
                cb(r.Ok);
            }));
        }

        public void EnsureSession(Action<bool> cb)
        {
            StartCoroutine(Ensure(cb));
        }

        bool _refreshing;
        IEnumerator Ensure(Action<bool> cb)
        {
            while (_refreshing) yield return null;
            if (!LoggedIn) { cb(false); yield break; }
            if (Time.realtimeSinceStartup <= _expiresAt) { cb(true); yield break; }
            _refreshing = true;
            bool done = false, valid = false;
            Refresh(_refresh, ok => { valid = ok; done = true; });
            while (!done) yield return null;
            _refreshing = false;
            cb(valid);
        }

        public void Logout()
        {
            SessionVersion++;
            GameServerClient.I.Close();
            _access = _refresh = null; UserId = null;
            PlayerPrefs.DeleteKey(PrefRefresh);
            PlayerPrefs.Save();
        }

        // ---------------- RPC ----------------
        public void Rpc(string fn, Dictionary<string, object> args, Action<ApiResult> cb)
        {
            if (LoggedIn && Time.realtimeSinceStartup > _expiresAt && !string.IsNullOrEmpty(_refresh))
            {
                Refresh(_refresh, ok => StartCoroutine(Send("POST", "/rest/v1/rpc/" + fn, args ?? new Dictionary<string, object>(), true, cb)));
                return;
            }
            StartCoroutine(Send("POST", "/rest/v1/rpc/" + fn, args ?? new Dictionary<string, object>(), true, cb));
        }
    }
}
