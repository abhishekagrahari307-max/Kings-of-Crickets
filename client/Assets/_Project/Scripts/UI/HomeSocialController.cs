// Stage 2.6 screens. Shares HomeController's navigation and profile bar; no prefab wiring.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using KingsOfCricket.Core;
using KingsOfCricket.Networking;
using UnityEngine;
using UnityEngine.UI;

namespace KingsOfCricket.UI
{
    public sealed partial class HomeController
    {
        string _socialTab = "";
        RectTransform _socialContent;
        Text _socialStatus, _chat;
        float _socialY;
        bool _socialBusy, _chatLoading, _chatDirty, _openingMatch;
        GameServerClient _socialSocket;
        long _oldestMessage;
        int _chatVersion;
        readonly List<Dictionary<string, object>> _messages = new List<Dictionary<string, object>>();

        void StartSocial()
        {
            _socialSocket = GameServerClient.I;
            _socialSocket.OnMessage += SocialEvent;
            if (!GameSession.IsGuest)
            {
                EnsureSocialConnection();
                ServerApi.RefreshProfile(r => { if (this != null && r.Ok) RefreshTop(); });
            }
        }

        void OnDestroy() { if (_socialSocket != null) _socialSocket.OnMessage -= SocialEvent; }

        void EnsureSocialConnection()
        {
            if (GameSession.IsGuest || GameServerClient.I.Connected || GameServerClient.I.Connecting) return;
            SupabaseClient.I.EnsureSession(ok =>
            {
                if (this != null && ok) GameServerClient.I.Connect(SupabaseClient.I.AccessToken);
            });
        }

        void SocialEvent(Dictionary<string, object> m)
        {
            if ((m.Str("type") == "CLUB_MESSAGE" || m.Str("type") == "AUTH_OK") && _socialTab == "chat") LoadChat(false);
            if (m.Str("type") == "SEASON_ENDED")
            {
                Toast("Season ended. Refreshing your standing and rewards…");
                ServerApi.RefreshProfile(r => { if (this != null && r.Ok) RefreshTop(); });
                if (_socialTab == "league") OpenLeague();
            }
            // Restore an interrupted match before offering another paid match.
            if (m.Str("type") == "RESUMED" && !GameSession.IsGuest && !_openingMatch)
            {
                _openingMatch = true;
                GameSession.NextMatch.Online = true;
                GameSession.NextMatch.Mode = m.Str("mode", GameSession.NextMatch.Mode);
                GameSession.NextMatch.StadiumId = m.Str("stadium", GameSession.NextMatch.StadiumId);
                GameSession.NextMatch.Overs = m.Int("overs", GameSession.NextMatch.Overs);
                SceneFlow.Match();
            }
        }

        bool SocialPage(string title, string tab)
        {
            if (GameSession.IsGuest) { ShowLogin(); Toast("Log in to use online features."); return false; }
            Clear(); _socialTab = tab; _socialY = 0; _chatVersion++; _chatLoading = false; _chatDirty = false;
            EnsureSocialConnection();
            UIFactory.Label(UIFactory.Box("Heading", _page, new Vector2(.5f, 1), new Vector2(1000, 90), Vector2.zero), title, 52, UIFactory.Gold);
            _socialStatus = UIFactory.Label(UIFactory.Box("Status", _page, new Vector2(.5f, 1), new Vector2(1000, 80), new Vector2(0, -95)), "Loading…", 28, UIFactory.Muted);
            _socialStatus.supportRichText = false;
            var viewport = UIFactory.Rect("Scroll", _page, Vector2.zero, Vector2.one, new Vector2(10, 180), new Vector2(-10, -190));
            UIFactory.Panel(viewport, UIFactory.Navy, false);
            viewport.gameObject.AddComponent<RectMask2D>();
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _socialContent = UIFactory.Rect("Content", viewport, new Vector2(0, 1), Vector2.one);
            _socialContent.pivot = new Vector2(.5f, 1);
            scroll.viewport = viewport; scroll.content = _socialContent; scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            UIFactory.Button(_page, "Back", "← HOME", UIFactory.NavyLight, new Vector2(.5f, 0), new Vector2(600, 110), new Vector2(0, 65), ShowMain, 36);
            return true;
        }

