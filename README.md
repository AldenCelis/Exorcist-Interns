# Exorcist Interns

A first-person, co-op horror game for 1-4 players. You and your team search a haunted house for ritual
supplies, perform the exorcism in the right order, and survive the Glutton. Built in Unity 6000.3.5f2
(URP) with Netcode for GameObjects (server-authoritative, host = server).

## Setup instructions

1. Install **Unity 6000.3.5f2** and open this folder as a project (first import takes a few minutes).
2. **Relay setup (one time):** Edit > Project Settings > Services, sign in, and link the project to a
   Unity Cloud project. In the Unity Cloud dashboard, enable **Relay** for that project.
   The `com.unity.services.multiplayer` package is already in `Packages/manifest.json`.
3. Open `Assets/Scenes/SampleScene.unity` and press Play.

### Playing with two players

| Way | Host | Joiner |
|---|---|---|
| **Relay (over the internet)** | Click **Host**. A 6-character **join code** appears in the top-right bar. | Type the code in the box and click **Join**. |
| **LAN / same machine** | Click Host (used automatically if Relay isn't set up). | Type the host's IP (e.g. `192.168.1.5`, or `127.0.0.1`) and click Join. |
| **Editor test** | Window > Multiplayer > Multiplayer Play Mode, add a Virtual Player, enable `autoStartInEditor` on NetworkMenuUI. | Joins automatically. |

Restart the extra Multiplayer Play Mode player after changing scenes or scripts.

### Controls

| Key | Action |
|---|---|
| W A S D / Mouse | Move / look |
| Shift | Sprint (uses the yellow energy bar) |
| Space | Jump |
| E | Pick up item |
| G | Drop item |
| Right-click | Throw item |
| Left-click | Use held item (flashlight, candle, salt, etc.) |
| F | Activate something in the world |
| Esc | Free the mouse |

## Feature list

### Baseline (required)
- Host / join lobby flow through Unity Relay with a join code (direct IP fallback)
- Lobby / van screen showing every connected player and a host-only Start Case button
- First-person movement: walk, sprint (energy-limited), jump, head bob, mouse look
- Item pickup, drop and **throw** (server-validated, synced to all players, late joiners see correct state)
- Owner-authoritative player movement replicated with NetworkTransform; server-authoritative items

### Custom features
- **Randomised co-op ritual:** a different set of steps each run, each step's instructions on a separate
  page held by a different player, so the team must communicate. Ritual length scales with player count.
- **The Glutton:** a demon that arrives at a random time (hidden from players), hunts the group, and
  *eats* items. Its rage rises over time, making it faster.
- **Health, knockdown and revive pressure:** downed players can't act and the team must finish the ritual.
- **Sprint energy** with exhaustion, **flashlight**, ritual items (candle, bell, incense, holy water, salt).
- **Menu lobby:** animated menu scene that shows a character for every joined player, mouse-driven
  camera, CRT shader, music with fades, fade-to-black scene transitions (van <-> house).

## Known issues
- Relay requires the project to be linked to a Unity Cloud project; otherwise the game falls back to LAN.
- Multiplayer Play Mode clones must be restarted after scene changes.
- The thrown item's flight is simulated on the host, so clients with high latency see it with a small delay.
- Menu logo artwork spells "EXORIST" (needs a new PNG).
- Some NavMesh agent warnings may appear in the console when the Glutton spawns.
- Only tested with 2 players so far.

## Screenshots / GIFs of a two-player session

_Add before submitting:_
- [ ] Host in the lobby showing the join code
- [ ] Two characters in the lobby screen
- [ ] Both players in the house (one's view of the other)
- [ ] Player picking up / throwing an item, seen from the other player
- [ ] GIF: second player joining with the code
