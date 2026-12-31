# Contributing

This page is for people who want to change Konekeba or build it themselves. To use it, follow the [README](README.md).

## What you need

- Windows 10/11 (64-bit) with .NET Framework 4, which is part of Windows
- Unity 2022.3.62f3 with Windows build support (Mono)
- Git
- Python 3 (tested with 3.12), no extra packages except for `Tools/StanceBake`

## Folders

| Folder | Content |
|---|---|
| `Packages/Studio` | The main package. `Runtime/Core` doesn't use Unity objects, `Runtime/Unity` runs in Play, `Editor` is the Control Panel |
| `Packages/Studio.VrmProbe` | VRM 0.x support. Only compiled when UniVRM is installed |
| `Tools/FaceWorker` | The program that runs MediaPipe |
| `Tools/OutputWindow` | The window that OBS captures |
| `Tools/Package` | Builds the unitypackage |
| `Tools/StanceBake` | Made the data of the standing poses. You only need it to make them again, with `numpy` for Python and the packages `@gltf-transform/core`, `@gltf-transform/extensions` and `meshoptimizer` for Node.js |

This repository holds packages, not a Unity project. Keep your project, models and builds outside of it.

## Open it in Unity

1. Create a project with Unity 2022.3.62f3 and the **3D (Built-In Render Pipeline)** template, then close it.
2. In its `Packages/manifest.json`, add the registry, the packages and `testables`. Replace `<repo>` with the path of this repository, written with `/`.

   ```json
   {
     "testables": ["com.kiri487.konekeba"],
     "scopedRegistries": [
       { "name": "Keijiro", "url": "https://registry.npmjs.com", "scopes": ["jp.keijiro"] }
     ],
     "dependencies": {
       "com.kiri487.konekeba": "file:<repo>/Packages/Studio",
       "jp.keijiro.klak.spout": "2.0.6",
       "com.unity.test-framework": "1.4.6"
     }
   }
   ```

   Keep the other entries under `dependencies`. If one is already there, change its version.

3. For VRM, also add these, and add `com.kiri487.konekeba.vrm` to `testables`:

   ```json
   "com.kiri487.konekeba.vrm": "file:<repo>/Packages/Studio.VrmProbe",
   "com.vrmc.gltf": "https://github.com/vrm-c/UniVRM.git?path=/Packages/UniGLTF#v0.131.4",
   "com.vrmc.univrm": "https://github.com/vrm-c/UniVRM.git?path=/Packages/VRM#v0.131.4"
   ```

4. Put the tracking program and the output window into the project. Run these in PowerShell from this repository. The first one downloads MediaPipe and its models and checks their hashes.

   ```powershell
   python Tools/FaceWorker/prepare.py ../Builds/A1 <project> --pose --hand
   powershell -ExecutionPolicy Bypass -File Tools/OutputWindow/build.ps1 -Install <project>
   ```

   If Unity isn't found, pass its path with `-Unity <Unity.exe>`.

## Tests

Open **Window → General → Test Runner** and run EditMode and PlayMode. Tests don't open your camera or microphone.

Two PlayMode tests press real keys for the whole computer, so they are skipped. Leave them off unless you change hotkeys.

Use made-up data in tests. Don't add models, recordings or anything that identifies a person.

## Build the unitypackage

```powershell
powershell -ExecutionPolicy Bypass -File Tools/OutputWindow/build.ps1
python Tools/Package/build.py ../Builds/Package
```

Commit your changes first. The second step stops at files in `Packages` that are not committed and when the files of the output window differ from `Tools/Package/player.txt`, so that nothing private gets into the package.

The result is `../Builds/Package/Konekeba-<version>.unitypackage`, with the hash of every file in `Konekeba.files.txt`. Keep the folder `../Builds`, because the second step looks for the output window in `../Builds/OutputWindow`.

To check it, import it into a new empty project. The Control Panel should open without errors in the Console.

## Rules

- Start commit messages and pull request titles with `feat:`, `fix:`, `docs:` or `chore:`, for example `fix: keep the output window open`.
- The main package must compile without the VRChat SDK, UniVRM and lilToon.
- Never change the user's models, materials or import settings.
- The camera and microphone only turn on when the user asks for it.
- Interface text comes in Traditional Chinese, English and Japanese. Add all three in `Runtime/Core/Words.Table.cs`.
- New third-party files need an entry in `Packages/Studio/ThirdPartyNotices.txt`.