        RectTransform Row(float height)
        {
            var row = UIFactory.Rect("Row", _socialContent, new Vector2(0, 1), Vector2.one);
            row.pivot = new Vector2(.5f, 1); row.sizeDelta = new Vector2(-30, height);
            row.anchoredPosition = new Vector2(0, -_socialY);
            _socialY += height + 18;
            _socialContent.sizeDelta = new Vector2(0, _socialY);
            return row;
        }

        Text Info(string text, float height = 120)
        {
            var label = UIFactory.Label(Row(height), text, 32, UIFactory.TextC, TextAnchor.UpperLeft, FontStyle.Normal);
            label.supportRichText = false; label.verticalOverflow = VerticalWrapMode.Truncate;
            return label;
        }

        void ActionButton(string label, Action action, bool enabled = true)
        {
            var b = UIFactory.Button(Row(100), label, label, UIFactory.Blue, new Vector2(.5f, .5f), new Vector2(920, 100), Vector2.zero, action, 32);
            b.GetComponentInChildren<Text>().supportRichText = false;
            b.interactable = enabled;
        }

        InputField Entry(string hint, int limit)
        {
            var field = UIFactory.Input(Row(110), hint, hint, new Vector2(.5f, .5f), new Vector2(920, 110), Vector2.zero);
            field.contentType = InputField.ContentType.Standard; field.characterLimit = limit;
            return field;
        }

        // Request responses may arrive after Back, navigation, destruction or logout. Never paint the wrong page.
        void Query(Action<Action<ApiResult>> send, Action<ApiResult> success, Action<ApiResult> failure = null)
        {
            int page = _pageVersion; int session = SupabaseClient.I.SessionVersion;
            send(r =>
            {
                if (this == null || page != _pageVersion || session != SupabaseClient.I.SessionVersion) return;
                _socialStatus.text = r.Ok ? "" : ServerApi.ErrorText(r.Error);
                if (r.Ok) success(r); else failure?.Invoke(r);
            });
        }

        void Write(Action<Action<ApiResult>> send, Action success)
        {
            if (_socialBusy) { Toast("Please wait…"); return; }
            _socialBusy = true;
            int page = _pageVersion; int session = SupabaseClient.I.SessionVersion;
            send(r =>
            {
                if (this == null) return;
                _socialBusy = false;
                if (session != SupabaseClient.I.SessionVersion) return;
                if (r.Ok)
                {
                    ServerApi.RefreshProfile(p => { if (this != null && p.Ok) RefreshTop(); });
                    if (page == _pageVersion) success?.Invoke();
                }
                else if (page == _pageVersion) { _socialStatus.text = ServerApi.ErrorText(r.Error); Toast(ServerApi.ErrorText(r.Error)); }
            });
        }

        void Confirm(string question, Action yes, Action back)
        {
            if (!SocialPage("PLEASE CONFIRM", "confirm")) return;
            _socialStatus.text = ""; Info(question, 220);
            ActionButton("CONFIRM", yes); ActionButton("CANCEL", back);
        }

        void OpenClubs()
        {
            if (!SocialPage("CLUBS", "clubs")) return;
            Query(ServerApi.MyClub, r => ShowClub(r.Obj), r =>
            {
                if (r.Error != "not_in_club") return; // network/auth errors are NOT an empty membership
                _socialStatus.text = "You are not in a club.";
                ActionButton("FIND A CLUB", () => BrowseClubs(""));
                ActionButton("CREATE CLUB · 1000 COINS", CreateClubPage);
            });
        }

