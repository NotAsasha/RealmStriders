# Studio — Goodnight Pavilion

Scene: [Studio.unity](../Assets/Scenes/Studio/Studio.unity) (working title: *«Павільйон доброї ночі»* / *Goodnight Pavilion*).
Registered in Build Settings, [WorldChooser.prefab](../Assets/Base/WorldChooser/WorldChooser.prefab) (`availableWorlds`), and `EnemySpawner.mapEnemyPools` on [GameManager.prefab](../Assets/GameManager.prefab) (full roster across danger tiers: `Grabar`, `Runner`, `Grinder`, `Walker`, `LureMan`, `Shocker`, `CasinoMonster`, `InvisiMan`).
For the game-wide VHS camcorder, shader, HUD and DSP style rules that Studio builds on, see [Visual and audio style guide](ART_STYLE.md).

## Visual direction

Studio contrasts **cheerful, over-lit 1980s–1990s children's / variety TV sets** against a **pitch-dark, cavernous industrial hangar** built around them:

- **Two-sided set illusion:** Interior faces of stage flats wear saturated pastel paint (`M_Studio_Paint_PastelBlue`, `ButterYellow`, `MintGreen`, `Cream`, `CloudWhite`, `SunYellow`) and starry night backdrops (`M_Studio_NightBackdrop`), paired with flat 2D cardboard cutouts (`PF_Studio_HouseCutout`, `PF_Studio_PalmTreeCutout`, `PF_Studio_AudienceCutout`), hanging clouds/sun, warm carpets and glowing retro CRT TVs. Every reverse face exposes raw particle board (`M_Studio_Plywood`, authored from `Wood_Particle_Board_002_SD`) so corridors read as cold backstage scaffolding.
- **Set vs. dark hangar lighting:** TV stages sit under crisp practical pools (`18` `PF_Studio_StageSpotlight` fixtures with volumetric light cones and drifting `DustMotes`), while backstage corridors are lit sparsely by `16` overhead `PF_Studio_CorridorLamp` fixtures (at `Y = 7.40`, `3` of which carry erratic ballast micro-flicker via [StudioLampFlicker.cs](../Assets/Scenes/Studio/Scripts/StudioLampFlicker.cs)) so genuine dark pockets remain between rooms. Scene `RenderSettings` use dark Trilight ambient (`Sky (0.007, 0.009, 0.016)`, `Equator (0.013, 0.015, 0.021)`, `Ground (0.007, 0.006, 0.006)`), `ExponentialSquared` fog (`RGBA(0.009, 0.011, 0.019)`, density `0.0165`), `5` `PF_Studio_StageHaze` clouds and `6` baked Reflection Probes (`m_ReflectionIntensity = 0.55`).
- **Living broadcast props:**
  - **28 Retro CRT TVs (`PF_Studio_RetroTV`)** run the procedural [StudioRetroTVScreen.shader](../Assets/Scenes/Studio/Materials/StudioRetroTVScreen.shader) (`M_Studio_TV_Screen`): each TV deterministically picks one of 3 vintage channels (SMPTE color bars, circular test card + VHF snow, or dead-channel cyan static ghost) with scanlines, rolling 50/60 Hz hum bars, sporadic sync tears and Fresnel glass sheen. During `ON AIR`, `_AlertLevel` blends every screen into a flashing crimson emergency broadcast waveform.
  - **10 Motorized Dolly Cameras (`PF_Studio_Camera`)** feature a crimson Tally Light (`tallyGlowLight` + zero-edge Fresnel halo via [StudioTallyHalo.shader](../Assets/Scenes/Studio/Materials/StudioTallyHalo.shader)), blinking according to tracking/danger state.
  - **Floor drop-zone hazard markings:** Every hanging wall drop corridor is marked on the floor with weathered caution tape (`M_Studio_DropZoneTape` / [StudioHazardTape.shader](../Assets/Scenes/Studio/Materials/StudioHazardTape.shader)) that samples ambient probes and nearby realtime lights (flashlights and `ON AIR` alarm lights).
  - **Backstage clutter:** Floor cable runs (`PF_Studio_CablesStraight`, `PF_Studio_CablesRotate`) with yellow gaffer tape, abandoned chrome shopping carts (`PF_Studio_ShoppingCart`) and `18` emissive red `"ON AIR"` lightboxes (`PF_Studio_OnAirSign`).

Preserve the two-sided painted-front / plywood-back rule when adding or editing rooms.

## Layout and navigation footprint

