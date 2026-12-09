# unbuild

A first-person stealth prototype set in a neon city. The city is finished; your job is to take it apart, brick by brick, before anyone notices.

This is an early prototype with a working title. Expect rough edges.

## Requirements

- Unity 6 (`6000.6.11f1`). Other Unity 6 versions may work but are untested.
- Git LFS, for binary assets added later: run `git lfs install` once before cloning.

The Universal Render Pipeline and the Input System are installed automatically from `Packages/manifest.json` when the project first opens.

## Running it

1. Clone the repository and add the folder as a project in Unity Hub.
2. Open `Assets/NeonCity/Scenes/NeonCity.unity`.
3. Press Play, then click in the Game view to take control.

The scene holds a single bootstrap object. The city, camera, post-processing and HUD are all built from code at runtime. To regenerate the scene and its settings assets, use **Tools > Neon City > Build Scene**.

## Controls

| Input | Action |
| --- | --- |
| Mouse | Look |
| W A S D or arrow keys | Move |
| Shift | Run |
| Left click or E | Take the brick under the crosshair |
| E at a dumpster | Climb in to hide. E again climbs out |
| Tab | Inventory |

## How it plays

Citizens walk the streets. If one sees you take a brick, suspicion rises, and enough of it brings a patrol. Wait until nobody is watching, or break line of sight, before you take the next one.

Patrol cars keep to the street. They follow the lanes, turn at the crossings and cannot enter an alley. Go where a car cannot and it pulls up at the kerb, an officer gets out and runs after you along the way you went, a little faster than you can run. Being seen does not end the run; being caught does.

Out of sight, the patrol only knows where your trail leads, and after a few seconds not even that. Dumpsters stand in the alleys. Climb into one unseen and the officers search the place where your trail ends, give up and drive off. Climb in while one of them is watching and they pull you out.

Three settings on `Assets/NeonCity/NeonCityConfig.asset` shape the chase:

| Setting | Effect |
| --- | --- |
| Officer Speed | How fast an officer runs, as a multiple of your run speed. 1.1 by default. |
| Trail Memory | Seconds the patrol can still follow your trail after losing sight of you. 8 by default. |
| Dumpsters | Turn the hiding places off. |

## Tuning the look

The default is a rain-soaked night: wet streets that mirror the city, haze, lit windows and holographic signs, with the brick outlines still the brightest thing on screen. Taking a brick breaks it into particles that stream into the scanner; that is visual only, and the brick counts the moment you click.

Everything is adjustable on `Assets/NeonCity/NeonCityConfig.asset`. The switches take effect while the game is running.

| Setting | Effect |
| --- | --- |
| Rain, Rain Intensity, Wetness | Turn the rain off or dry the streets out. Wetness 0 with Rain off gives a clear night. |
| Reflections, Reflection Scale, Reflection Strength | The street mirror. It is the most expensive effect, so turn it off first on slow hardware. |
| Surface Light, Local Lights | How much walls and street pick up light from signs, strobes and the take effect. Surface Light 0 returns the original pure black look. |
| Signs, Sign Density, Sign Brightness, Beacons, Traffic | City dressing. |
| Take Effect, Take Effect Duration | The particle effect when a brick is taken. |
| Hud Glow, Hud Scale | HUD bloom and size. |

## Project layout

| Path | Contents |
| --- | --- |
| `Assets/NeonCity/Scripts` | Runtime code: bootstrap, world generation, game loop, atmosphere, signs, reflections, HUD, config |
| `Assets/NeonCity/Shaders` | Hand-written URP shaders for buildings, street, props, signs, sky, rain and the take effect |
| `Assets/NeonCity/Editor` | The scene builder behind the Tools menu |
| `Assets/NeonCity/Settings` | Render pipeline assets |
| `Assets/NeonCity/Fonts` | HUD typefaces |
| `Assets/NeonCity/UI` | Panel settings and theme for the HUD |
| `Assets/NeonCity/NeonCityConfig.asset` | All gameplay and visual tunables in one place |

## Credits

The HUD uses [Oxanium](https://github.com/sevmeyer/oxanium) and [JetBrains Mono](https://github.com/JetBrains/JetBrainsMono), both under the SIL Open Font License 1.1. The licence texts sit next to the font files.