        void BrowseClubs(string search)
        {
            if (!SocialPage("FIND A CLUB", "browse")) return;
            var input = Entry("Club name or tag", 24); input.text = search;
            ActionButton("SEARCH", () => BrowseClubs(input.text.Trim()));
            Query(cb => ServerApi.Clubs(search, cb), r =>
            {
                var clubs = r.Obj.Arr("clubs") ?? new List<object>();
                if (clubs.Count == 0) Info("No clubs found. Try another name.");
                foreach (var item in clubs)
                {
                    var c = item as Dictionary<string, object>;
                    Info(c.Str("name") + " [" + c.Str("tag") + "]\n" + c.Int("members") + "/30 members · " + c.Str("points") + " points · Level " + c.Int("minLevel"));
                    string id = c.Str("id");
                    ActionButton("JOIN " + c.Str("name"), () => Write(cb => ServerApi.JoinClub(id, cb), OpenClubs), c.Bool("isOpen") && c.Int("members") < 30);
                }
                ActionButton("CREATE YOUR OWN CLUB", CreateClubPage);
            });
        }

        void CreateClubPage()
        {
            if (!SocialPage("CREATE CLUB", "create")) return;
            _socialStatus.text = "Costs 1000 coins. Name: 3–24 letters, digits, spaces, _ or -.";
            var name = Entry("Club name", 24); var tag = Entry("Tag (optional)", 5); var description = Entry("Description (optional)", 120);
            ActionButton("CREATE · SPEND 1000 COINS", () =>
            {
                string n = name.text.Trim(), t = tag.text.Trim(), d = description.text.Trim();
                if (!System.Text.RegularExpressions.Regex.IsMatch(n, "^[A-Za-z0-9 _-]{3,24}$")) { Toast("Invalid club name."); return; }
                Confirm("Create " + n + " for 1000 coins?", () => Write(cb => ServerApi.CreateClub(n, t, "🏏", d, cb), OpenClubs), CreateClubPage);
            });
        }

        void ShowClub(Dictionary<string, object> data)
        {
            var club = data.Obj("club"); string role = data.Str("myRole", "member");
            Info(club.Str("name") + " [" + club.Str("tag") + "]\n" + club.Str("description") + "\nPoints: " + club.Str("points") + " · Your role: " + role, 180);
            ActionButton("LIVE CHAT", OpenChat);
            if (role != "member") ActionButton("CLUB SETTINGS", () => ClubSettings(club));
            ActionButton("LEAVE CLUB", () => Confirm("Leave this club? If you are the owner, ownership is transferred automatically.", () => Write(ServerApi.LeaveClub, OpenClubs), OpenClubs));
            Info("MEMBERS", 65);
            foreach (var item in data.Arr("members") ?? new List<object>())
            {
                var member = item as Dictionary<string, object>;
                string id = member.Str("userId"), name = member.Str("username"), targetRole = member.Str("role");
                Info(name + " · " + targetRole + "\nLevel " + member.Int("level") + " · " + member.Int("rp") + " RP", 100);
                if (id == GameSession.Profile.Id) continue;
                if (role == "owner")
                {
                    string nextRole = targetRole == "admin" ? "member" : "admin";
                    ActionButton("SET " + name + " AS " + nextRole.ToUpperInvariant(), () => Confirm("Change " + name + " to " + nextRole + "?", () => Write(cb => ServerApi.SetRole(id, nextRole, cb), OpenClubs), OpenClubs));
                    ActionButton("TRANSFER OWNERSHIP TO " + name, () => Confirm("Make " + name + " owner? You will no longer own this club.", () => Write(cb => ServerApi.SetRole(id, "owner", cb), OpenClubs), OpenClubs));
                }
                if (role == "owner" || (role == "admin" && targetRole == "member"))
                    ActionButton("KICK " + name, () => Confirm("Remove " + name + "?", () => Write(cb => ServerApi.Kick(id, cb), OpenClubs), OpenClubs));
            }
        }

