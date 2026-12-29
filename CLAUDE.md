# NTE Planner

Windows app: a field guide to Neverness to Everness for one player's own account. It reads the account from the network traffic of the login, the game's costs and texts from published data tables, and recommended builds from four websites. It "needs no further maintenance and just works": a new game version must never need an app update.

- `app/`: WPF app (.NET 10, Windows). Self-contained, no other tool needed. Updates itself from this repo's GitHub releases.
- `packages/core/`: everything without a window, runs and is tested on the Mac too. `Model` is the contract between the parts.
- `cli/`: developer tool: record, replay a recording, build the catalog. `cli/render.sh` draws the views on a Windows PC over ssh.
- `setup/`: installer. Releasing: `docs/RELEASING.md`.
- `tests/`: `dotnet test tests`.

Rules
- No lists of characters, elements, stats, sets or materials in code. Everything comes from the catalog by the game's id. An unknown id is shown as itself, never dropped, never a crash.
- The app only listens. No input to the game, no reading of its memory or files while it runs, nothing sent to its servers.
- Recordings and account data are private: only in `private/` (ignored), never in commits, tests or logs. Test fixtures are made up.
- This repo is public: no names, machines, addresses or account pictures in it.
- Texts in English and German.
- Websites: only facts (names, order, numbers), with credit and link, never their article text. Read slowly, respect robots.txt, never dodge a bot check: such pages open in a normal browser window inside the app.
- Reference projects without a licence (Apen/nte-optimizer, RishiMenon2004/nte-exporter) and ok-nte (GPL): facts about the format may be used, code may not be copied.
