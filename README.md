<div align="center">

<img src="src/PyroLauncher.Desktop/Assets/logo.png" width="96" alt="PyroLauncher logo">

# PyroLauncher

A custom Minecraft launcher for people who play with mods

[![License: GPL v3](https://img.shields.io/badge/license-GPLv3-1f1f1f?style=flat-square)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10-1f1f1f?style=flat-square)](https://dotnet.microsoft.com/)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20macOS%20%7C%20Linux-1f1f1f?style=flat-square)](https://github.com/PyroByteTeam/PyroLauncher/releases/latest)
[![Latest release](https://img.shields.io/github/v/release/PyroByteTeam/PyroLauncher?style=flat-square&color=1f1f1f&label=release)](https://github.com/PyroByteTeam/PyroLauncher/releases/latest)

**[Website](https://launcher.pyrobyte.top/)** · **[Roadmap](https://launcher.pyrobyte.top/roadmap)** · **[Support me on Ko-fi](https://ko-fi.com/lynxarapyrobyte)**

<img src=".github/assets/home.png" width="860" alt="Instances on the home page">

</div>

## About

A fast (for non-vanilla), feature-rich launcher that treats every instance as a modpack.

**Features:** Vanilla, Fabric, Forge and NeoForge instances · Modrinth and CurseForge mods,
resource packs and shaders · Network connections breakdown · Updating instances, moving items between them · Modpacks · Export · Presets · Microsoft accounts
and skins · Server packs with a server panel · LAN over the internet · Partial uninstall with data saving

> [!NOTE]
> Some functionality is Windows-only for now: the installer (and with it the partial uninstall) and opening `.pyropack` files from the file manager with the PyroLauncher icon. Everything else works the same on macOS and Linux.

The main reason behind the project was to make a launcher I actually want to play with, without sitting around waiting seconds for menus to load. Now, after the 2.0 update, I believe I have all the core features anyone would need without... overbloating the launcher

## Platform testing

Temporary, until every platform is tested.

| Platform | Tested | Notes |
| --- | :---: | --- |
| Windows x64 | ✅ | Works. Rare edge cases or older versions may slip past our tests, [open an issue](https://github.com/PyroByteTeam/PyroLauncher/issues/new?template=bug_report.yml) |
| Linux (`.deb`, AppImage) | ✅ | Works fully on Ubuntu. Same caveat as Windows |
| macOS | ❔ | Not tested yet. Tried it? Share results in a [Suggestion issue](https://github.com/PyroByteTeam/PyroLauncher/issues/new?template=feature_request.yml) |
| Windows ARM64 | ❔ | Not tested yet. Same as macOS |

## Building from source

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```sh
git clone https://github.com/PyroByteTeam/PyroLauncher.git
cd PyroLauncher
dotnet run --project src/PyroLauncher.Desktop
```

Release packages are built with `./build.ps1` (PowerShell 7) into `artifacts/`.

## AI usage

Large parts of the code were written with Claude (Opus 5.5) for speeding up the process, alongside hand-written code.
Every change is reviewed, nothing is pushed blindly, tested and edited by the PyroByte team (mainly LynxarA) before merging.

## Contributing

Bug reports and pull requests are welcome. For anything bigger than a fix, open an issue first.

## License

[GPL-3.0](LICENSE). Made by the PyroByte team.

PyroLauncher is not an official Minecraft product and is not approved by or associated with
Mojang or Microsoft.