        void ClubSettings(Dictionary<string, object> club)
        {
            if (!SocialPage("CLUB SETTINGS", "settings")) return;
            _socialStatus.text = "Server enforces owner/admin permissions.";
            var description = Entry("Description", 120); description.text = club.Str("description", "");
            var minLevel = Entry("Minimum level: 1–999", 3); minLevel.contentType = InputField.ContentType.IntegerNumber; minLevel.text = club.Int("minLevel", 1).ToString();
            bool open = club.Bool("isOpen");
            Button toggle = null;
            toggle = UIFactory.Button(Row(100), "Open", open ? "OPEN TO JOIN" : "CLOSED TO JOIN", UIFactory.Blue, new Vector2(.5f, .5f), new Vector2(920, 100), Vector2.zero, () => { open = !open; UIFactory.SetButtonText(toggle, open ? "OPEN TO JOIN" : "CLOSED TO JOIN"); }, 32);
            ActionButton("SAVE", () =>
            {
                if (!int.TryParse(minLevel.text, out int level) || level < 1 || level > 999) { Toast("Minimum level must be 1–999."); return; }
                var changes = new Dictionary<string, object> { ["description"] = description.text.Trim(), ["isOpen"] = open, ["minLevel"] = level };
                Write(cb => ServerApi.UpdateClub(changes, cb), OpenClubs);
            });
        }

        void OpenChat()
        {
            if (!SocialPage("CLUB CHAT", "chat")) return;
            _messages.Clear(); _oldestMessage = 0;
            var input = Entry("Message (max 200 characters)", 200);
            ActionButton("SEND", () =>
            {
                string body = input.text.Trim(); if (body.Length == 0) return;
                Write(cb => ServerApi.SendClubMessage(body, cb), () => { if (input.text.Trim() == body) input.text = ""; LoadChat(false); });
            });
            ActionButton("REFRESH", () => LoadChat(false));
            ActionButton("OLDER MESSAGES", () => LoadChat(true));
            _chat = Info("Loading chat…", 1100);
            LoadChat(false);
        }

        void LoadChat(bool older)
        {
            if (_socialTab != "chat") return;
            if (_chatLoading) { _chatDirty = true; return; }
            _chatLoading = true; int version = ++_chatVersion;
            Query(cb => ServerApi.ClubMessages(older ? _oldestMessage : 0, 50, cb), r =>
            {
                if (version != _chatVersion) return;
                _chatLoading = false;
                var incoming = r.Obj.Arr("messages") ?? new List<object>();
                foreach (var item in incoming)
                {
                    var msg = item as Dictionary<string, object>;
                    if (msg == null || _messages.Exists(x => x.Str("id") == msg.Str("id"))) continue;
                    _messages.Add(msg);
                }
                _messages.Sort((a, b) => a.Num("id").CompareTo(b.Num("id")));
                if (_messages.Count > 0) _oldestMessage = (long)_messages[0].Num("id");
                var text = new StringBuilder();
                foreach (var msg in _messages) text.AppendLine(msg.Str("username") + ": " + msg.Str("body") + "\n");
                _chat.text = text.Length == 0 ? "No messages yet." : text.ToString();
                float height = Mathf.Max(1100, _chat.preferredHeight + 60);
                var row = (RectTransform)_chat.transform.parent;
                float delta = height - row.sizeDelta.y;
                row.sizeDelta = new Vector2(row.sizeDelta.x, height); _socialY += delta;
                _socialContent.sizeDelta = new Vector2(0, _socialY);
                _socialStatus.text = older && incoming.Count == 0 ? "No older messages." : "Max 3 messages per 10 seconds.";
                if (_chatDirty) { _chatDirty = false; LoadChat(false); }
            }, _ => _chatLoading = false);
        }

