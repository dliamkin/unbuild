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
| Tab | Inventory |

## How it plays

Citizens walk the streets. If one sees you take a brick, suspicion rises, and enough of it brings a patrol. Wait until nobody is watching, or break line of sight, before you take the next one.

## Project layout

| Path | Contents |
| --- | --- |
| `Assets/NeonCity/Scripts` | Runtime code: bootstrap, world generation, game loop, config |
| `Assets/NeonCity/Shaders` | Hand-written URP shaders for buildings, ground and props |
| `Assets/NeonCity/Editor` | The scene builder behind the Tools menu |
| `Assets/NeonCity/Settings` | Render pipeline assets |
| `Assets/NeonCity/NeonCityConfig.asset` | All gameplay and visual tunables in one place |
