# TouchMeScum

> **Adults only (18+).** This is a mod for *Virtual Succubus*, an adult game. The repository holds only code and non-explicit screenshots. Don't download it if you're under 18 or adult content isn't legal where you live.

A BepInEx mod that lets you touch the character with your VR hands, and has her react to it.

**VR only.** Both plugins switch themselves off in a NO VR launch (`-novr`), or when VSVRMod2 is running without a headset.

## Features

- **Hand contact.** Your VR hands collide with her body. She notices where you touch her and reacts with her face, voice and body.
- **Slaps.** A fast swing counts as a slap: she flinches, the controller vibrates, and a fading red handprint shows where you hit.
- **Grabbing.** Hold **grip** to grab and hold on. Soft-body physics follow your hand and settle back when you let go. Pull the **trigger** to squeeze harder.
- **Fingertip touch.** Pull the **trigger** without grip to touch with a fingertip, for finer interactions such as touching her lips.
- **She takes your hand.** Now and then she takes your hand and guides it.
- **Feelings.** Gentle touching pleases her. Rough handling annoys her. It shows in her expression, her mood and small reactions, like glancing at your hand, giggling when tickled, or pushing your hand away. Good touching can earn back some Favor.
- **Permission.** In a session she only lets you touch her after you buy permission in **Request Favors → Roleplay**. Touching her beyond what you paid for counts as an offence, and enough offences earn a punishment.
- **Touch scenes.** New reward tasks where she comes close and holds a pose for you, with the game's own ASMR sounds. Each one is a kink in **Contract → Kinks**, so you can turn off the ones you don't want.
- **Settings.** Everything is adjustable in the game's **Options → Mods** tab (added by the mod) or in `BepInEx\config\touch.cfg`.

<p>
<img src="docs/images/face-slap.jpg" width="380" alt="Her face reacting to a slap from your hand">
<img src="docs/images/favors.jpg" width="420" alt="Touch permission rows in Request Favors → Roleplay">
</p>

## Requirements

- *Virtual Succubus* (PC) with **BepInEx 6** (Unity Mono build) installed
- **VSVRMod2** (the VR mod for the game) and a VR headset with motion controllers

## Install

1. Download the zip from [Releases](../../releases).
2. Copy what's inside the zip's `BepInEx` folder into the game's `BepInEx` folder:
   - `plugins\Touch.dll`, `plugins\TouchHands.glb`, `plugins\ModelShaders.dll`
   - `config\ModelShaders\modelshaders.bundle`
3. Start the game in VR.

**Back up your save first** (`SaveFile.es3`). Touch adds its permission rows and contract kinks to the game's menus, and turns on the touch-scene kinks in your save once.

**Model Shaders** puts a cel shader on the character. The handprints and touch marks are drawn by these shaders, so they only show while Model Shaders' `Look` setting isn't `Off`. Press `]` in game to cycle through the looks, including the game's own shaders (`Off`).

## Build from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) (for its C# compiler) and a game folder with BepInEx and VSVRMod2 installed.

```powershell
powershell -File Touch\build.ps1 -GameDir "D:\Games\Virtual Succubus" -Install
powershell -File ModelShaders\build.ps1 -GameDir "D:\Games\Virtual Succubus" -PluginOnly -Install
```

Compiling the shader bundle (`ModelShaders\build.ps1` without `-PluginOnly`) also needs a Unity **2022.3** editor. Otherwise, use the prebuilt `modelshaders.bundle` from the release.

## License

The code is under the [MIT License](LICENSE). The hand model (`Touch/TouchHands.glb`) is CC BY 4.0; see [CREDITS.md](CREDITS.md).
