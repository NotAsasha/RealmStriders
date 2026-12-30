# Systems Overview

For gameplay rules, see [Game Design](GAME_DESIGN.md). For replication and
session admission, see [Networking](NETWORKING.md).

| Area | Entry points |
| --- | --- |
| Mission flow and campaign | `Assets/GameManager.cs`, `CampaignProgression`, `WorldChooser` |
| Players and equipment | `Assets/Player/`, [Held items](HELD_ITEMS.md) |
| Enemies and encounters | `Assets/Enemy/`, [Enemies](ENEMIES.md) |
| Base services | `Assets/Base/` |
| Save files and local settings | `Assets/FileSystem/Scripts/` |
| Steam startup and sessions | `Assets/Steam/`, [Networking](NETWORKING.md#session-and-persistence) |
| Tutorial | `Assets/Scripts/Tutorial/` |
| Audio authoring | [Steam Audio](STEAM_AUDIO.md), [Art & audio style](ART_STYLE.md#retro-horror-audio-style) |
| Rendering and content authoring | `Assets/Shaders/`, `Assets/Materials/`, `Assets/Settings/`, [Art & audio style](ART_STYLE.md), [Content Pipeline](CONTENT_PIPELINE.md) |

## Scene and mission lifecycle

The build starts in SteamBoot, which initializes services before Menu. The
campaign base loads in Lobby. Field, Casino, Library, Studio and End are mission scenes.
Tutorial starts a separate training session. `LobbyUiManager` requires an
available save selection before hosting or choosing Play Solo. An online
failure stays in Menu with feedback and can be retried.

`GameManager` loads the mission additively, makes it active for NavMesh queries
and spawns the pre-rolled roster. WorldChooser uses GameManager's cached
spawner for both ordinary rolls and the End preview. End's explicit prefab
roster keeps the preview and actual encounters aligned. The spawner validates
the full prefab/position plan before instantiating, and `GameManager` staggers
the validated instantiations across frames (one enemy per frame) and defers
`DynamicGI.UpdateEnvironment()` by one frame so additive mission activation
does not spike a single frame. GameManager tracks
`Entity.CapturedServer` separately from the remaining enemy list. Success
requires the full roster to spawn and be captured and a living player to be
at the base at closure.

A living operator can close the mission using the base lever. The server also
handles timeout, base alarm consequences and team wipes observed on death or
disconnect. Cleanup blocks mission selection, startup and manual saves. The
rating check uses `baseRadius` around `spawnPoint` at closure. An early return
with a survivor and outstanding targets keeps the rating. If nobody is alive
at the base, the team loses one point, down to a minimum of zero. Item cleanup
and save snapshots use position alone, so any item or cage already delivered
to the base survives even if the last living player later dies outside the
base. Cleanup promotes
returned scene items to runtime NetworkObjects while preserving held inventory
identities, unloads the scene, revives players and saves progression.
`ItemReturnZone` separately returns items that fall below the lobby to the
configured shop-tube spawn.

End sets the server-written `endReturnLocked` during mission startup. It
unlocks once the full roster has spawned and no registered target remains
alive. Capture finalization also sets the target's death state.
`PortalTeleporter.returnsToBase` marks the affected leg for player and enemy
travel. `PortalManager` also gates the assigned upper portal root, including
its renderers and trigger, and applies the initial lock on spawn.
`ReturnTeleporter` is independent of that gate.

On timeout, `Human.KillForMissionEnd` sends the owner-only `PORTAL CLOSED`
notice to living players outside the base. `PortalClosedNotice` uses unscaled
time, survives immediate revival and clears on despawn.

## Player and base services

- `Human` extends `Entity` for health, status and capture. `PlayerMovement`
  preserves foot position when resizing the crouch capsule and checks head
  clearance before standing. Freeze blocks stance input, death clears it and
  teleport resets it where standing is possible. `CameraMovement` blends the
  crouch viewpoint and hides its assigned first-person head and helmet renderers.
- Shop resolves catalog prices and rating requirements server-side. Purchases,
  emergency equipment and in-base casino prizes use the shop tube. Crafter has
  a separate outlet. Both use `ItemDeliveryTube.DispenseServer` for spawning
  and client sound and particles. See [shop previews](CONTENT_PIPELINE.md#shop-previews)
  and [crafting recipes](CONTENT_PIPELINE.md#crafting-recipes) for authoring.
- `BestiaryTerminal` (`Assets/Base/Bestiary/`, `PrefabId = 41`) displays the
  team's discovered enemy dossiers in the same Windows 95 style as `Shop`,
  backed by `BestiaryCatalog` and `BestiaryModelPreview` (mesh-only specimen
  prefabs in an isolated preview scene). `GameManager.discoveredEnemiesMask`
  replicates team discoveries (`BestiaryProgression`) and accepts validated
  sight encounters from `BestiaryEncounterDetector`, server-side `Scanner`
  locks, captures and attacks.
- `BaseManager` owns shared upgrades. `BaseUpgrader` presents their live state
  and affordability. `PowerGrid` owns base charge. `Charger` checks layer,
  range and occlusion for dropped items and the active equipped item on the
  server. Stored slots are ineligible.
- `Crafter` matches unordered inputs on the server, revalidates occupied
  sockets, consumes the inputs and spawns the output after the recipe duration.
  Replicated slots, recipe and crafting state drive the UI.
- Radar's local camera updates only when its assigned screen is visible to the
  player camera. It samples screen center and corners for occlusion at 10 Hz
  using the authored mask. The Inspector frame cap is 1–60 (default 30),
  measured in unscaled time. Skipped updates retain the last render texture.
  Server targeting and strike timers run independently.

## Persistence and settings

The active host slot snapshots live state. `SaveFile` stores campaign completion,
ratings, money, discovered bestiary enemies (`discoveredEnemies`), base upgrades,
charge and registered saveable objects. Older saves without `discoveredEnemies`
default to an empty bestiary.
`NetworkItemsHandler` restores objects through stable `NetworkSaveables`
prefab IDs. Preserve those IDs when updating content. Format 2 tracks scene
object identity and removed base furniture so unpacking persists a single
replacement. Empty slots start with the authored base.

`GameFile` validates the snapshot, writes and flushes a temporary file, then
atomically replaces the slot and retains the previous valid file as a backup.
Loading falls back to the backup if the primary is missing or invalid.
An unsupported newer primary
blocks loading. If the base cannot restore the selected slot, the host
returns to Menu with feedback and the files remain available for recovery.
Manual saves and mission autosaves report their result. Confirmed deletion
clears the selected slot, its backup and selection while preserving other
slots and settings.

Older files default `campaignCompleted` to false. `GameManager` replicates the
flag and sets it permanently after a successful End return. `LoadSaveButton`
uses it for the slot star. `CampaignRatingDisplay` observes rating and
completion, updates the assigned OverRating panel, and formats total stars to
one decimal place. See the [End selection rules](GAME_DESIGN.md#campaign-completion).

`SettingsFile` owns local input, sensitivity, audio (master volume, voice mode
and `voiceNoiseThreshold`, defaulting to `0.04` including for older settings),
graphics and crouch mode. Menu and Pause share the settings, including the live
microphone level preview on the Sound page. Apply saves pending values,
including Restore Defaults, and closing discards them. Master volume previews
through `AudioListener.volume`. Hold is the default crouch mode, including for
older settings, and `Off` is the default upscaling mode (`UpscalingMode.Off`).
Graphics controls cover quality, display, VSync, frame rate, shadows, upscaling
and film noise.

`TerrainGraphicsQuality` scales grass on the assigned Terrain instance in
Field and Menu at enable and when graphics settings apply. Performant uses
30% of authored density and 50% of detail distance, Balanced uses 65% and 75%,
and High Fidelity uses the authored values. The component preserves TerrainData
and restores authored values on disable. `World3Terrain.asset` uses GPU-instanced
crossed-quad grass detail prototypes (`FieldInstancedGrass.shader`) in
`CoverageMode` so camera creation and portal rendering avoid legacy CPU detail
mesh rebuilds.

## Casino slot machine and gate

`SlotMachine` checks the spin lock and funds server-side before charging,
selecting the result and broadcasting accepted presentation. `CasinoSpinPresentation`
plays the isolated lever clip after the body Animator so the handle can move
while the monster is dormant. Assign the handle, clip, effects and drum
sources and the handle, `SlotClick` and stop sounds. The two sources bind
through `EnemyAcoustics`. Drum clicks start in quick succession and spread out
as the spin nears completion. Despawn stops the sources and restores the handle.

`CasinoCagePedestal` consumes CasinoCage server-side. Its replicated activation
time drives the mesh-only mounted cage and `CasinoDoorPresentation`. Assign
the Animator, `Base Layer.Closed` and `Base Layer.Opening` state paths, duration,
ChipPoint, audio, lights and particles. Closed holds frame zero and Opening
holds the final pose. Include state speed in the duration, animate the leaf
colliders, use Always Animate culling, leave activation objects active and
disable particle Play On Awake. See [timed presentation](NETWORKING.md#timed-presentation-and-late-joins)
for late-join behavior and [Casino art](CASINO_ART.md) for scene authoring.

## Tutorial

`TutorialSession` initializes services as needed, clears the save selection
and starts a local host. `TutorialDirector` advances five tapes from
authoritative capture, sale and purchase events and tracks all training items
for cleanup, including held items and purchases. Networked props are explicitly
spawned and despawned. `TutorialDummy` uses production capture and status
without AI.

Training starts with 500 temporary credits and rating 4. Disable
`followTeamRating` on the physical difficulty RatingScreen and emergency
LeafBlower spawning in the training shop. The training Charger bypasses
upgrades only here and activates for the final tape. The cassette overlay
uses an assigned grain Volume and AudioSource and survives the final bootstrap
transition before destroying itself. See [Tutorial design](GAME_DESIGN.md#tutorial)
and [ceiling clock authoring](CONTENT_PIPELINE.md#tutorial-ceiling-clock).

## Presentation

- `UIControlSound` plays enabled click/submit feedback through the persistent
  local 2D `Resources/UIAudio` source. Hover and focus changes are silent.
- `PainterlyFullscreen.shader` applies the shared URP filter after
  post-processing. Tune intensity, stroke radius and stretch, tone, color
  variation and canvas texture on the material. Overlay UI is unaffected.
  Disable the renderer feature to remove the render pass.
- `GrungeHorrorCameraFeature` (`GrungeHorrorCamera.shader`), `RetroCamcorderHUD`
  and `RetroHorrorAudioFX` provide the shared 1990s VHS camcorder presentation
  (NTSC chroma bleed, Vidicon halation, enemy proximity dread, enemy censor
  mosaic, temporal death visual + audio datamoshing, `VT323` viewfinder HUD and
  streamer-friendly `Film Noise` setting). See [Art & audio style](ART_STYLE.md).
- `ItemOutlineFeature` and `ItemOutlineRegistry` apply a proximity white-cyan
  outline to nearby lying `Item` renderers using Rendering Layer 8
  (`ItemOutline`), visible through grass and obstacles with occluded dimming.
  Tune distance and bias on `Assets/Materials/ItemOutlineMask.mat`, and colors
  and thickness on `Assets/Materials/ItemOutlineComposite.mat`. Offscreen/portal
  cameras and frames with no nearby items skip the pass.
- `PortalCamera` disables rendering while hidden, outside view/range, occluded by
  structural walls (`visibilityOccluders`), across the vertical Lobby/mission
  separation or throttled by the Performant distance check, and narrows its
  `cullingMatrix` to the portal's projected on-screen aperture while preserving
  the oblique near clip plane. The behaviour stays active to wake its Camera and
  keeps the previous render texture, using its own `farClipPlane` so clamping the
  main camera in Lobby does not truncate the portal view. While the local player
  camera is underground in Lobby, `GameManager` clamps its `farClipPlane`, clips
  frustum culling at the `Y <= -25` ceiling separator, suppresses upper-terrain
  foliage and keeps the active APV probe scene aligned with the camera's zone.
  `PortalManager` creates the textures before first opening.
  `SciFiFogRenderFeature` skips render-texture cameras: its ray-marched fog is
  intended for on-screen views and is too expensive to repeat for a portal image,
  especially in Field.
- Reserve renderer index 1 for `URP-Radar-Renderer` in each quality asset.
  It uses Forward+ with the RadarOnly marker pass. All three quality main
  renderers (`URP-HighFidelity-Renderer`, `URP-Balanced-Renderer`,
  `URP-Performant-Renderer`) use `ForwardPlus` and Auto intermediate textures.
  Both volumetric fog renderer features — `VolumetricFogRenderFeature`
  (`SciFiFogRenderFeature.cs` / `VolumetricFox.shader`) and
  `VolumetricFogRendererFeature` (`com.cqf.urpvolumetricfog`) — are intentionally
  kept active for visuals and must not be removed. Fog and distortion passes
  request intermediates only for eligible cameras and active effects. Equipment
  and scene shaders still sample depth/opaque textures.
- `GameplayShaderWarmup` loads and retains `Resources/GameplayShaderVariants`
  and `Resources/GameplayGraphicsStates` (`GraphicsStateCollection`) before the
  first scene, with `PlayerSettings.keepLoadedShadersAlive` enabled so loaded
  shaders survive scene unloads. During `SteamBoot`, `BootstrapManager` drives
  `GameplayShaderWarmup.WarmUpProgressivelyRoutine()` to precompile DX12 PSOs
  asynchronously via `GraphicsStateCollection.WarmUpProgressively` while
  continuing to skip legacy `ShaderVariantCollection.WarmUp()` on `Direct3D12`
  to avoid the Unity 6000.7 `ConstantBuffersD3D12::ResizeConstantBuffers` crash
  (`UUM-162764`). Build-time generation, PSO tracing, shader settings and Player
  verification are in the [content pipeline](CONTENT_PIPELINE.md#shader-warmup).
