# Don't Say Hello – core scripts

All scripts are in the `DontSayHello` namespace. Every field has a tooltip in the Inspector, so hover over a field to see what it does.
Input is read directly from the new Input System (keyboard/mouse plus gamepad), so you don't need to set up any action assets.

## Test scene

Menu **Don't Say Hello > Build Test Scene** generates `Assets/_Game/Scenes/TestScene.unity`. It is a foggy night street with orange sodium lamps and these stations: A Movement (40 m sprint lane), B Stealth (caretakers door corridor with a creaky board), C Smoking (bench + cigarette pack), D Lamp vs Dark, plus empty marked plots E/F/G for later. You can run it again any time to rebuild the scene from scratch, so don't hand-edit that scene; build your own maps in separate scenes. The builder lives in `Assets/_Game/Editor/TestSceneBuilder.cs` and its materials go to `Assets/_Game/Materials/TestScene/`.

**WorldLabel**: world-space text for signs. It uses a legacy TextMesh with a depth-tested, fogged shader, so it doesn't need the TextMeshPro resources. Add it to an empty GameObject and type the text.

## Quick setup: player

```
Player              (CharacterController, PlayerController, Stamina, Sanity, Smoking, NoiseEmitter, Interactor)
└── Camera          (Camera, PS1Camera, SanityGlitch, ViewmodelSprite)   local position (0, 1.6, 0)
HUD                 (empty GameObject + HUD)
Snow                (empty GameObject + SnowFollower)
```

