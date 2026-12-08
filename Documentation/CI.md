### Continuous integration

Three workflows in `.github/workflows/` gate duplicate merges by Git tree SHA, execute Unity EditMode/PlayMode tests and sample player builds across Unity `2022.3.62f3` and `6000.5.11f1`, and sweep stale caches and artifacts without colliding with active runs.

| Workflow | File | Automatic triggers | Manual trigger | Timeout bounds | Storage per run |
| --- | --- | --- | --- | --- | --- |
| `Continuous integration` | `continuous-integration.yml` | `pull_request` and `push` to `main` (ignoring `**.md`, `**.jpg`, `**.png`, `**.svg`) | `workflow_dispatch` | `5` min `gate`, `5` min `passed` | `41 B` `passed-files-<tree>` marker (`7` days) |
| `Unity` | `unity.yml` | Called by `continuous-integration.yml` via `workflow_call` | Via `Continuous integration` | `5` min `license`, `60` min `tests`, `90` min `builds` | `test-results-<unityVersion>` logs (`7` days) + `UnityProject/Library` caches |
| `Cleanup` | `cleanup.yml` | Daily schedule at `04:00 UTC` | `workflow_dispatch` (`olderThanHours`, default `24`) | `10` min `cleanup` | Reclaims stale caches and artifacts |

Every job runs on `ubuntu-latest` (`1x` Linux runner billing multiplier). Actual wall-clock durations and `UnityProject/Library` cache sizes are unmeasured until the first licensed GitHub Actions run completes.

### Tree-SHA deduplication and gating

`continuous-integration.yml` prevents re-running Unity jobs on `main` after a squash merge whose file tree already passed on a pull request in the same repository.

1. `paths-ignore` skips runs when a commit or pull request touches only `**.md`, `**.jpg`, `**.png`, or `**.svg`.
2. `concurrency` scopes to `${{ github.workflow }}-${{ github.ref }}` with `cancel-in-progress: true` so newer pushes immediately cancel superseded runs.
3. `gate` (`Check for an earlier pass`, `5` min timeout) runs on `push` events, looks up an unexpired `passed-files-<tree>` artifact for `github.event.head_commit.tree_id` where `head_repository_id == repository_id`, and sets `is-verified=true` with a `::notice::` annotation when found.
4. `unity` invokes `./.github/workflows/unity.yml` with `secrets: inherit` only when `needs.gate.outputs.is-verified != 'true'`. Wrapping the Unity matrix in `workflow_call` renders one static `Unity` skipped check instead of unexpanded `${{ matrix.* }}` expressions.
5. `passed` (`Record this pass`, `5` min timeout, `continue-on-error: true`) uploads the `41`-byte `passed-files-<tree>` artifact (`retention-days: 7`) only when `success() && needs.unity.outputs.did-run == 'true'`. Unlicensed skipped runs never publish a false pass marker.

### Unity test and build matrix

`unity.yml` verifies both oldest LTS (`2022.3.62f3`) and newest (`6000.5.11f1`) target Unity editors on `ubuntu-latest` against the minimal `UnityProject` harness.

| Job | Unity versions | Targets or modes | Static job name | Timeout | Cache and artifacts |
| --- | --- | --- | --- | --- | --- |
| `license` | None | Checks `UNITY_LICENSE` or serial credentials | `Check Unity license` | `5` min | None |
| `tests` | `2022.3.62f3`, `6000.5.11f1` | `EditMode` + `PlayMode` (`testMode: all`) + zero-warning gate | `Tests` | `60` min | `Library-tests-<unityVersion>-*` cache; `test-results-<unityVersion>` (`7` days) |
| `builds` | `2022.3.62f3`, `6000.5.11f1` | `WebGL`, `Android`, `StandaloneLinux64` sample players | `Build` | `90` min | `Library-build-<targetPlatform>-<unityVersion>-*` cache |

1. `tests` runs `game-ci/unity-test-runner` (`v4.4.0`, `cliVersion: v0.1.69`) with `GAME_CI_COVERAGE_ENABLED: false` (avoiding Unity 6 PlayMode coverage crashes), creates a check run via `githubToken`, and uploads `artifacts` as `test-results-<unityVersion>` (`retention-days: 7`, `if: always()`).
2. Zero-warning gate (`if: always()`): runs `grep -hs "warning CS" artifacts/*.log` filtered to `UnityPackage` and `Packages/com.reromanlee.blockymesher` so NUnit XML test output is excluded while any C# compiler warning in package sources fails the job with `::error::`.
3. `builds` deletes `com.unity.test-framework`, `com.unity.test-framework.performance`, and `testables` from `UnityProject/Packages/manifest.json`, copies `UnityPackage/Samples~` into `UnityProject/Assets/Samples`, and invokes `game-ci/unity-builder` (`v5.0.1`) with `buildMethod: reromanlee.BlockyMesher.ContinuousIntegration.PlayerBuild.Build` and `versioning: None`.
4. Static `name: Tests` and `name: Build` omit `${{ matrix.* }}` so GitHub appends matrix values when jobs execute and displays clean static names if `license` skips them.

### Required secrets

Unity jobs require repository secrets passed through `secrets: inherit`. Fork pull requests and repositories without configured credentials do not fail red: `license` emits `::notice::`, outputs `has-license=false`, skips `tests` and `builds`, and prevents `passed` from recording a tree marker.

| Secret | Required for | Purpose |
| --- | --- | --- |
| `UNITY_LICENSE` | Personal `.ulf` activation | Full Unity license XML file content; satisfies the license check alone |
| `UNITY_SERIAL` | Pro/Plus serial activation | Seat serial key; satisfies the license check when paired with `UNITY_EMAIL` and `UNITY_PASSWORD` |
| `UNITY_EMAIL` | Serial or account activation | Unity account email address passed to GameCI |
| `UNITY_PASSWORD` | Serial or account activation | Unity account password passed to GameCI |

### Storage cleanup

`cleanup.yml` runs nightly at `04:00 UTC` and on `workflow_dispatch` (`olderThanHours`, default `24`; `0` sweeps all finished storage) under `concurrency: cleanup` (`cancel-in-progress: true`) and a `10`-minute timeout.

1. Collision guard: queries `repos/$GITHUB_REPOSITORY/actions/runs?per_page=100` and exits `0` untouched if any other workflow run has `status != "completed"`.
2. Cache sweep: deletes every Actions cache attached to a non-branch ref (including closed `refs/pull/*/merge` refs), a deleted branch, or untouched for `>= olderThanHours` hours.
3. Artifact sweep: deletes non-expired artifacts on deleted branches, all artifacts when `olderThanHours == 0`, and non-`test-results-*` / non-`passed-files-*` artifacts older than `olderThanHours` hours while preserving `passed-files-*` markers and `test-results-*` logs on live branches for their `7`-day retention.

### Security and pinning

1. Least-privilege permissions: `continuous-integration.yml` grants `contents: read`, `checks: write`, and `actions: read`; `unity.yml` restricts default scope to `contents: read` and grants `checks: write` only on `tests`; `cleanup.yml` grants `actions: write` and `contents: read`.
2. Commit-SHA pinning: every action step (`actions/checkout`, `actions/cache`, `actions/upload-artifact`, `jlumbroso/free-disk-space`, `game-ci/unity-test-runner`, `game-ci/unity-builder`) is pinned to a `40`-character commit SHA with its release tag comment, with `0` floating `@main`, `@master`, `@HEAD`, or `@latest` references.
