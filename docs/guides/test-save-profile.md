**English** | [简体中文](../zh-CN/guides/test-save-profile.md)

# Fixed Test Save Profile

To protect normal player savegames from unintended automation writes, every write command requires an explicit local binding to a single dedicated test savegame.

## Configuration

1. Create or edit `<SPZ2_PERSISTENT>/Shapez2AutomationBridge/test-save.txt`.
2. Write the exact **single-line** savegame display name, for example `Automation Test` (see the neutral template at `samples/test-save.txt`; the sample never implicitly authorizes any local save).
3. A trailing newline is permitted; empty files, multiple lines, or NUL characters are rejected. Matching uses exact ordinal string comparison (no fuzzy matching).

## Runtime Behavior

- **Loaded at startup**: The bridge reads `test-save.txt` when the game starts. Updating the file requires restarting the game; target authorization never changes mid-process.
- **Read-only when unconfigured**: If `test-save.txt` is missing or invalid, read-only status and diagnostics remain available with `requiredTestSaveName = ""`, `targetTestSaveLoaded = false`, and `writeCommandsAllowed = false`. Any write request fails with `test-save-profile-required`; the bridge never guesses or auto-authorizes the active save.
- **Runner binding**: `Shapez2AutomationRunner` reads the confirmed savegame name and directory UUID from `open-test-save`, and with `-RequireTargetPrepareCompletion` verifies matching `Stage 4` / `Prepare` completion lines in `Player.log` before marking the session ready.
- **Double gate**: Even when the target test save is loaded, callers must pass `allowWrite=true` (CLI `--allow-write`), and destructive operations require their own confirmation flags.
