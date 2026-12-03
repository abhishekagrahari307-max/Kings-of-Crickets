// Kings of Cricket — cross-scene session state (profile, owned cards, next match).
using System.Collections.Generic;
using KingsOfCricket.Rules;

namespace KingsOfCricket.Core
{
    public sealed class Profile
    {
        public string Id, Username, Avatar = "🏏", Country = "IN";
        public int Level = 1, Xp, Coins = 1500, Gems = 50, Rp, Matches, Wins, Losses;
        public Dictionary<string, int> Cards = new Dictionary<string, int>();   // key → level
        public List<string> Lineup = new List<string>();
        public Dictionary<string, int> Tours = new Dictionary<string, int>();   // stadium → wins

        public static Profile Guest()
        {
            var p = new Profile { Username = "Guest" };
            foreach (var k in GameData.Starters) p.Cards[k] = 1;
            return p;
        }

        public static Profile FromServerJson(Dictionary<string, object> me)
        {
            var profile = me.Obj("profile");
            var p = FromJson(profile ?? new Dictionary<string, object>());
            p.Id = me.Str("id"); p.Username = me.Str("username", "Player");
            p.Coins = me.Obj("wallet").Int("coins"); p.Gems = me.Obj("wallet").Int("gems");
            p.Cards.Clear();
            foreach (var item in me.Arr("cards") ?? new List<object>())
            {
                var card = item as Dictionary<string, object>;
                if (!string.IsNullOrEmpty(card.Str("key"))) p.Cards[card.Str("key")] = card.Int("level", 1);
            }
            p.Tours.Clear();
            foreach (var item in me.Arr("tours") ?? new List<object>())
            {
                var tour = item as Dictionary<string, object>;
                if (!string.IsNullOrEmpty(tour.Str("tour_id"))) p.Tours[tour.Str("tour_id")] = tour.Int("wins");
            }
            return p;
        }

        public static Profile FromJson(Dictionary<string, object> me)
        {
            var p = new Profile
            {
                Id = me.Str("id"), Username = me.Str("username", "Player"), Avatar = me.Str("avatar", "🏏"), Country = me.Str("country", "IN"),
                Level = me.Int("level", 1), Xp = me.Int("xp"), Coins = me.Int("coins"), Gems = me.Int("gems"), Rp = me.Int("rp"),
                Matches = me.Int("matches"), Wins = me.Int("wins"), Losses = me.Int("losses")
            };
            var cards = me.Arr("cards");
            if (cards != null) foreach (Dictionary<string, object> c in cards) p.Cards[c.Str("key")] = c.Int("level", 1);
            var lineup = me.Arr("lineup");
            if (lineup != null) foreach (var k in lineup) p.Lineup.Add((string)k);
            var tours = me.Obj("tours");
            if (tours != null) foreach (var kv in tours) p.Tours[kv.Key] = kv.Value is double d ? (int)d : 0;
            return p;
        }
    }

    /// <summary>What the Home screen asks the Match scene to play.</summary>
    public sealed class MatchRequest
    {
        public string Mode = "quick";      // quick | practice | tour | ranked | cup
        public string StadiumId = "mumbai";
        public int Overs = 2;
        public bool Online;                // true = Phase 2 authoritative WebSocket match; never submit local results
        public string Ticket;
        public int Fee;
        public Difficulty Difficulty = Difficulty.Normal;
    }

    public static class GameSession
    {
        public static Profile Profile;
        public static bool IsGuest => Profile == null || string.IsNullOrEmpty(Profile.Id);
        public static MatchRequest NextMatch = new MatchRequest();
        public static string LastResultText;
    }
}
