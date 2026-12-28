# Studio — Goodnight Pavilion

Scene: [Studio.unity](../Assets/Scenes/Studio/Studio.unity) (working title: *«Павільйон доброї ночі»* / *Goodnight Pavilion*).
Registered in Build Settings, [WorldChooser.prefab](../Assets/Base/WorldChooser/WorldChooser.prefab) (`availableWorlds`), and `EnemySpawner.mapEnemyPools` on [GameManager.prefab](../Assets/GameManager.prefab) (full roster across danger tiers: `Grabar`, `Runner`, `Grinder`, `Walker`, `LureMan`, `Shocker`, `CasinoMonster`, `InvisiMan`).

## Visual direction

Studio contrasts **cheerful, over-lit 1980s–1990s children's / variety TV sets** against the **cold, cavernous industrial hangar** built around them:

- **Two-sided set illusion:** Interior faces of stage flats wear saturated pastel paint (`M_Studio_Paint_PastelBlue`, `ButterYellow`, `MintGreen`, `Cream`, `CloudWhite`, `SunYellow`) and starry night backdrops (`M_Studio_NightBackdrop`), paired with flat 2D cardboard cutouts (`PF_Studio_HouseCutout`, `PF_Studio_PalmTreeCutout`, `PF_Studio_AudienceCutout`), hanging clouds/sun, warm carpets and retro CRT TVs. Every reverse face exposes raw particle board (`M_Studio_Plywood`, authored from `Wood_Particle_Board_002_SD`) so corridors read as backstage scaffolding.
- **Set vs. hangar lighting:** Rooms sit under bright, crisp television pools (`PF_Studio_StageSpotlight`), while the connecting labyrinth corridors and high ceiling drop into dim navy-grey ambient (`Flat` ambient `RGBA(0.082, 0.092, 0.122)`, exponential fog `RGBA(0.040, 0.044, 0.068)`, density `0.0125`).
- **Backstage clutter:** Floor cable runs (`PF_Studio_CablesStraight`, `PF_Studio_CablesRotate`) with yellow gaffer tape, abandoned chrome shopping carts (`PF_Studio_ShoppingCart`), studio dolly cameras (`PF_Studio_Camera`) and red `"ON AIR"` lightboxes (`PF_Studio_OnAirSign`) anchor the liminal broadcast-studio mood and pair cleanly with the global `PainterlyFullscreen.shader` and retro-camera aesthetic.

Preserve the two-sided painted-front / plywood-back rule when adding or editing rooms.

## Layout and navigation footprint

The soundstage spans **184 × 184 m** (`X/Z ∈ [-92, 92]`), scaled for the 7-minute mission timer:

- **17 enclosed rooms (`R00`–`R16`)** arranged on a staggered grid inside `Environment`:
  - `R00_PortalReception` — mission arrival zone (`Portal_B` lands at `(0.18, 1.75, 5.08)`).
  - `R01_FairyMeadowMain`, `R02_TalkShowStudio`, `R03_TropicalPalmStage`, `R04_CardboardMainStreet`, `R05_YellowKitchenClass`, `R06_StarlightArchive`, `R07_HostLivingRoom`, `R08_WestDressingWing`, `R09_StarTheaterStage`, `R10_EastMonitorLabyrinth`, `R11_AudienceAmphitheater`, `R13_WestPropGraveyard`, `R14_NWCornerStudio`, `R15_EastLabyrinthStage`, `R16_NEBroadcastVault`.
  - `R12_DirectorsControlBooth` — northern control room housing the `ON AIR` override button (`Button_BroadcastCut`) and master `"ON AIR"` sign.
- **Labyrinth corridors:**
  - **Main winding corridors (`6–8 m` wide)** fit both `Humanoid` (`agentTypeID = 0`, radius `0.5 m`) and `Spider` (`agentTypeID = -1372625422`, radius `1.8 m`, used by `Walker`).
  - **Backstage alleys (`~4 m`) and `PF_Studio_PlywoodDoor` (`~2 m` openings)** act as human-only shortcuts and escape loops.
  - **`CorridorLabyrinthBarriers`** (32 plywood wall/door panels forming 16 static corridor barriers) breaks long sightlines across inner lanes and outer perimeter corridors so teams must navigate rather than sprint straight across the map.

