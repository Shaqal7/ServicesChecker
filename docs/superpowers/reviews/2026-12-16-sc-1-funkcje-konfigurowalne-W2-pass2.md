# SC-1 W2 pass 2: narrow re-review of bb9e46a (gate G3, concurrency)

- Scope: `git show bb9e46a`. Branch `feat/sc-1-funkcje-konfigurowalne`, HEAD `e5004fc`.
- Reviewer: Claude `reviewer` (Opus 5.5). Codex: not run (no codex CLI on this machine).
- Verdict: **CHANGES REQUESTED**. The fix binds the confirmation correctly for `newestFile` and `newestFolder`. For `wholeFolder` sources it binds nothing, and the README claim it adds is false for them.
- Counts: BLOCKER 0, IMPORTANT 1, MINOR 2.

## Answer to the question

Does the fix guarantee that the deployed package is the one the user confirmed, when the GUI and `--mcp` run in parallel?

- **Check under the same locks as the copy (no window): yes.** `DeployAsync` takes `deployment:` and `source:` through `using var held = Acquire(...)` (DeploymentService.cs:144). It holds them until `DeployLockedAsync` returns, so through validation, listing, backup and copy. The check reads `read.Sources` (DeploymentService.cs:259-261), and that state is read under those locks (`ReadStateAsync`, :248). A fetch takes `OperationScope.Source` before it replaces the target or saves the state (PackageFetchService.cs:245-256). `FileOperationLock` is a lock file opened with `FileShare.None` (FileOperationLock.cs:12), so it is held across processes. An MCP fetch therefore cannot run between the check and the copy.
- **Missing fetch state, empty vs null: consistent.** The UI sends `item.FetchedIdentity ?? ""` (DeploymentConfirmation.cs:38). The service compares `fetched?.Identity ?? ""` (DeploymentService.cs:260). MCP passes `null`, which means no check. The test `Deploy_NothingFetchedWhenConfirmedButFetchedSince_FailsBeforeAnyChange` is green for `newestFolder`.
- **Identity unique per fetch: no, and the hypothesis is confirmed for `wholeFolder`.** See R1.

## Findings

### R1. IMPORTANT: for a `wholeFolder` source the confirmation is bound to nothing, so a re-fetch after confirming deploys content the user never saw

