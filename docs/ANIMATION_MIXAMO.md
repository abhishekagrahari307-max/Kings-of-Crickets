# 3D cricketers: Mixamo / Blender animation pipeline

The game works **without any downloaded art**. In that case `CricketerRig` builds the low-poly procedural cricketers, as before.

If you drop in a rigged Humanoid character plus clips and run one menu item, every batter, bowler, fielder, keeper and umpire switches to the animated character. Gameplay code doesn't change: `CricketerRig.PlayShot/PlayDeliver/RunTo…` drive either the procedural rig or the Animator.

```
client/Assets/_Project/
  Art/Characters/Models/Cricketer.fbx          ← your character (With Skin). Optional: Cricketer_Keeper.fbx, Cricketer_Umpire.fbx
  Art/Characters/Animations/<clip>.fbx         ← one animation per file, named exactly as in the table below
  Art/Characters/Cricketer.controller          ← generated
  Resources/Characters/CharacterLibrary.asset  ← generated; read at runtime
Scripts/World/Animation/   CricketerAnimIds, CharacterLibrary, CricketerAnimator   (runtime)
Editor/Animation/          MixamoImportProcessor, CricketerAnimatorBuilder           (editor only)
```

## 1. Get a character

**Option A: Mixamo (fastest).** Go to mixamo.com → Characters, and pick any humanoid. Download it with:
- Format **FBX for Unity (.fbx)**
- Skin **With Skin**
- Pose **T-pose**

Save it as `Art/Characters/Models/Cricketer.fbx`.

**Option B: your own Blender model.**
1. Model at real scale, about 1.8 m tall, standing on the origin and facing **−Y**.
2. Auto-rig it on mixamo.com: upload the FBX/OBJ, place the markers, then download it as above. Or rig it yourself with a standard humanoid armature: hips → spine → chest → neck → head, plus arms and legs. With Rigify, export only the `DEF-` deform bones; Mixamo auto-rig is simpler.
3. Name the materials so the kit colours apply: something containing `shirt`/`jersey`/`top`, `trouser`/`pant`, and `helmet`/`cap`. The words are editable in `CharacterLibrary`. Every other material keeps its texture.
4. Export **File ▸ Export ▸ FBX** with these settings:

| Setting | Value |
|---|---|
| Limit to | Selected Objects (mesh + armature) |
| Object Types | Armature + Mesh |
| Apply Scalings | **FBX All** |
| Forward | **−Z Forward** |
| Up | **Y Up** |
| Apply Unit | ✔ |
| Use Space Transform | ✔ |
| Apply Transform | ✔ |
| Armature ▸ Add Leaf Bones | **✘** |
| Bake Animation | only for clip files |

Keep the polycount ≤ 10–15k tris. 22 characters are on screen at once on a phone.

## 2. Get the animations

On Mixamo, select **your character**, search for a clip and tune it. Then download with:
- Format **FBX for Unity**
- Skin **Without Skin** (keeps files small)
- 30 fps
- Keyframe reduction none

Tick **In Place** whenever Mixamo offers it. Gameplay moves the characters; root motion is baked away anyway.

Rename each file to the **exact** name below and drop it in `Art/Characters/Animations/`.

| File (`.fbx`) | Required | Loops | Mixamo search ideas | Stand-in if missing |
|---|---|---|---|---|
| `idle` | ✔ | ✔ | "Idle", "Breathing Idle" | – |
| `run` | ✔ | ✔ | "Running" (In Place) | – |
| `bat_stance` | ✔ | ✔ | "Baseball Idle", "Batter Idle"; a crouched idle works | idle |
| `bowl_deliver` | ✔ | | "Baseball Pitching", "Throw", "Overhand Throw" | – |
| `bat_straight` | ✔ | | "Baseball Hit", "Golf Drive" | – |
| `bat_defend` | | | "Block", short "Baseball Bunt" | bat_straight |
| `bat_cover` | | | "Baseball Hit" mirrored/trimmed, "Tennis Forehand" | bat_straight |
| `bat_pull` | | | "Baseball Hit" (strong), "Tennis Backhand" | bat_straight |
| `bat_hook` | | | "Baseball Hit High" | bat_straight |
| `bat_sweep` | | | "Kneeling" + swing, "Golf Putt" | bat_straight |
| `bat_loft` | | | "Baseball Home Run", "Golf Drive" | bat_straight |
| `bowl_runup` | | ✔ | "Running" (lighter), "Jog" | run |
| `field_ready` | | ✔ | "Goalkeeper Idle", "Ready Idle" | idle |
| `keeper_crouch` | | ✔ | "Crouch Idle", "Catcher Idle" | bat_stance/idle |
| `dive` | | | "Goalkeeper Diving Save", "Jump Dive" | field_ready/idle |
| `celebrate` | | | "Victory", "Fist Pump", "Cheering" | idle |
| `dejected` | | | "Defeated", "Sad Idle" | idle |

> Cricket-specific clips (a true cover drive or a bowling action) aren't on Mixamo. The baseball/tennis/golf clips above are close stand-ins. For accurate ones, animate in Blender on the same skeleton, or buy a cricket animation pack. Then export each action as its own FBX with the **Bake Animation** setting on and **Without Skin**, keeping the same names.