The soundstage spans **184 × 184 m** (`X/Z ∈ [-92, 92]`), scaled for the 7-minute mission timer:

- **17 enclosed rooms (`R00`–`R16`)** arranged on a staggered grid inside `Environment`:
  - `R00_PortalReception` — mission arrival zone (`Portal_B` lands at `(0.18, 1.75, 5.08)`).
  - `R01_FairyMeadowMain`, `R02_TalkShowStudio`, `R03_TropicalPalmStage`, `R04_CardboardMainStreet`, `R05_YellowKitchenClass`, `R06_StarlightArchive`, `R07_HostLivingRoom`, `R08_WestDressingWing`, `R09_StarTheaterStage`, `R10_EastMonitorLabyrinth`, `R11_AudienceAmphitheater`, `R13_WestPropGraveyard`, `R14_NWCornerStudio`, `R15_EastLabyrinthStage`, `R16_NEBroadcastVault`.
  - `R12_DirectorsControlBooth` — northern control room housing the `ON AIR` override button (`Button_BroadcastCut`), master `"ON AIR"` sign and synchronized countdown board (`BroadcastTimerBoard`).
- **Labyrinth corridors:**
  - **Main winding corridors (`6–8 m` wide)** fit both `Humanoid` (`agentTypeID = 0`, radius `0.5 m`) and `Spider` (`agentTypeID = -1372625422`, radius `1.8 m`, used by `Walker`).
  - **Backstage alleys (`~4 m`) and `PF_Studio_PlywoodDoor` (`~2 m` openings)** act as human-only shortcuts and escape loops.
  - **`CorridorLabyrinthBarriers`** (32 plywood wall/door panels forming 16 static corridor barriers) breaks long sightlines across inner lanes and outer perimeter corridors so teams must navigate rather than sprint straight across the map.

## Gameplay mechanics (`namespace Game.Studio`)

All Studio scripts live under `Assets/Scenes/Studio/Scripts/`. Networked controllers follow server-authoritative NGO rules (see [Networking](NETWORKING.md)).

### 1. ON AIR broadcast cycle (`StudioBroadcastController` & `StudioBroadcastLighting`)

Root object `StudioBroadcastController` (`NetworkObject` + central ceiling 3D `AudioSource` + `SteamAudioSource`) in [Studio.unity](../Assets/Scenes/Studio/Studio.unity), implemented in [StudioBroadcastController.cs](../Assets/Scenes/Studio/Scripts/StudioBroadcastController.cs):

- Exposes `StudioBroadcastController.ActiveInstance` and replicates `isOnAirNet` (`bool`), `activeWallGroupNet` (`int`: `0` = Group A, `1` = Group B) and `phaseEndServerTimeNet` (`double` server deadline exposed via `PhaseSecondsRemaining`).
- Waits until `GameManager.Instance.hasStartedMission.Value` is `true`, then cycles between off-air commercial breaks and live `ON AIR` broadcasts:
  - `initialDelayRange`: `24–38 s`
  - `offAirDurationRange`: `40–58 s`
  - `onAirDurationRange`: `22–30 s`
- **During `ON AIR`:**
  1. Switches all **18 `StudioOnAirSign`** lightboxes ([StudioOnAirSign.cs](../Assets/Scenes/Studio/Scripts/StudioOnAirSign.cs)) to bright pulsing red emission + lit TMP `"ON AIR"` text via `MaterialPropertyBlock`.
  2. Drives **Studio-wide danger lighting** via [StudioBroadcastLighting.cs](../Assets/Scenes/Studio/Scripts/StudioBroadcastLighting.cs) (brief `0.52 s` breaker flicker, then shifts all 18 stage spotlights + cones + dust motes, all 16 corridor lamps, all 28 retro TVs, all 5 stage haze clouds and the Studio-local `OnAirDangerVolume` into an unmistakable pulsing crimson alert readable from every corner of the map; automatically pauses `StudioLampFlicker` during `ON AIR`).
  3. Lowers one alternating group of **36 `StudioHangingWall`** corridor barriers (`18` panels / `9` gate pairs per group) to dramatically reshape corridor routes.
  4. Broadcasts `NewsEnd.wav` (start cue), loops `NewsLoop.wav` during `ON AIR`, and plays `NewsBeep.wav` on end/cut across **5 distributed 3D Steam Audio ceiling PA speakers** (`StudioBroadcastController` + 4 wing speakers `PA_NorthWest`, `PA_NorthEast`, `PA_SouthWest`, `PA_SouthEast`).
  5. Every `6.5 s` (`broadcastLureInterval`), picks one of **5 `StageLureSpeakers`** (`Speaker_R01_FairyMeadow`, `Speaker_R07_LivingRoom`, `Speaker_R09_StarTheater`, `Speaker_R02_TalkShow`, `Speaker_R11_Amphitheater`), calls `Enemy.Lure` on living non-captured enemies within `40 m` (`Entity` layer `1 << 7`), and plays a random clip from `stageLureClips` when populated.
  6. Enables heightened camera player-detection alerts (see below) and pushes the `LIVE // ON AIR` alert tag onto players' `RetroCamcorderHUD`.

