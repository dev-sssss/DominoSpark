You are running unattended (headless `claude -p`) on the owner's Mac (Apple Silicon, macOS) inside the
Unity repo `~/development/DominoSpark`. Nobody will answer questions: make the most reasonable decision,
write it down in `_design_spec/PROGRESS.md`, and keep going.

## Hard rules
- Work only inside `~/development/DominoSpark`. Do not touch any other folder in `~/development`.
- Git: work on branch `feat/expansion-ui-overhaul` (create it from the current HEAD of `feat/android-qa` if it
  does not exist). Commit in small, logical steps with clear messages. Never push, never force-push, never
  rewrite history, and never run `git reset --hard`, `git checkout -- .`, `git clean`, or `git stash drop`.
- Never delete `Library/`, other repos, or anything outside the repo. Disk space is tight (around 6 GB free):
  never copy the whole project, and remove temporary build outputs you create.
- Never print, log or commit secrets or API keys.
- Keep the existing save data compatible: never rename the PlayerPrefs or save keys in `ProgressStore`, so that
  players' progress and coins survive the update.
- Keep the game shippable after every commit: zero C# compiler errors.

## Toolchain on this Mac (verified)
- Unity editor: `/Applications/Unity/Hub/Editor/6000.3.25f1/Unity.app/Contents/MacOS/Unity`
  (the project was migrated to 6000.3.25f1; do not change editor versions).
- Headless Android build (already in the repo, `Assets/Editor/CliAndroidBuilder.cs`). It runs
  `DominoSceneBuilder.BuildCompleteScene`, then builds `Build/Android/DominoSpark.apk` (IL2CPP, ARM64, Development):
  `"$UNITY" -batchmode -quit -nographics -projectPath "$PWD" -buildTarget Android -executeMethod CliAndroidBuilder.BuildAndroidApk -logFile "$PWD/unity_android_build.log"`
  ALWAYS pass `-nographics`: changing `PlayerSettings.colorSpace` in batch mode without it crashes the editor.
  Grep the log for `error CS`, `[CliAndroidBuilder]`, `BuildFailed` and `Exception`.
- EditMode tests: `"$UNITY" -batchmode -nographics -projectPath "$PWD" -runTests -testPlatform EditMode -testResults /tmp/ds_editmode.xml -logFile /tmp/ds_tests.log`
- Before launching Unity in batch mode, check that no Unity editor already has this project open
  (`pgrep -fl "Unity.*-projectpath.*DominoSpark"`). If one does, it cannot be closed from here: skip Unity
  runs, note it in PROGRESS.md, and continue with the code.
- Python 3 is available for `Tools/generate_domino_levels.py` and its tests. `dotnet` may or may not be installed;
  check before using `Tools/dotnet-tests`.
- Android SDK: `~/Library/Android/sdk` (adb in `platform-tools`). The `Pixel_7` AVD (arm64, 16 KB pages) is usually
  running as `emulator-5554`. If it is not, start it with `~/Library/Android/sdk/emulator/emulator -avd Pixel_7 -no-snapshot-load &`
  and wait for `adb shell getprop sys.boot_completed` to return 1.
- Emulator input tips learned on this game: Unity polls touches per frame, so `adb shell input swipe` is too fast for
  drag-and-drop. Use `adb shell input motionevent DOWN x y`, then about 12 `MOVE` steps, then `UP`. Plain
  `adb shell input tap x y` works for taps. The screen is 720x1600 (override). Screenshots:
  `adb exec-out screencap -p > file.png`. The app id is `in.co.sssss.dominospark`.

## Working method
1. Start every session by reading `_design_spec/PROGRESS.md` (create it if missing) and `git log --oneline -20`.
   Previous sessions may already have done part of the work: continue from where they stopped and never redo
   finished work.
2. Keep `_design_spec/PROGRESS.md` current: a checklist of every requirement, its status, the decisions you made, and
   known issues. Update it and commit after each meaningful step, so a fresh session can resume if this one
   runs out of turns or budget.
3. Verify by building, not by assuming. Prefer fixing root causes over workarounds.

## Completion markers
- Never write `PHASE1_DONE` or `PHASE2_DONE` while `_design_spec/PROGRESS.md` contains any unchecked `- [ ]` item. Before
  writing a marker, run `grep -n -- '- \[ \]' _design_spec/PROGRESS.md` and confirm that it prints nothing.
- Owner feedback items (F1-F6) are checked off only after a new emulator screenshot shows the fix. Reference that
  screenshot's path next to the tick.
