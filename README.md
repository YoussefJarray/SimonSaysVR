<p align="center">
  <img src="Docs/logo.png" alt="Simon Says VR" width="100%">
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Unity-6000.0%2B-000?logo=unity&logoColor=white" alt="Unity 6000.0+">
  <img src="https://img.shields.io/badge/Platform-Meta%20Quest%20%7C%20Standalone%20VR-231F20?logo=meta&logoColor=white" alt="Platform">
  <img src="https://img.shields.io/badge/XR-OpenXR%20%7C%20Meta%20XR-1C1C1C?logo=openxr&logoColor=white" alt="XR">
  <img src="https://img.shields.io/badge/License-MIT-green" alt="MIT License">
</p>

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Overview

**Simon Says VR** is a VR memory game inspired by the classic *Simon Says*. A wall of TVs shows a sequence of hand gestures. The player watches it, then repeats the same gestures in the same order with their own hands. There are no controllers: input comes entirely from hand tracking through **OpenXR** and **Meta XR Hands**.

Gestures are classified by a convolutional neural network (CNN) running as an ONNX model inside Unity. If the player makes a mistake or runs out of time, an executioner NPC walks in and shoots them. The game-over screen shows the score, rounds survived and time survived. Any button press, or a thumbs-up gesture, restarts the game.

## Table of Contents

