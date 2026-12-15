# Glamfastic

I got tired of switching my collection in Penumbra and then digging for the matching design in Glamourer every single time. So now there's Glamfastic.

You set up outfits, and every outfit remembers:

- which **Penumbra collection** should be on
- which **Glamourer design** goes with it
- a **photo**, so you can see right away which outfit it is

One click and both are on your character. Doesn't matter which character you're logged in with.

You'll need [Penumbra](https://github.com/xivdev/Penumbra) and [Glamourer](https://github.com/Ottermandias/Glamourer).

## Install

1. Type `/xlsettings` in game
2. Open the **Experimental** tab
3. Paste this into **Custom Plugin Repositories**:
   ```
   https://raw.githubusercontent.com/Sheyssu/Glamfastic/main/repo.json
   ```
4. Hit the **+** and then **Save** at the bottom
5. Open `/xlplugins`, search for **Glamfastic** and install it

Updates come through Dalamud like any other plugin.

## How it works

- `/gf` (or `/glamfastic`) opens the window
- Click **New outfit**, give it a name, pick a collection and a design
- The little arrow next to the collection just grabs whatever is active on you right now
- Double-click the picture or hit **Apply outfit**, done
- `/gf name` puts the outfit on right away, e.g. `/gf Summer Dress`. Works in macros too
- Right-click an outfit for a small menu
- Deleting only works with **Ctrl + click**, so nothing disappears by accident

### Photos

Click **Take photo** and a frame shows up. Move the camera with your mouse until it looks the way you want and hit **Take photo**. After the countdown the game UI hides for a moment and the picture gets saved. Plugin windows are never in the shot.

The pictures are saved as PNGs in the plugin folder, you can find it under Settings → **Open photo folder**.

## Good to know

When you apply an outfit, the collection also gets selected in Penumbra's own window, and Glamfastic makes sure it really ends up on your character. If your character has its own assignment in Penumbra, that one gets changed, otherwise **Your Character** is used. Works for every character you log in with. You can change this in the settings if you want.

## Building it yourself

You don't really need to, every push to `main` makes GitHub build the plugin and update `repo.json` on its own.

If you want to anyway: install the .NET 10 SDK and run `dotnet build -c Release`. Dalamud has to be installed through XIVLauncher, or `DALAMUD_HOME` has to point to a Dalamud folder.
