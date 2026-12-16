# Waddle

![Waddle Hero Image](https://user-images.githubusercontent.com/102836974/230182694-ac6dd98b-ac03-42ef-9dcf-8e575b68c3e1.png)

Waddle (previously Penguins VR) replicates the Antarctic environment of the Adelie penguins into a fun, task filled virtual reality space. The game’s intention is to promote curiosity and understanding about the Antarctic by getting users to feel like they are truly within the body of a penguin.

The user can access this environment through a Head Mounted Display (HMD) device, and will be given instructions to be able to move and perform tasks as a penguin like waddling, eating, move its flippers or use its beak to move or pick things, protect its eggs from predators etc.

User input via trials and surveys were recorded to gain insight into the actual versus the intended user experience of the game, in order to further improve the game’s nature. Some of these trials were part of excursion trips for primary and middle school students from the Madison Metropolitan school district as part of Expedition VRctica’s broader goal to advance STEM education in Wisconsin’s communities.

This game was developed by the Virtual Environments Group and Field Day Lab from the University of Wisconsin-Madison campus. It is planned to be released on the Meta Quest Store and the App Lab as a Virtual Reality application.

## Firebase Debugging

For Firebase to recognize the Oculus Quest as a debug device, run the following in the command line:

`$ adb shell setprop debug.firebase.analytics.app com.DefaultCompany.PenguinsVR`

Events logged with `FirebaseAnalytics.LogEvent` will then appear in DebugView in the Firebase console.

## Firebase Telemetry Events

Firebase automatically adds the following parameters to all events, documented [here](https://support.google.com/firebase/answer/7061705?hl=en). Event data is then dumped to BigQuery daily - the BigQuery schema can be found [here](https://support.google.com/firebase/answer/7029846?hl=en&ref_topic=7029512).
* event_timestamp
* user_id (We need to manually set this if we have it)
* device.category
* device.mobile_brand_name (i.e Apple)
* device.mobile_model_name (i.e Safari)
* device.operating_system
* device.language
* geo.country
* geo.region (i.e Wisconsin)
* geo.city (i.e Madison)
* ga_session_id

Firebase automatically logs the following meaningful events, documented [here](https://support.google.com/firebase/answer/9234069?hl=en&ref_topic=6317484).
* first_visit
* page_view
* session_start
* user_engagement

### Change Log
1. Initial version (2/4/22)


### Events
Full [event schema](https://github.com/opengamedata/opengamedata-core/blob/master/games/PENGUINS/schemas/PENGUINS.json.template)


## OGD 1.0 Telemetry Schema

This game logs through `com.fieldday.opengamedata-unity` **3.0.0-rc1** using OpenGameData
**event schema v1.0**. The endpoint and schema version are inherited from the logging module and
are not set by the game.

### Elements sent on every event

| element | source | notes |
|---|---|---|
| `game_id` | module | `PENGUINS` |
| `session_id`, `player_id`, `instance_id` | module | upload header |
| `timestamp` | module | local time with UTC offset |
| `game_time` | module | seconds since session start |
| `session_sequence_index` | module | monotonic per session |
| `source_version`, `game_version` | module | application version |
| `schema_version` | module | 1.0 |
| `log_version` | game | `11` |
| `condition` | module | build branch |
| `platform` | module | OS, device model, Unity version |
| `event_name` | game | the game-specific name, unchanged |
| **`event_id`** | game | **standard catalog code (see below)** |
| `event_data` | game | per-event payload, unchanged |
| **`game_state`** | game | see below |
| **`game_segment`** | game | see below |
| **`player_history`** | game | upload header, once per request |

### `event_id`

Every logging call site now passes a reserved code from the OpenGameData event catalog
(`opengamedata/ogd-standards` -> `events/0004_catalog.md`), referenced through the generated
`OGD.OGDEvents` constants rather than as a bare integer. Events previously logged by name only were
sent with the standard's `9999` ("logged without an event id"); `event_name` is unchanged, so no
existing query breaks.

#### Event code mapping (Waddle)

| event_name | event_id | catalog type |
|---|---|---|
| `session_start` | 1100 | SessionStarted |
| `device_identifier` | 1104 | SessionReset |
| `end` | 1103 | SessionEnded |
| `survey_code` | 1401 | Login |
| `headset_on` / `headset_off` | 1002 / 1003 | App Foregrounded / Backgrounded |
| `language_selected` | 1301 | ChangeSetting |
| `open_menu` / `close_menu` / `select_menu_item` | 1200 / 1201 / 1204 | Main menu nav |
| `scene_change` | 1503 | CompleteApplicationTransition |
| `game_start` | 3000 | StartGlobalSegment |
| `begin_mode` | 3100 | StartSegmentLevel |
| `enter_region` / `exit_region` | 3300 / 3301 | Enter / ExitRegion |
| `activity_begin` / `activity_end` | 3200 / 3201 | Start / EndSegmentQuestObjective |
| `nest_complete` | 3201 | EndSegmentQuestObjective |
| `script_audio_started` / `script_audio_complete` | 2110 / 2111 | Start / CompleteDialog |
| `player_waddle` | 4400 | StartMovement |
| `stand_on_rock` / `stand_on_nest` | 4405 | SnapToLocation |
| `pickup_rock` / `place_rock` | 4100 / 4101 | PickUpObject / PlaceObjectValid |
| `peck_rock` / `peck_nest` / `peck_penguin` | 4205 | UseObject |
| `peck_skua` / `flipper_bash_skua` | 4301 | InitiateAttack |
| `flipper_bash_rock` / `_penguin` / `_nest` | 4205 | UseObject |
| `push_snowball` | 4107 | ModifyObject |
| `eat_fish` / `egg_recovered` | 4503 | Collect |
| `egg_lost` | 4505 | LoseResource |
| `object_selected` | 4200 | SelectObject |
| `object_assigned` | 4600 | Assign |
| `bubble_pop` | 4202 | ActivateObject |
| `gaze_object_begin` / `gaze_object_end` | 4204 | InspectObject |
| `skua_spawn` / `egg_hatched` / `new_object_displayed` | 7110 | CreateEntity |
| `skua_move` | 7200 | StartEntityMovement |
| `penguin_pin_fell` | 7112 | TransformEntity |
| `menu_appeared` / `bubble_appeared` | 7500 | DisplayInterfaceElement |
| `bubble_expired` | 7501 | HideInterfaceElement |
| `mating_dance_indicator_updated`, `egg_hatch_indicator_updated` | 7502 | UpdateInterfaceElement |
| `ring_chime` | 7600 | StartSystemSignal |
| `global_timer_begin` / `_pause` / `_unpause` / `_expired` | 7301 / 7302 / 7303 / 7306 | Simulation execution |

### `game_state` (per event, unchanged from the 1.0 migration)

```json
{
  "seconds_from_launch": 183.442,
  "has_rock": true,
  "pos": "[1.200,0.000,3.400]",
  "rot": "[0.000,0.707,0.000,0.707]"
}
```

### `game_segment` (per event)

```json
{ "mode": "NEST_BUILDING", "region": "colony", "activity": "gather_rocks" }
```

Where the player is in the experience: the mode, the spatial region, and the activity under way.
A field whose value is currently unknown is **omitted** rather than sent as `null`, so an event
outside any region or activity pays nothing for it.

`region` and `activity` were dropped in the enrichment round to get under the then-current 20%
data-growth gate — `{mode, region, activity}` measured +27.56% and `{mode, region}` +20.36%,
against +15.02% for `mode` alone. On 2026-12-16 David relaxed that gate ("add whatever fields are
needed to get a good log"), so both are restored and the cost below is reported rather than
enforced.

These carry genuinely **new** per-event information. Waddle's `game_state` holds only
`seconds_from_launch`, `has_rock`, `pos` and `rot` — the one region line in `LogCurrentRegion` is
commented out — so before this change the region and activity of an arbitrary event could only be
recovered by replaying `enter_region`/`exit_region` and `activity_begin`/`activity_end` in order
and carrying the state forward by hand. That is exactly the work `game_segment` exists to remove.

This is the opposite case to two fields that stay dropped elsewhere in the same round: bacteria's
`game_configuration` (grid dimensions) is a build-time constant identical in every row, and
pennycookvr's `day`/`margo_mode` are already carried per-event in `game_state`. Those were
**redundant** — paying twice for a value the log already has. Waddle's were cut only to fit a
budget, which is why they come back and those do not. The standing rule still holds: never
duplicate a `game_state` key into `game_segment`.

### `player_history` (upload header, once per request, NEW)

```json
{ "sessions": 3, "nests_done": 2, "rocks_total": 147 }
```

Under schema v1.0 this module sends `player_history` as a POST form field in the upload header
(`OGDLog.BuildUploadHeader`), **not** on each event, so these counters are cheap.

### Measured data cost

Serializer-accurate computation, **not** a runtime capture — there is no local Unity. Model built
from the pinned `OGDLog.cs` (escape → base64 → `EscapePostData`, plus the upload header).

Representative session, unchanged from the enrichment round so the numbers stay comparable:
**499 events in 125 POSTs** (batch 4), including 10 `enter_region` / 10 `exit_region` and
4 `activity_begin` / 4 `activity_end`.

| Stage | total | per event | vs baseline |
|---|---|---|---|
| baseline (`OGD1.0` head) | 277,146 B | 555.4 B | — |
| enriched, `{mode}` only (as first shipped) | 318,773 B | 638.8 B | +15.02% |
| enriched, `{mode, region, activity}` (now) | 353,527 B | 708.5 B | **+27.56%** |

Per field, each applied to the baseline alone: `event_id` **+0.00%** (the baseline already sent
`"event_id":9999`), `game_segment {mode, region, activity}` **+23.55%**, `player_history`
**+4.01%**.