### 2. Hanging plywood corridor walls (`StudioHangingWall`)

Component [StudioHangingWall.cs](../Assets/Scenes/Studio/Scripts/StudioHangingWall.cs) on [PF_Studio_HangingWall.prefab](../Assets/Scenes/Studio/Prefabs/PF_Studio_HangingWall.prefab) (36 instances forming 18 two-panel gates under `StudioGameplaySystems/HangingOnAirWalls`):

- Smoothly winches `MovingPanel` between `loweredLocalY = 0` and `raisedLocalY = 6.25` over `1.65 s`.
- Plays `WinchMove.wav` with per-instance random pitch variance (`winchPitchVariance = ±0.08`) and start stagger (`winchMaxStaggerDelay = 0..0.14 s` via `PlayDelayed`) so simultaneous drops sound mechanical and layered without phase cancellation.
- Dynamically enables blocking colliders and `NavMeshObstacle` (`carving = true`) whenever lowered (or below `65%` raised) so both players and AI enemies must reroute around closed gates.
- **Gate groups:** `18` panels (`9` gate pairs) in **Group A (`wallGroup = 0`)** and `18` panels (`9` gate pairs) in **Group B (`wallGroup = 1`)**, alternating on each `ON AIR` cycle.
- **Authoring invariant:** All `PF_Studio_HangingWall` instances must remain **non-static** and **raised (`Y = 6.25`) with collider and `NavMeshObstacle` disabled in Edit Mode** so static NavMesh bakes cleanly underneath every gate.

### 3. Studio tracking cameras (`StudioCameraTracker`)

Component [StudioCameraTracker.cs](../Assets/Scenes/Studio/Scripts/StudioCameraTracker.cs) (`NetworkObject`) on [PF_Studio_Camera.prefab](../Assets/Scenes/Studio/Prefabs/PF_Studio_Camera.prefab) (10 instances under `StudioGameplaySystems/StudioCameras`):

- Server scans `Entity` layer (`1 << 7`) every `0.16 s` within `18 m` and `±72°` horizontal FOV from `LensOrigin`, filtering by line of sight against `Default` (`1 << 0`) walls/plywood.
- **Smooth motion:** In `Idle`, every client computes a continuous native-FPS sinusoidal sweep (`±42°`) directly from synchronized `NetworkManager.ServerTime.Time` + deterministic `sweepPhaseOffset` (avoiding `0.16 s` server-tick stair-stepping and idle `NetworkVariable` traffic). Both `Idle` and tracking rotations glide through `Mathf.SmoothDampAngle` (`idleYawSmoothTime = 0.24 s`, `trackYawSmoothTime = 0.15 s`).
- **Tally Light & Halo:** Drives the `REC` bulb material, realtime crimson `tallyGlowLight`, and Fresnel `tallyHaloRenderer` (`StudioTallyHalo.shader`) via `MaterialPropertyBlock`:
  - **`Idle`:** slow pulse (`1.6 s` off-air, `0.55 s` during `ON AIR`).
  - **`TrackingPlayer` (off-air):** steady crimson Tally Light.
  - **`TrackingEnemy` (off-air):** rapid blink (`0.24 s` period); takes priority over players when off-air so cameras double as subtle monster warnings.
  - **`OnAirPlayerAlert` (during `ON AIR`):** spotting a living player becomes **top priority** — boosted urgent blink (`0.13 s` period, `1.75×` light/halo intensity), emits an audible alert beep (`PlayOnAirAlertBeepClientRpc` every `1.35 s` via `YawPivot/AlertAudio`) and calls `StudioBroadcastController.LureEnemiesNearPositionServer` (`42 m` radius) to draw nearby monsters straight toward the camera.
