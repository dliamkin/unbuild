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
| Space | Jump |
| Left click or E | Take the brick under the crosshair. Hold it down to keep taking |
| E at a dumpster | Climb in to hide. E again climbs out |
| Left click or E at a kiosk | Sell everything in the bag |
| F at a kiosk | Open the kiosk's shop. F, Escape or a click on its cross closes it |
| Click a price in the shop, or 1 to 5 | Buy that upgrade |
| Q at a wall | Stand the ladder against it and get on. Q on the ladder slides down |
| W and S on the ladder | Climb up and down. Shift is faster |
| Tab | Inventory: the bag, what it is worth, your credits and your upgrades |
| Hold Delete on the title screen | Wipe the saved game and start over |

## How it plays

Citizens walk the streets. If one sees you take a brick, suspicion rises, and enough of it brings a patrol. Wait until nobody is watching, or break line of sight, before you take the next one.

Patrol cars keep to the street. They follow the lanes, turn at the crossings and cannot enter an alley. Go where a car cannot and it pulls up at the kerb, an officer gets out and runs after you along the way you went, a little faster than you can run. Being seen does not end the run; being caught does.

Out of sight, the patrol only knows where your trail leads, and after a few seconds not even that. Dumpsters stand in the alleys. Climb into one unseen and the officers search the place where your trail ends, give up and drive off. Climb in while one of them is watching and they pull you out.

Calling the hunt off is not the same as being gone. The officers walk back to their cars and the cars drive away, and until they have, a plate at the top of the screen says PATROL LEAVING. All of them still keep their eyes open. Let one of them see you for half a second, climbing out of the dumpster or anywhere else, and the hunt is on again at once, with the patrol already there. Wait until the plate has gone.

Three settings on `Assets/NeonCity/NeonCityConfig.asset` shape the chase:

| Setting | Effect |
| --- | --- |
| Officer Speed | How fast an officer runs, as a multiple of your run speed. 1.1 by default. |
| Trail Memory | Seconds the patrol can still follow your trail after losing sight of you. 8 by default. |
| Dumpsters | Turn the hiding places off. |

## The bag and the kiosks

Every brick you take goes into a bag, and the bag is small. Once it is full the tool takes nothing more until you have sold what you carry.

Kiosks buy bricks. They stand deep in the alleys, far fewer of them than dumpsters, and their orange light shows from the end of the alley. One is always in the block you start beside.

A kiosk is a small booth under a striped awning. A vendor stands behind the counter in front of shelves of bricks and looks up when you come near. The sign on the roof shows what is traded here, bricks for credits, and the board on the front has a bar for each colour of brick, as long as its price.

Look at the booth from close by and a prompt beside the crosshair names the two keys that work there. The upper one is E, with what the bag holds and what that fetches. Press it, or click, and the whole bag turns into credits: the bricks fly from the crosshair to your credits, which go up as they land, the kiosk's lights flare and the vendor waves. Rarer colours pay more, and the inventory lists the price of each.

Only what you have sold is safe. A bust costs you the bag, but never your credits. The vendors also pull their shutters down while a patrol is out, so a full bag has to survive the hunt before it can be sold. The shutters go up again the moment the hunt is called off.

Credits buy upgrades, at the same kiosks.

| Setting | Effect |
| --- | --- |
| Bag Capacity | Bricks the bag holds. 24 by default. |
| Brick Values | Credits paid for a brick of each palette colour, the most common colour first. |
| Height Band | Bricks from higher up pay more: every full band of this many metres adds a brick's value once more. 10 by default, 0 turns it off. |
| Bust Takes Bag | Turn off to keep the bag after a bust. |
| Kiosk Spacing | One kiosk stands in every square of this many blocks a side. 3 by default. Read when the city is built, so change it before pressing Play. |

## Upgrades

The lower key of the prompt at a kiosk is F, with how many upgrades your credits cover. Press it and the kiosk's shop opens over the paused game. It has a card for each of the five upgrades: a picture of the item, its level, what the next level makes it, and the price. The mouse is a pointer while the shop is open. Click the price on a card to buy it, or press the card's number. F, Escape or the cross in the corner leaves, and the mouse looks around again.

An item you can afford is lit and turns on its stand, and its button says what buying it would leave you. One you cannot afford is dimmed and stands still. An orange strip under its price says how many credits are still to go, with a meter of how far you have come.

| Upgrade | Effect |
| --- | --- |
| Bag | More bricks per trip: 24 to start with, 256 at the most. |
| Scanner | Less time between takes: from 0.22 s down to 0.09 s. Hold the button and the tool keeps taking at that rate. |
| Reach | The tool reaches further: from 5.5 m up to 12 m. From 8.5 m on it gets at bricks above 10 m, which pay double. |
| Silencer | A take nobody sees raises suspicion less: from 2 down to 0.6. A take somebody sees counts as before. |
| Ladder | A way up the wall: 4 m of it at first, 30 m at the most. You start without one. |

Every level costs more than the last. Upgrades are kept for good. A bust does not touch them, and they are part of the saved game, so wiping the saved game resets them.

