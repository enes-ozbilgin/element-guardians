# Element Guardians (Element Muhafızları)

A two-player, **server-authoritative** 2.5D co-op action game made with Unity 6.3 LTS and FishNet. Two mages fight through a five-biome campaign: Windy Highland, Ancient Forest, Sand Desert, Snowy Tundra and Volcano. Each biome is a corridor level with enemy encounters, hidden treasure chests and a market shrine, and ends in a boss arena. One person can also play alone with an AI ally.

Current version: **1.2.1**, for Windows 10/11 (64-bit). The game starts in Turkish; Settings → Game (Oyun) → Language (Dil) switches it to English.

| | |
|---|---|
| ![Element selection](docs/screenshots/element-select.jpg) | ![Level selection](docs/screenshots/level-select.jpg) |
| ![A level with the HUD](docs/screenshots/level.jpg) | ![Storm Monolith, the first boss](docs/screenshots/boss-storm-monolith.jpg) |
| ![Frost Giant, the fourth boss](docs/screenshots/boss-frost-giant.jpg) | ![Magma Titan, the final boss](docs/screenshots/boss-magma-titan.jpg) |

## Features

- **Authoritative server.** Clients send only their intent (move, aim, cast). Damage, mana, cooldowns, hits, purchases and the match result are decided on the server. The client predicts its own character, so movement responds at once even at high latency.
- **One executable.** Single player and hosting start the server in the background as a windowless process of the same exe.
- **Four elements** with different roles: Fire (attack), Water (healer), Earth (defence), Air (support). An element matrix sets strengths and weaknesses; player and boss projectiles and beams can cancel each other out.
- **Data-driven content.** Elements, spells, weapons, enemies, bosses, items and biomes are ScriptableObjects.
- **Enemy AI.** Enemies, the AI ally and bosses 1–4 use behaviour trees ([diagrams](docs/bt/)).
- **A trained final boss.** The Magma Titan picks its attacks with a small neural network, trained offline on simulated fights and run on the server as an ONNX model. Its movement is a hand-written rule, and the model does not change while you play.
- **Progression.** Levels, stats, gold, inventory, weapon tiers and unlocked biomes are saved on the host's computer.
- **Reconnection.** If a player drops out, the AI plays their character until they return.

## Download and play

1. Download `ElementGuardians-v1.2.1-win64.zip` from the [Releases](../../releases) page.
2. Extract the whole zip to a folder and double-click `ElementGuardians\ElementGuardians.exe`. No installation, admin rights or Unity needed. The exe is not signed, so if Windows SmartScreen warns you, choose **More info → Run anyway**.
3. Type a player name in the menu, then choose:
   - **Single player (Tek Oyunculu):** you and an AI ally. This is the quickest way to try the game on one computer.
   - **Multiplayer → Host a game (Çok Oyunculu → Oyun Kur):** the lobby shows the address the other player types, e.g. `192.168.1.20:7770`. If Windows Firewall asks, choose **Allow**.
   - **Multiplayer → Join a game (Çok Oyunculu → Oyuna Katıl):** type the host's address and press **Connect (Bağlan)**.
4. Pick an element, press **Ready (Hazır)** and choose a level.

Both players need the same version of the game.

### Playing over the internet

The lobby's addresses work only on the same network. From different homes, the host opens a free UDP tunnel with [playit.gg](https://playit.gg) to port 7770 and sends its address (e.g. `ornek-ad.ply.gg:12345` or `203.0.113.7:12345`) to the other player, who types it under **Join a game**. No port forwarding or VPN is needed, and the other player needs no account. Share the address only with the person you play with.

The step-by-step guide, in Turkish and English, is in [`docs/OKU-BENI.txt`](docs/OKU-BENI.txt), which is also in the zip together with firewall and troubleshooting help.

### Controls

Keys can be changed in Settings → Controls.

