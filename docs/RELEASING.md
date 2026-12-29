# Releasing

1. Set `VERSION` and add a `## x.y.z` section to `CHANGELOG.md`. Commit to main.
2. Run `dotnet test tests`. Look at the pages that changed, in both languages.
3. Tag the commit `vx.y.z` and push the tag. `.github/workflows/release.yml` builds the setup and publishes it as the latest release, where every installed app looks.

To try an update before that, run the app with `--updates <address>`; it asks there instead of GitHub. The answer has the form of GitHub's `releases/latest`.
