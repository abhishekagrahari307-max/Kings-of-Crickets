# Interactive browser concept preview

This is a standalone **illustrative UI demo**, not a Unity build, Unity screenshot or validated reproduction of the native client layout. Its browser renderer is separate from the C# client and is not used for native gameplay.

Includes Home navigation, sample club membership/chat, a sample Cup bracket, illustrative League standings, and a simplified canvas batting/timing exercise. All player identities, balances, scores and standings are sample data. Reward/fee reference values mirror the existing rules, but no rewards are granted or fees charged.

No backend requests, authentication, database access, persistent storage or credentials are used. Refreshing resets demo state. Real game integration must be tested in Unity separately.

## Run

From the repository root:

```bash
python -m http.server 3000 --bind 0.0.0.0 --directory preview
```

Open the server URL in a browser. For same-computer use, `http://localhost:3000` works. In Arena, use the live preview panel. Never run the static server from the repository root without `--directory preview`; only the demo directory should be exposed.

## Checks performed

- `node --check preview/app.js`.
- Local HTTP request returns the HTML.
- jsdom smoke checks for navigation, sample chat escaping, membership toggle, Cup state, League table and timing exercise.
- Canvas rendering, actual mobile layout and touch behavior have not been visually validated by an automated browser here.

This does not deploy or change the Render backend, Vercel website or Unity application.
