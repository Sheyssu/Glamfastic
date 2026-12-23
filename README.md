# Glamfastic

I got tired of switching my collection in Penumbra, digging for the matching design in Glamourer and then fixing Customize+ every single time. So now there's Glamfastic.

There are two tabs:

**Collections** – every entry remembers:

- which **Penumbra collection** should be on
- which **Glamourer design** goes with it
- which **Customize+ profile** goes with it (optional)
- a **Honorific title** and **Moodles** (both optional)
- a **photo**, so you can see right away which outfit it is

**Outfits** – just your Glamourer designs, each with a photo, when you only want to change clothes.

One click and it's on your character. Doesn't matter which character you're logged in with.

You'll need [Penumbra](https://github.com/xivdev/Penumbra) and [Glamourer](https://github.com/Ottermandias/Glamourer). Customize+, Honorific and Moodles are optional, use whatever you have. Simple Heels works on its own next to Glamfastic, Glamfastic doesn't touch it.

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

### Testing versions

Want new features before everyone else? In `/xlsettings` → **Experimental**, turn on **Get plugin testing builds**. Then in `/xlplugins` right-click Glamfastic (or open its menu) and turn on **Receive plugin testing versions**. Testing versions can still have bugs, you can switch back the same way at any time.

## How it works

- `/gf` (or `/glamfastic`) opens the window
- Click **New collection** (or **New outfit** in the Outfits tab), give it a name and pick what should go with it
- Or just hit the **Save my look** button (the little person with the plus): it makes a new entry from what you're wearing right now (collection, Glamourer look as a new design, Customize+ and title)
- Give entries **tags** (e.g. Casual, RP, Summer). Click a tag above the cards to only see those
- The little crosshair next to the collection just grabs whatever is active on you right now
- Double-click the picture or hit **Apply outfit**, done
- `/gf name` puts the outfit on right away, e.g. `/gf Summer Dress` or `/gf Outfit 1`. Works in macros too. An exact name always wins, otherwise the first entry whose name contains what you typed is used
- Same in the Collections tab: the file button there adds your Penumbra collections, as many as you like at once
- Lots of Glamourer designs? In the Outfits tab hit **Import from Glamourer** (the file button) and add all of them at once. The Glamourer folder can become a tag
- `/gf random` picks a random entry from Collections, `/gf random Casual` one with that tag, `/gf random outfit` one from the Outfits tab. Or right-click a card → **Put on a random one**
- Right-click a card to quickly change its name, collection and outfit, or to apply, take a photo, upload a picture, duplicate or delete it
- Deleting only works with **Ctrl + click**, so nothing disappears by accident
- Changed your mind? Hit **Back** (or `/gf undo`) to go back to the look you had before. Press it again to switch back
- Click the **star** on a card to make it a favorite. Favorites always stay at the top
- Drag a card onto another one to change the order
- **Ctrl + click** selects several cards, **Shift + click** a whole range. Then you can drag them together, make them favorites, add or remove a tag, put outfits under a collection or delete them all at once
- New entries, **Save my look** and new rules ask for a name first. Rules show their name at the top
- A red warning sign on a card means something it links to (collection, design, profile ...) was deleted. Renamed stuff keeps working, the name just updates
- In the settings you can turn on an entry in the server info bar (top right) that shows your current look. Click it to open the window

### Photos

Click **Take photo**, the game UI hides and a box shows up on your screen. Drag it around with your mouse, pull an edge to make it wider or taller, pull a corner (hold Shift to keep the shape) or use the mouse wheel on it. Outside the box you can still move the game camera like normal. When it looks right, hit **Take photo** (or double-click the box). Exactly what you see in the box gets saved and the UI comes back. Plugin windows are never in the shot.

Already have a nice picture? Hit **Upload** and pick a PNG or JPG from your PC instead.

An entry can have more than one picture. Every new photo or upload gets added, and the arrows on the picture let you flip through them. The first one is the main picture, which is always shown when you open the window. To change it, flip to the one you like and hit the star button below the picture (or right-click the card).

The pictures are saved in the plugin folder, you can find it under Settings → **Open photo folder**.

