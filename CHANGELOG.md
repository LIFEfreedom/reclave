# Changelog

User-visible changes of Reclave by release. The full history is in the commit log.

## 0.9.7 (not released yet)

### Platforms

- Linux x64: the game builds, runs and ships as a release archive (glibc 2.35 or newer:
  Ubuntu 22.04, Debian 12, SteamOS 3). Game files are found whatever the case of their names. So far it has been
  tried only with a software renderer and without sound.
- macOS on Apple Silicon: CI runs the tests and the NativeAOT build on macOS, and a release gets an
  `osx-arm64` archive with a minimal FFmpeg. Contributed by NikolaiAkaKobzev.
- The original install is found in more places: Steam on Linux (native, Flatpak, Snap), GOG and
  Heroic folders, the Wine wrapper of Steam's Linux and macOS builds, and Steam on macOS
  (`~/Library/Application Support/Steam`, contributed by NikolaiAkaKobzev). A link to the install's
  saves counts as the install, and a Steam library labelled `path` no longer adds a bogus library.

### Added

- The gamepad gets its own layout on the BINDINGS screen, options for look speed, inverted Y and
  dead zone, and A/B button hints in menus. X deletes a save, Y works as Space.
  One pad only; local split screen is not planned.
- A gamepad can choose the arena's hero.
- `--debug-keys`: the debug keys (F2, F3, F5–F7, P, PageUp, PageDown) now work only in a single world
  unless this option is given. Before, PageDown changed the mission's world for every player.

### Fixed: gameplay

- Ark_Moor_L: the fight with Murran no longer ends the game after two minutes.
- The potion hotkey drinks one potion when the hands are free, as in the original; before, every
  press healed at once, even in the middle of a blow.
- A wraith that finds no point to dive to flies straight on and keeps attacking.
- NPCs keep their path while the next leg is searched for; some routes never arrived before.
- Summoned companions: a golem appears in front of a wall, not behind it, serves its summoner's new
  body, and its kills in the arena modes count for the summoner. A companion's lifetime and the blow
  that ends it work as in the original.
- A shot that lands after the shooter has respawned still counts for the shooter.
- A siege machine goes on without its rider.
- `trigger_damage` with an interval hurts everyone inside it.
- A dead body no longer picks up coins and potions, and a shot no longer turns a used key into a
  shield.
- Transparent water covers the bodies in it.

### Fixed: co-op and network

- "Exit to menu" in the pause leaves a co-op game properly; the host saves the campaign first.
- In-game scenes end when the player they play for leaves; before, every NPC stood still until the
  next scene.
- `$player` in a script stays one player for the whole script.
- `trigger_teleport` puts a co-op player beside a partner who stands at the exit without crushing
  them.
- Guests: a guest still loading gets a hero only when entering the mission; a late guest gets the
  lives of an active checkpoint; the mission items of a player who leaves stay in the mission; a new
  guest does not continue the statistics of the one who left; the ending credits return a guest to
  the campaign; joining during the departure video no longer freezes the window.
- Campaign films no longer wait for a slow guest. Two deaths in a row no longer leave a checkpoint
  closed. Whoever enters after the trap of The_Guardian is past it.
- During a pause the guests see what their commands changed, for example a purchase.
- Equipment screen: fast presses are no longer lost, and Escape no longer breaks a pending
  readiness.
- A co-op game opens to others when its campaign starts. Escape while connecting cancels the
  connection.
- The host's game comes back even when its port is taken. A failed LAN search is not retried every
  frame, and broken LAN answers are not listed as games.
- Network hardening: malformed or oversized messages close the connection instead of breaking the
  game, a refused connection gets one packet, chat and arena loadout changes are rate-limited.

### Fixed: menu, saves and settings

- A new game no longer overwrites a save the menu has not shown, and asks again if the name was
  taken meanwhile.
- A save of the original install loads whatever its name. Continue reads the saves once, and a
  shorter list fills the load page from its top.
- Options changed in the menu are written when the game closes. Two copies of the game keep each
  other's settings. Saves and settings follow the case rules of the system.
- No launch option writes into the original install.
- Menu errors use the language of the edition. The pointer no longer scrolls a list of items. The
  pause menu buttons make their sound while paused.

### Fixed: graphics, sound and video

- Music no longer leaks memory (about 0.6 GB an hour per track).
- The game starts without a sound device and without a list of display modes; a video without an
  audio device retries it once a second, and a stuck audio thread no longer blocks exit.
- A damaged lightmap page or world file is reported on load instead of ending the game.
- Fewer allocations per frame (falling leaves, match HUD, overlay, equipment scene); colour
  correction redraws only when needed.
- The hero on the equipment screen is no longer see-through; an ally's silhouette is one tone.
- Edge cases of particles, explosions, fire and flares are handled safely.
- A fatal error shows its window on Linux too.

### Changed

- Release archives are built with pinned actions and keep no trace of the build machine.

## 0.9.6 (2026-12-08)

The first public release: Windows x64, the Light and Dark campaigns, the original worlds, and
network co-op over UDP. See the [release notes](https://github.com/LIFEfreedom/reclave/releases/tag/v0.9.6).
