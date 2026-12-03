# Unity 6 setup and Android build

> Current integration status and required acceptance tests: [LAUNCH_CHECKLIST.md](LAUNCH_CHECKLIST.md). The scripts have syntax/contract checks, but have not been compiled or played in Unity in Arena.

## 1. Install and create the project

Install **Unity 6** in Unity Hub with **Android Build Support**, OpenJDK, Android SDK and NDK. Create a **Universal 3D (URP)** project named `KingsOfCricket`.

Close Unity, copy `client/Assets/_Project` from this branch into that project's `Assets/` directory, then reopen. Unity generates asset metadata on import. This source distribution does not include a pre-created `Packages/` or `ProjectSettings/` directory; those come from your selected URP template.

Wait for compilation. Fix any Console errors before setup or building. A C# parser pass is not a semantic compiler/API compatibility check.

## 2. Generate scenes/settings

Run **Kings of Cricket → 1. Setup Project**. It creates scenes, configures URP/mobile materials and Android IL2CPP/ARM64 settings.

- Open **`01_Boot`** and press Play for loading, authentication, Home and online play.
- Playing **`03_Match`** directly without a loaded session starts a short offline test game.
- **`02_Home`** includes Clubs/chat, Kings Cup and League navigation. Guests must sign in to use these features.

## 3. Live server configuration

`Scripts/Core/AppConfig.cs` is already configured:

```csharp
public const string MatchServerWs = "wss://kings-of-cricket-server.onrender.com/v1/ws";
```

`ServerApi` derives `https://kings-of-cricket-server.onrender.com` for REST. Do not add a second independent base URL. The Supabase URL/publishable key in this file are public authentication settings; never add a service-role key or database URI.

**Deploy backend v0.3.0 first** for explicit-abandon support. See the launch checklist for verification. Render Free may have a cold start; the client warms the health endpoint and retries initial connections.

For local development only, use `ws://10.0.2.2:8090/v1/ws` from the Android emulator or your PC LAN IP from a phone on the same Wi-Fi. Production Android builds must use TLS (`wss://`).

## 4. Online/offline ownership

- Signed-in matches use **`ServerMatchController`** with `GameServerClient` and canonical server events. Do not call `JoinMatch` before `AUTH_OK` or create a parallel local match to decide the result.
- **`MatchManager`** handles offline presentation/rules and delegates when `NextMatch.Online` is true. Offline matches do not submit rewards.
- Profile refresh uses `/v1/me`; the server imports the original Phase 1 account once. The two phases' balances are not continuously synchronized.
- REST callbacks carry typed `ApiResult` objects. Existing `ServerApi` methods are callback-based `void`, **not** coroutines to pass to `StartCoroutine`.
- Live chat and season changes arrive through `GameServerClient.OnMessage`. There is no `Instance.OnServerEvent` interface.

The standalone `KocApi` Phase 1 helpers are legacy compatibility code and are not used for current match/profile flows.

## 5. Optional character assets

Procedural low-poly cricketers are available without downloads. Optional humanoid assets:

1. Add `Cricketer.fbx` to `Art/Characters/Models/`.
2. Add in-place clips to `Art/Characters/Animations/`.
3. Run **Kings of Cricket → 3. Build Cricketer Animator**.

See [ANIMATION_MIXAMO.md](ANIMATION_MIXAMO.md). No Mixamo/third-party FBX assets are bundled.

## 6. Test and build

Complete the Editor/device tests in the launch checklist with dedicated accounts. Then run **Kings of Cricket → 2. Build Android APK**. Expected output: `Builds/KingsOfCricket.apk`.

```bash
adb install -r Builds/KingsOfCricket.apk
```

The build helper is configured to throw/fail if the Android build does not succeed. Unity compilation, Android packaging and on-device input/performance must be checked locally. Arena has not produced an APK.

For Play Store distribution, configure a private signing keystore and signed AAB separately. Never commit signing keys.

Batch build on a machine with a licensed/configured Unity installation:

```bash
Unity -batchmode -nographics -projectPath KingsOfCricket \
  -executeMethod KingsOfCricket.EditorTools.KocProjectSetup.CiBuild -quit -logFile build.log
```

## Troubleshooting

- **Menu absent:** inspect script errors; keep `Editor/` inside `_Project`.
- **Pink materials:** use a Universal 3D project and run URP setup.
- **Gradle/JDK failure:** verify Unity Hub Android modules and SDK/NDK versions.
- **Server unavailable:** verify `/v1/health`, allow cold-start time, check the WSS endpoint and network.
- **Old profile/wallet:** use the Phase 2 profile refresh, not Phase 1 `get_me`.
- **`unknown_type` when abandoning:** deploy backend v0.3.0, then retry on a new test match.
- **Missing glyphs/overlapping UI:** validate font coverage and target-device layout before release; not tested in Arena.
