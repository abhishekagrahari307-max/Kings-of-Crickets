// Kings of Cricket — connection settings. Only PUBLIC values belong here.
// The publishable key is designed to ship in clients; all writes go through server-validated RPCs.
// NEVER put a service_role / secret key in the Unity project.
namespace KingsOfCricket.Core
{
    public static class AppConfig
    {
        public const string SupabaseUrl = "https://qznlpynwpaxegnlxhfyf.supabase.co";
        public const string SupabasePublishableKey = "sb_publishable_ppn8ec-ypQu9zi1IQifZew_M5-Zg8fi";
        public const string PlayerEmailDomain = "players.kingsofcricket.app"; // Phase 1 synthetic login email
        // Phase 2 Node server. Local: emulator → host. Production (Render): "wss://<name>.onrender.com/v1/ws"
        // (wss is required on Android release builds). ServerApi derives https://<name>.onrender.com from this.
        public const string MatchServerWs = "wss://kings-of-cricket-server.onrender.com/v1/ws";
        public const int RequestTimeoutSec = 15;
    }
}