- [Screenshots](#screenshots)
- [Game Modes](#game-modes)
- [Features](#features)
- [Gestures](#gestures)
- [How Recognition Works](#how-recognition-works)
- [Difficulty and Scoring](#difficulty-and-scoring)
- [Architecture](#architecture)
- [Getting Started](#getting-started)
- [Configuration](#configuration)
- [Known Issues](#known-issues)
- [License](#license)
- [Credits](#credits)

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Screenshots

| | | |
|:-:|:-:|:-:|
| <img src="Docs/screenshot_tvs.jpg" width="100%"> | <img src="Docs/screenshot_executioner.jpg" width="100%"> | <img src="Docs/screenshot_room.jpg" width="100%"> |
| TV wall: timer, gesture, state, score, time survived | Executioner NPC | The room |

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Game Modes

| Mode | Description |
|------|-------------|
| **Classic** | Watch the sequence, then repeat it. Rounds get longer. One mistake ends the game. |
| **Survival** | Three lives and endless rounds. The recall time shrinks every round, from 30 s down to 5 s. A mistake costs one life, and the game ends at zero lives. |

## Features

| Feature | Description |
|---------|-------------|
| Full hand tracking | 21-joint, MediaPipe-compatible gesture recognition using an ONNX model |
| Five TV screens | Timer, gesture, state, score and time survived, each on its own Render Texture |
| Gesture-driven menu | Palm selects, thumb and index cycle, fist goes back |
| Dynamic difficulty | Classic: 30 s to 15 s over 8 rounds. Survival: 30 s to 5 s, decreasing each round |
| Scoring | Base points plus a time bonus (faster answers score more) |
| Executioner NPC | Generic-rig hitman with idle, walk, turn and shoot states, including a rotation fix for the baked animation |
| Post-process game over | Red vignette and color filter through a URP Volume |
| Ambiance system | Layered music and stings per round state: normal, low time, win, fail, game over |
| Instant replay | Scene reload on any key press or a thumbs-up gesture |
| Editor preview | Scrub the executioner's full sequence in Edit Mode and rotate the shoot direction live |

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Gestures

The model recognizes 10 classes, defined in `gesture_model_mine_classes.txt` in the same order as the ONNX model output.

| Image | Class | Description | Menu action |
|:-----:|-------|-------------|-------------|
| <img src="Docs/palm.png" width="70"> | `palm` | Open hand | Select / confirm |
| <img src="Docs/L.png" width="70"> | `l` | L shape (thumb and index) | None |
| <img src="Docs/fist.png" width="70"> | `fist` | Closed fist | Back / cancel |
| <img src="Docs/fist.png" width="70"> | `fist_moved` | Fist with motion | None |
| <img src="Docs/thumbs.png" width="70"> | `thumb` | Thumbs up | Cycle up / replay |
| <img src="Docs/index.png" width="70"> | `index` | Pointing | Cycle down |
| <img src="Docs/ok.png" width="70"> | `ok` | OK sign | None |
| <img src="Docs/palm.png" width="70"> | `palm_moved` | Palm with motion | None |
| <img src="Docs/C.png" width="70"> | `c` | C shape | None |
| <img src="Docs/down.png" width="70"> | `down` | Palm down | None |

The two `_moved` classes are the same pose as `fist` and `palm` with the hand moving, so they reuse those images.

## How Recognition Works

<p align="center"><img src="Docs/pipeline.png" width="100%" alt="Pipeline from hand tracking to round manager"></p>

1. The headset's hand tracking (Meta XR Hands) provides the hand joints.
2. The joints are mapped onto MediaPipe's 21 landmarks, in MediaPipe's order.
3. The ONNX model runs through Inference Engine and outputs scores for the 10 classes.
4. `GestureRecognizer.CurrentGesture` holds the top class, and `GestureRoundManager` compares it with the current step of the sequence.

**Model.** The class set comes from the LeapGestRecog dataset (20,000 infrared images, 10 people, 10 gestures), on which the CNN was first trained. Infrared images from a Leap Motion sensor look very different from what a webcam or headset sees, so for the game the model was fine-tuned on MediaPipe landmarks from webcam data (21 points, each with x, y and z) instead of pixels. Landmarks do not depend on lighting, skin tone or background.

**Joint mapping.** The headset reports more joints than MediaPipe does. The model expects MediaPipe's 21 in MediaPipe's order, so headset joints are mapped onto them. This mapping has not been calibrated yet (see [Known Issues](#known-issues)).

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Difficulty and Scoring

<p align="center"><img src="Docs/difficulty.png" width="80%" alt="Classic mode recall time per round"></p>

Score per round is the base score plus a time bonus: the earlier the player finishes, the more bonus they keep. Timings and scoring are tunable (see [Configuration](#configuration)).

## Architecture

<p align="center"><img src="Docs/architecture.png" width="100%" alt="Architecture diagram"></p>

- **Input:** Unity Input System (`Keyboard.current`, `Mouse.current`) and `GestureRecognizer.CurrentGesture`
- **Rendering:** URP. Screen-Space-Camera canvases render to Render Textures, which are applied to the TV MeshRenderer materials.

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Getting Started

### Prerequisites

- Unity 6000.0 LTS or newer
- Meta XR Core SDK and OpenXR packages
- Inference Engine (for ONNX) or Sentis
- TextMeshPro, Input System and URP

### Setup

1. Clone the repository and open it in Unity 6000.0 or newer:

   ```bash
   git clone https://github.com/<your-username>/<repository>.git
   ```

2. Go to **Project Settings > XR Plug-in Management > OpenXR** and enable:
   - Meta Quest Support (Android)
   - Hand Tracking Subsystem (Standalone and Android)
3. Open `Assets/Scenes/MainScene.unity`.
4. In the `RoundManager` Inspector, assign:
   - **Model Asset:** `gesture_model_mine.onnx`
   - **Classes File:** `gesture_model_mine_classes.txt`
   - The five TV MeshRenderers (Timer, Gesture, State, Score, TimeSurvived)
   - The Post Process Volume (Global, with ColorAdjustments and Vignette)
   - The Ambiance AudioSource and its clips
5. Build and run on a Quest, or press Play in the Editor with an XR device connected.

## Configuration

| To change | Edit |
|-----------|------|
| Gestures | `gesture_model_mine_classes.txt`, then retrain the ONNX model |
| Classic round timing | `GestureRoundManager.recallTimeStart` and `recallTimeEnd` |
| Survival timing | `survivalInitialTime`, `survivalTimeDecreasePerRound`, `survivalMinTime` |
| Survival lives | `survivalStartingLives` |
| Scoring | `baseScorePerRound`, `timeBonusMultiplier` |
| Executioner model | Replace the `NpcExecutioner` prefab and its animations |
| TV layout | Assign different MeshRenderers in the Inspector |
| Post-process look | Edit the Global Volume profile (ColorAdjustments, Vignette) |

<p align="center"><img src="Docs/divider.png" width="100%" alt=""></p>

## Known Issues

- [ ] Hand tracking requires a real device; the Editor fallback is limited.
- [ ] The gesture model was trained on MediaPipe webcam data, so the XR Hands joint mapping may need calibration.
- [ ] Multiplayer and a leaderboard are not implemented.
- [ ] VisionOS and PICO ports are not done.

## License

Released under the MIT License.

## Credits

- **Unity:** engine, XR Hands, Inference Engine
- **Meta:** OpenXR hand tracking, XR Interaction Toolkit
- **ONNX Runtime / Sentis:** model inference
- **LeapGestRecog dataset (Kaggle):** gesture classes
- **Community:** gesture model training data, TV mesh assets
