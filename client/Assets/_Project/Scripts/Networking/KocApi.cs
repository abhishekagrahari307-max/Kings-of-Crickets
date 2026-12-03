// Kings of Cricket — typed wrappers over the Phase 1 RPCs used by the Unity client.
using System;
using System.Collections.Generic;
using KingsOfCricket.Core;

namespace KingsOfCricket.Networking
{
    public static class KocApi
    {
        static SupabaseClient C => SupabaseClient.I;

        /// <summary>Loads the signed-in player's profile + owned cards into GameSession.</summary>
        public static void RefreshProfile(Action<ApiResult> cb)
        {
            C.Rpc("get_me", null, r =>
            {
                if (r.Ok && r.Obj != null) GameSession.Profile = Profile.FromJson(r.Obj);
                cb?.Invoke(r);
            });
        }

        /// <summary>Server charges the entry fee and returns a single-use ticket (valid 3 h).</summary>
        public static void StartMatch(string mode, string stadium, int overs, Action<ApiResult> cb)
        {
            var args = new Dictionary<string, object>
            {
                ["p_mode"] = mode, ["p_stadium"] = stadium, ["p_overs"] = overs, ["p_code"] = null, ["p_extra"] = false
            };
            C.Rpc("start_match", args, r =>
            {
                if (r.Ok && r.Obj != null && r.Obj.Obj("me") != null) GameSession.Profile = Profile.FromJson(r.Obj.Obj("me"));
                cb(r);
            });
        }

        /// <summary>Server validates the result (completed match, plausible score, real time per ball) and pays rewards.</summary>
        public static void FinishMatch(string ticket, Dictionary<string, object> payload, Action<ApiResult> cb)
        {
            var args = new Dictionary<string, object> { ["p_ticket"] = ticket, ["p"] = payload };
            C.Rpc("finish_match", args, r =>
            {
                if (r.Ok && r.Obj != null && r.Obj.Obj("me") != null) GameSession.Profile = Profile.FromJson(r.Obj.Obj("me"));
                cb(r);
            });
        }

        public static string ErrorText(string code)
        {
            switch (code)
            {
                case "network": return "No connection. Check your internet.";
                case "invalid_credentials": return "Wrong username or password.";
                case "username_taken": return "That username is taken.";
                case "insufficient_coins": return "Not enough coins.";
                case "insufficient_gems": return "Not enough gems.";
                case "stadium_locked": return "Stadium locked — level up first.";
                case "incomplete_match": return "Result rejected (match not completed).";
                case "too_fast": return "Result rejected (too fast).";
                case "invalid_score": return "Result rejected (invalid score).";
                case "ticket_used": return "This match was already submitted.";
                case "ticket_expired": return "Match ticket expired.";
                case "weak_password": return "Password must be at least 6 characters.";
                default: return string.IsNullOrEmpty(code) ? "Something went wrong." : code.Replace('_', ' ');
            }
        }
    }
}