| Key | Action |
|---|---|
| WASD, mouse | Move, aim |
| Left / right click | The weapon's two attacks |
| E / R | Extra spells; E also opens shops and chests |
| 1 / 2 / 3 or mouse wheel | Book, sword, staff |
| Space | Dash, with a short invulnerability |
| F / G | Health potion / mana potion |
| Tab / I | Stats / inventory |
| Esc | Pause menu |
| F3 | Network overlay: latency, download, server tick time, FPS |

Attacks are shown on the ground before they land: dash out of the glowing area. Stand next to a fallen teammate for 3 seconds to revive them.

## Build and test

You need Unity **6000.3.25f1** with Windows Build Support, Git for Windows (run the commands in Git Bash) and Python 3. If Unity is not in its default Unity Hub folder, set the `UNITY` environment variable to the path of `Unity.exe`. Close the project in the Unity editor first.

```bash
git clone -c core.autocrlf=true https://github.com/enes-ozbilgin/element-guardians
cd element-guardians/ElementGuardians
Tools/run-tests.sh EditMode   # the first run also imports the project; results in Build/Tests/editmode.xml
Tools/build.sh Release        # the game, in Build/Release/ElementGuardians/
python Tools/package.py       # the zip, Build/ElementGuardians-v1.2.1-win64.zip
```

To open the project in the editor, add the `ElementGuardians/` folder in Unity Hub.

The EditMode suite has 1148 tests: combat rules, the element matrix, prediction, AI, maps, content, saves and menus. `Tools/smoke.py` runs a real server and clients with bots under simulated latency and packet loss, `Tools/run_matrix.py` runs those scenarios in bulk, and `Tools/ml/` holds the final boss's training pipeline. Each script explains its usage in its header.

## Measurements

- **Server load:** with 80 enemies, the 95th percentile of the server tick stays at or below 1.31 ms, against a budget of 33 ms at 30 ticks per second ([table and charts](docs/perf/)).
- **Latency:** the player's own character reacts in 25 ms (median), with or without 200 ms of simulated round-trip time and 2% packet loss. Median round-trip time through a playit.gg tunnel was 67–100 ms.
- **Final boss:** over five seeds, the damage it deals for each point it takes is 22–25% better than with random attack choice against the melee, ranged and style-switching bots ([chart](docs/ml/trade_process.png), [training curve](docs/ml/training_curve.png)). Against a beam play style left out of its training it is only about 1% better.

## Project structure

| Path | Contents |
|---|---|
| `ElementGuardians/` | The Unity project |
| `ElementGuardians/Assets/_Project/Scripts/Core` | Game rules and combat simulation in plain C#, without Unity |
| `ElementGuardians/Assets/_Project/Scripts/AI` | Behaviour trees, boss decisions, campaign simulation |
| `ElementGuardians/Assets/_Project/Scripts/Data` | ScriptableObject content and its validation |
| `ElementGuardians/Assets/_Project/Scripts/ML` | Runs the final boss's model |
| `ElementGuardians/Assets/_Project/Scripts/Net` | Server, connection, saves (FishNet) |
| `ElementGuardians/Assets/_Project/Scripts/Client` | Menus, camera, visuals, audio, prediction |
| `ElementGuardians/Assets/_Project/Tests` | Automated tests |
| `ElementGuardians/Tools/` | Build, test, measurement and ML scripts |
| `ArtSource/` | Scripts that generate the models and textures and prepare the audio |
| `docs/` | Player guide, two-computer checklist, behaviour trees, charts, asset sources |

## Authors

- Enes Utku Selbes
- Enes Emin Özbilgin

Advisor: Dr. Göksel Biricik (Asst. Prof.), Yıldız Technical University, Department of Computer Engineering. Graduation project.

## Use of AI tools

Generative AI assistants were used while developing this project's code, tests, asset scripts and documentation.

## License

The project's own code and assets are under the [MIT License](LICENSE). Third-party parts keep their own licences, including [FishNet](ElementGuardians/Assets/FishNet/LICENSE.txt), the fonts (SIL OFL) and CC0 icons and audio; all are listed in [`docs/ASSETS.md`](docs/ASSETS.md).
