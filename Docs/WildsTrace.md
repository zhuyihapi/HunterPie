# Investigating a missing Wilds health bar

Turn on **Settings > Debug** before entering the stage. Reproduce the problem, select **Stop**, then **Logs**. Allocation profiling is optional. Follow the [recording index](DebugRecordings.md#reading-and-keeping-recordings) for the `events` stream. No event file is created without observations. The recorder stays local and uses the same rotation, flush and cleanup policy as the summary.

Read rows in segment order. `utc` and `last_utc` are the first and last observation times in a group. Time ranges for different steps can overlap. Use the recording stem, `stage_epoch` and `entity` together. A new entry into the same numeric stage receives a new epoch. Entity keys are local sequence numbers. Zero denotes a stage-wide observation or a loss count. A blank monster ID means it was unavailable. The trace does not include names, account IDs, target keys, process addresses or raw memory.

## Find the first missing transition

1. **Stage and Snapshot.** `Entered` is the first observation of a stage, possibly mid-hunt. `Empty` means the list was read successfully with zero entries. `MissingList`, `HeaderUnavailable`, `InvalidCount`, `MissingElements` and `PayloadUnavailable` mean the list was unavailable. Only `Populated` supplies candidates.
2. **Candidate and Publication.** `MagicUnavailable`, `MissingBasicData` and `BasicReadFailed` leave identity unresolved. `WrongMagic`, `Disabled` and `WrongCategory` show failed checks. `Accepted` precedes publication. `Published` is the game adding a monster. `Retained` means stage revalidation kept the existing scanner, so a second initialization is not expected. `Removed` ends tracking. Cached skips do not count as fresh reads.
3. **Health, AI, Initialization and Spawn.** `ValidHealth` records the first observed finite, positive current and maximum health, and recovery after `AwaitingHealth`. This diagnostic classification does not change the game rules. `DeathBeforeInit` or `CaptureBeforeInit` followed by `Initialized` and `SuppressedTerminal` explains why no monster-level spawn was dispatched. `SpawnSent` is distinct from game publication. Health can arrive before or after initialization.
4. **Target and display.** `LockOnContext` records `ContextValid` or `ContextUnavailable`. The context chain cannot distinguish a null identity from a failed read. `LockOnCamera` records `CameraChainUnavailable` (null or unreadable chain), `CameraReadFailed` (incomplete final read), `CameraEmpty` (successfully read zero) or `CameraTarget` (nonzero). These independent observations contain no addresses. The two reads are sequential and can straddle a game update.

   `LockOn` reports `TargetSelf` only for matching nonzero identities, `TargetOther` for different nonzero identities, and `TargetNone` for a valid context with an empty camera target. Missing context or camera data yields `TargetUnavailable`. Strict lock-on clears selection for both unavailable and empty input. A valid match can select again on the next scan. Only changes are recorded. `Target` is the adapter result with the configured mode. `Selection` describes the widget's actual selected model. `Binding` records the model's alive flag. `Widget` observes the WPF content container, including an initially hidden state. `WidgetMissing` means no registered view was available. `Bar` explains the presentation path, including target-only filtering, another selection, compact icons and the health-bar setting. `BarVisible` means the model and visible container request a full bar. It cannot establish whether pixels reached the screen.

Identical snapshots are grouped within each recorder interval. Candidate rejections emit on first sight and change. Repeats accumulate per slot for up to one minute, with counts and UTC ranges drained on disappearance, stage change, acceptance, explicit flush or Stop. State observations emit on first sight or change. The candidate table holds at most 700 slots. Up to 2,048 rows wait between drains, with the last 256 reserved against routine candidate rejections. A separate `Loss,Dropped` row counts omitted observations. Treat gaps near losses or before Debug started as unknown.

## Reading compact local events

Incident exports always use the original `utc` header and expanded rows. Local segments with `utc_v2` in column one mix original rows with compact rows. Update local parsers before reading these segments. Each row stands alone, including after rotation. Rows without a leading `@` retain the original nine fields.

For a compact row, remove the leading `@`. Decode numeric fields as unsigned base-64 integers, most significant digit first, using `0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz-_` in that order. The first field holds .NET UTC ticks since year 1. Add the second field to the first to obtain the last UTC tick. Precision remains 100 ns. Stage, epoch, entity, optional monster ID and count retain their positions. Empty ID means unknown. Empty step means Candidate, with reason `M` for MagicUnavailable or `W` for WrongCategory. See [EventCsv.Expand](../HunterPie.UI/Diagnostics/EventCsv.cs).

Incident selection includes a complete group when its first observation is at or before the end and its last is at or after the start. Counts can include observations outside the window. Group endpoints alone cannot identify the exact number inside.

## Synthetic replay excerpt

These rows use an artificial clock and monster ID. They illustrate the test replay and do not establish the cause of any reported hunt.

```csv
utc,last_utc,stage,stage_epoch,entity,monster_id,step,reason,count
1970-01-01T00:00:00.0000000Z,1970-01-01T00:00:00.0000000Z,7,1,0,,Stage,Entered,1
1970-01-01T00:00:00.0000000Z,1970-01-01T00:00:00.0000000Z,7,1,0,,Snapshot,Populated,1
1970-01-01T00:00:00.0000000Z,1970-01-01T00:00:00.9999000Z,7,1,1,,Candidate,MissingBasicData,10000
1970-01-01T00:00:01.0000000Z,1970-01-01T00:00:01.0000000Z,7,1,1,42,Candidate,Accepted,1
1970-01-01T00:00:01.0000000Z,1970-01-01T00:00:01.0000000Z,7,1,1,42,Publication,Published,1
1970-01-01T00:00:01.0000000Z,1970-01-01T00:00:01.0000000Z,7,1,1,42,Health,AwaitingHealth,1
1970-01-01T00:00:01.0000000Z,1970-01-01T00:00:01.0000000Z,7,1,1,42,Bar,TargetOnly,1
1970-01-01T00:00:02.0000000Z,1970-01-01T00:00:02.0000000Z,7,1,1,42,Health,ValidHealth,1
1970-01-01T00:00:02.0000000Z,1970-01-01T00:00:02.0000000Z,7,1,1,42,Spawn,SpawnSent,1
1970-01-01T00:00:02.0000000Z,1970-01-01T00:00:02.0000000Z,7,1,1,42,Target,TargetSelf,1
1970-01-01T00:00:02.0000000Z,1970-01-01T00:00:02.0000000Z,7,1,1,42,Selection,Selected,1
1970-01-01T00:00:02.0000000Z,1970-01-01T00:00:02.0000000Z,7,1,1,42,Bar,BarVisible,1
```

Entity 1 eventually passed discovery. The widget initially required a selected target, and health was still unavailable. At second 2 the same entity had valid health, received a spawn notification and became selected. Its bar path recovered. The trace alone cannot say why the earlier reads lacked basic data.
