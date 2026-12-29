# Contributing

Bug reports and pull requests are welcome.

- `app/` is the window (WPF), `packages/core/` everything without one, `cli/` a developer tool, `setup/` the installer.
- Run `dotnet test tests` and add a test for behaviour you change. Test data is made up: never add recordings or real accounts, also not to an issue.
- No lists of characters, elements, stats or items in code. They come from the game's data by id, so a new game version needs no new app.
- The app only listens. No input to the game, no reading of its memory or files, nothing sent to its servers.
- From the guides only facts (names, order, numbers), with credit and link. Read slowly, respect `robots.txt`, never get around a bot check.
- Texts in English and German: `L.T("English", "Deutsch")`.
- `"NTE Planner.exe" --render <data folder> <output> lang=en builds tiers` draws pages into pictures without opening a window.
- By contributing you agree that your contribution is licensed under GPL-3.0.
