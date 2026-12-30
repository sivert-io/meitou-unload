![Meitou Unload](images/banner.jpg)

# Meitou Unload

Everyone empties their bags into the right chests.

> **Early Alpha.** It's been tested in the game, but nobody has played with it for long yet. If something is off, or you want it to work differently, [open an issue](https://github.com/sivert-io/meitou-unload/issues).

| | |
|---|---|
| **Website** | [mods.sivert.io/unload](https://mods.sivert.io/unload) |
| **Needs** | Meitou 0.51.0 or newer |
| **Tested on** | Meitou 0.59.2 |
| **License** | [PolyForm Noncommercial 1.0.0](LICENSE.md) |

An unofficial community mod for [Meitou](https://github.com/VlcekM/MeitouClient), the open-source Kenshi client. The Meitou team didn't make it and doesn't endorse it.

![How many things are in the bags, and how many are in the wrong chest](images/ul_1_window.jpg)

## Install

1. [Subscribe on the Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3866558793).
2. Enable **Unload** in the Meitou launcher's mod list.
3. Click **Main menu** in the launcher and load your save from there. Don't use **Continue** the first time. It loads the mods your save was made with, so this one won't be on.

![Main menu in the Meitou launcher, next to Continue](images/launcher.jpg)

Steam keeps it up to date.

<details>
<summary><b>Install without Steam</b></summary>

1. Download **Unload.zip** from the [latest release](https://github.com/sivert-io/meitou-unload/releases/latest).
2. Unzip it into Kenshi's `mods` folder, so you get `Kenshi\mods\Unload\Unload.dll`. With Steam that's usually `C:\Program Files (x86)\Steam\steamapps\common\Kenshi\mods`.
3. Enable it and start with **Main menu**, as above.

To update, close the game and unzip the new release over the old folder. The game locks the mod while it runs.

</details>

<details>
<summary><b>Build from source</b></summary>

Needs the .NET 11 SDK. Run `.\build.ps1`. It builds the mod and copies it to Kenshi's `mods\Unload`. Set `KENSHI_PATH` or pass `-KenshiPath` if Kenshi isn't in Steam's default folder.

</details>

## How to use it

**1. Open the window.** Click **Mods** above the command dock in the bottom right, and then **Unload**.

![Unload in the Mods menu](images/ul_2_menu.jpg)

**2. Empty the bags.** Click **Empty the bags**. Everyone who is home puts their things away and goes back to what they were doing. Click **Stop** if you need them for something else.

![Emptying the bags, with a Stop button](images/ul_3_running.jpg)

**3. Tidy up the chests.** Click **Tidy up** to move things that are in the wrong chest.

**4. Keep a chest the way it is.** Do you have a chest with your own system? Click it and choose **Unload: leave this alone**. Nobody puts things in it or takes things out.

![Unload: leave this alone on a chest](images/ul_4_chest.jpg)

## Good to know

- Tidies the chests too. If your chests are already a mess, up to four people move things around so the same things end up in the same place.
- Tells you what's missing. If you carry something that none of your chests take, it's on a list. Then you know what to build.
- Leaves your shop alone. What you have for sale stays for sale.
- Careful with the good stuff. Locked and unique items stay with whoever has them.
- Stops for the alarm. If you have my Alarm Bell mod and ring it, everybody drops this and does what the bell says.
- It needs the Meitou interface, not the classic one.
- They keep what they wear, three things to eat and two of each kit. You can change that in the game's mod settings.
- Only people who are home help out. Nobody walks across the map.
- There's no key for it, but you can set one in the game's controls.
- Works with the Fiefdom mod. Nothing goes in a disposal box, and your town stock only gets something when none of your own chests take it.

## Something not working?

- Check that the mod is on in the launcher, and that you started with **Main menu**, not **Continue**.
- Is something still in a bag? The chests for it may be full, or no chest takes it. The window tells you.
- Does nothing happen? Check that the game isn't paused.
- Still stuck? [Open an issue](https://github.com/sivert-io/meitou-unload/issues) with your Meitou version and what you see. A screenshot helps a lot.

<details>
<summary><b>Releasing (for maintainers)</b></summary>

- **GitHub:** push a tag like `v0.2.0`. GitHub Actions builds the mod and attaches the zip to a release.
- **Steam Workshop:** run `.\publish.ps1 -Note "What changed"` on Windows. It uploads through the Steam that's running, so there's nothing to sign in to. You need Kenshi installed. The first run creates a private item and saves its id in `workshop/id.txt` (commit it). Add `-Public` to make it public. An optional `workshop/preview.png` (under 1 MB) becomes the Workshop picture.

</details>

## License

[PolyForm Noncommercial 1.0.0](LICENSE.md). Free to use, share and change for anything noncommercial. Commercial use isn't allowed.

## My other mods

Each mod works on its own. [Get them all in one collection.](https://steamcommunity.com/sharedfiles/filedetails/?id=3861093187) Or see them all at [mods.sivert.io](https://mods.sivert.io).

[![Meitou Work Manager](https://raw.githubusercontent.com/sivert-io/meitou-work-manager/main/images/banner.jpg)](https://github.com/sivert-io/meitou-work-manager)

**[Meitou Work Manager](https://github.com/sivert-io/meitou-work-manager)**: Puts everyone in your base on the job they're best at.

[![Meitou Alt Overview](https://raw.githubusercontent.com/sivert-io/meitou-alt-overview/main/images/banner.jpg)](https://github.com/sivert-io/meitou-alt-overview)

**[Meitou Alt Overview](https://github.com/sivert-io/meitou-alt-overview)**: Hold Alt to see what every farm and machine is doing.

[![Meitou Recruit](https://raw.githubusercontent.com/sivert-io/meitou-recruit/main/images/banner.jpg)](https://github.com/sivert-io/meitou-recruit)

**[Meitou Recruit](https://github.com/sivert-io/meitou-recruit)**: Pay people to join, or turn your prisoners into recruits.

[![Meitou Item Finder](https://raw.githubusercontent.com/sivert-io/meitou-item-finder/main/images/banner.jpg)](https://github.com/sivert-io/meitou-item-finder)

**[Meitou Item Finder](https://github.com/sivert-io/meitou-item-finder)**: Type a name, and every chest, machine and person that has it lights up.

[![Meitou Alarm Bell](https://raw.githubusercontent.com/sivert-io/meitou-alarm-bell/main/images/banner.jpg)](https://github.com/sivert-io/meitou-alarm-bell)

**[Meitou Alarm Bell](https://github.com/sivert-io/meitou-alarm-bell)**: Ring a bell when raiders come. Fighters take their posts, everyone else hides.

[![Meitou Raid Warning](https://raw.githubusercontent.com/sivert-io/meitou-raid-warning/main/images/banner.jpg)](https://github.com/sivert-io/meitou-raid-warning)

**[Meitou Raid Warning](https://github.com/sivert-io/meitou-raid-warning)**: See who's coming to your base, how many they are and when they get there.

[![Meitou Auto Equip](https://raw.githubusercontent.com/sivert-io/meitou-auto-equip/main/images/banner.jpg)](https://github.com/sivert-io/meitou-auto-equip)

**[Meitou Auto Equip](https://github.com/sivert-io/meitou-auto-equip)**: One click, and everyone puts on the best gear you own.

[![Meitou Shop](https://raw.githubusercontent.com/sivert-io/meitou-shop/main/images/banner.jpg)](https://github.com/sivert-io/meitou-shop)

**[Meitou Shop](https://github.com/sivert-io/meitou-shop)**: People from the towns near you come to your base and buy your stuff.

[![Meitou Rescuer](https://raw.githubusercontent.com/sivert-io/meitou-rescuer/main/images/banner.jpg)](https://github.com/sivert-io/meitou-rescuer)

**[Meitou Rescuer](https://github.com/sivert-io/meitou-rescuer)**: Your wounded get carried to a bed.

[![Meitou Stock Warning](https://raw.githubusercontent.com/sivert-io/meitou-stock-warning/main/images/banner.jpg)](https://github.com/sivert-io/meitou-stock-warning)

**[Meitou Stock Warning](https://github.com/sivert-io/meitou-stock-warning)**: Tells you before the food runs out.

[![Meitou Sell Junk](https://raw.githubusercontent.com/sivert-io/meitou-sell-junk/main/images/banner.jpg)](https://github.com/sivert-io/meitou-sell-junk)

**[Meitou Sell Junk](https://github.com/sivert-io/meitou-sell-junk)**: Sell all your rusted swords with one click.
