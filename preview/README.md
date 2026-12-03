# Interactive browser preview with a real 3D pitch

A standalone **Three.js/WebGL concept demo**, not a Unity build, Unity screenshot or validated reproduction of the native client. Its browser renderer is separate from the C# client and is not used for native gameplay.

## 3D scene

The preview opens directly on Play cricket and renders actual perspective geometry: a 20.12 m pitch, crease markings, stumps, procedural player meshes, a cricket ball, mown outfield, boundary rope, stadium tiers/seats and floodlight towers. These are deliberately simple placeholder assets, not realistic/licensed characters.

- Drag to orbit the camera; pinch or scroll to zoom.
- Presets: Pitch, Batting, Bowling and Stadium.
- Tap Next Ball, then a shot when the timing marker reaches green. The animated ball and bat are a simplified local timing exercise, not a complete cricket simulation.
- WebGL2 is required. If unavailable, the UI displays a graphics error; it does not silently substitute a flat illustration.
- Camera controls and GPU resources are disposed when navigating away.

Also includes Home navigation, sample club membership/chat, sample Cup bracket and illustrative League standings. All player identities, balances, scores and standings are sample data. No rewards are granted or fees charged.

No backend requests, authentication, database access, persistent storage or credentials are used. Refreshing resets demo state. The renderer and dependencies are bundled locally; no third-party CDN is needed at runtime. Real game integration must be tested in Unity separately.

## Run

From the repository root:

```bash
python -m http.server 3000 --bind 0.0.0.0 --directory preview
```

Open the server URL in a browser. On the same computer use `http://localhost:3000`; in Arena use the live preview panel. Only serve this directory, not the repository root.

## Rebuild 3D bundle

Requires Node.js and npm:

```bash
cd preview
npm ci
npm run build
```

`ground3d.js` is the editable Three.js source; `ground3d.bundle.js` is the committed browser-ready bundle. The small interface controller remains `app.js`. Three.js is MIT-licensed; see `THREE-LICENSE.txt` and the bundle's license notice.

## Checks performed

- Bundle build, JavaScript syntax checks and local HTTP serving.
- Real headless Chromium with software WebGL rendered the 3D scene, switched camera views, exercised ball/shot controls, navigated away and recreated the renderer.
- Local chat escaping/membership and other sample screens were exercised by smoke checks.
- Desktop and 390px-wide mobile-emulation screenshots inspected; no horizontal mobile overflow or page exceptions in the browser check.
- This is **not** a real-phone GPU/performance test, native touch acceptance test, Unity compile, full cricket simulation or APK validation.

This preview does not deploy or change the Render backend, Vercel website or Unity application.
