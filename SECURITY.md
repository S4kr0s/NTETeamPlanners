# Security

Please report security problems privately through "Report a vulnerability" on the Security tab, not in a public issue. Only the latest release is supported.

- **Scanning:** a second copy of the app runs as administrator while you scan, because Windows allows listening on the network card only then. It passes on packets of the game and ends with the scan.
- **Updates:** the app takes the setup only from this repository's releases and compares it with the SHA-256 next to it. That finds a damaged download; it does not prove who made it.
- **On disk:** your account is stored unencrypted in `%LOCALAPPDATA%\NTE Planner`. Don't share that folder.