| Setting | Effect |
| --- | --- |
| Bag Upgrades, Scanner Upgrades, Reach Upgrades, Silencer Upgrades, Ladder Upgrades | The levels a kiosk sells, in order: the value after each purchase and its price. An empty list leaves that upgrade at its starting value. |
| Bag Capacity, Take Cooldown, Take Reach, Take Suspicion | The starting values, before any upgrade. There is no ladder before the first one is bought. |
| Shop Spin Time | Seconds an item you can afford takes to turn once in the shop. 1.6 by default. |

## The ladder

Bricks from higher up pay more, and the tool only reaches so far. The ladder gets you up there. Face a wall from close by and a prompt beside the crosshair says how high the ladder goes at that spot. Q stands it against the wall and puts you on it.

On the ladder W and S climb, and Shift climbs half as fast again. The tool works as it does in the street, and its label says how many times over the brick under the crosshair pays. A plate under the bag shows how high you stand. Q slides down. At the foot, a step back or aside takes you off, and the ladder comes along by itself.

The ladder ends where the wall does, or under a sign that hangs in its way. A few steps along the wall usually get you past the sign.

Nobody is safe up there. Citizens see you as they do in the street, and an officer who reaches the foot of the ladder has caught you, however high you stand. Coming down takes time, so mind how far up you go while there are eyes about.

| Setting | Effect |
| --- | --- |
| Climb Speed | Metres a second up and down the ladder. 2.4 by default. |

## Jumping

Space jumps, about a metre high. The tool reaches from where your eyes are, so at the top of a jump it gets at bricks a metre higher than it does from the ground. That is all a jump gets you: it does not lift you onto or over anything, and the patrol sees and catches you as it does on the ground. A press just before you land counts, so one jump can follow another without a pause.

There is no jumping on the ladder or in a dumpster. Under the awning of a kiosk there is only room for a hop, and a jump from further out stops at the awning's edge until you are down again.

| Setting | Effect |
| --- | --- |
| Jump Height | Metres a jump lifts you. 1 by default, 0 turns jumping off. |

## Behind the bricks

A wall is one brick thick, and a hole in it shows what stands behind. Three courses of brick are a storey, and a storey is divided into bays about four metres wide.

The storey on the street is the frame that carries the building: posts on a grid, beams under the floor above, and a work lamp hanging behind every bay. Every storey above it is rooms, one to a bay: living rooms, bedrooms and kitchens, each with a door at the back and a lamp hanging from the ceiling. A tier that stands on another has rooms from its first storey up, and the top storey takes the courses that are left over, so it is the tall one.

The lit glass bricks in a wall are the windows of the bay behind them. Where a window is lit the lamp behind it is on, where it is dark the room is dark as well, and the odd blue one is a screen somebody left running. The wall tells you what you will find before you open it.

None of this can be entered. It is drawn on the back of the hole, and it changes nothing about what a brick is worth or who sees you take it. From far off a bay is an even glow, and beyond 150 m the back of a hole is dark.

| Setting | Effect |
| --- | --- |
| Interiors | Turn off and the back of a hole is dark masonry. |
| Window Glow | Brightness of the lit glass bricks, and of the lamps behind them. |

## Saving

The game saves itself. Credits, upgrades, the bag, suspicion and every brick you have taken are written to disk a few seconds after they change, and at once when you sell, buy an upgrade, get busted, open the inventory or a shop, or quit. The next session starts with the same holes in the same walls. It always starts at the same corner, though: where you stood is not kept.

Quitting does not shake a patrol off. Leave during a hunt and the patrol is out again when you come back.

When there is a saved game, the title screen says what is in it. Hold Delete there for a moment and a half to wipe it and start from nothing.

The file is `save.json` in Unity's persistent data folder for the project. On Windows that is `%USERPROFILE%\AppData\LocalLow\DefaultCompany\unbuild`. The Editor and a built player share it. A file that cannot be read is not loaded and not overwritten: it is kept beside the new one as `save.broken.json`. The holes belong to the city they were made in. If the city is ever generated differently, credits and the bag still load and the walls start whole.

| Setting | Effect |
| --- | --- |
| Save Progress | Turn off and every session starts from nothing. The saved game is left alone. |

## Tuning the look

The default is a rain-soaked night: wet streets that mirror the city, haze, lit windows and holographic signs, with the brick outlines still the brightest thing on screen. Taking a brick breaks it into particles that stream into the scanner; that is visual only, and the brick counts the moment you click.

Everything is adjustable on `Assets/NeonCity/NeonCityConfig.asset`. The switches take effect while the game is running.

| Setting | Effect |
| --- | --- |
| Rain, Rain Intensity, Wetness | Turn the rain off or dry the streets out. Wetness 0 with Rain off gives a clear night. |
| Reflections, Reflection Scale, Reflection Strength | The street mirror. It is the most expensive effect, so turn it off first on slow hardware. |
| Surface Light, Local Lights | How much walls and street pick up light from signs, strobes and the take effect. Surface Light 0 returns the original pure black look. |
| Signs, Sign Density, Sign Brightness, Beacons, Traffic | City dressing. With Signs off, only the top of the wall stops the ladder. |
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
