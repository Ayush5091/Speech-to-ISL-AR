# Speech to ISL AR

A Unity project that turns spoken phrases into Indian Sign Language (ISL) animations. An avatar signs in augmented reality on Android, with a separate mixed-reality showcase scene for Meta Quest 3.

![Unity Editor showing the ISL avatar and Android AR scene hierarchy](Docs/Media/android-ar-unity.png)

*Android AR scene in the Unity Editor.*

## Features

| Feature | Android phone | Meta Quest 3 |
| --- | --- | --- |
| Speech input | Android system or on-device speech service | Bundled offline English recognition |
| Multilingual processing | English, plus Hindi and Kannada with compatible recognition and ML Kit models | Hindi and Kannada recognition depends on headset speech-service availability |
| Avatar placement | AR scene and placement controls | Automatic placement beside one visible conversation partner, with controller adjustments |
| Sign playback | Word animations and alphabet fingerspelling | Same lexicon and playback pipeline |

## How it works

```mermaid
flowchart LR
    A[Microphone] --> B[Speech recognition]
    B --> C[English text]
    B --> D[Hindi or Kannada text]
    D --> E[ML Kit translation]
    E --> C
    C --> F[Rule-based gloss generation]
    F --> G[Sign lexicon and fingerspelling]
    G --> H[AR avatar playback]
```

1. The app captures microphone input and obtains a transcript.
2. Hindi or Kannada transcripts can pass through ML Kit for translation into English when the required models are available.
3. A rule-based text processor converts English into ISL-oriented glosses. The lexicon resolves glosses to animation clips, with fingerspelling for supported letters when a word clip is missing.
4. The avatar plays the resolved clips. On Quest, a visible person's detected feet are projected onto the calibrated floor plane so the avatar can appear beside them when speech is recognized.

Quest bundles offline English recognition. Hindi and Kannada speech recognition depend on the platform speech service and available language packs. The gloss rules and animation vocabulary cover a limited set of phrases.

## Open and run

```bash
git clone https://github.com/Ayush5091/Speech-to-ISL-AR.git
```

- Install **Unity 6000.3.10f1** through Unity Hub with **Android Build Support**, including the Android SDK, NDK, and OpenJDK.
- Clone this repository, open its root in Unity Hub, and let Unity import assets and resolve packages.
- **Android phone:** Open `Assets/Scenes/SampleScene.unity`. If the project is configured for Quest, use **Tools → ISL → Quest → Restore Phone XR** and check that ARCore is selected for Android before building.
- **Quest 3:** Use **Tools → ISL → Quest → Build Showcase APK**. The build uses `Assets/Scenes/QuestShowcase.unity` and writes to `Builds/Quest/`. On the headset, grant the requested permissions and face one person with their head and feet in view. Press **Y** to open or recenter the adjustment panel. Aim and press the right trigger to select a button, or hold the right grip to move the panel.

### Quest demo

1. Calibrate the headset floor and launch the app in passthrough.
2. Face a standing conversation partner with their head and feet in view. Start with a short English phrase such as “Hello” or “Thank you.”
3. Watch the avatar appear and sign beside the person. The detector estimates distance by intersecting the feet ray with the floor plane, then places the avatar about 65 cm to the side.
4. Press **Y** if you need the adjustment panel. Point at a button until it highlights and pull the **right trigger**. Hold **right grip** to move the panel.

The microphone captures the room audio. Placement uses the visible person and does not identify the speaker when several people are present.

## Repository contents

The repository includes both Unity scenes, project settings, package manifests, runtime code, Android bridge code, the avatar and animation assets, bundled models, and automated tests. Unity generates its import cache and build output locally. Authoring references, local reports, and APKs are kept outside the published project.

## Source map

| Path | Contents |
| --- | --- |
| [Assets/ISL/Scripts](Assets/ISL/Scripts) | Speech input, translation, gloss generation, lexicon, and avatar playback |
| [Assets/ISL/Quest](Assets/ISL/Quest) | Person detection and Quest build tooling |
| [Assets/Plugins/Android](Assets/Plugins/Android) | Android speech and ML Kit integration |
| [Assets/ISL/Tests](Assets/ISL/Tests) | Unity EditMode and PlayMode tests |

Run the tests from Unity's **Test Runner**. They exercise software behavior including gloss generation, sign lookup, and simulated Quest placement and selection. Camera, microphone, floor calibration, and controller behavior should also be checked on the target device.

Model notices are available with the [offline speech assets](Assets/StreamingAssets/ISLSpeech) and the [Quest detection model](Assets/ISL/Quest/Models).

## Contributors

- Ayush Narayan
- K Gaurav Ganesh Shetty