## Gameplay mechanics (`namespace Game.Studio`)

All Studio scripts live under `Assets/Scenes/Studio/Scripts/`. Networked controllers follow server-authoritative NGO rules (see [Networking](NETWORKING.md)).

### 1. ON AIR broadcast cycle (`StudioBroadcastController`)

Root object `StudioBroadcastController` (`NetworkObject` + 2D `AudioSource`) in [Studio.unity](../Assets/Scenes/Studio/Studio.unity), implemented in [StudioBroadcastController.cs](../Assets/Scenes/Studio/Scripts/StudioBroadcastController.cs):

- Exposes `StudioBroadcastController.ActiveInstance` and replicates `isOnAirNet` (`bool`) and `activeWallGroupNet` (`int`: `0` = Group A, `1` = Group B).
- Waits until `GameManager.Instance.hasStartedMission.Value` is `true`, then cycles between off-air commercial breaks and live `ON AIR` broadcasts:
  - `initialDelayRange`: `24–38 s`
  - `offAirDurationRange`: `40–58 s`
  - `onAirDurationRange`: `22–30 s`
- **During `ON AIR`:**
  1. Switches all **18 `StudioOnAirSign`** lightboxes ([StudioOnAirSign.cs](../Assets/Scenes/Studio/Scripts/StudioOnAirSign.cs)) to bright pulsing red emission + lit TMP `"ON AIR"` text via `MaterialPropertyBlock`.
  2. Lowers one alternating group of **12 `StudioHangingWall`** corridor barriers (`Group A` or `Group B`, 6 panels / 3 gates per group) to reshape corridor routes.
  3. Every `6.5 s` (`broadcastLureInterval`), picks one of **5 `StageLureSpeakers`** (`Speaker_R01_FairyMeadow`, `Speaker_R07_LivingRoom`, `Speaker_R09_StarTheater`, `Speaker_R02_TalkShow`, `Speaker_R11_Amphitheater`), calls `Enemy.Lure` on living non-captured enemies within `40 m` (`Entity` layer `1 << 7`), and plays a random clip from `stageLureClips` when populated.
  4. Enables heightened camera player-detection alerts (see below).

### 2. Hanging plywood corridor walls (`StudioHangingWall`)

Component [StudioHangingWall.cs](../Assets/Scenes/Studio/Scripts/StudioHangingWall.cs) on [PF_Studio_HangingWall.prefab](../Assets/Scenes/Studio/Prefabs/PF_Studio_HangingWall.prefab) (placed under `StudioGameplaySystems/HangingOnAirWalls`):

- Smoothly winches `MovingPanel` between `loweredLocalY = 0` and `raisedLocalY = 6.25` over `1.65 s`.
- Dynamically enables blocking colliders and `NavMeshObstacle` (`carving = true`) whenever lowered (or below `65%` raised) so both players and AI enemies must reroute around closed gates.
- **Gate groups:**
  - **Group A (`wallGroup = 0`, 6 panels):** `SouthFoyer`, `NorthEastLane`, `WestBackstage`.
  - **Group B (`wallGroup = 1`, 6 panels):** `PortalWestExit`, `PortalEastExit`, `ControlApproach`.
- **Authoring invariant:** All `PF_Studio_HangingWall` instances must remain **non-static** and **raised (`Y = 6.25`) with collider and `NavMeshObstacle` disabled in Edit Mode** so static NavMesh bakes cleanly underneath every gate.

### 3. Studio tracking cameras (`StudioCameraTracker`)

Component [StudioCameraTracker.cs](../Assets/Scenes/Studio/Scripts/StudioCameraTracker.cs) (`NetworkObject`) on [PF_Studio_Camera.prefab](../Assets/Scenes/Studio/Prefabs/PF_Studio_Camera.prefab) (10 instances under `StudioGameplaySystems/StudioCameras`):