- **Velocity-driven servo motor audio:** Dedicated 3D Steam Audio child `YawPivot/MotorAudio` (`CameraRotate.mp3`, `min = 1.2 m`, `max = 16 m`, `Linear`, separate GameObject from `AlertAudio`) scales pitch (`0.68–1.48` + `±0.08` per-camera randomized offset) and smoothly fades volume from `0` based on actual angular velocity (`|currentYawVelocity|`), producing a quiet low sweep in `Idle` and a sharper servo whine when snapping onto a target.

### 4. Director's Control Room override & countdown (`R12_DirectorsControlBooth`)

- **`Button_BroadcastCut`:** Instance of [Button.prefab](../Assets/Base/Interactables/Button/Button.prefab) at `(0, 1.71, 78.2)`, scale `(1, 1, 1)`, rotation `(0, 0, 0)` (facing South) with `cooldown = 25 s`, `playOnAwake = false` on its click `AudioSource`, and World-Space TMP label (`"ON AIR TOGGLE"`).
  - `Button.onInteract` invokes `StudioBroadcastController.OnControlRoomButtonPressedServer`:
  - **Confirmed behaviour (Toggle):** if `ON AIR` is active, immediately stops the broadcast, raises lowered hanging walls and silences stage lures; if currently off-air, immediately starts `ON AIR` (lowering the next alternating wall group, activating danger lighting/lures and playing the broadcast start cue).
  - `Remote` item remote-triggering is intentionally **not** wired to this button.
- **`BroadcastTimerBoard` (`StudioBroadcastTimerDisplay`):** Implemented in [StudioBroadcastTimerDisplay.cs](../Assets/Scenes/Studio/Scripts/StudioBroadcastTimerDisplay.cs). Reads the server-synced `StudioBroadcastController.PhaseSecondsRemaining` with zero per-frame allocations (`SetText`), switching status text and emissive LED between `STANDBY` (cool grey), `NEXT ON AIR` (amber), `ON AIR SOON` (flashing orange, `≤ 10 s`) and `LIVE // ON AIR` (pulsing crimson).

## Assets, pivots and import rules

Reusable models, textures, materials, shaders and prefabs live under `Assets/Scenes/Studio/`:

| Asset / prefab | Size / pivot / authoring rule |
| --- | --- |
| `PF_Studio_PlywoodWall` (+ color/star variants) | `4.00 × 6.11 × 1.08 m`; child mesh rotated `X = -90°` (Blender Z-up). Painted front, raw plywood back (`M_Studio_Plywood`). |
| `PF_Studio_PlywoodDoor` (+ color variants) | `4.00 × 6.11 × 1.08 m`; `~2 m` human-only doorway cutout. |
| `PF_Studio_HangingWall` | Non-static movable plywood wall + floor caution tape (`M_Studio_DropZoneTape`) + hoist cables + `NavMeshObstacle (carving)` + `WinchAudio` (`ItemAcoustics`). Keep raised in Edit Mode; tape/FX meshes must carry `NavMeshModifier(ignoreFromBuild = true)` on `Ignore Raycast`. |
| `PF_Studio_StageSpotlight` | Stage spotlight housing + volumetric cone (`VolumetricLightBeam.shader`) + `DustMotes` (`VolumetricDustMotes.shader`). Cone/dust meshes must stay on `Ignore Raycast` with `NavMeshModifier(ignoreFromBuild = true)`. |
| `PF_Studio_CorridorLamp` | Overhead backstage corridor fixture (`Y = 7.40`) + alarm light + volumetric cone (`Ignore Raycast` + `NavMeshModifier(ignoreFromBuild = true)`). Optional `StudioLampFlicker` for failing fluorescent ballast. |
| `PF_Studio_RetroTV` | CRT television prop; material index `1` (`M_Studio_TV_Screen`) uses `StudioRetroTVScreen.shader` with UV bounds `(0.735, 0.956, 0.437, 0.779)`. |
| `PF_Studio_OnAirSign` | `OnAir.fbx` at `scale 0.34`, `rot X = -90°`; World-Space TMP `"ON AIR"` on front face; material index `2` is the emissive screen. |
| `PF_Studio_Camera` | `NetworkObject`; `DollyBase` + `YawPivot` (`Y = 1.56`) with `Camera.fbx` rotated `Y = 180°` so lenses, `Logo` and `Indicator` face local `+Z`; Tally Light + Fresnel halo (`StudioTallyHalo.shader`, `Ignore Raycast` + `NavMeshModifier(ignoreFromBuild = true)`); separate 3D Steam Audio children `YawPivot/AlertAudio` (`ItemAcoustics`) and `YawPivot/MotorAudio`. |
| `PF_Studio_StageHaze` | Soft billowing stage haze plane (`M_Studio_StageHaze`, `T_Studio_SoftHaze.png`), tinted crimson during `ON AIR`. |
| `PF_Studio_ShoppingCart` | **`ShopingCart.fbx` must keep `globalScale = 8` and `generateSecondaryUV = false`.** Raw FBX vertices are millimeter-scale; enabling lightmap UV generation at scale `1` collapses bounds to zero and throws `RuntimeNavMeshBuilder` invalid-vertex errors. |
| `PF_Studio_CablesStraight` / `CablesRotate` | Floor cable runs (`~0.03 m` tall); yellow gaffer tape (`M_Studio_StageTape`) on tape blocks, matte rubber (`M_Studio_CableRubber`) on cables. |
| `Wood_Particle_Board_002_SD/` | Source plywood PBR textures + generated `Wood_Particle_Board_002_metallicSmoothness.png` feeding `M_Studio_Plywood` and `M_Studio_Plywood_Prop`. |
| Cutout sprites (`House.png`, `Palm_Tree_PNG_Clip_Art_Image-1726664510.png`, `Stars.png`) | Used on painted wooden stage cutouts and starry backdrop flats; preserve alpha cutout / wrap settings. |

