# Mecha Depot Looter Shooter — Handoff (Design + Avatar/Voice Adapter)

This chat produced the design for a post-apocalyptic mecha-depot looter shooter prototype in Unity, plus one C# adapter script for Meta avatars and voice.

- Full chat export (one Markdown file, public, no login): https://drive.google.com/file/d/188xSx40w2ukdObuxjbhHBLKMATppnEyi/view
- Drive folder with the export, README and script: https://drive.google.com/drive/folders/1peRU3wtbNmF0Z5zfSkzQj-l0kaZloO35
- Adapter script: [Assets/Scripts/Platform/PlayerPlatformAdapter.cs](Assets/Scripts/Platform/PlayerPlatformAdapter.cs)

## What is here

- **Design only** in the export: raid loop, on-foot vs mecha rules, map layout in simple shapes, multiplayer rules, modes, location/server switching, voice plan, build order.
- **Prototype code**: `PlayerPlatformAdapter.cs` — one `MonoBehaviour` that shows a blue capsule, tries to load the logged-in Meta avatar (third-person, full body) when `META_AVATARS_SDK` is defined, hides the capsule only on a loaded event, and keeps the capsule with an on-screen reason on any failure or timeout (default 30 s). Voice goes through `IVoiceBackend` with a stub; no voice SDK is wired yet.

No story names. All plain words.

## Build / test the adapter

1. Copy `Assets/Scripts/Platform/PlayerPlatformAdapter.cs` into a Unity 6 project (Unity 6000.0.66f2 or newer for Meta Avatars SDK 40.0.1).
2. Install Meta Avatars SDK 40.0.1 and import its samples. Add `Samples~/Common/Prefabs/AvatarSdkManager/Recommended/AvatarSdkManagerStyle2Meta.prefab` to the scene.
3. Scene: camera + light; put the adapter on an empty object at ground level and aim the camera at it.
4. Put the PC app ID into `Meta Pc App Id` (or Meta > Platform > Edit Settings, "Oculus Rift" field). Enable avatars in Data Use Checkup. Sign in to the Meta/Oculus desktop app.
5. Add `META_AVATARS_SDK` to Project Settings > Player > Scripting Define Symbols. Build a Windows desktop player and run it. Read the overlay.
6. To test the fallback: remove the define (or untick `Try Meta Avatar`) and rebuild. The capsule must stay.

## Status

- Compiles against stand-in Unity/Meta types with and without `META_AVATARS_SDK` (0 errors).
- Meta calls were checked against the real Avatars SDK 40.0.1 and Platform SDK 69.0.0 package source.
- The real flat-screen desktop load was NOT run. There is no Unity project or editor in this workspace. Run the test on a PC with Unity.
- Voice backend (Vivox for voice chat, or Meta Voice SDK/Wit.ai for voice commands) is not wired yet. The user has not said which one "voice sdk" means.