- Server scans `Entity` layer (`1 << 7`) every `0.16 s` within `18 m` and `±72°` horizontal FOV from `LensOrigin`, filtering by line of sight against `Default` (`1 << 0`) walls/plywood.
- Rotates `YawPivot` smoothly toward the target (or performs a `±42°` sinusoidal sweep while idle) and drives the red `REC` indicator via `MaterialPropertyBlock`:
  - **`Idle`:** slow pulse (`1.6 s` period).
  - **`TrackingPlayer` (off-air):** steady red `REC` light.
  - **`TrackingEnemy` (off-air):** rapid blink (`0.24 s` period); takes priority over players when off-air so cameras double as subtle monster warnings.
  - **`OnAirPlayerAlert` (during `ON AIR`):** spotting a living player becomes **top priority** — urgent blink (`0.13 s` period), emits an audible alert beep (`PlayOnAirAlertBeepClientRpc` every `1.35 s`) and calls `StudioBroadcastController.LureEnemiesNearPositionServer` (`42 m` radius) to draw nearby monsters straight toward the camera.

### 4. Director's Control Room override (`R12_DirectorsControlBooth`)

- `Button_BroadcastCut` is an instance of [Button.prefab](../Assets/Base/Interactables/Button/Button.prefab) placed at `(0, 1.71, 78.2)`, scale `(1, 1, 1)`, rotation `(0, 0, 0)` (facing South) with `cooldown = 25 s` and a World-Space TMP label (`"CUT BROADCAST (ON AIR OVERRIDE)"`).
- `Button.onInteract` (already server-validated for alive state, reach and cooldown) invokes `StudioBroadcastController.OnControlRoomButtonPressedServer`:
  - **Confirmed behaviour (Variant A):** if `ON AIR` is active, immediately cuts the broadcast, raises lowered hanging walls and stops stage lures; if currently off-air, adds `+30 s` (`buttonDelayExtensionSeconds`) to the remaining quiet break.
  - `Remote` item remote-triggering is intentionally **not** wired to this button.

## Assets, pivots and import rules

Reusable models, textures, materials and prefabs live under `Assets/Scenes/Studio/`:

| Asset / prefab | Size / pivot / authoring rule |
| --- | --- |
| `PF_Studio_PlywoodWall` (+ color/star variants) | `4.00 × 6.11 × 1.08 m`; child mesh rotated `X = -90°` (Blender Z-up). Painted front, raw plywood back (`M_Studio_Plywood`). |
| `PF_Studio_PlywoodDoor` (+ color variants) | `4.00 × 6.11 × 1.08 m`; `~2 m` human-only doorway cutout. |
| `PF_Studio_HangingWall` | Non-static movable plywood wall + warning strips + hoist cables + `NavMeshObstacle (carving)` + `WinchAudio` (`ItemAcoustics`). Keep raised in Edit Mode. |
| `PF_Studio_OnAirSign` | `OnAir.fbx` at `scale 0.34`, `rot X = -90°`; World-Space TMP `"ON AIR"` on front face; material index `2` is the emissive screen. |
| `PF_Studio_Camera` | `NetworkObject`; `DollyBase` + `YawPivot` (`Y = 1.56`) with `Camera.fbx` rotated `Y = 180°` so lenses, `Logo` and `Indicator` face local `+Z`; `AlertAudio` (`ItemAcoustics`). |
| `PF_Studio_ShoppingCart` | **`ShopingCart.fbx` must keep `globalScale = 8` and `generateSecondaryUV = false`.** Raw FBX vertices are millimeter-scale; enabling lightmap UV generation at scale `1` collapses bounds to zero and throws `RuntimeNavMeshBuilder` invalid-vertex errors. |
| `PF_Studio_CablesStraight` / `CablesRotate` | Floor cable runs (`~0.03 m` tall); yellow gaffer tape (`M_Studio_StageTape`) on tape blocks, matte rubber (`M_Studio_CableRubber`) on cables. |
| `Wood_Particle_Board_002_SD/` | Source plywood PBR textures + generated `Wood_Particle_Board_002_metallicSmoothness.png` feeding `M_Studio_Plywood` and `M_Studio_Plywood_Prop`. |
| Cutout sprites (`House.png`, `Palm_Tree_PNG_Clip_Art_Image-1726664510.png`, `Stars.png`) | Used on painted wooden stage cutouts and starry backdrop flats; preserve alpha cutout / wrap settings. |

