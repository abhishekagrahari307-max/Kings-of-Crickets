# Unity setup and Android build

## 1. Install
- **Unity Hub**, then **Unity 6 (6000.0 LTS or newer)** with these modules:
  - Android Build Support
  - OpenJDK
  - Android SDK & NDK Tools
- **Disk:** about 15 GB. **RAM:** 8 GB minimum.

## 2. Create the project
1. In Unity Hub, choose **New project ▸ Universal 3D** (URP). Name it `KingsOfCricket`.
2. Close Unity. Copy this repo's `client/Assets/_Project` folder into the new project's `Assets/` folder.
3. Re-open the project and wait for the scripts to compile. The Console should show 0 errors.

## 3. One-click setup
Use the menu **Kings of Cricket ▸ 1. Setup Project**. It does the following:
- Switches the platform to Android and sets the Player settings:
  - `app.kingsofcricket.game`
  - IL2CPP, ARM64, min API 26
  - portrait orientation, linear colour space, internet permission
- Configures URP for mobile: HDR off, MSAA ×2, soft shadows, shadow distance 45 m.
- Creates `01_Boot`, `02_Home` and `03_Match` in `Assets/_Project/Scenes` and adds them to Build Settings.
- Opens `03_Match`.

Press **Play** in `03_Match` to try the test match. The defaults are 1 over, 2 wickets, and you bowl first.
For the full flow (login, then home, then match), open `01_Boot` and press Play.

Other menu items:
- `Recreate Scenes`
- `Configure Android only`
- `Configure URP only`

## 4. Build the APK
Use **Kings of Cricket ▸ 2. Build Android APK**. The output is `Builds/KingsOfCricket.apk`.
Install it with `adb install -r Builds/KingsOfCricket.apk`, or copy it to the phone.

For Play Store releases, create a keystore in *Project Settings ▸ Player ▸ Publishing Settings*. Then switch to an AAB with *Build Settings ▸ Build App Bundle*.

**CI / headless build:**
```bash
Unity -batchmode -nographics -projectPath KingsOfCricket \
  -executeMethod KingsOfCricket.EditorTools.KocProjectSetup.CiBuild -quit -logFile build.log
```

## 5. Point the client at the server
In `Scripts/Core/AppConfig.cs`:
- `SupabaseUrl` / `SupabasePublishableKey`: the Phase 1 project. These are public values and are already set.
- `MatchServerWs`: the Phase 2 server. Use these values:
  - `ws://10.0.2.2:8090/v1/ws` for the Android emulator talking to a server on your PC.
  - `ws://<PC-LAN-IP>:8090/v1/ws` for a real phone on the same Wi-Fi.
  - `wss://your-server.example.com/v1/ws` in production. Android blocks plain `ws://` in release builds unless cleartext is allowed, so production must use TLS.

**Never put a service-role key in the Unity project.**

## 6. Using the authoritative server from gameplay
`GameServerClient` connects with the player's Phase 1 token:
```csharp
var gs = GameServerClient.I;
gs.OnMessage += m => { /* switch (m.Str("type")) … render CANONICAL_EVENT, show AWAIT_BOWL UI, etc. */ };
gs.Connect(SupabaseClient.I.AccessToken);
gs.JoinMatch("quick", "mumbai", overs: 2, difficulty: "normal");
// bowling turn:  gs.Bowl("off", "good", "fast", "swing", "attack");
// batting:       gs.Bat("cover", meterProgress, frontFoot: true, power: false);
```
The offline `MatchManager` uses the local C# `MatchEngine`, which is identical to the server rules. Practice and offline play therefore feel the same as online play, but only server matches pay rewards.

## Troubleshooting
| Symptom | Fix |
|---|---|
| Pink materials | The project is not URP. Create it from the *Universal 3D* template, or run *Configure URP only*. |
| `Kings of Cricket` menu missing | Script compile errors. Check the Console. The `Editor/` folder must stay inside `_Project`. |
| Gradle/JDK errors | In Unity Hub ▸ Installs ▸ Modules, re-add OpenJDK and Android SDK & NDK. |
| Phone can't reach server | Use the PC's LAN IP rather than localhost, and open port 8090 in the firewall. |
| Text shows squares | uGUI's default font lacks emoji. The project uses plain text only. |

## Optional: animated 3D cricketers (Mixamo / Blender)
Out of the box the game uses procedural low-poly cricketers, so nothing has to be downloaded.

For rigged, animated players:
1. Put `Cricketer.fbx` in `Assets/_Project/Art/Characters/Models/`.
2. Put the clips (`idle`, `run`, `bat_stance`, `bowl_deliver`, `bat_straight`, plus optional extras) in `Art/Characters/Animations/`.
3. Run **Kings of Cricket ▸ 3. Build Cricketer Animator**.

Full guide: [ANIMATION_MIXAMO.md](ANIMATION_MIXAMO.md).

## Pointing the app at your deployed server
Set `AppConfig.MatchServerWs` to `wss://<your-server>/v1/ws`. `ServerApi` (clubs/cup/league REST) derives `https://<your-server>` from it automatically.
