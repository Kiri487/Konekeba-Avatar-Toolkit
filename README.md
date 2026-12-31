# Konekeba Avatar Toolkit

English | [繁體中文](README.zh-TW.md) | [日本語](README.ja.md)

> The English and Japanese texts were translated with AI and may contain mistakes.

A free and open-source 3D avatar toolkit with real-time face, upper-body, and hand tracking using only a single webcam.

## Requirements

- Windows 10/11 (64-bit)
- A webcam
- [OBS](https://obsproject.com/)
- [Unity Hub](https://unity.com/download) and [**Unity 2022.3.62f3**](https://unity.com/releases/editor/whats-new/2022.3.62f3)
- A character model: a Unity Prefab or FBX (Humanoid rig), or a VRM 0.x file. Use the Prefab if there is one. VRM 1.x is not supported yet, so choose VRM 0.0 when exporting from VRoid Studio

## 1. Install

1. Download `Konekeba.unitypackage` from [Releases](https://github.com/Kiri487/Konekeba-Avatar-Toolkit/releases).
2. Create a new project with Unity 2022.3.62f3, using the **3D (Built-In Render Pipeline)** template.
3. In the menu **Assets → Import Package → Custom Package**, choose `Konekeba.unitypackage`, then press “Import”.
4. The Control Panel opens when it is done. If it doesn't, open it from the menu **Konekeba → Control Panel**.

## 2. Add your character

1. Install what your model needs. “Settings → Extra model support” has links to the official pages. Stop Play before you install anything.
   - **lilToon** (if the model uses lilToon materials): Download `jp.lilxyzw.liltoon-<version>.zip` from the [official GitHub](https://github.com/lilxyzw/lilToon/releases). Create a folder named `jp.lilxyzw.liltoon` in the `Packages` folder of the project, extract the contents of the zip into it, then return to Unity and wait for the import.
   - **UniVRM** (for VRM files): Download `UniVRM-<version>.unitypackage`, marked **VRM 0.x**, from the [official GitHub](https://github.com/vrm-c/UniVRM/releases). Import it the same way as Konekeba. Don't choose the file for VRM 1.0.
   - Tested with lilToon 1.9.0 and UniVRM 0.131.4. If another version doesn't work, use these.
2. Import the unitypackage of your model. Skip this step for a VRM file.
   - If the model only has an FBX, drag the FBX and its textures into the Project window. Select the FBX, set Animation Type to Humanoid under “Rig” in the Inspector, then press “Apply”.
3. Press “▶︎ Get started” at the top right of the Control Panel. It enters Play automatically. When you are done, press “■ Stop” in the same place.
4. Drag the Prefab, FBX or VRM file onto “＋ New character” in the “Closet” tab.

Characters and settings are saved automatically. Model files are not copied, so put a VRM file in a permanent folder first. It can no longer be loaded once it is moved or deleted.

## 3. Start tracking

1. In the “Live” tab, press “Scan”, then choose your camera and a mode.
2. Keep your face and both shoulders in view and press “Start tracking”. The first start can take a while.
3. Sit comfortably and press “Center pose”. The “Face only” mode doesn't need this step.

### Expression calibration and automatic expressions

1. Go to “Calibrate → Expression calibration”, choose “Quick (recommended)” and press “Calibrate”. Choose “Standard” instead for more accuracy.
2. In the “Faces” tab, press “＋ New expression”, then “＋ Add shape”, and choose the face shapes to change.
3. Press “Record” to unfold the settings, then “Record my face”, and make the expression when told to.

Your character then switches whenever you make the same expression. You can turn this off. If it triggers by mistake too often, press the gear and raise “Trigger level”. Recording only keeps values, never images.

If your character smiles too widely after calibration, or you want a different mouth shape, go to “Faces → Live expressions” and change “Amount” or choose another “Shape”.

### Lip sync with your voice (vowel detection)

1. Under “Sound” in the “Live” tab, press “Scan”, choose your microphone and press “Turn mic on”.
2. Go to “Calibrate → Voice lip sync calibration”, choose a language, press the button to calibrate its vowels and say them as shown. Without this, your voice only controls how far the mouth opens.
3. To change the shape of a single vowel, go to “Faces → Speaking → Vowel shapes” and choose a “Shape” or change the “Amount”.

## 4. Capture in OBS

1. In the “Live” tab, press “Start output”.
2. In OBS, add a “Game Capture” source, set the mode to “Capture specific window”, choose KonekebaOutput as the window and tick “Allow Transparency”.
3. Switch the framing with “Full body”, “Half body” and “Close-up”. Once you have chosen one, you can also drag or scroll in the output window to fine-tune it, then press “Save angle”. Press the gear beside it to rename them or add up to five more.

Don't press “■ Stop” while you stream. When you step away, press “Hide character” at the top right, and press the button again to show the character when you are back. Hiding the character does not turn off the microphone.

## Other features

| Tab | Features |
|---|---|
| Closet | Switch characters and outfits, add clothes, place hair and props, turn them on and off, prevent clipping, adjust the shape of the body and objects, change colors and materials, adjust physics |
| Faces | Adjust live expressions, automatic blinking, closing the eyes when you are away, jelly eyes and the mouth while speaking. Switch expressions by hand, with hotkeys, or automatically from your own face |
| Motion | Range and smoothing of the head and arms, breathing, standing and sitting poses, importing FBX motions |
| Calibrate | Calibrate expressions, gaze and voice lip sync |
| Settings | Language, extra model support |

### Adjust physics

In “Closet → Physics”, you can adjust how hair, animal ears, tails and skirts sway. Each outfit keeps its own settings. To move hair with your hands, turn on “Hands can touch”.

- Prefabs and VRM files keep the physics settings of the model's author. The movement may differ slightly from other apps.
- Parts without physics settings, including those of an FBX, are filled in from their bone names and marked “Auto” or “Partly auto”. If the result doesn't look right, turn off “Fill in missing physics”.
- These settings only affect the picture on stream. They are not exported with the outfit.

## FAQ

| Problem | What to do |
|---|---|
| The Prefab is pink, or “Closet” says a material “can't be displayed” | A shader is missing, usually lilToon. See “2. Add your character” |
| The character is still pink after installing lilToon | Check that `package.json` is directly inside `Packages/jp.lilxyzw.liltoon`, not in another folder within it |
| VRM files still don't work after installing UniVRM | Check that you downloaded the file for VRM 0.x, and use the tested version |
| Nothing happens when you drag in a model | Press “▶︎ Get started” first |
| A message says the model isn't set to Humanoid | Set the rig as described in “2. Add your character”, then drag the model in again |
| An FBX has wrong colors or materials | Use the Prefab if there is one, or change the materials in “Closet → Materials” |
| The Control Panel says that the tracking or output program can't be installed | Press “■ Stop” and close the output window, then press “Try again” next to the message. If a program goes missing later, go to “Settings” and press “Check and repair programs” |
| Tracking doesn't start, or there is no camera picture | Close other programs that use the camera, such as Discord, browsers and the “Video Capture Device” in OBS. If it still fails, plug the camera in again, or stop tracking, press the gear beside the camera in “Live”, and turn on “Use device default” |
| OBS shows nothing | Check that the Control Panel says “Output On”, then choose the window again. If it says “No window”, press “Show output window” |
| OBS shows the character of another project | Don't output from several projects at the same time. Stop the output of the other project |
| The character freezes while you choose a file | This is normal. It continues when you close the file window |

## Update and remove

- **Update**: Press “■ Stop”, close the output window and import the new unitypackage. Your characters and settings are kept. We recommend backing up `UserSettings/StudioFace` first.
- **Remove**: Close Unity and delete `com.kiri487.konekeba`, `com.kiri487.konekeba.vrm` and `jp.keijiro.klak.spout` from the `Packages` folder of the project.
  - The tracking and output programs take about 110 MB. Also delete `StudioFace/bin`, `StudioOutput` and `StudioPrograms.txt` in `UserSettings`.
  - Your characters and settings are in `UserSettings/StudioFace`. To keep them, don't delete the whole folder.
  - Preview scenes and `Konekeba Images`, the pictures you imported to change materials, may remain in `Assets`. Delete them if you no longer need them.

## Privacy

Camera and microphone data is processed only on your computer. It is never uploaded.

## Development

To change the code, run the tests or build the package yourself, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

Released under the [MIT License](LICENSE). Third-party components have [their own terms](Packages/Studio/ThirdPartyNotices.txt). Follow the terms of the creators of your models, clothes and motions.

The output window contains Unity's runtime files, which are not under the MIT License. Section C of the terms above covers their use.

## Author

Developed by [Kiri487](https://kiri487.github.io/), with AI assistance for the code and the translations.

[Buy me some cat food :3](https://ko-fi.com/kiri487_xxx)