## Lighting, navigation and acoustics

- **Lighting:** Uses [Studio_Lighting.lighting](../Assets/Scenes/Studio/Studio_Lighting.lighting) with **79 lights** (`61 Baked`, `18 Mixed`, `0 Realtime`), `Adaptive Probe Volume` and `ProbeVolumePerSceneData`.
  - *Pending polish:* Lightmaps have not yet been rebaked for the 32 static panels added under `CorridorLabyrinthBarriers` (rebaking may prompt Unity's APV dialog depending on active URP asset settings).
- **Navigation:** Two `NavMeshSurface` components on `NavMesh Surface` bake into persistent assets under `Assets/Scenes/Studio/Studio/`:
  - `NavMesh-NavMesh Surface.asset` (`Humanoid`, `id = 0`)
  - `NavMesh-NavMesh Surface 1.asset` (`Spider`, `id = -1372625422`)
  - Always persist updated `NavMeshData` into those `.asset` files (keeping each asset's main object name matching its filename) rather than leaving transient runtime data.
- **Steam Audio:** Uses `SteamAudioStaticMesh` and `Steam Audio Probe Batch` (`SceneAcoustics` + `SteamAudioProbeBatch`, `1622` baked probes). Spatial `AudioSource` + `SteamAudioSource` + `ItemAcoustics` are configured on all 10 cameras (`AlertAudio`), 12 hanging walls (`WinchAudio`) and 5 stage lure speakers (`StageLureSpeakers`). Follow the [Steam Audio rebake workflow](STEAM_AUDIO.md#геометрія-та-повторне-запікання) after structural geometry changes.

## Audio slots awaiting final clips

The following `[SerializeField]` audio clip slots were intentionally left empty (or given a temporary placeholder) for later sound design:

| Owner | Field | Status |
| --- | --- | --- |
| `StudioBroadcastController` (scene root) | `onAirStartJingleClip` | Empty — jingle when `ON AIR` begins |
| `StudioBroadcastController` (scene root) | `onAirStopClip` | Empty — cue when `ON AIR` ends or Control Room button cuts broadcast |
| `StudioBroadcastController` (scene root) | `onAirLoopClip` | Empty — optional looping studio hiss / broadcast ambience during `ON AIR` |
| `StudioBroadcastController` (scene root) | `stageLureClips` (`AudioClip[]`) | Empty — laugh track / applause / kids jingle clips for the 5 `StageLureSpeakers` |
| `PF_Studio_HangingWall` (`StudioHangingWall`) | `winchMoveClip` | Empty — mechanical winch / cable rattle when lowering or raising walls |
| `PF_Studio_Camera` (`StudioCameraTracker`) | `onAirAlertClip` | Temporary placeholder: [SimpleBeep.mp3](../Assets/Base/Crafter/SimpleBeep.mp3) — replace with final camera alert beep |
| `PF_Studio_Camera` (`StudioCameraTracker`) | `motorWhirClip` | Empty — reserved field for subtle servo pan audio (not yet triggered in code) |

## Validation checklist

After modifying geometry, prefabs or Studio scripts:

1. Confirm **0 compile errors, 0 Console errors and 0 warnings**.
2. Confirm all 12 `StudioHangingWall` instances are raised (`Y = 6.25`) with `NavMeshObstacle` (`carving = true`) and colliders disabled in Edit Mode.
3. Rebake both persistent `NavMeshSurface` assets (`Humanoid` and `Spider`) and verify `PathComplete` from Portal arrival `(0.18, 1.75, 5.08)` to all 17 rooms, `Button_BroadcastCut` and perimeter corners.
4. Re-export `SteamAudioStaticMesh`, regenerate/fill probes and rebake Steam Audio Pathing if room or barrier geometry changed.
5. Rebake lightmaps/APV after lighting or static barrier edits.
6. Verify multiplayer replication (host + client) for `ON AIR` sign sync, hanging wall lowering/carving, camera `ON AIR` player alert beep + enemy lure, and `Button_BroadcastCut` override.
