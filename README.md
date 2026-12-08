# Pink Kitty: Desktop Pet for Windows

A little pink cat that lives on your Windows desktop. She walks, runs, jumps onto your windows,
naps on the taskbar, stretches, grooms, plays, chases your mouse cursor and reacts when you
click or pet her. She is always on top, has a transparent background, never takes keyboard focus,
and clicks pass straight through everything except the cat itself.

## Run it
1. Unzip `PinkKitty-win-x64.zip` anywhere (e.g. `C:\Users\you\Apps\PinkKitty\`).
2. Double-click **PinkKitty.exe**. No install needed and no .NET install needed (self-contained, Windows 10/11 x64).
   - Windows SmartScreen may warn because the exe isn't code-signed: click *More info → Run anyway*.
3. **Pin to taskbar:** while the Control Panel is open, right-click its taskbar icon → *Pin to taskbar*.
   Clicking the pinned icon later starts the kitty, or re-opens the panel if she's already running.
4. Closing the Control Panel only hides it: the kitty keeps living in the system tray.
   Use *Exit* from the tray menu, the cat's right-click menu, or *Menu → Exit* to quit.

## Playing with her
| Do this | She does |
|---|---|
| Click | Meows with hearts, swats at your cursor, or gets startled and scoots away |
| Click 4+ times quickly | Gets annoyed (hiss) and runs off |
| Double-click | Big happy jump |
| Hover and wiggle the mouse over her | Petting: she sits, purrs, hearts float up |
| Drag | Pick her up (she dangles), release to drop or throw her |
| Click a sleeping kitty | First a twitch, then a second click wakes her (she stretches) |
| Right-click | Menu: pet, play, chase, nap, toys, control panel, hide, exit |
| Move the mouse fast near her | Sometimes she chases it, swats at it, or leaps up at it |

On her own she strolls, has zoomies, sits, grooms, plays, stretches, climbs onto the top edges of your
windows (and rides along if you move the window), hops back down, and goes to the taskbar to sleep
when her energy runs low. She sleeps more when the energy level is set low and late at night.

## Control Panel
* **Header:** live animated kitty, name and what she's doing right now.
* **Behaviour switches:** wander, chase cursor (Off / Sometimes / Always), climb windows, nap on the
  taskbar, react to clicks and petting, pick up and throw, speech bubbles and hearts, hide during
  fullscreen apps (games/videos), ghost mode (clicks pass through her), roam all monitors.
* **Sliders:** size (50–300%), speed, energy level (sleepy to hyper).
* **Mood:** energy and happiness meters, petting and treat stats.
* **Quick actions:** Walk, Run, Jump, Sit, Groom, Stretch, Play, Pet, Sleep, Wake.
* **Big buttons:** Start/Stop Kitty, Call Kitty (she runs over and hops onto the panel), Toss Yarn
  (a ball she stalks, pounces on and bats around), Give Treat (a fish she runs to and eats), Chase Me!
* **Menu:** rename kitty, bring her back on screen, put away toys, *Start with Windows*, settings folder, exit.

Toys can be dragged and thrown too; right-click a toy to put it away.
Settings and mood are saved in `%APPDATA%\PinkKitty\settings.json`.

## Build from source
Requires the .NET 8 SDK.
```
cd src
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o ..\dist
```
How it works: the sprite sheet (`src/Assets/pink_kitty_spritesheet.png`, 11 animations, 128×116 frames)
is cut into frames at startup, and the painted ground shadow is separated so it can be hidden while she
is really airborne. The cat is drawn into a per-pixel-alpha layered window (`WS_EX_LAYERED | TOOLWINDOW |
TOPMOST | NOACTIVATE`). A behaviour queue chains smooth pose transitions (stand ↔ sit_down ↔ sit ↔ lie_down ↔ sleep).
Walking and running use acceleration with leg animation synced to distance, and jumps follow real ballistic arcs onto window
tops found with `EnumWindows` and DWM frame bounds.