- Where: DeploymentService.cs:260, DeploymentConfirmation.cs:38 and :75. The cause is PackageFetchService.cs:366 (`WholeFolder => new PickedPackage(directory, null, null, null)`) together with :694 (the state saves `Identity = null`).
- Cause: the spec (§ deploy-state, "`wholeFolder` = brak tożsamości") gives a `wholeFolder` package no identity. Every fetch of such a source saves `Identity = null`, and so does "never fetched". The token the fix compares (`Identity ?? ""`) is therefore `""` before and after any number of re-fetches. The UI check `IsCurrent` has the same blind spot. A reload after an MCP fetch does not dismiss the pending confirmation, and the dialog keeps the old text.
- Failure scenario: the user clicks Deploy on a `wholeFolder` deployment (the spec's own example source "App B config" is `wholeFolder`). The confirmation says "Package to deploy: 2026-12-18 10:00, fetched from …", because `Version()` falls back to the fetch time when the version is null. MCP `fetch` runs, either before the user confirms or after Confirm while the deploy task waits for the lock. The user confirms. `DeployAsync(expectedPackage: "")` passes the check, stops the services and copies the re-fetched content. The README sentence this commit adds ("…or the source is fetched again before a confirmed Deploy starts, nothing is run") is false for this source kind.
- Evidence: a probe added temporarily to `DeploymentServiceTests` (file restored with `git checkout`, `git status` clean afterwards; probe text in `sesje/2026-12-16/SC-1/scratch/W2/pass2/probe.cs.txt`):
  ```
  PROBE1 confirmed='' id1='' at1=2026-12-18T10:00:00+01:00 id2='' at2=2026-12-18T11:00:00+01:00 status=Success errors= installed=v2-NOT-CONFIRMED
  PROBE2 confirmed='' status=Success errors=
  ```
  - PROBE1: fetch v1, take the token the UI would hold, change the share to v2, advance the time, fetch again, then deploy with the token. The deploy succeeds and installs `v2-NOT-CONFIRMED`.
  - PROBE2: nothing was fetched when the user confirmed, then a fetch ran. The deploy succeeds. This is the `wholeFolder` version of the case `Deploy_NothingFetchedWhenConfirmedButFetchedSince_*` is meant to block.
  - The test runner summary was not captured: I grepped for English words, but the output is in Polish. The printed values come from the lines just before the final assertions, and they match those assertions.
- Fix direction (suggestion): bind to something unique per saved fetch, not only to the identity. For example, `expectedPackage` = identity + `FetchedAt` ticks, with the UI token built the same way from `DeploymentInfo.FetchedAt`. `FetchedAt` already differs per fetch (at1 vs at2 above). Compare the same token in `IsCurrent`. Add a `wholeFolder` test on both sides.
- Severity note: G3 itself was MINOR, because it needs a parallel MCP fetch. This is IMPORTANT because the commit and the README now promise the guarantee, and for a documented source kind it does not hold.

### R2. MINOR (hypothesis, code reading): a fetch whose state save fails leaves new content under the old identity, so the check passes

- Where: PackageFetchService.cs:317-321 and :686-707.
- Cause: `Replace` swaps `packagesRoot\<target>` first and `SaveStateAsync` runs after it. When the save fails (`update.Saved == false`), the fetch ends with `Warning`, and `Sources[name]` still holds the previous identity.
- Failure scenario: the user confirms identity A. An MCP fetch replaces the folder with B, but the state write fails (for example, `deploy-state.json` locked past its timeout). The deploy compares the stale A with A, passes, and copies B. This needs an additional failure, and the inconsistency existed before this commit, but it is a second way around the new guarantee.
- Evidence: code reading only, not probed (the state store would have to fail mid-fetch).

### R3. MINOR (code reading): the identity of `newestFolder`+`inner` (and of a folder without `inner`) can repeat while the content changes

- Where: PackageFetchService.cs:444-465 (`FolderIdentity`: folder name, creation time, inner name and size; no mtime). MCP `fetch` accepts `force` (McpToolService.cs:103, `force` passed through).
- Failure scenario: the inner zip in the same build folder is rebuilt with the same name and size, and MCP runs `fetch force=true`. The working folder now holds different bytes under the same identity, and a pending confirmation passes the check.
- This follows the spec's identity definition, so it is a design limit, not a bug in the fix. The `FetchedAt` binding suggested in R1 would close it too. Not probed.

## Coverage

| Point | Status | How / where |
|---|---|---|
| Check under the same locks as the copy | checked | DeploymentService.cs:144-147 (`using var held` around `DeployLockedAsync`), :248 `ReadStateAsync` under the locks, :259-261 check; PackageFetchService.cs:245-256 fetch takes the `source:` lock |
| Locks work across processes (GUI vs `--mcp`) | checked | FileOperationLock.cs:12 (`FileShare.None` lock file) |
| Empty vs null on both sides | checked | DeploymentConfirmation.cs:38/75, DeploymentService.cs:260, McpToolService.cs:116 (null = no check) |
| Identity unique per fetch | checked, **fails** for `wholeFolder` (R1, probed); see also R2 and R3 | PackageFetchService.cs:366, :444-465, :694; spec § deploy-state |
| UI dismisses a stale confirmation on reload | checked; holds except for `wholeFolder` (R1) | PackagesTabViewModel.cs:140-144, `IsCurrent` |
| Deploy in the UI passes the shown token | checked | PackagesTabViewModel.cs:264 passes `confirmed.Package` |
| Update and rollback unaffected (Package null, no check) | checked | DeploymentConfirmation.cs:36-45; `UpdateAsync` fetches under its own locks |
| Tests of the fix green | checked | `dotnet test --filter` on the 6 new tests: Infrastructure 3/3, UI 3/3 passed |
| Leftovers in the worktree | checked | probe removed with `git checkout`; `git status --short` clean, apart from this report |

## Ledger

Fix round: W2 fix 2 (`impl-hard`). Red runs were made on the code before each fix. The confirmation token used by the tests is whatever the UI passes: `FetchedIdentity` before the fix, `FetchId` after it.

| ID | Verdict | Evidence | Commit |
|---|---|---|---|
| R1 | CONFIRMED | Red on `e5004fc`. Service side: `DeploymentServiceTests.Deploy_WholeFolderFetchedAgainSinceTheConfirmation_FailsBeforeAnyChange` and `Deploy_WholeFolderNothingFetchedWhenConfirmedButFetchedSince_FailsBeforeAnyChange` gave "Expected report.Status to be Failed, but found Success". UI side, real fetch and deploy services: `PackagesTabDeployConfirmationTests.Deploy_WholeFolderConfirmedThenFetchedAgainByAnotherProcess_IsRefusedWithPackageChanged` (cross-run: GUI fetch, confirmation, second fetch, Confirm) gave "Expected report.IsFailed to be True, but found False"; `Reload_WholeFolderFetchedAgainByAnotherProcess_DismissesTheDeployConfirmation` gave "Expected tab.Confirmation to be <null>, but found DeploymentConfirmation". Fix: a new `SourceState.FetchId` for every fetch that replaces the folder. The deploy check (DeploymentService `ConfirmedPackageError`, under the locks) and the UI (`DeploymentConfirmation.Package` / `IsCurrent`) compare it. No state entry = `""` (never fetched); an entry without a fetch id never matches (`packageUnknown`). Green, also `PackagesTabViewModelTests.Reload_WholeFolderFetchedAgain_DismissesADeployConfirmation`. | fc4809d |
| R2 | CONFIRMED | Red on `fc4809d`: `DeploymentServiceTests.Deploy_FetchReplacedThePackageButCouldNotSaveItsState_FailsBeforeAnyChange` (the state save after the replace fails) gave "Expected report.Status to be Failed, but found Success". The deploy copied content that was never confirmed. Fix: before the replace, the fetch clears the identity and fetch id of the source (`ForgetFetchedAsync`); when that write fails, the fetch fails with `stateNotSaved` and nothing changes. A failed replace puts the previous state back (`RestoreFetchedAsync`). Green: the deploy fails with `packageUnknown`. Also covered: `PackageFetchServiceTests.Fetch_StateCannotBeSavedBeforeTheReplace_FailsAndKeepsPreviousAndItsState` (red on `fc4809d`: Warning instead of Failed), `Fetch_ReplaceFails_KeepsTheStateOfThePreviousFetch`, `Fetch_SameIdentityButNoFetchIdInTheState_FetchesAgain`. | e2e01b8 |
| R3 | CONFIRMED | Red on `e5004fc`: `DeploymentServiceTests.Deploy_SourceFetchedAgainWithForceUnderTheSameIdentity_FailsBeforeAnyChange` (`newestFolder`, file rewritten with the same size, `fetch force=true`, identity asserted equal) gave "Expected report.Status to be Failed, but found Success". The R1 fix closes it, because a forced fetch saves a new fetch id. Green, also `PackageFetchServiceTests.Fetch_UpToDate_KeepsTheFetchId_AndForceSavesANewOne`. | fc4809d |
| S1 | CONFIRMED | Automated security scan of e2e01b8 (MEDIUM, unverified). Red on `798f5c1`: `DeploymentServiceTests.Deploy_ReplaceFailedAfterAnUnreadableStateRead_KeepsThePreviousFetchAndRefusesAnEmptyConfirmation`. The first state read of the fetch reports `stateUnreadable`, the later writes succeed, and the replace fails on a file held open. The test failed with `KeyNotFoundException: 'App B'`: the entry of the previous fetch was removed, and the package left in place counted as never fetched. Same class, also red on `798f5c1`: `Deploy_StateLostWhileAPackageIsFetched_RefusesAnEmptyConfirmation` (deploy-state.json deleted, folder present) gave "Expected Failed, found Success". `Deploy_ReplaceFailedWithoutAKnownPreviousFetch_RefusesAnEmptyConfirmation` (state corrupted, replace fails) gave "Expected Failed, found Success". All three tests were rerun in their final form against the `798f5c1` versions of `DeploymentService.cs` and `PackageFetchService.cs`, and all three were red. Fix: `ForgetFetchedAsync` takes the previous entry inside its own update, under the state lock, and `RestoreFetchedAsync` puts back exactly that entry. The deploy check returns `packageUnknown` also when there is no entry but the source folder exists. The scanner's other suggestion was not taken: keeping an entry without a fetch id after a failed replace would break "state unchanged" (spec 5.2.6), and the deploy rule already covers that case. Green: full `dotnet test ServicesChecker.sln`. | a526ecf |
