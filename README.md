# Reclave

<p align="center"><img src="docs/images/logo.svg" alt="Reclave" width="400"></p>

An open-source remake of Enclave (Starbreeze, 2002) built on MonoGame and .NET. The remake runs on the
resources of your installed copy of the original game and does not start without it.

[![Discord](https://img.shields.io/badge/discord-Reclave-blue?logo=discord&logoColor=white&style=flat)](https://discord.gg/B6Wb83Ta7Y)
[![Build](https://github.com/LIFEfreedom/reclave/actions/workflows/ci.yml/badge.svg)](https://github.com/LIFEfreedom/reclave/actions/workflows/ci.yml)
[![License](https://img.shields.io/github/license/LIFEfreedom/reclave)](https://github.com/LIFEfreedom/reclave/blob/master/LICENSE)
[![Releases](https://img.shields.io/github/downloads/LIFEfreedom/reclave/total?label=releases)](https://github.com/LIFEfreedom/reclave/releases)

## Status

The remake is in development, version 0.9. What already works:

- the main menu and the Light and Dark campaigns: the world map, briefings, the equipment shop, saves,
  music;
- the original worlds with physics, scripts and triggers, enemy and ally AI, the HUD, dialogue lines,
  in-engine cutscenes and videos;
- network co-op: a host and clients over UDP, LAN game search. There is no split screen.

The whole campaign has been played through from start to finish in network co-op. Only minor visual
bugs are left.

Bugs of the original are fixed, while odd but consistent behaviour is kept as intended (rule `Р15` in
the [decisions](docs/decisions.md#выбрано-пользователем)). All deliberate differences are collected in
[Differences from the original](docs/decisions.md#отличия-от-оригинала).

If something works differently than in the original, [open an issue](https://github.com/LIFEfreedom/reclave/issues).

## Requirements

- A purchased PC copy of Enclave. The remake is checked against the Steam version; the GOG and disc
  versions have not been checked yet.
- Windows x64, Linux x64 with glibc 2.35 or newer (Ubuntu 22.04, Debian 12, SteamOS 3), or macOS 15
  or newer on Apple Silicon. The Linux build is new and has been tried only without a real graphics
  card and sound so far.
- FFmpeg for the videos (Bink). The release archive already has it next to the program: a minimal
  build for Bink only. When built from source, the remake looks for it next to the program, in `PATH`
  or, on Windows, in Program Files; otherwise `--ffmpeg` sets the path. The minimal build is made by
  [tools/ffmpeg/build-minimal.sh](tools/ffmpeg/build-minimal.sh).
- To build from source: the .NET 11 SDK (the version is pinned in [global.json](global.json)).

## Download

The builds are in [Releases](https://github.com/LIFEfreedom/reclave/releases): an archive with the
program, its libraries, FFmpeg and the licenses. Unpack it into any folder and run `reclave.exe` on
Windows or `./reclave` in a terminal on Linux and macOS. The Linux (`linux-x64`) and macOS
(`osx-arm64`) archives come with v0.9.7 and later; v0.9.6 is for Windows only. Build the
dedicated server from source using the instructions below.

## Build and run

```bash
git clone https://github.com/LIFEfreedom/reclave.git
cd reclave
dotnet build Reclave.slnx
dotnet run --project src/Reclave.Desktop
```

That is all on Windows. On Linux and macOS, MonoGame's effect compiler needs Wine; without it, build with
`-p:EnableMGCBItems=false` and put the compiled `Layer.xnb` into `Content` next to the program
([details](docs/development.md#сборка-под-linux), in Russian). The dedicated server and the tests need
neither.

The original install is found automatically: the `RECLAVE_GAME` variable, the folder found by an
earlier run, the current folder and the program's own, the Steam and GOG registries and the registry
keys of the disc install. On Linux and macOS, Reclave checks Steam's libraries and the usual GOG and
Heroic folders. On macOS this includes Steam's library under `~/Library/Application Support/Steam`
and installations inside `Enclave.app`. If the original install is not found, pass
`--game <Enclave folder>`, the one with `Sbz1` in it. Without flags the main menu opens;
`--help` lists all options.

Network play: the host starts a game, the others connect by address. Everyone needs the same build of
the remake and the same files of the original; the host listens on UDP port 28000. Network play is
meant for a LAN among trusted players: the traffic is not encrypted, and a client receives more than
its player sees ([details](docs/development.md#сетевая-игра)).

```bash
dotnet run --project src/Reclave.Desktop -- --world Csd01 --host
```

```bash
dotnet run --project src/Reclave.Desktop -- --connect 192.168.1.10 --name Bob
```

The dedicated server runs without a window, graphics or sound, and all players connect to it with
`--connect`; its console takes `map <world>`, `pause`, `status`, `quit`:

```bash
dotnet run --project src/Reclave.Server -- --game "<Enclave folder>" --world Csd01 --name "LAN party"
```

The server does not search Steam and GOG itself. Without `--game` it takes `RECLAVE_GAME`, the folder
the game found on this machine, the current folder or its own.

The tests do not need the installed game:

```bash
dotnet test Reclave.slnx
```

## Documentation

The documentation is in Russian.

- [Development](docs/development.md): how the solution is laid out, all launch options, network play
  and the checks on the original's resources;
- [Architecture](docs/architecture.md): server and client, protocol, physics, characters, AI, sound;
- [Decisions](docs/decisions.md): the chosen options and the differences from the original;
- [Analysis of the original](analysis/README.md): how the engine works and the file formats, described
  in our own words;
- [Work log](docs/history.md): the results of each stage.

Numbers like #31 and №31 in documents written before November 2026 refer to tasks of the closed
development archive; they do not open in this repository.

## Contributing

Before your first PR, read [CONTRIBUTING](CONTRIBUTING.md): its legal rules are mandatory.

## Legal

Reclave is an unofficial, non-commercial project. Its goals are to preserve the game, run it on modern
systems and make it possible to improve it. The project is not affiliated with or endorsed by
Starbreeze or any other rights holder of Enclave. "Enclave" is a trademark of its owner.

The line from the original's Copyright screen:

> © 2002 Swing! Entertainment Media AG. All rights reserved. Enclave, Swing! Entertainment Media AG
> and the Swing! Entertainment Media AG logo are trademarks and/or registered trademarks of Swing!
> Entertainment Media AG. All other trademarks and copyrights are the property of the respective
> holders.

The license agreement of the current Steam edition names TopWare Interactive as the licensor.

Neither the repository nor the remake's builds contain any resources of the original game: graphics,
models, sound, video or text. Nor do they contain any of the original's code. The remake's code is
written anew from descriptions made in our own words, and the resources are read from the installed
copy at run time. We do not support piracy: the game requires a purchased copy of the original.

The remake's code is distributed under the MIT license; its text is in [LICENSE](LICENSE).

Third-party components are distributed under their own licenses: MonoGame (MS-PL) with SDL2 (zlib)
and OpenAL Soft (LGPL), LiteNetLib (MIT), NVorbis (MIT). FFmpeg runs as a separate program under its
own license: the build in the release archive is under LGPL 2.1 or later, and its source is published
next to the archive; an FFmpeg you install yourself is under the license of its build (LGPL or GPL).