### Outfits that belong to a collection

Outfits only change clothes by default, so your race, face and body stay the way they are (Settings → "Outfits only change clothes"). If you use both tabs, you can tell an outfit which collection it belongs to: open the outfit and pick the entry under **Collection**, or open the collection entry and use **Link an outfit …** under **Outfits for this collection**. The collection then shows its outfits like a little sub-folder (and the card gets a folder icon). The play button next to an outfit there puts on the whole collection entry, just with that outfit instead of its own design.

### Single mods instead of a whole collection

Every entry has a **Mods** part (under the design). Mods you put there get switched on while you wear that entry, in whatever collection is active right now, and they win against everything else. Your collections themselves are never changed, Penumbra's temporary settings are used for that. When you put on something else (or hit **Back**), they get switched off again.

- Mods are only added when you do it yourself, with **Find mods** or **Add a mod …**
- If two mods change the same piece (e.g. one for Rue and one for Lava), only one gets ticked. In the outfit's mod list the upper one wins, use the arrows to change the order
- The puzzle button in the toolbar switches the outfit's mods off again. That also happens on its own when you put on something else from Glamfastic or press **Back**
- **Find mods** shows what was found, the ones that are on right now are ticked. In the Collections tab it lists every mod that's on in that entry's collection. The cog next to each mod lets you set its options right there
- **Add a mod …** lets you pick any mod by hand
- The cog next to a mod lets you pick its options. If you never picked any, Glamfastic uses the options you have set for that mod in Penumbra (in a collection where the mod is on)
- If mods in your collection change the same things as the outfit's mods (same item, same body part …), you get a note with a **Turn them off** button. They're only off while you wear the outfit, and **Back** brings them back. In the settings you can choose to always switch them off, only warn, or do nothing
- A mod that isn't installed anymore gets the red warning sign. Renaming a mod is fine

### Moving to another PC

Settings → **Export …** puts all your entries, rules, settings, pictures and the Glamourer designs they use into one .zip file. On the other PC hit **Import …** and pick that file. Glamourer designs get created there if they're missing. Penumbra collections, Customize+ profiles and Moodles can't go into the file, so they're found again by name. Anything that can't be found gets the red warning sign. Entries you already have on that PC stay, and a backup of your old setup is saved before importing.

### Rules

In the **Rules** tab you can let Glamfastic dress you up on its own. A rule says *when* and *what*: when I enter a zone (e.g. your house or the Gold Saucer), switch gearset or log in, put on this entry. It works with entries from both tabs, so collection, Customize+ and everything else come along. The rules are checked from top to bottom and the first one that fits wins. They wait until the zone is loaded and don't run in GPose or cutscenes. The play button tries a rule right away.

## Good to know

When you apply an outfit, the collection also gets selected in Penumbra's own window, and Glamfastic makes sure it really ends up on your character. If your character has its own assignment in Penumbra, that one gets changed, otherwise **Your Character** is used. Works for every character you log in with. You can change this under Settings → **Advanced** if you want.

If an entry has a Customize+ profile, that profile gets turned on and every other profile on your character gets turned off, so switching really switches. Pick **Turn Customize+ off** if an entry should switch Customize+ off, or hit the power button next to it to do that right away. If the profile isn't set up for your character yet, your character gets added to it.

Title and Moodles are in the collapsed **Extras** part of an entry and only show up if you have those plugins. The title (pick one of the titles you set up in Honorific) shows on your character (outfits without one bring your normal title back), and the outfit's Moodles get added while the ones from your other outfits get removed.

## Building it yourself

You don't really need to, every release is built by GitHub and `repo.json` is updated on its own.

If you want to anyway: install the .NET 10 SDK and run `dotnet build -c Release`. Dalamud has to be installed through XIVLauncher, or `DALAMUD_HOME` has to point to a Dalamud folder.

## License

Glamfastic is licensed under the [GNU Affero General Public License v3.0](LICENSE).

## Support

If you like Glamfastic, you can buy me a coffee on [Ko-fi](https://ko-fi.com/sheyssu). There's also a little Ko-fi button in the plugin.
