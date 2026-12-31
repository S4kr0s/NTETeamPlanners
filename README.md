# NTE Planner

A Windows app for your own *Neverness to Everness* account: what every character has, what it still needs, and which build to aim for.

![All characters with level, arc, console and abilities](docs/images/1-characters.png)

## Features

- **All characters on one screen:** level, arc, cartridge, modules with their stats, abilities, awakenings and city abilities.
- **Builds from five sources in one design:** the game itself, [Prydwen](https://www.prydwen.gg/neverness-to-everness), [Kaiden.gg](https://www.kaiden.gg/nte/), [ntebuild.com](https://www.ntebuild.com/) and [Icy Veins](https://www.icy-veins.com/neverness-to-everness/). Filter by tier, source, role and element. Every card links to its guide.
- **Goals:** save builds you like. The app shows what is open, better modules you already own, and the materials you still need.
- **Farming list:** what is left to farm to max all the characters you pick, added up against your one inventory, with crafting and selection boxes.
- **Teams and tier lists** of the same guides.
- **Bonds:** every gift with its points and price, the cheapest one lit up.
- **Stays current:** new characters, costs and builds are fetched by themselves. So are new versions of the app.

![One character with everything it wears](docs/images/2-character.png)

![Recommended builds, sorted by tier](docs/images/3-builds.png)

![Tier lists](docs/images/4-tiers.png)

![Gifts for bonds](docs/images/5-bonds.png)

*The account in these pictures is made up.*

## Install

1. Get **NTEPlanner-…-Setup.exe** from the [latest release](https://github.com/S4kr0s/NTETeamPlanners/releases/latest) and run it. It has no paid certificate, so Windows may warn: *More info → Run anyway*.
2. Press **Scan account**, allow the question from Windows, and enter the game. If it is already running, go back to its login screen; no need to log out.

Windows 10 (22H2) or 11, x64. English and German.

## Is it safe for my account?

The app only listens. When you enter the game, its server sends your account to your PC; the app reads that from the network card. It sends nothing to the game's servers, clicks nothing, and does not touch the game's memory or files. Listening is why Windows asks for permission, and only while you scan.

It is still a third-party tool that the publisher has not approved, so using it is your decision.

## Privacy

Your account stays on your PC, in `%LOCALAPPDATA%\NTE Planner`. There is no login, no analytics and no server of ours. The app contacts GitHub (game data and new versions) and the four guide sites.

## Build from source

Needs the .NET 10 SDK. `setup\build.ps1` makes the setup on Windows; `dotnet test tests` also runs on a Mac. See [CONTRIBUTING.md](CONTRIBUTING.md).

## Credits & license

Made by **Sakros** ([sakros.de](https://sakros.de)). The recommendations belong to the guides named above; the app shows their choices in short and links to them. Game data comes from [NTE_Assets](https://github.com/Waifus-Grace/NTE_Assets). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

Licensed under the [GNU General Public License v3.0](LICENSE).

Unofficial fan project, not connected to Hotta Studio or Perfect World. All game content belongs to them.
