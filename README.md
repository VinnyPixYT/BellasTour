# Bella's Tour

A R.E.P.O. mod that gives Bella a forced sightseeing tour when you tap her.

In the base game, blocking Bella (the tricycle enemy, `EnemyTricycle` in the game files) makes her ring her bell and eventually attack. With this mod, deliberately tapping/hitting Bella starts a tour instead, while simply standing in front of her or blocking her path keeps the vanilla bell/attack behaviour:

1. The camera cuts to a close-up of Bella and her tricycle, and she asks: **"Want to go explore?"**
2. You are planted on a rear footplate behind her seat and cannot jump, walk, grab, or tumble off.
3. Bella drives a loop through the level's navigation points, covering the map, then returns to where the tour began.
4. She lets you off and says: **"Thank you for exploring! Come again."**

All players in a lobby should install the mod. The host drives the tricycle and the tour state is synchronized with Photon RPCs.

## Features

- Starts a tour only when a player deliberately taps/hits Bella at close range. Standing in front of her, blocking her path, or merely being nearby never starts a tour.
- Third-person close-up intro camera with a short transition.
- Synthesized voice lines using the game's built-in Klattersynth TTS, plus optional on-screen subtitles.
- Forced ride on a generated rear step behind Bella's seat. The rider's robot stays upright with its feet on the step; no input is accepted until the tour ends.
- Automatic route building from the level's `LevelPoint`s and the NavMesh, with reachability checks, nearest-neighbour ordering, a return trip, unstick logic, and a safety timeout.
- Graceful cleanup if the rider dies, Bella despawns, the level unloads, or the tour is cancelled.
- Most gameplay values and the two voice lines are configurable.

## Installation

### r2modman / Thunderstore

Install **Bella's Tour** and let r2modman install the BepInEx dependency. Make sure every player in the lobby has the mod enabled.

### Manual

1. Install [BepInEx 5.4.23.x (x64)](https://thunderstore.io/c/repo/p/BepInEx/BepInExPack/) for R.E.P.O.
2. Copy `BellasTour.dll` into `BepInEx/plugins/BellasTour/`.
3. Start the game through BepInEx/r2modman.

## Configuration

The config file is created at `BepInEx/config/VinnyPixYT.BellasTour.cfg` (in the active r2modman profile when using a mod manager).

| Section | Key | Default | Description |
| --- | --- | --- | --- |
| General | `Enabled` | `true` | Turn the behaviour on or off. |
| General | `TapRange` | `4.5` | Maximum distance between Bella and the player who tapped her. |
| Tour | `Speed` | `6.5` | Tricycle speed during the tour. |
| Tour | `MaxStops` | `16` | Maximum number of stops spread across the level before returning. |
| Tour | `MinStopSpacing` | `5` | Minimum spacing between chosen stops. |
| Tour | `ArrivalRadius` | `1.4` | How close Bella must get before moving to the next stop. |
| Tour | `MaxTourSeconds` | `240` | Safety timeout; the rider is released and the outro plays when it expires. |
| Dialogue | `IntroLine` | `Want to go explore?` | Line spoken during the close-up. |
| Dialogue | `OutroLine` | `Thank you for exploring! Come again.` | Line spoken after the rider is let off. |
| Dialogue | `IntroDelay` | `2.4` | Minimum length of the intro before driving starts. |
| Dialogue | `ShowSubtitles` | `true` | Show Bella's lines as subtitles. |
| Dialogue | `VoiceBaseFrequency` | `290` | TTS pitch; higher sounds more childlike. |
| Visuals | `AddRearStep` | `true` | Draw a small footplate for the rider behind Bella's seat. |
| Visuals | `SeatOffsetX/Y/Z` | `0` | Fine-tune the rider's standing position in tricycle-local space. |

If a future game update moves Bella's seat, adjust `SeatOffsetX`, `SeatOffsetY`, and `SeatOffsetZ` instead of rebuilding the mod.

## How it works

- `EnemyTricyclePatches` Harmony-patches `EnemyTricycle.Awake`, `OnHurt`, `SetState`, and `SetStateRPC`.
- A tour starts only from `EnemyTricycle.OnHurt` (a deliberate tap/hit) and only when a valid player is within `TapRange`. `GotoBellState` is not intercepted, so blocking Bella's NavMesh path still produces her normal bell/attack reaction instead of a tour.
- The tricycle is put into an unused custom `EnemyTricycle.State` value (`99`), so its own state machine stops running while the tour controller takes over.
- On the host, `TourController` selects spread-out `LevelPoint` destinations, orders them, and drives Bella with her existing `NavMeshAgent` and `EnemyRigidbody` following behaviour. It does not require SelfMovingCart.
- The rider's client locks the local `PlayerController` (kinematic, input-disabled, no collision, no turn) and places it on a seat point computed from the tricycle's renderer bounds and rear collider surface. The host sends that local seat offset to every client so everyone sees the same mounting point.
- The intro camera uses `CameraPosition.OverridePosition` and `CameraAim.AimTargetSet`; both are released when driving begins.
- Voice lines are pre-generated at runtime with `Strobotnik.Klattersynth.Speech` and played from a 3D `AudioSource` on the tricycle.
- Photon RPCs (`BellasTourStartRPC`, `BellasTourDriveRPC`, `BellasTourEndRPC`, `BellasTourCancelRPC`) keep the intro, drive, and outro phases in sync for every player.

## Building from source

Requirements:

- .NET SDK 8 or newer
- R.E.P.O. installed through Steam
- BepInEx 5 core files (from a manual install or an r2modman profile)

```powershell
dotnet build .\BellasTour.csproj -c Release
```

The project auto-detects the default R.E.P.O. Steam folders and the default r2modman profile on Windows. Otherwise pass the paths explicitly:

```powershell
dotnet build .\BellasTour.csproj -c Release `
  -p:GameDir="D:\SteamLibrary\steamapps\common\REPO" `
  -p:BepInExCoreDir="C:\Users\you\AppData\Roaming\r2modmanPlus-local\REPO\profiles\Default\BepInEx\core"
```

The built plugin is written to `bin/Release/BellasTour.dll`. The project references the game's own assemblies and does not redistribute them.

## Compatibility notes

- Built for the Unity 6 R.E.P.O. assembly layout (Game `EnemyTricycle` state machine, Photon PUN, Klattersynth TTS).
- Does not modify game assets or require an asset bundle.
- Other mods that also patch `EnemyTricycle.OnHurt`, `SetState`, or the tricycle's NavMeshAgent may change how the tour behaves. The mod is self-contained and does not depend on SelfMovingCart or TalkingCart.

## License

MIT