- On the CharacterController, set Height to about 1.8 and Center to (0, 0.9, 0). That puts the player's feet at the object's origin.
- Remove or disable any other camera in the scene (for example the template's Main Camera). Otherwise it renders on top of the PS1 output.
- Use the **DontSayHello/PS1 Lit** shader on world materials to get vertex wobble, warped textures and the fog.
- Mood reference: a night with falling snow and fog, but no snow lying on the ground. The streetlamps are orange sodium lamps: try a Point or Spot Light with colour around (1, 0.6, 0.25) and a LightZone trigger under each one. The default fog is dense and pale grey-white (#C8CCD0, exponential-squared, about 30 m visibility); tune Fog Color and Fog Density on PS1Camera.

Controls: WASD to move, Shift to sprint, C or Ctrl to creep, mouse to look, E to interact, F to smoke, R to drink a Crimson Stag energy drink, Tab for the phone, the key left of 1 (^ on a German keyboard) for the dev console, Esc to free the mouse (click to lock it again).

## Player

**PlayerController**: first-person movement and mouse look. The speeds are walk 3 m/s, sprint 6 m/s and creep 1.4 m/s; creeping also lowers the camera. It needs a CharacterController (added automatically). The camera should be a child object; if `cameraPivot` is empty, it uses the first child Camera. It uses Stamina and Smoking if they are on the same object. Eye height (`standHeight`, 1.7 m) and vertical **Field Of View** (62°) are set here too. `PlayerController.Instance` points to the player.

**Stamina**: drains while you sprint and refills after a short delay. If it runs dry, sprint stays locked until it climbs back to `recoverThreshold`. Low sanity lowers the maximum (down to `maxAtZeroSanity` × `baseMax`). Put it on the player.

**Sanity**: a value from 0 to 100, starting at `startValue`. LightZone and DarkZone add their rates while you stand in them, and Smoking adds to it directly. Put it on the player root (the object with the CharacterController, so the trigger zones can detect it).

**Smoking**: press F to smoke one cigarette, about 11 s (`lightTime` 1.2 + `smokeTime` 10). No hands: the cigarette appears lit in your mouth (lighter click, small flame at the tip), burns down, the ember flares on each drag (every `dragInterval` s) followed by an exhale puff, and when it's done it simply disappears. It adds `sanityGain` (60) spread over that time. You can still walk, sprint and use the phone, unless you turn on `smokingSlowsYou` on PlayerController. You only have `cigarettes` many. It needs Sanity on the same object.

**Interactor**: casts a ray from the camera. When you look at something with an `IInteractable` component and press E, it calls `Interact()`, and the HUD shows that object's `Prompt`. To make your own interactables, write a MonoBehaviour that implements `IInteractable` and put it on an object with a normal collider. Trigger colliders are ignored, so that LightZones and similar triggers don't block the ray.

## World

**LightZone**: for a lamp's pool of light; it slowly raises sanity (+1.5/s by default). Add a SphereCollider or BoxCollider, set it to **Is Trigger**, then add LightZone. It shows as a yellow gizmo.

**DarkZone**: for darkness; it slowly lowers sanity (−1/s by default). The setup is the same as LightZone: a trigger collider plus DarkZone. Overlapping zones add their rates together. (**SanityZone** is the base class, which you can use directly with any rate.)

**CigarettePack**: press E on it to get `amount` cigarettes. It comes back after `respawnSeconds`, so you can test repeatedly. Put it on any object with a collider (a small cube works). **Respawner** is a helper it creates automatically.

**CrimsonStag**: an energy drink can. The generated towns stand one in 40% of the stalker alleys, just inside the mouth by the clear wall (CityMesher.PlaceDrinks); it is a little pale and glints every few seconds so it shows in the dark. Press E to pick it up (you can carry 2); press R (Energy drink, rebindable) to drink one: for 20 s sprinting costs no stamina, nothing lowers sanity and you can't black out. The HUD shows the can and its count next to the cigarettes while you carry one. Console: `drink [n]`, `drinks [tp]`.

**SnowFollower**: snow that falls around the player and disappears when it hits colliders. Put it on an empty GameObject, but not as a child of the player. It creates its own particle system and flake texture. **For builds**, assign a URP *Particles/Unlit* material to `material`, because the fallback looks the shader up by name and that shader can be left out of a build.

## Stealth

**NoiseEmitter**: plays a footstep at each stride and sends out a noise value. The defaults are creep 1, walk 4 and sprint 10. Each step plays a random clip from **Footstep Clips** (never the same twice in a row; in the editor an empty list fills itself from `Audio/SFX/Footsteps`, 11 steps cut from `concrete walk.mp3`), with **Pitch Variation** (±5%) and **Volume Variation** (±15%). Volume per mode: **Creep Volume** 0.25, **Walk Volume** 0.5, **Sprint Volume** 0.75; during a chase steps get a bit louder and higher. The cadence follows the stride lengths (the camera bob uses the same steps). No steps while standing or in the air. Put it on the player next to PlayerController.

**NoiseListener**: someone listening, for example the caretaker (Betreuer) behind a door. Put it on an empty GameObject where that person is; no collider is needed. Noise inside `hearingRadius` adds to `Level`, with louder noise when closer, and `Level` drops by `decayPerSecond`. When it reaches `maxLevel`, it shows "Hello? Who's there?", runs `onAlerted`, and teleports the player to `resetPoint`. For `resetPoint`, place an empty GameObject at the corridor start, facing the way the player should look. With the defaults, creeping is safe, walking past is risky, and sprinting gets you caught.

**CreakyBoard**: a floorboard that creaks. When the player steps on it, it sends out a noise spike (18, or half that while creeping) and plays a creak. Add a BoxCollider set to **Is Trigger**, a little taller than the board, then add CreakyBoard.

## Rendering

**PS1Camera**: put it on the player Camera. The camera renders into a point-filtered 320×240 RenderTexture, which is stretched to fill the screen. It creates its own display camera and full-screen image when you press Play, so you don't need to set those up. It also feeds the PS1 Lit shader its vertex snap grid, fog colour and distances, and flat ambient light. The console command `ps1` switches to full resolution with no wobble or warping, for debugging. The render keeps 240 pixels of height and matches the window's aspect ratio, so the picture is never stretched. Use the **Snap Strength** and **Affine Strength** sliders to tune wobble and texture warping for the whole game at once, live in Play mode; each material's own sliders multiply these. **Sky Color** is the background (pure black by default), and **Fog Color** is what distant geometry fades into. **Monochrome** (on by default) shows the whole game in greyscale, using Rec.709 luminance after the glitch. **Black Point**, **White Point** and **Gamma** set the grey levels live; keep Black Point at 0 so the sky and the stalker stay pure black.

**SanityGlitch**: put it next to PS1Camera (it requires it). Below `startSanity`, the screen slowly gains horizontal tears, a slight colour split, grain and a darker vignette. Each one has its own strength slider (defaults 0.5, half the old strength). **Static Noise** (the rolling noise band and flashes) is 0, which means off. It starts at 40 sanity with a curve of 1.8, so it stays subtle until sanity is low. Call `Burst()` for a short spike. It is at full strength at `fullSanity`. To preview it without changing sanity, set `debugOverride`.

**ViewmodelSprite**: draws the cigarette in your mouth while smoking: from the bottom centre of the screen, slightly angled (`mouthOffset`, `angle`), drawn through the low-res render so it gets pixelated and glitched too. Bobs while you walk, burns down, wisps rise from the ember. The pixel cigarette is generated in code (placeholder); put a sprite into `cigaretteSprite` (filter at the bottom) to use real art. Put it on the player Camera.

**Shaders**
- `Shaders/PS1Lit.shader` (**DontSayHello/PS1 Lit**) is for world materials. It has per-vertex lighting from the main light and point/spot lights (works with both Forward and Forward+), vertex snapping, affine texture warping and linear fog. Per-material sliders control how much warp and snap each material gets. For pixelated textures, set the texture's Filter Mode to **Point**.
- `Shaders/Resources/PS1Present.shader` is the full-screen output and glitch shader. PS1Camera loads it from Resources, so it is included in builds automatically. It also reduces colours to a PS1-like palette with ordered dithering.

## Stalker

**StalkerBillboard**: the stalker's look, a pitch-black, featureless "shadow person" about 1.95 m tall. He always turns to face the camera, so you only ever see him from behind. He is unlit, so lamps never brighten him, and his outline crawls and flickers (**Edge Noise**, **Edge Flicker Fps**). Fog only partly fades him (**Fog Influence** 0.55), so in the white fog he reads as a dark shape coming out of it. He plays idle (2 frames), walk (4) or run (4) depending on how fast the object moves. Put it on an empty GameObject at his feet. It has no AI yet, so move the object yourself to see walk and run. To use real art, fill the frame arrays; only the alpha channel is used. **StalkerSprites** generates the placeholder frames, and the shader is `Shaders/Resources/PS1ShadowPerson.shader`.

## Stalker AI

**Build AI Test Scene** (menu **Don't Say Hello > Build AI Test Scene**) generates `Scenes/AITestScene.unity`. It has a 3×3 grid of city blocks with 7 dark dead-end alleys, about 14 dark recessed doorways and 14 building-corner spawn points, and the real corner: a park fence with two stone gate pillars, the stalker frozen on the corner, a zebra crossing, and a ramp up to a raised lane with parked cars. A green SAFE door at the far end (on the phone's route) ends a chase. Debug: console commands `spawn`, `chase`, `reset`, `director`; `dbg` shows the stalker and director state.

**StalkerAI**: his brain. Put it on the stalker next to StalkerBillboard; it adds a NavMeshAgent at runtime, so he never walks through buildings. The states are:
- *Frozen*: stands still and never moves while seen.
- *FollowUnseen*: closes in only while you're not looking and freezes the instant you look. If you look back and he's within **Chase Trigger Distance**, he switches to *Chase*.
- *Chase*: runs at you even while watched. The speed is rubber-banded between **Chase Speed Near** and **Chase Speed Far**: sprint 6 m/s beats near speed 4.9, but stamina runs out.
- *Lost* (he gives up and dissolves into the fog, then the director waits its cooldown): each time you break his line of sight for **LOS Lost Delay** (1 s) he rolls once, with a **Despawn Chance** of 1 in 3. If that roll fails, the next roll only happens after he has seen you again and you break sight again. He also always gives up beyond **Give Up Distance** (30 m), or when you reach a SafeZone. The `dbg` debug HUD shows the out-of-sight timer and the last roll.
- *Caught*: −40 sanity, then you respawn at **Checkpoint**.

Look detection uses the camera frustum, an angle from the view centre and a line-of-sight raycast; walls and cars block it. Seeing him drains sanity, and a chase drains it faster. The audio slots are **Stingers** (jumpscares: one picked at random, never the same twice in a row, when you spot him in an encounter and when a chase starts; toggles Stinger On Spotted / Stinger On Chase Start) and **Footsteps Behind** (while he follows unseen). The very first time you see him in a session (standing still) plays no stinger; his first chase start does. In the editor an empty Stingers list fills itself from `Audio/SFX/stinger*`. The events are onSpotted, onChaseStart, onCaught and onLost.

**StalkerSpawnPoint**: drop it into a map wherever he may appear. Stand it on the ground where he stands, blue Z arrow pointing to where he'd step out. **Kind**: *Alley Mouth* (Glimpse, Deeper, Emerge; Depth ~10–13 m into the alley), *Doorway* (dark recessed doorway; Glimpse, Emerge; Depth ~0.4), *Corner* (just behind a building corner; Glimpse = peeking, Emerge = steps out around it; Depth ~3 along the wall). **Require Out Of View** (on) means it only rolls/spawns while you can't see the spot. The old **AlleySpawnPoint** is the same thing with Kind = Alley Mouth, so existing scenes keep working. Gizmo colours: purple alley, orange doorway, blue corner.

**Glimpse Chases / Deeper Chases / Emerge Chases** (StalkerAI; off / on / on): Deeper and Emerge encounters turn into a chase as soon as you've actually seen him for **Seen Chase Delay** (0.5 s), at any distance. Glimpses (alley, doorway, corner) never chase: he vanishes once you look away. The sighting stinger plays when you spot him; the chase doesn't play a second one right after. With a flag off that variant vanishes when you look away (Emerge then only chases within Emerge Chase Distance).

**Encounter mix**: when a spawn point roll hits, the director picks what happens by weight: **Point Weight** (3) = Glimpse/Deeper/Emerge at that point, **Wait Ahead Weight** (1), **Shadow Weight** (1), **Echo Weight** (1). If a free type finds no valid place it falls back to the point encounter. Cooldown and pity are shared.

- *Waiting ahead*: he stands still in the middle of a street ahead of you, on the way to the phone's destination, **Wait Ahead Min/Max** (36–52 m, beyond the fog so he never pops in). Looking at him doesn't make him vanish. Only coming within **Wait Approach Radius** (12 m, clear line) starts the chase. Detour round him and he quietly vanishes once you're **Wait Vanish Distance** (70 m) away or after **Wait Max Lifetime** (180 s), while you're not looking. (The phone route is still a straight line, so it doesn't draw a detour yet.)
- *Shadowing*: he walks along the other side of the street, mirrored across its centre line and **Shadow Lag** (3 m) behind, at your pace: walks when you walk, stops when you stop. Getting within **Shadow Chase Distance** (6 m) or staring at him for **Shadow Stare Time** (4 s) starts the chase. After 30–60 s, or when you leave the street, he walks off and is gone once you look away. No stinger when you notice him (**Shadow Stinger On Sight** off); the chase gets one. Needs the PhoneMap streets.
- *Echo* (`EchoSteps`, added to the director automatically): no body, only your footstep sounds from about 8 m behind you on your path, half a step after each of yours, with alley reverb. When you stop they take one more step. They stop the moment you turn round (within 45°); with **Stalker Chance** (20%) he's then standing about 30 m back in the fog (a Glimpse). Lasts 15–30 s, drains 1 sanity/s.

**StalkerDirector**: put it anywhere in the scene. Spawn points are the only random source (plus scripted encounters). A point rolls **once per approach**: within **Alley Radius** (25 m), ahead of you (**Ahead Angle** 100°), while you're walking towards it (**Require Approach**), at least **Hard Min Distance** (10 m) away, and only while you can't see it. With **Alley Chance** (1 in 10, plus pity: every miss adds **Pity Step** +4 points up to **Pity Max** 50%, back to 10% once he appears; `reset`/`reload` clear it) he's already standing there as one of the encounters its kind allows. After a roll that point waits until you've left its radius and **Alley Cooldown** (60 s) has passed; the same point is never used twice in a row; rolls are at least **Min Seconds Between Rolls** (4 s) apart, so passing three points at once doesn't triple the odds; and after an encounter nothing rolls for **Cooldown** (25 s). There are no rolls during an encounter, chase or scripted encounter, and **Alley Low Sanity Bonus** (0 = off) can raise the chance at low sanity. Console: `director` prints the state (cooldown, how many points are ready, last rolls), `spawnpoints` shows every point on screen (green = ready to roll, grey = the reason it can't), `spawn` forces an encounter at the nearest out-of-view point ahead of you and `spawn glimpse|deeper|emerge` forces a type. Every roll and spawn is also written to the Console as `[StalkerDirector] ...`. Encounters you never spot vanish once you're 45 m away. The old 30–90 s timer director is still there behind **Use Legacy Timer** (off), and Crossing/Behind only happen there with **Allow Crossing And Behind**. The encounter types are:
- *Glimpse*: he stands at an alley mouth and is gone once you look away.
- *Deeper*: the same, but far back in the alley.
- *Crossing*: he walks across the street to the paired alley.
- *Behind*: he appears behind you and follows unseen.
- *Right Behind* (director, after the first chase): turn round fast (a look-back of at least `lookBackSnap` 55 deg within `lookBackWindow` 0.4 s) and he spawns `lookBackSpawnAngle` 60 deg into the turn, so he's standing right behind you when you finish it. The debug HUD logs "Right Behind: armed / look-back blocked (why) / fired". Console `spawn behind` skips the first-chase gate and cooldowns. `unlock_postchase` marks the first chase as done (everything unlocked) without playing it.
- *Emerge*: he steps out of an alley, and getting close starts a chase.

Optionally (**Lamp Flicker Warning**, off by default) it flickers the nearest lamp before he appears. It pauses while a ScriptedEncounter is running.

**AlleySpawnPoint**: put an empty GameObject at an alley mouth with its blue Z arrow pointing out to the street. **Depth** sets the 'Deeper' spot. **Cross To** pairs it with the alley across the street.

**ScriptedEncounter**: the real corner. He stands frozen at this object; the first sighting is silent. With **Chase On Second Look** (on), once you've seen him, looked away for **Look Away Time** (0.5 s) and look at him again, he chases you immediately at any distance (with a chase stinger). If you walk more than **Release Distance** away without looking back, he starts following you unseen in the meantime. Console `reset` restarts it. **Nothing else happens before it**: until the first encounter is done (his chase starts, or it ends any other way) the director, echo steps, shadowing, waiting-ahead, lamp camping (no flicker, buzz or lamp death) and the phone's ghost dot are all off (`ScriptedEncounter.FirstEncounterDone`; turn **Blocks Everything Until Done** off to opt out). `reset` resets that lock too; `first` shows it, `first done` unlocks it. **Say hello** (**Allow Hello**, on): walk within **Hello Reach** (3 m) while he stands there, look at him and press E ("[E] Say hello"): subtitles "Hello?" (1.5 s) then "..." (2 s). He doesn't react; the encounter carries on as designed. Once per encounter; **Hello Sanity Loss** (3) after his line. The Interactor offers collider-less things like him via `IProximityInteractable`.

**SafeZone**: a trigger collider plus SafeZone. Reaching it ends a chase.

**NavMeshRuntimeBaker** (World): builds the NavMesh from the scene's colliders when Play starts. It's built into Unity, so there's no package to install. Set **Bounds** to cover your map. Trigger colliders and the player are ignored.

## Music

`Audio/MusicDirector.cs` is added automatically at runtime if no scene has one (put one in a scene to tweak it; its lists fill themselves from `Audio/Music` in the editor). Three looping groups, a random clip per group:

- **Pre Chase** (`idle_pre_encounter`): from the start until he chases you the first time.
- **Chase** (`chase`): whenever he is chasing you.
- **Post Chase** (`idle_postchase`): every calm moment after you have outrun him once (he gave up, lost you, safe door). Being caught does not count as escaping.

Crossfades: Start Fade 2.5 s, To Chase 0.5 s, From Chase 3 s, other 1.5 s; Volume 0.6. The music files import as Streaming. For a build, put a MusicDirector into the scene once so the clips get saved with it.

## Phone
**Routing**: PhoneMap builds a graph from `streets` (segment ends within 0.5 m join) and draws an A* route along the streets to the destination; more than `offRouteDistance` (14 m) off the route = "recalculating" and a new route. Only streets near you are drawn.


**PhoneViewmodel**: the phone as a HUD overlay, no hand. Tab slides a plain dark phone panel with the live map into the bottom-right corner (`margin`), away from the sanity / stamina meters. Drawn through the low-res render, so the sanity glitch affects it. Works while smoking. Put it on the player Camera; it requires PhoneMap.

**PhoneMap**: draws the dark-mode map app into a small 52×92 px point-filtered texture. The map turns with you (your facing is always up). It shows the streets (`streets` = line segments x0, z0, x1, z1 in world metres), a blue route to `destination` (a red pin that stays at the edge when off-screen), your dot with a heading arrow, a 01:xx clock, battery, metres and minutes left, and a "RECALCULATING ROUTE..." banner (`ShowRecalculating()`, or R while testing). For now the route is a straight line; real routing comes later. **PixelFont** is the tiny 3×5 font it uses.


**Second dot (low sanity)**: below **Ghost Sanity Below** (25), while the phone is up, every 20–45 s (shorter the lower your sanity) a second dot just like yours flashes on the map **Ghost Behind** (6 m) behind you on the path you walked, flickering twice in **Ghost Flash Time** (0.35 s). It always comes with a full-screen glitch burst and a random stinger. The timer only runs while the phone is up. Test: console `sanity 10`, raise the phone (Tab), wait, or `gpsghost` to force it.
## Performance

- The world renders once into the low-res target; both cameras skip depth/opaque texture copies, shadows, AA and post-processing (`PS1Camera.Lean`). The URP PC asset has depth/opaque textures, HDR and additional-light shadows off, and the SSAO renderer feature is disabled (the PS1 look never used them).
- Snow has no particle collision any more (thousands of flakes doing physics queries every frame); flakes fall through the ground and expire.
- The director checks spawn points 10x a second instead of every frame; the HUD rebuilds its debug text 4x a second and stops making garbage strings every frame.
- Street lamps have no per-frame script of their own: `World/LampManager.cs` (created automatically) keeps a grid of all lamps and only updates the ones near the camera. Light pool + glow within **Visual Radius** (90 m), the real point Light only within **Light Radius** (45 m; fog hides lighting beyond that), every other lamp's light off on Low. In the 1,300-lamp sample city this took the main thread from about 2.2 ms to 0.7 ms (lamp scripts 0.96 ms -> 0.01 ms, culling 0.29 -> 0.09 ms).
- Generated cities: about 1.27M vertices in total, but the 80 m view distance (70 m on Low) with the fog means a frame draws only about 80 batches / 45k vertices, so no LODs or occlusion culling are needed.
- `Core/GameQuality.cs`: console `quality low|medium|high` (remembered). Low = 180-line render, a third of the snow, every other street lamp light off (LampManager), view distance 70 m (fog hides it). VSync is on.
- `Core/PerfStats.cs`: the `dbg` debug HUD and console `fps` show FPS, average and worst frame time, main-thread time, draw calls and GC per frame.
- The editor is much slower than a build, especially with the Scene view open while playing. Judge performance in a build (File > Build Profiles > Development Build).

## Dev console

`UI/DevConsole.cs` (editor and development builds only, added automatically). Open/close with the key left of 1 (^ on German keyboards, ` on US), Esc closes it too. While it's open you don't move, look or interact; time keeps running. Up/Down = history, Tab = complete. Other scripts add commands with `DevConsole.Register("name <arg>", "description", args => ...)` and print with `DevConsole.Print`.

| Command | What it does |
|---|---|
| help / clear | list commands / clear the log |
| dbg | debug HUD on/off (old name `hud` still works) |
| ps1 | PS1 look on/off |
| spawn [glimpse\|deeper\|emerge\|waiting\|shadow\|echo] | force an encounter (no type = random at the nearest spawn point out of view) |
| chase / despawn / stalker | force a chase / remove him / print his state |
| reset | reset the scripted first encounter (and the "nothing before it" lock) |
| first [done] | is the first encounter done / unlock everything now |
| hello / say <text> | play the "say hello" subtitles / show any subtitle line |
| director [on\|off] | stalker director on/off |
| stinger | play a random stinger |
| sanity <0-100> / stamina <0-100> | set them |
| tp <x> <y> <z> / pos | teleport / print position |
| music [pre\|post] | show music state / set whether you've outrun him yet |
| quality [low\|medium\|high] | quality preset (low = potato), remembered |
| fps | frame stats |
| timescale <n> | game speed |
| reload | reload the scene |

All old F-key shortcuts are gone.

## UI

**HUD**: put it on any GameObject. It creates its own overlay canvas showing sanity and stamina bars (a red mark shows the stamina maximum lowered by sanity), the cigarette count, the interaction prompt and messages in the centre of the screen. The console command `dbg` toggles a debug overlay with movement mode, speed, step noise, the nearest NoiseListener's level, sanity rate, stamina, smoking phase, PS1 and glitch state, FPS and a short event log. Any script can call `HUD.ShowMessage("text", seconds)` or `HUD.Log("text")`.

**Subtitles** (`UI/Subtitles.cs`): monochrome lines bottom centre above the HUD in the game's pixel font (no portraits or names). Any script: `Subtitles.Say("Hello?", 1.5f); Subtitles.Say("...", 2f, Subtitles.Dim);`. Lines queue and play one after another; `Subtitles.Busy`, `Subtitles.Clear()`. It creates itself when first used; put it on a GameObject to change **Pixel Scale** / **Bottom Offset** / **Fade**.

**Glitch-free stalker**: the PS1 Shadow Person shader writes alpha 0 into the low-res render texture, and PS1 Present draws those pixels clean, with no grain, tearing, colour split, drain, vignette or dither, so he stays a crisp black shape while the screen glitches. That's why PS1Camera turns HDR, MSAA and post-processing off on the world camera, since those would drop the alpha channel. Transparent effects that write alpha 1 (e.g. UI hands in front of him) still cover him normally.

## Builds
- `Resources/GameAssets.asset` holds the music, stingers, footsteps and `Materials/Snow.mat` for builds
  (the AutoFill helpers only exist in the editor). It refreshes itself on script reload and before every build;
  manual: Tools > Don't Say Hello > Refresh Game Assets.
- The first enabled scene in the build is `AITestScene` (the template SampleScene is disabled).
- On Linux build for **Linux** (File > Build Profiles > Linux > Switch Platform), not Windows, then run `./"Dont Say Hello.x86_64"`.
  Player log: `~/.config/unity3d/DefaultCompany/Dont Say Hello/Player.log`.
- The dev console only exists in the editor and in Development Builds.

## HUD meters
- **Current HUD: `UI/StatusHud.cs`** (approved D1 design), drawn by `HUD.DrawStatus()` into a PixelCanvas at a whole-number
  scale (3 at 1080p, 4 at 1440p), bottom-left, `HUD.statusMargin` art pixels from the corner: cigarette glyph + "xN" on top,
  brain glyph + 25-block sanity bar, runner glyph + 25-block stamina bar (blocks above the current stamina cap stay dark).
  Greys only (lit 225, rim 200, fill 150, dim 58, outline 10). It only repaints when a value changes; hidden while the game
  can't pause (menus, death). No burn % (that's in the debug HUD's Smoking line). The old BlockMeter PNG meters below are
  kept but unused (`HUD.legacyMeters` = false).
- `UI/BlockMeter.cs`: icon + frame + blocks, using the art in `Sprites/Resources/Hud` (bar.png 192x32, bar_bloock.png 4x28, icons 32x32).
  Blocks are 8 px wide (blockWidth, 9-sliced so the bevel stays 1 px): 23 blocks across the 188 px inside, 2 px margin each side. They just switch off/on, no flash or blink (popTime, lowWarning = 0).
- HUD: bottom-left, stamina below, sanity above, cigarettes text on top. Own canvas, whole-number pixel scale
  (`HUD.meterScale`, 0 = auto = screen height / 540), `meterMargin` = distance from the corner in art pixels.
- Stamina greys out while exhausted; blocks above the current max (lowered by low sanity) show as faint ghost blocks.
- Tweak per meter on the `BlockMeter` component at runtime, or the defaults in `HUD.BuildMeters()`:
  blockCount, spacing, frameBorder, rightToLeft, roundUp/partialAlpha, lowWarning, popTime, colours.

## Lamp camping (Stalker/LampCamp.cs)
Standing under one street lamp to regain sanity is risky. The component is added next to the StalkerDirector automatically.
- 20 s in the same light pool: the lamp starts to buzz and flicker, getting worse. At 35 s it dies for 30 s: no regen,
  sanity drains 1.5/s in its pool, stinger. Timers are shorter at low sanity (x0.7 at 0 sanity).
- If the stalker is free (and the director is off cooldown) he stands 8-12 m away at the edge of the dark, out of view.
  Still in the dead pool 5 s later, or looking at him for 3 s = chase. Walk away = he is gone once you look away.
- Leaving the light only resets the timer after 10 s outside. Console: `lampcamp`. All values are inspector fields.

## Lamp visuals (World/LampVisuals.cs, Shaders/Resources/PS1Additive.shader)
Why lamps looked dark: PS1 Lit lights per vertex, and the sidewalks the lamps stand on are boxes with a vertex only at each corner,
so a 12 m point light in the middle of a face lights nothing you can see. Fix: every lamp gets an additive light pool
on the ground (raycast down from the light) and a camera-facing glow at the head, tinted by the light colour, faded by fog.
Added automatically at scene start; they follow the light's intensity (LampCamp flicker, dead lamp = off).
Sprites: `Resources/Lamp/lamp_pool` and `Resources/Lamp/lamp_glow` when imported, else a generated soft circle.

## City from a donjon map (Editor/City/*)
Menu **Don't Say Hello > City From Image...** turns a donjon.bin.sh *Fantasy Town* map into a playable scene.
1. On donjon: make a town, **untick "Label Map"** (labels are filled in, but cleaner without), press **Save Map** (PNG).
2. In the window: **Import PNG...** (copies it to `Assets/_Game/Maps/Source/`) or pick a PNG already there. A profile
   `<name>_profile.asset` is created next to it with all settings, so re-imports are one click.
3. **Analyse**: the colour table is filled with donjon's colours for the detected environment (Grassland, Forest, Arctic,
   Desert, Mountain, Subterranean). Change a class if something is wrong. The preview shows streets, blocks (white
   outlines, orange = irregular), wall + towers (red), water, bridges/gate links (cyan), start (green), destination (magenta).
   Click "START"/"DESTINATION" and then the preview to choose them (default: the two street points farthest apart).
   "FIRST ENCOUNTER" sets where he stands (yellow dot; default automatic, see below).
4. **Build Scene** -> `Assets/_Game/Scenes/City_<name>.unity` (asks before overwriting), meshes in `Assets/_Game/Maps/Generated/<name>/`.
   Batch: `-executeMethod DontSayHello.EditorTools.CityFromImageWindow.BuildFromCommandLine -cityImage Assets/_Game/Maps/Source/x.png`.

What it reads: every Voronoi cell outlined by streets is a block; street centre lines (A* routing for the phone);
the wall line, its corner towers and gates where streets cross it; the river (donjon paints it over the streets, so
bridges are added where streets meet on both banks, at most one per `bridgeSpacing`); building shapes; the market "well" (a pocket park now).
Scale: automatic so a median block is `targetBlockSize` (70 m) across (~2-2.6 m per pixel), or set `metresPerPixel`.
Streets narrower than `minStreetWidth` are widened by pulling the blocks back.

What it builds (**Modern Vienna**, on by default; off = the old medieval version): asphalt ground, 15 cm sidewalks with curbs,
Gründerzeit perimeter blocks (4-6 storeys of 3.6 m, tall windows, cornices, mansard roofs with dormers, shop fronts on the
ground floor (`shopChance`), entrance portals that are doorway spawn points, courtyards and alleys), a few clustered high-rise
towers (`highRiseChance`, `highRiseClustering`, 10-25 floors) and Gemeindebau slab blocks (`gemeindebauChance`), Beserlparks
instead of wells (low fence with a gate, bare trees, benches, a park lamp, a small playground, spawn points in the dark corners),
the river as a real river (dark slowly flowing water via WaterFlow, stone quay walls with railings where streets run along it,
a footpath at the quay's foot `riverDepth` below the street with steps down every `rampSpacing`, natural sloped banks with
reeds, stones and bare trees on open ground), bridges, the town wall as a Stadtbahn viaduct (brick arches every `archSpacing`,
shops in bricked bays, open bays as underpasses and alley spawn points, gates as underpasses, stations at the towers, track,
masts and wires), street details (parked cars `carDensity`, kiosks, advertising columns, street signs with Viennese-sounding
names at junctions, bins, bollards, bike racks; no trams) under "Street Props", which QualityDetail hides on Low quality, street lamps every `lampSpacing` (with LightZone, LampVisuals auto-attach), stalker spawn
points (alley mouths, doorways, building corners), 1-2 cigarette machines, the first encounter, SAFE door at the destination, player, stalker,
director, NavMesh baker, HUD, snow, phone streets. Style "As Drawn" extrudes donjon's building shapes instead of perimeter blocks.
Everything is chunked (64 m) per material with MeshColliders; mesh files are split per 256 m region (each ~2 MB).
**First encounter**: a "First Encounter (drag to move him)" object with the ScriptedEncounter. Automatic spot: a street corner on
the route start -> office, `encounterRouteMin`-`encounterRouteMax` (30-45%) of the way, ~13 m into the street you turn into, against
the wall on the inside of the turn, so the corner building hides him until you turn; prefers a park gate and a lamp next to him
and adds a lamp if none is within 7 m. Seeded; the build log says where and why. Override it with the preview's click mode
(`firstEncounterPixel`) or drag the object in the scene (lost on rebuild).
Expect large files for a big city (Small City sample: ~57 MB meshes + 31 MB scene, 1300 lamps); the NavMesh bake at Play takes a moment.

## Cigarette machines (World/CigaretteMachine.cs)
Wall-mounted Zigarettenautomat. [E] = +20 cigarettes (`packSize`), takes 1.5 s, makes noise 7 (sprinting is 10), one pack (`stock`), then dark.
Placeholder model + whirr/clunk sound are made in code at Play (an empty GameObject with the component is enough; gizmo shows the box).
Cities get 1-2 (profile: machinesMin/Max, noMachineChance, machineSpacing 400 m), on a street facade near a corner and a lamp, never within 80 m of the start.
AI test scene: one on the east face of block (1,1) (rebuild the scene to get it). Player starts with 3, carries up to 40.
Phone: `PhoneMap.showSeenMachines` (off) draws a small square for machines you have seen. Console: `cigs <n>`, `machines`, `machines tp`.

## Jumpscare FX (Rendering/JumpscareFX.cs)
Every stinger (`StalkerAI.PlayStinger`: spotted, chase start, lamp camp, GPS ghost) also fires about 1 s of extreme glitch
(shake, blocks jumping sideways, tearing, ghosting, scanlines) while the brights turn red (black -> red -> light red), fading out.
The stalker stays clean black. No stinger = no effect. Sliders on the camera's JumpscareFX (added automatically if missing):
duration, hold, glitch, blocks, red, shake, scanlines. Console: `jumpscare [0-1]`.

**CarEvent** (added to the generated town by CityRuntime, next to RareEvents): stand in the middle of the street (asphalt; not the sidewalk, curb, park ground or a bridge) for `Difficulty.CarRoadSeconds` of the last 25 s (Restless 16 / Insomniac 12 / Incubus 9) and a roll (`CarChance` 1/3, 1/2, 2/3) may send a car. 90 s cooldown after a car or a failed roll. Only after the first chase; never while the stalker is out, in a blackout, during another event or within 40 m of the office. The car (`MovingCar`, pure logic in `CarCore.cs`: `RoadMeter`, `DriveGraph`, `CarPlanner`, `CarBrain`) follows the street graph for its whole life: it starts 50-90 m away by road in a side street, out of view and hidden, turns into your street, passes you, drives on to the next junction at least 12 m past you that has a real side street (45-135 degrees, at least 30 m long), turns off and drives 45 m down it. No such junction within ~110 m: it goes straight on and leaves out of view before the street ends. It never drives past the end of its planned road. **It never brakes**: it keeps `CarStreetKmh` (52 / 58 / 64) the whole way, corners included (rounded as wide as the street allows: 9, 7, 5 or 3 m). The whole drive line (spawn to the end of the exit street, every 0.5 m) must be clear: no parked car, kiosk, post, wall or building in the car's body box and all four wheels on asphalt, else another route or no car. It honks while you're on the road ahead of it by road (round its corner too) from `max(40 m, 3 s at its speed)`; the tyre screech plays when it's too close to miss you (sound only, no slowing). The swept hit test (15 cm steps along its and your motion) makes the hit frame-rate independent. Step onto the sidewalk and it passes; it despawns once it's turned off and out of view (or lost in the fog > 45 m). Hit (`GameSession.DieByCar`, GameSession.Car.cs): the crash sound at once, a 0.2 s slice of the hit (`CarSlam`: head whipped sideways, never up, rolling, a time-based shake, headlight glare), a hard cut to black, 2 s of black with a faint ringing, then about 5.6 s of coming to: lying on the road at 13 cm, hazy (PS1Present `_Haze`: blur, drifting double image, vignette), drifting, muffled heartbeat and breath, your blood spreading; the car is gone (it never stopped). Vision fades out, 1 s black, GAME OVER with "Cause of death: Hit by a car". Headlights are two real spot lights, lit per pixel in PS1 Lit (8 bands + ordered dither), plus emissive faces, glow sprites and faint beam cones; grey tail lights. Console: `car` (meter/state), `spawn car`.
Placeholder sounds (code-made in ProcAudio, replace with recordings later): CarHonk, CarHonkLong, CarEngine (loop), CarScreech (loop), CarImpact, BodyThud, CarCrash (the hit), EarRing (loop, the black), SlowHeartbeat (loop, the wake-up).
