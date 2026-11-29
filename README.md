# Augmented Reality Marker Tracking with ArUco and Unity

A camera-based augmented reality prototype that uses ArUco markers to track physical objects and control their corresponding virtual models in Unity. The system combines Python, OpenCV, UDP communication and Unity to provide real-time marker tracking, virtual object movement and a marker-controlled visual clipping plane.

## Overview

This project implements a marker-based tracking system using a webcam and ArUco markers.

Python and OpenCV are responsible for image acquisition, marker detection and pose estimation. The estimated pose data is transmitted to Unity through UDP, where virtual models are updated according to the corresponding marker positions and orientations.

The system also includes a marker-controlled clipping plane, allowing a visual cutting effect to be applied to virtual objects.

## Features

- **ArUco Marker Detection:** Detects ArUco markers using OpenCV.
- **Pose Estimation:** Estimates marker position and orientation using camera images and `solvePnP`.
- **Real-Time Communication:** Transmits tracking data from Python to Unity via UDP.
- **Multi-Marker Tracking:** Supports multiple markers mapped to different virtual objects.
- **Tabletop-Constrained Movement:** Virtual objects are moved along the X and Z axes while their Y position remains fixed.
- **Rotation Tracking:** Updates virtual object orientation based on marker rotation.
- **Automatic Visibility Management:** Virtual objects are hidden when their corresponding markers are no longer detected.
- **Marker-Controlled Clipping:** Uses a dedicated marker to control a visual clipping plane in Unity.

## System Architecture

The system consists of three main components:

1. **Camera and Python/OpenCV:** Captures camera images, detects ArUco markers and estimates their poses.
2. **UDP Communication:** Transfers marker tracking data from Python to Unity.
3. **Unity Application:** Receives tracking data, maps markers to virtual models and updates their positions, rotations and visibility. A dedicated marker controls the visual clipping effect.

```mermaid
flowchart TD
    A[Webcam] --> B[Python and OpenCV]
    B --> C[ArUco Detection]
    C --> D[Pose Estimation]
    D --> E[UDP Transmission]
    E --> F[Unity UDP Receiver]
    F --> G[Marker Model Mapping]
    G --> H[Virtual Object Tracking]
    F --> I[Clipping Plane Control]
```

## Technologies

| Technology | Purpose |
|---|---|
| Python | Image processing and marker tracking |
| OpenCV | ArUco detection and pose estimation |
| NumPy | Matrix and numerical operations |
| UDP | Communication between Python and Unity |
| Unity | Virtual object tracking and visualization |
| C# | Unity tracking and control logic |

## Requirements

### Hardware

- A webcam or compatible camera
- ArUco markers
- A computer capable of running Unity

### Software

- Unity 6000.3.24f1
- Python or the packaged tracking executable
- OpenCV 5.0.0
- NumPy
- Newtonsoft.Json for Unity

## Marker Configuration

The project uses the `DICT_5X5_50` ArUco dictionary.

The marker size used for pose estimation is:

- **Marker size:** 9.7 cm (0.097 m)
- **Dictionary:** `DICT_5X5_50`
- **UDP port:** `5005`
- **UDP destination:** `127.0.0.1`

Marker ID `1` is reserved for controlling the clipping plane. Other configured marker IDs are associated with virtual models in Unity.

## How to Use

### 1. Open the Unity Project

Clone or download this repository and open it using Unity 6000.3.24f1.

```bash
git clone https://github.com/hugohangwu-cell/RA_Marker.git
```

Open the project through Unity Hub.

### 2. Configure the Unity Scene

Configure the `UDPReceiver` component in the Unity scene.

The system requires the following elements to be configured:

- Virtual models associated with their corresponding marker IDs.
- The main camera.
- The clipping plane visual.
- The clipping camera.
- The `Cuttable` layer and the appropriate camera settings for the clipping effect.
- Additional camera configuration if the secondary clipping view is used.

The marker-to-model mapping, position offsets and rotation offsets can be adjusted according to the scene and virtual model configuration.

### 3. Configure the Python Tracking Program

The Python tracking program is configured to use:

- Camera index: `0`
- ArUco dictionary: `DICT_5X5_50`
- Marker size: `0.097` metres
- UDP port: `5005`

If camera calibration parameters are available, the program can load them from `calib.npz`.

The calibration file should contain the camera matrix (`K`) and distortion coefficients (`dist`).

Without calibration parameters, the program can use an approximate camera matrix for pose estimation.

### 4. Start the Tracking System

When the Unity application starts, the tracking executable is launched by the Unity application if it is configured and available in the `StreamingAssets` directory.

The Python program captures images from the camera, detects markers, estimates their poses and sends the tracking data to Unity through UDP.

Unity processes the received data and updates the corresponding virtual objects.

## Movement and Coordinate Mapping

The virtual object tracking system uses a reference pose to calculate relative marker rotation.

Translation is mapped to the Unity tabletop plane:

- X-axis: Horizontal movement.
- Z-axis: Depth movement.
- Y-axis: Fixed height.

The normal virtual objects are therefore constrained to tabletop movement, even if the physical marker is moved vertically.

The clipping plane marker is handled separately and can control its position and orientation in three-dimensional space.

## Visual Clipping

A dedicated ArUco marker controls the clipping plane.

The marker pose is used to calculate the clipping plane position and normal direction. Unity uses an oblique projection matrix to implement the visual clipping effect through a dedicated camera.

This approach modifies the camera projection rather than permanently modifying the mesh geometry.

## Limitations

- Tracking accuracy depends on camera conditions, marker visibility and pose estimation quality.
- The default camera matrix is approximate when no calibration file is provided.
- Virtual object translation is intentionally restricted to a tabletop plane.
- Initial marker placement may affect the reference position and orientation. For more consistent results, markers should ideally be initialized while placed on the tabletop.
- UDP communication does not guarantee packet delivery.
- The clipping effect depends on the Unity camera and scene configuration.

## Project Structure

```text
RA_Marker/
├── Assets/
├── Packages/
├── ProjectSettings/
├── .gitattributes
├── .gitignore
└── .vsconfig
```

The Python tracking program and its configuration files may need to be placed in the appropriate Unity `StreamingAssets` directory depending on the project setup.

## Future Improvements

- Improve camera calibration and tracking accuracy.
- Add more robust initialization and recalibration procedures.
- Improve marker tracking stability under changing lighting conditions.
- Optimize the communication and tracking pipeline.
- Extend the clipping system and virtual object interaction capabilities.

## Author

Developed as part of an augmented reality project.

## License

No license has been specified yet.
