# Speech to ISL AR

A Unity project that turns spoken phrases into Indian Sign Language (ISL) animations. An avatar signs in augmented reality on Android, with a separate mixed-reality showcase scene for Meta Quest 3.

## How it works

1. The app captures microphone input and obtains a transcript.
2. Hindi or Kannada transcripts can pass through ML Kit for translation into English when the required models are available.
3. A rule-based text processor converts English into ISL-oriented glosses. The lexicon resolves glosses to animation clips, with fingerspelling for supported letters when a word clip is missing.
4. The avatar plays the resolved clips. On Quest, a visible person's detected feet are projected onto the calibrated floor plane so the avatar can appear beside them when speech is recognized.

Quest bundles offline English recognition. Hindi and Kannada speech recognition depend on the platform speech service and available language packs. The gloss rules and animation vocabulary cover a limited set of phrases.

## Open and run

- Install **Unity 6000.3.10f1** through Unity Hub with **Android Build Support**, including the Android SDK, NDK, and OpenJDK.
- Clone this repository, open its root in Unity Hub, and let Unity import assets and resolve packages.
- **Android phone:** Open `Assets/Scenes/SampleScene.unity`. If the project is configured for Quest, use **Tools → ISL → Quest → Restore Phone XR** and check that ARCore is selected for Android before building.
- **Quest 3:** Use **Tools → ISL → Quest → Build Showcase APK**. The build uses `Assets/Scenes/QuestShowcase.unity` and writes to `Builds/Quest/`. On the headset, grant the requested permissions and face one person with their head and feet in view. Press **Y** to open or recenter the adjustment panel. Aim and press the right trigger to select a button, or hold the right grip to move the panel.

## Source map

| Path | Contents |
| --- | --- |
| [Assets/ISL/Scripts](Assets/ISL/Scripts) | Speech input, translation, gloss generation, lexicon, and avatar playback |
| [Assets/ISL/Quest](Assets/ISL/Quest) | Person detection and Quest build tooling |
| [Assets/Plugins/Android](Assets/Plugins/Android) | Android speech and ML Kit integration |
| [Assets/ISL/Tests](Assets/ISL/Tests) | Unity EditMode and PlayMode tests |

Run the tests from Unity's **Test Runner**. They exercise software behavior including gloss generation, sign lookup, and simulated Quest placement and selection. Camera, microphone, floor calibration, and controller behavior should also be checked on the target device.

## Contributors

- Ayush Narayan
- K Gaurav Ganesh Shetty