## 3. Import and build (Unity)

1. Copy the files in. `MixamoImportProcessor` sets everything automatically:
   - Humanoid rig. Clips copy the avatar of `Cricketer.fbx`, so import the model **first**. If you didn't, clips are reimported automatically when the model arrives.
   - Clip renamed from `mixamo.com` to the file name.
   - Loop flags as in the table.
   - Root rotation and position baked into the pose.
   - Animation events **`OnBallRelease`** (in `bowl_deliver`) and **`OnBatContact`** (in every `bat_*`).
2. Menu **Kings of Cricket ▸ 3. Build Cricketer Animator**. It:
   - Creates `Cricketer.controller`:
     - Locomotion blend idle↔run.
     - Stance, keeper and fielding postures.
     - Run-up → delivery.
     - 7 shot states picked by `ShotType`.
     - Dive, celebrate, dejected.
   - Fills `CharacterLibrary.asset` and lists the stand-ins in `missingClips`.
   - Switches animated characters **ON** only if the model and the 5 required clips exist. Otherwise the procedural rig stays and the dialog says what's missing.
3. Press Play. Re-run step 2 any time you add or replace clips; it's idempotent.
4. **Kings of Cricket ▸ Animated Characters On-Off** flips back to the procedural rig without deleting anything. This is handy for comparing performance on a low-end phone.

## 4. Timing: gameplay stays the authority

The match engine decides *when* the ball leaves the hand and *when* bat meets ball. This keeps the online server and Phase 1 parity exact. Animations are time-scaled to match:

- **Bowling:** `BowlingController` releases the ball 0.18 s after `PlayDeliver`.
  - The delivery clip's speed is set so that its frame at `DeliverReleaseNormalized` (default **0.55** of the clip) arrives at exactly 0.18 s.
- **Batting:** a swing lasts 0.42 s, and contact is 40% into it.
  - Each `bat_*` clip is scaled so its frame at `BatContactNormalized` (default **0.42**) lands there.
- **Speed limits:** the speed multiplier is clamped to 0.35×–4×. A very long clip stays readable; trim it in the import settings (Animation tab ▸ Start/End) if it looks rushed.
- **Running:** `run` is assumed to be authored at **6 m/s** (`RunClipSpeed`). Fielders run at 4–7 m/s, so the blend value keeps the feet roughly planted.

**Tuning per clip** (do this if the ball leaves before or after the hand):
1. Select the clip FBX ▸ Animation tab and scrub to the release (or contact) frame.
2. Read the normalized time (frame ÷ last frame).
3. Put that value in `CricketerAnimIds.DeliverReleaseNormalized` / `BatContactNormalized`.
4. Right-click the Animations folder ▸ **Reimport**, which moves the events, then re-run the builder.

If your clips differ a lot from each other, trim them all so the key moment sits at the same normalized time. This is easier than per-clip constants.

The `BallReleased` / `BatContact` C# events on `CricketerAnimator` fire from those animation events. Use them for **cosmetic** extras only (a sound, dust, bat-crack VFX), never to drive the result.

## 5. Props, kit and LOD

- **Props:**
  - The bat is attached to the **RightHand** bone of batters.
  - A helmet goes on the **Head** bone for batters and the keeper.
  - Adjust `batLocalPosition`/`batLocalEuler` in `CharacterLibrary` if the grip looks off on your skeleton. Untick `addHelmetToBatters` if your model already has one.
- **Kit:** shirt, trouser and helmet colours (team kits) are applied via `MaterialPropertyBlock` to materials whose names contain the slot words. No material copies are made, so batching survives.
- **Performance:**
  - Animator culling is `CullUpdateTransforms`, so off-screen fielders cost almost nothing.
  - Keep clips on **Optimal** compression (set by the importer).
  - For a low-end target, use a ≤ 8k-tri model and 2 bone influences: Project Settings ▸ Quality ▸ Skin Weights.
  - If the frame rate drops, flip **Animated Characters On-Off** to compare.

## 6. Troubleshooting

| Symptom | Fix |
|---|---|
| Still procedural characters | Read the builder's dialog. The model or a required clip is missing, or `useAnimatedCharacters` is off. Check the Console for `[KoC]`. |
| Character T-poses | The clip has its own avatar. Make sure `Cricketer.fbx` imported first, then Reimport the Animations folder. |
| "AnimationEvent 'OnBallRelease' has no receiver" | The clip is played by an Animator without `CricketerAnimator`. Only spawn characters through `CricketerRig.Create`. |
| Character slides or drifts | Download the clip with **In Place**. Root motion is already baked, but a moving hip can still drift; re-download with In Place. |
| Lying down or rotated 90° | Blender export axes: use −Z Forward, Y Up, Apply Transform, FBX All. |
| Bat floats | Tune `batLocalPosition/Euler` in Play mode, then copy the values back into the asset. |
| Wrong kit colours | Rename the materials in Blender to include `shirt`/`trouser`/`helmet`, or edit the slot words in `CharacterLibrary`. |
