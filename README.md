# Warhammer Survivors Multiplayer Mod

Play **Warhammer Survivors co-op** with 2–4 players on Windows. This unofficial online multiplayer mod lets friends join both the **Warhammer 40,000** and **Age of Sigmar** campaigns over Steam or LAN. Each player has their own screen, hero and equipment. The host keeps the party’s progress in a separate co-op save.

**[Download the Windows release](https://github.com/Xanteike/warhammer-survivors-coop/releases/download/v1.0.0/WarhammerCoop-1.0.0-Windows.zip)** · [Install](#installation) · [Host or join](#host-or-join) · [Report a bug](https://github.com/Xanteike/warhammer-survivors-coop/issues/new?template=bug.md)

![A real-time clip from a two-player LAN run in Warhammer Survivors](media/battle.gif)

## Installation

**First public release · Mod 1.0.0 · Warhammer Survivors 2.1.6 · Windows x64**

Use the **Windows release ZIP** for installation. It contains the installer, the two mod libraries and plain-text instructions. The animated walkthroughs are hosted on this page.

1. Close the game on each PC. Download the Windows release above and extract the **entire ZIP**.
2. Run **Install.exe**. If prompted, select the folder containing **WarhammerSurvivors.exe**. In the Steam Library, right-click the game and choose **Manage → Browse local files** to find it.
3. Open **Properties → General → Launch Options** for the game in Steam. Add the flag below, then launch through Steam and select **Co-op**. The installer and the first launch need internet access to set up BepInEx. Everyone needs the same game and mod versions.

```text
--wh-coop
```

<details>
<summary>Show the three installation steps</summary>

![Animated guide to extracting the ZIP, choosing the game folder and entering the Steam launch option](media/install.gif)

</details>

## Host or join

| | Host | Guest |
| --- | --- | --- |
| **Meet in the lobby** | Open **Co-op**, select **Steam** and create a game. Select **Copy** and send the code to your friends. | Open **Co-op → Steam**, paste the code and select **Join**. |
| **Choose heroes** | Once everyone joins, select **Start**, then choose your hero and mission. | Pick a hero from the host’s unlocked roster and confirm. The run begins when everyone is ready. |

On the same local network, select **Local Network** on both PCs and join using the host’s LAN address and port, for example `192.168.1.10:7777`.

![English in-game walkthrough of the co-op lobby and guest hero selection](media/lobby.gif)

## In a run

- **Build your own loadout.** XP is shared. Level-up turns rotate, and each hero keeps their own weapons and passives. Click a teammate’s upgrade card to recommend it.
- **Share the loot.** Chest rewards go to individual heroes. Use **Q / E** to inspect the items in a multi-item chest.
- **Revive a friend.** Stand beside a fallen ally and hold **E** for two seconds to bring them back at half health.

| Party size | Base weapon slots per hero | Base passive slots per hero |
| --- | ---: | ---: |
| 2 | 4 | 4 |
| 3 | 3 | 3 |
| 4 | 2 | 2 |

Co-op menus follow each player’s game language. Character bonuses can add equipment slots.

## Help test the first public release

If a run breaks, tell us how to reproduce it. Include the versions, party size, Steam or LAN, and which player saw the problem. For a visual mismatch, two screenshots from the same attack help more than a description alone. Please remove lobby codes, account IDs and personal paths from logs. [Open a bug report](https://github.com/Xanteike/warhammer-survivors-coop/issues/new?template=bug.md)

Local two-instance tests covered party-wipe results, the upgrade sequence after a revival, and standard and heavy flamer effects. Party-wipe recovery over Steam with two separate accounts still needs confirmation. Some particle edges differ between the two views. [Test results](VALIDATION.md)

Unofficial fan mod. The source code is available under the MIT license. Game artwork and trademarks belong to their respective owners. [License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