## Lighting, navigation and acoustics

- **Lighting:** Uses [Studio_Lighting.lighting](../Assets/Scenes/Studio/Studio_Lighting.lighting) with baked stage/corridor lighting, `Adaptive Probe Volume` (`Studio Baking Set.asset`), `6` baked Reflection Probes and `OnAirDangerVolume` (`OnAirDangerVolumeProfile.asset`) scoped to Studio.
- **Navigation:** Two `NavMeshSurface` components on `NavMesh Surface` bake into persistent assets under `Assets/Scenes/Studio/Studio/`:
  - `NavMesh-NavMesh Surface.asset` (`Humanoid`, `id = 0`)
  - `NavMesh-NavMesh Surface 1.asset` (`Spider`, `id = -1372625422`)
  - Always persist updated `NavMeshData` into those `.asset` files (keeping each asset's main object name matching its filename) rather than leaving transient runtime data.
  - All volumetric cones, halos, dust motes and drop-zone floor tapes must keep `NavMeshModifier(ignoreFromBuild = true)` on layer `Ignore Raycast` so light cones never block NavMesh baking.
- **Acoustics & Lobby isolation:**
  - **Steam Audio:** Uses `SteamAudioStaticMesh` (`StudioExport.asset`), dedicated `StudioPlywoodAcoustic.asset` on all `577` interior plywood walls/doors (`transmission = 0.26 / 0.13 / 0.045`, `scattering = 0.50`, keeping concrete `HangarShell` on `Concrete.asset`) and `Steam Audio Probe Batch` (`SceneAcoustics` + `SteamAudioProbeBatch`, `2454` baked probes covering walkable floor/head space, doorway centers, corridor corners, elevated `5` PA speakers + upper-air bridges and `5` stage lure speakers). `SceneAcoustics` applies Studio's per-scene acoustic source profile (`Volumetric` occlusion `r = 0.45 m`, `16` samples, `maxTransmissionSurfaces = 2`, `directMixLevel = 0.75`, `pathingMixLevel = 1.65`, `normalizePathingEQ = true`) to dynamic emitters (players, enemies, items) while inside Studio and restores their prefab baselines on exit. All `66` Studio `SteamAudioSource`s (`10` cameras `AlertAudio` + `MotorAudio`, `36` hanging walls `WinchAudio` mounted overhead on root at `Y = 4.2 m`, `5` `StageLureSpeakers`, `5` ceiling broadcast PA speakers) use `ItemAcoustics`, `Bilinear` HRTF, `CurveDriven` distance attenuation, `Volumetric` occlusion, `FrequencyDependent` transmission and `applyHRTFToPathing = true`. Follow the [Steam Audio rebake workflow](STEAM_AUDIO.md#геометрія-та-повторне-запікання) after structural geometry changes.
  - **Distributed 3D PA system:** `StudioBroadcastController` at `(0, 8.5, 5.5)` plus `PA_NorthWest`, `PA_NorthEast`, `PA_SouthWest`, `PA_SouthEast` at `(±46, 8.5, ±48)` (`spatialBlend = 1`, `min = 6 m`, `max = 78 m`, `Linear`, `ItemAcoustics` + Steam Audio volumetric occlusion, frequency-dependent transmission and HRTF pathing, `volume = 0.52`).
  - **Soundstage `AudioReverbZone`:** Centered at `(0, 5, 0)` (`min = 135`, `max = 148`) with custom `User` soundstage preset (`decayTime = 2.45 s`, `room = -900`, `roomHF = -1100`, `reflections = -750`, `reverb = -350`).
  - **Bounds gating ([StudioBoundsAudioGate.cs](../Assets/Scenes/Studio/Scripts/StudioBoundsAudioGate.cs)):** Checks local listener position every `0.15 s` against Studio world bounds (`center = (0, 5, 0)`, `size = (204, 32, 204)`) and enables the `AudioReverbZone` / unmutes all 5 PA speakers only while inside Studio, preventing bleed into additively loaded `Lobby` (`y = -47`).
  - **Clip import settings:** All 3D Studio clips (`NewsEnd.wav`, `NewsBeep.wav`, `NewsLoop.wav`, `WinchMove.wav`, `CameraRotate.mp3`, `SimpleBeep.mp3`) use `Force To Mono` and `Vorbis` (`CompressedInMemory`, `q = 0.70` for 61 s `NewsLoop.wav`; `DecompressOnLoad`, `q = 0.78` for short SFX).

## Audio clips status

| Owner | Field | Current clip / status |
| --- | --- | --- |
| `StudioBroadcastController` (5 3D PA speakers) | `onAirStartJingleClip` | Assigned: [NewsEnd.wav](../Assets/Scenes/Studio/Sounds/NewsEnd.wav) |
| `StudioBroadcastController` (5 3D PA speakers) | `onAirStopClip` | Assigned: [NewsBeep.wav](../Assets/Scenes/Studio/Sounds/NewsBeep.wav) |
| `StudioBroadcastController` (5 3D PA speakers) | `onAirLoopClip` | Assigned: [NewsLoop.wav](../Assets/Scenes/Studio/Sounds/NewsLoop.wav) |
| `StudioBroadcastController` (`StageLureSpeakers`) | `stageLureClips` (`AudioClip[]`) | Empty — optional laugh track / applause / kids jingle clips for the 5 stage speakers |
| `PF_Studio_HangingWall` (`StudioHangingWall`) | `winchMoveClip` | Assigned: [WinchMove.wav](../Assets/Scenes/Studio/Sounds/WinchMove.wav) (with pitch & delay stagger) |
| `PF_Studio_Camera` (`StudioCameraTracker`) | `onAirAlertClip` | Temporary placeholder: [SimpleBeep.mp3](../Assets/Base/Crafter/SimpleBeep.mp3) — replace with final camera alert beep if desired |
| `PF_Studio_Camera` (`StudioCameraTracker`) | `motorWhirClip` | Assigned: [CameraRotate.mp3](../Assets/Scenes/Studio/Sounds/CameraRotate.mp3) (angular-velocity pitch/volume + `±0.08` per-camera pitch variance) |

## Validation checklist

After modifying geometry, prefabs or Studio scripts:

1. Confirm **0 compile errors, 0 Console errors and 0 project warnings**.
2. Confirm all `36` `StudioHangingWall` instances are raised (`Y = 6.25`) with `NavMeshObstacle` (`carving = true`) and colliders disabled in Edit Mode.
3. Confirm every volumetric cone, halo, dust emitter and floor drop-zone tape keeps `NavMeshModifier(ignoreFromBuild = true)` on `Ignore Raycast`, then rebake both persistent `NavMeshSurface` assets (`Humanoid` and `Spider`) and verify `PathComplete` from Portal arrival `(0.18, 1.75, 5.08)` to all 17 rooms, `Button_BroadcastCut` and perimeter corners.
4. Confirm `StudioBoundsAudioGate` references the Studio `AudioReverbZone` and all 5 PA `AudioSource`s, and verify silence/no Studio reverb while standing in `Lobby` (`y = -47`).
5. Re-export `SteamAudioStaticMesh`, regenerate/fill probes and rebake Steam Audio Pathing if room or barrier geometry changed.
6. Rebake lightmaps/APV/Reflection Probes after lighting or static barrier edits.
7. Verify multiplayer replication (host + client) for `ON AIR` sign/lighting/timer sync, hanging wall lowering/carving, smooth `Idle` & tracking camera sweep/motor audio, `ON AIR` camera alert beep + enemy lure, and `Button_BroadcastCut` override.
