// Kings of Cricket — scene loading helper.
using UnityEngine.SceneManagement;

namespace KingsOfCricket.Core
{
    public static class SceneFlow
    {
        public static void Home() => SceneManager.LoadScene(GameConstants.SceneHome);
        public static void Match() => SceneManager.LoadScene(GameConstants.SceneMatch);
        public static void Boot() => SceneManager.LoadScene(GameConstants.SceneBoot);
    }
}