        void OpenCup()
        {
            if (!SocialPage("KINGS CUP", "cup")) return;
            Query(ServerApi.Cup, r =>
            {
                var cup = r.Obj.Obj("cup"); var rules = r.Obj.Obj("rules"); var prize = rules.Obj("championReward");
                Info("Titles: " + r.Obj.Int("titles") + " · " + rules.Int("overs", 2) + " overs per round\nChampion bonus: " + prize.Int("coins") + " coins + " + prize.Int("gems") + " gems");
                bool active = cup != null && cup.Str("status") == "active";
                if (!active) ActionButton("START NEW CUP", () => Write(ServerApi.StartCup, OpenCup));
                if (cup == null) return;
                Info(cup.Str("status").ToUpperInvariant() + " · " + cup.Str("roundName"));
                if (active)
                {
                    ActionButton(string.IsNullOrEmpty(cup.Str("pendingMatchId")) ? "PLAY NEXT ROUND" : "RESUME ROUND", () => Play("cup", "mumbai", 2));
                    ActionButton("FORFEIT CUP", () => Confirm("Forfeit this cup? You will be eliminated.", () => Write(ServerApi.ForfeitCup, OpenCup), OpenCup));
                    if (string.IsNullOrEmpty(cup.Str("pendingMatchId")))
                        Query(ServerApi.CupNext, next => Info("Next opponent: " + next.Obj.Str("name") + "\n" + next.Obj.Str("roundName") + " · " + next.Obj.Str("stadium")));
                }
                var bracket = cup.Obj("bracket"); var teams = bracket.Arr("teams") ?? new List<object>();
                int round = 0;
                foreach (var item in bracket.Arr("rounds") ?? new List<object>())
                {
                    Info(new[] { "QUARTER-FINALS", "SEMI-FINALS", "FINAL" }[round++], 70);
                    foreach (var tieItem in item as List<object> ?? new List<object>())
                    {
                        var tie = tieItem as Dictionary<string, object>;
                        string Team(int slot) => slot >= 0 && slot < teams.Count ? (teams[slot] as Dictionary<string, object>).Str("name", "TBD") : "TBD";
                        Info(Team(tie.Int("a", -1)) + " vs " + Team(tie.Int("b", -1)) + "\n" + (tie.Str("winner") == null ? "Pending" : "Winner: " + Team(tie.Int("winner", -1))) + " " + tie.Str("score"), 130);
                    }
                }
            });
        }

        void OpenLeague()
        {
            if (!SocialPage("RANKED LEAGUE", "league")) return;
            Query(ServerApi.League, r =>
            {
                var season = r.Obj.Obj("season"); var me = r.Obj.Obj("me"); var league = me.Obj("league"); var prize = me.Obj("seasonReward");
                Info(season.Str("name", "Season pending") + "\nEnds (UTC): " + season.Str("endsAt") + "\n" + league.Str("name") + " · " + me.Int("rp") + " RP · Rank " + me.Str("rank"), 190);
                Info("Entry: " + league.Int("fee") + " coins · 3 overs\nSeason reward: " + prize.Int("coins") + " coins, " + prize.Int("gems") + " gems\nRanked participation required for season rewards.", 170);
                ActionButton("PLAY RANKED · " + league.Int("fee") + " COINS", () => Play("ranked", "mumbai", 3));
                ActionButton("REFRESH", OpenLeague); ActionButton("PAST SEASONS", LeagueHistory);
                foreach (var item in r.Obj.Arr("top") ?? new List<object>())
                {
                    var p = item as Dictionary<string, object>;
                    Info("#" + p.Int("rank") + "  " + p.Str("username") + " · " + p.Int("rp") + " RP\n" + p.Str("league") + " · " + p.Str("club", "No club"), 100);
                }
            });
        }

        void LeagueHistory()
        {
            if (!SocialPage("PAST SEASONS", "history")) return;
            Query(ServerApi.LeagueHistory, r =>
            {
                var seasons = r.Obj.Arr("seasons") ?? new List<object>();
                if (seasons.Count == 0) Info("No past ranked season rewards yet.");
                foreach (var item in seasons)
                {
                    var s = item as Dictionary<string, object>;
                    Info(s.Str("name") + " · " + s.Str("tier") + "\nFinal " + s.Int("finalRp") + " RP → " + s.Int("newRp") + " RP\nAwarded " + s.Int("coins") + " coins + " + s.Int("gems") + " gems", 170);
                }
            });
        }
    }
}
