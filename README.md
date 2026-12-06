# TouchMeScum

**18+ only.** A BepInEx mod for the VR game *Virtual Succubus*: touch her with your VR hands, and she reacts.

**VR only.** Both plugins switch themselves off in a NO VR launch (`-novr`), or when VSVRMod2 is running without a headset.

## What it does

- **Slaps:** swing a hand into her fast enough and it's a slap. Her chest bounces, the controller vibrates, she flinches and makes a face, and a red handprint fades in.
- **Grabs:** hold **grip** with your palm on her to grab her chest, butt, thighs, hips, feet, crotch, or a handful of hair (neck holding is optional). Pull and her breasts follow your hand, then bounce back when you let go. Squeeze harder with the trigger.
- **Fingers:** pull the **trigger** (without grip) with a fingertip at her pussy, anus or mouth. Her lips part around your finger. In her mouth, grip to hook a corner or her lower lip and stretch it. Pull too hard and she bites.
- **Feelings:** gentle touching pleases her; rough squeezes, long holds and slaps annoy her. It shows on her face, in her mood, and in small reactions (she glances at your hand, giggles when you tickle her feet or neck, swats your hand away). Good touching can earn back some Favor.
- **Permission:** in a session she only lets you touch her if you paid for it in **Request Favors → Roleplay**: *Touch Me* (100), *Hands-on* (300) or *Intimate* (500). Touching her beyond that counts as an offence, and enough offences earn a punishment. During the "keep your hands off" punishment, any touching is an offence.
- **Touch scenes:** new reward tasks where she comes close and holds a pose for you (breasts, smother, bend over, bouncy, butt, squat), with the game's own ASMR sounds. Buy a **Grope sesh** (200) in Request Favors → Roleplay and every task in that session is a touch scene, including hands-on versions of the worship tasks.
- **Contract kinks:** each touch scene is a kink in **Contract → Kinks**, so you can turn off the ones you don't want.
- **She takes your hand** now and then, and guides it somewhere.

All settings are in the game's **Options → Mods** tab (added by Touch) and in `BepInEx\config\touch.cfg`.

## Requirements

- *Virtual Succubus* (PC) with **BepInEx 6** (Unity Mono build) installed
- **VSVRMod2** (the VR mod for the game) and a VR headset with motion controllers

## Install

1. Download the zip from [Releases](../../releases).
2. Copy what's inside the zip's `BepInEx` folder into the game's `BepInEx` folder:
   - `plugins\Touch.dll`, `plugins\TouchHands.glb`, `plugins\ModelShaders.dll`
   - `config\ModelShaders\modelshaders.bundle`
3. Start the game in VR.

**Back up your save first** (`SaveFile.es3`). Touch adds its permission rows and contract kinks to the game's menus, and ticks the touch-scene kinks in your save once.

**Model Shaders** puts a cel shader on the character. Touch's handprints, finger dents and slap ripples are drawn by these shaders, so they only show while Model Shaders' `Look` setting isn't `Off`. Press `]` in game to cycle through the looks, including the game's own shaders (`Off`).

## Build from source

You need the [.NET SDK](https://dotnet.microsoft.com/download) (for its C# compiler) and a game folder with BepInEx and VSVRMod2 installed.

```powershell
powershell -File Touch\build.ps1 -GameDir "D:\Games\Virtual Succubus" -Install
powershell -File ModelShaders\build.ps1 -GameDir "D:\Games\Virtual Succubus" -PluginOnly -Install
```

Compiling the shader bundle (`ModelShaders\build.ps1` without `-PluginOnly`) also needs a Unity **2022.3** editor. Otherwise, use the prebuilt `modelshaders.bundle` from the release.

## Credits

See [CREDITS.md](CREDITS.md).
