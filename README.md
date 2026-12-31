# Suco de Uva: source code

Source of the Lethal Company mod **Suco de Uva** by **SucoLabs** (Thunderstore packages `SucoLabs/Suco_de_Uva_*`, base version 1.0.1). It is here so that anybody can check what the mod does.

## What the mod does

Six moons, new interiors, new monsters, items and boss fights, for the whole crew in multiplayer. BepInEx 5 plugin with Harmony patches, LethalLib and LethalLevelLoader.

It makes no web requests, starts no other programs and does not update itself. The code is not obfuscated.

## Packages

`Suco_de_Uva_Base` holds all the code (`BowserMod.dll`). `Halcyon`, `Respite`, `Votive`, `Pyre`, `Pueblo`, `Gallifrey`, `Events`, `Transformations` and `Items` hold only content; `Transformations` also has the native library `sm64.dll` and `SucoDeUva.Mario.dll`, the link to it. The base has no native code. The code of what is not installed stays off (`plugin/Modules.cs`).

## What is here

- `plugin/`: all the C# code of `BowserMod.dll`.
- `mario-native/`: the code of `SucoDeUva.Mario.dll`.
- `libsm64-changes.patch`: our changes to [libsm64](https://github.com/libsm64/libsm64) (on top of commit `fd118132`), the native library `sm64.dll` that moves the playable Mario.

The models, sounds and asset bundles are not in this repository, only in the packages.

## Build

Needs the .NET SDK, the game, and a mod manager profile with BepInExPack 5.4.2305 and LethalLib 1.2.0.

```
cd plugin
dotnet build -c Release "-p:GameDir=<game folder>" "-p:ProfileDir=<profile folder>"
cd ../mario-native
dotnet build -c Release "-p:GameDir=<game folder>" "-p:ProfileDir=<profile folder>"
```

The results are `plugin/bin/store/BowserMod.dll` and `mario-native/bin/store/SucoDeUva.Mario.dll`. With the same compiler, game version and libraries they come out identical to the ones in the packages:

| File | SHA-256 |
|---|---|
| `BowserMod.dll` | `deebce057e5a94e9c66314c18b5bc42b8d757f64e79e54b6788cf81bff2bd4e5` |
| `SucoDeUva.Mario.dll` | `d71e6208709d7419474248ff8b7bba4c38c406f3ba378802e324d34081c38fea` |
| `sm64.dll` | `44125381daa89926d41f9e3f65ac519990ca9d67e4571a1e987e52c2e6c2d79b` |

## Where the content comes from

- Made for this mod: most of the moons and interiors, several of the monsters and items. Many textures and props are from Poly Haven (CC0).
- Fan content that uses models, sounds or data of other games: Super Mario 64, The Legend of Zelda: Ocarina of Time, Resident Evil 4, Dark Souls III, Persona 3 Reload, Umamusume. These belong to their owners. The project is free and not connected with them.
- Code and part of the art and music were made with the help of AI tools. The mod was tested in multiplayer.

Some comments in the code are in Portuguese.
