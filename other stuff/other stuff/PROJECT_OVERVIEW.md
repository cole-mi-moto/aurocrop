# AuroCrop — Complete Project Deep Dive

## What It Is

AuroCrop is an **AI-powered digital agronomist** built specifically for **Ugandan tomato farmers**. It lets a farmer point a device at their tomato plants and get instant analysis: Is the tomato ripe or unripe? What's its health status? How many days of shelf life remain? What should the farmer do next?

The system runs across **three platforms**: a Python ML backend, a WebXR browser-based AR app, and a native Meta Quest 3 VR application.

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                        USER INTERFACES                              │
│                                                                     │
│  ┌─────────────┐   ┌──────────────────┐   ┌─────────────────────┐  │
│  │ Web Demo    │   │ WebXR AR         │   │ Quest 3 VR App      │  │
│  │ (React)     │   │ (A-Frame)        │   │ (Unity C#)          │  │
│  │ Desktop     │   │ Quest Browser    │   │ Native APK          │  │
│  └──────┬──────┘   └────────┬─────────┘   └──────────┬──────────┘  │
│         │                   │                         │             │
│         │    HTTP POST /predict (multipart JPEG)      │             │
│         └───────────────────┼─────────────────────────┘             │
│                             │                                       │
│                    ┌────────▼────────┐                              │
│                    │  LocalTunnel    │  (HTTPS tunnel to laptop)    │
│                    └────────┬────────┘                              │
│                             │                                       │
├─────────────────────────────┼───────────────────────────────────────┤
│                     BACKEND │                                       │
│                    ┌────────▼────────┐                              │
│                    │  FastAPI Server │  (api.py, port 8001)         │
│                    │  + Static Files │                              │
│                    └────────┬────────┘                              │
│                             │                                       │
│              ┌──────────────┼──────────────┐                       │
│              │              │              │                        │
│     ┌────────▼───────┐ ┌───▼────────┐ ┌───▼──────────┐            │
│     │ Stage 1:       │ │ Stage 2:   │ │ Response     │            │
│     │ Plant/Tomato   │ │ Ripeness   │ │ Generation   │            │
│     │ Detection      │ │ Classifier │ │ (JSON)       │            │
│     │ (ImageNet      │ │ (Custom    │ │              │            │
│     │  ResNet18)     │ │  ResNet18) │ │              │            │
│     └────────────────┘ └────────────┘ └──────────────┘            │
│                                                                     │
└─────────────────────────────────────────────────────────────────────┘
```

---

## Component 1: Machine Learning Pipeline

### Model Training — `train_model.py`

The project uses **transfer learning** with PyTorch's ResNet18 architecture:

1. **Base model**: ResNet18 pretrained on ImageNet (1000-class general object recognition)
2. **Modification**: The final fully-connected layer is replaced with a 2-output layer (`ripe` / `unripe`)
3. **Training data**: Images organized in `data/train/ripe/`, `data/train/unripe/`, `data/val/ripe/`, `data/val/unripe/`
4. **Hyperparameters**: Adam optimizer, lr=0.001, CrossEntropyLoss, batch size 16, 5 epochs
5. **Output**: `tomato_model.pth` (~44 MB)

The training is intentionally lightweight — 5 epochs of fine-tuning on a binary classification task. The ImageNet pretrained features already understand visual patterns; the fine-tuning just teaches the model to distinguish ripe vs unripe tomatoes specifically.

### Inference Pipeline — `api.py`

The prediction happens in **two stages**:

**Stage 1 — "Is this even a plant?"**

- Uses a **separate** ResNet18 with full ImageNet weights (1000 classes)
- Gets the top-5 predicted classes
- Checks if any match against curated keyword lists:
  - `TOMATO_KEYWORDS`: `["tomato"]`
  - `PLANT_KEYWORDS`: 26 terms like `"plant"`, `"leaf"`, `"flower"`, `"vine"`, `"greenhouse"`, `"vegetable"`, `"fruit"`, `"corn"`, `"strawberry"`, etc.
- **Forgiving approach**: If ImageNet detects *any* plant-like object, it proceeds to Stage 2 anyway. This is deliberate — ImageNet often can't distinguish between similar plant leaves, so the system gives the ripeness model a chance.

**Stage 2 — "Ripe or unripe?"**

- Runs the custom-trained `tomato_model.pth`
- Preprocesses image to 224x224, normalizes with ImageNet stats
- Softmax over 2 classes → confidence percentage
- Winner determines `ripenessLabel`

**Response generation** builds a comprehensive JSON object with agronomic advice:

- `shelfLifeDays`: 4 (ripe) or 10 (unripe)
- `bestByProduct`: `"fresh_market"` (ripe) or `"tomato_sauce"` (unripe)
- `recommendations`: Contextual farming advice (e.g., "Harvest within 1-2 days for optimal freshness" or "Allow 5-7 more days on the vine before harvesting")
- `harvestReady`: boolean based on ripeness
- `developmentStage`: `"ripening"` or `"fruiting"`

---

## Component 2: FastAPI Backend — `api.py`

### Dual-purpose server

The backend serves both the ML API and hosts the HTML files as static assets:

- **`GET /`** — Health check endpoint (returns `{"status": "ok"}`)
- **`POST /predict`** — Accepts multipart form data with a `file` field (JPEG image), returns the full analysis JSON
- **Static files** — Mounts the current directory at `/`, so `aurocrop-ar.html` and `aurocrop-demo-working.html` are served directly

### CORS configuration

Wide-open CORS (`allow_origins=["*"]`) is enabled because the server needs to accept requests from:

- Local browser tabs (different origins)
- Quest browser (via LocalTunnel URL)
- Unity app (via HTTP client)

### Device handling

Automatically detects CUDA GPU and uses it for inference if available, otherwise falls back to CPU.

---

## Component 3: Web Demo — `aurocrop-demo-working.html`

A **React 18** single-page application (loaded via CDN + Babel for in-browser JSX transpilation, no build step required).

**Purpose**: Desktop/mobile testing interface for the API.

**UI layout**:

- Dark theme with animated background blobs (lime green gradients)
- Drag-and-drop image upload with preview
- "Analyze" button triggers `POST /predict`
- Results dashboard shows:
  - Plant/tomato detection validation
  - Development stage with visual indicators
  - Health status with color coding
  - Harvest readiness + shelf life
  - Product use recommendations (Fresh Market, Tomato Sauce, etc.)
  - Numbered recommendations list
  - Pest/disease alerts

**Note**: The demo currently shows a "Demo Mode" label, suggesting some placeholder behavior may be present.

---

## Component 4: WebXR AR App — `aurocrop-ar.html`

An **A-Frame** (WebXR) application designed for the Quest browser with passthrough AR.

**How it works**:

1. Opens in Quest browser with passthrough enabled
2. Creates a 3D scene overlaid on the real world
3. Controller laser pointers aim at the environment
4. Trigger pull captures the camera feed via `navigator.mediaDevices.getUserMedia()`
5. Image is drawn to a hidden canvas, cropped, encoded to JPEG
6. Sent to `/predict` endpoint
7. Results appear as a floating 3D panel in the user's space

**Key elements**:

- Scan box (green rectangle with corner brackets) follows controller aim
- Laser pointers from controllers
- 3D results board with: Stage, Health, Confidence, Shelf Life, Recommendations
- Close button (red X) to dismiss
- Manual upload fallback for desktop testing

---

## Component 5: Unity Quest 3 VR App — `AuroCropQuest/`

The most complex component. A native Android APK built with Unity 2022.3 LTS targeting Meta Quest 2/3/Pro/3S headsets.

### Script Architecture

**5 runtime scripts** + **3 editor scripts** form the app:

#### `AuroCropManager.cs` — Orchestrator

The central controller that wires everything together:

- **Startup**: Shows splash screen → tests backend connection → hides splash → enters scan mode
- **Every frame**: Reads controller positions via `OVRInput` → calculates aim points 1m ahead of each controller → updates scan box positions → checks for trigger input
- **On trigger**: Applies haptic vibration → tells `CameraCapture` to grab a frame → waits for result → shows results or error
- **Input mapping**:
  - Right/Left index trigger → capture and analyze
  - B/Y button → dismiss panel (also cancels stuck analysis)
  - Any trigger during splash → dismiss splash early
- **Failsafes**: 3-second cooldown between scans, 45-second auto-reset if analysis gets stuck
- **Anchor resolution**: Continuously retries finding `RightHandAnchor` / `LeftHandAnchor` from the OVRCameraRig hierarchy (they may initialize late)

#### `CameraCapture.cs` — Image Capture

Captures the passthrough camera feed and crops it to the scan box region:

- **Primary method**: `PassthroughCameraAccess` from Meta XR SDK — gets the actual passthrough camera texture
- **Fallback method**: Renders `Camera.main` to a RenderTexture (gets whatever Unity's camera sees)
- **Smart cropping**: Projects the 3D scan box corners onto the 2D camera image using `WorldToViewportPoint()`, extracts just that region
- **Fallback cropping**: Center-crops 50% of the image if projection math fails
- **Output**: JPEG at quality 85, resolution 1280x960
- Fires `OnPreviewReady` event so UIManager can show the cropped image while waiting for AI results

#### `APIClient.cs` — Network Communication

Handles HTTP communication with the backend:

- Sends JPEG bytes as multipart form data via `UnityWebRequest.Post()`
- Adds `Bypass-Tunnel-Reminder: true` header for LocalTunnel compatibility
- 30-second HTTP timeout
- JSON parsing with `JsonUtility` + regex fallback for the `recommendations[]` array (Unity's JSON parser struggles with string arrays)
- `TestConnection()` method hits the root `/` endpoint for health check
- Default URL: `https://aurocrop-backend-10123.loca.lt/predict`

#### `UIManager.cs` — All Visual UI

Everything the user sees in VR:

**Scan Boxes** (inner class `ScanBoxRenderer`):

- Two independent green rectangle outlines (one per hand) built from `LineRenderer` components
- Corner L-brackets with breathing pulse animation (sine wave)
- Crosshair (horizontal + vertical lines) at center
- Center dot at aim point
- All face the camera for proper 3D projection

**Laser Pointers**:

- Green `LineRenderer` from controller to scan box
- Fades from bright to dim via RGB dimming (NOT alpha, because alpha < 1 would cause passthrough bleed-through)

**Splash Screen** (immersive welcome):

- Separate world-space Canvas (1m x 0.7m in world space)
- Dark background with green accent border
- "AUROCROP" title + "AI-Powered Digital Agronomist" subtitle
- Three instruction cards: AIM → SCAN → ANALYZE
- Backend connection status indicator
- Ambient floating green particles (`ParticleSystem`)
- Animated fade-in with scale (ease-out cubic curve)

**Results Panel**:

- World-space Canvas (0.8m x 0.6m)
- Fields: Title, Stage, Health, Confidence, Shelf Life, Recommendations, Summary
- Color-coded stage indicator (green=ripe, amber=unripe, red=error)
- Positioned 1.5m in front of user, slightly below eye level

**Preview Quad**:

- Shows the actual cropped image sent to the AI
- Positioned beside the results panel
- "Analyzing..." overlay with animated dots while waiting

**Critical rendering fix**: All materials and colors use **alpha = 1.0**. The Quest 3 passthrough compositor uses the alpha channel to decide what's visible — alpha=0 shows passthrough, alpha=1 shows rendered content. Materials use `ZTest Always` + `ZWrite On` + render queue 3100 to render above passthrough.

#### `PredictResult.cs` — Data Model

Serializable C# class that mirrors the API JSON response. Also includes `PredictResultRaw` for `JsonUtility` deserialization (which can't handle string arrays directly).

### Editor Build Scripts

#### `SceneBuilder.cs` — Programmatic Scene Construction

Builds the entire Unity scene via code (no manual drag-and-drop required):

- Creates `OVRCameraRig` with passthrough configuration (Floor Level tracking, passthrough Required, Insight Passthrough enabled)
- Adds `OVRPassthroughLayer` as Underlay
- Configures camera for transparent background (`Color(0,0,0,0)`)
- Instantiates `OVRControllerPrefab` under each hand anchor for controller model visualization
- Creates the full results Canvas with all text fields and wires references
- Saves scene to `Assets/Scenes/AuroCropMain.unity`

#### `ProjectSetup.cs` — Project Configuration

Automates Unity project settings:

- Switches to Android platform
- Sets package name `com.aurocrop.questapp`, min API 29, IL2CPP, ARM64
- Enables OpenXR loader for Meta Quest
- Imports TextMeshPro essentials

#### `BuildScript.cs` — APK Build

CLI-callable script that produces the final APK at `Builds/AuroCrop.apk`.

### Android Manifest — `AndroidManifest.xml`

- VR category: `com.oculus.intent.category.VR`
- Supported devices: Quest 2, Quest Pro, Quest 3, Quest 3S
- Permissions: `INTERNET`, `ACCESS_NETWORK_STATE`, `HEADSET_CAMERA` (for passthrough)
- Horizon OS SDK: min 60, target 85

### Dependencies — `manifest.json`

- **Meta XR SDK v85.0.0**: core, interaction, MR Utility Kit
- **OpenXR 1.16.1**: Modern XR loader (replaces legacy Oculus plugin)
- **AR Core 6.4.1**: For passthrough capabilities
- **Input System 1.19.0**: New Unity input handling

---

## Component 6: Deployment Infrastructure

### LocalTunnel — Network Bridge

Since the Quest headset can't directly reach `localhost` on your laptop, **LocalTunnel** creates a public HTTPS URL that tunnels to your local FastAPI server:

```
Quest headset → https://aurocrop-backend-10123.loca.lt → your laptop:8001
```

### HTTPS Server — `https_server.py`

A minimal Python HTTPS wrapper using self-signed certificates (`cert.pem` + `key.pem`). Required because WebXR camera access demands HTTPS.

### Automated Setup — `setup_project.ps1`

PowerShell script that automates the entire Unity project setup:

1. Finds Unity 2022.3 LTS installation
2. Creates project
3. Installs packages
4. Runs `ProjectSetup.Configure`
5. Runs `SceneBuilder.BuildScene`
6. Runs `BuildScript.Build`
7. Outputs `AuroCrop.apk`

---

## Complete Data Flow (Quest 3 App)

```
 1. User launches AuroCrop.apk on Quest 3
 2. Passthrough activates — user sees their real room
 3. Splash screen fades in with instructions + floating particles
 4. Backend connection test runs in parallel
 5. After 6 seconds (or trigger press), splash dismisses
 6. Green scan boxes appear on both controllers, tracking aim 1m ahead
 7. Laser pointers draw from controller to scan box

 8. User aims at a tomato plant and pulls trigger
 9. Haptic buzz on triggering controller (0.15s)
10. "Analyzing..." panel appears in front of user
11. PassthroughCameraAccess captures passthrough frame (1280x960)
12. Frame is cropped to the scan box region using 3D-to-2D projection
13. Cropped image shown as preview quad (user sees what's being analyzed)
14. Image encoded to JPEG (quality 85)
15. JPEG sent via HTTP POST to /predict endpoint

16. Backend receives image
17. Stage 1: ImageNet ResNet18 checks if it's a plant
18. Stage 2: Custom ResNet18 classifies ripe vs unripe
19. JSON response generated with full agronomic analysis
20. Response sent back to Quest app

21. JSON parsed into PredictResult object
22. Double haptic pulse on both controllers (success feedback)
23. Results panel populates with: ripeness, stage, health, confidence,
    shelf life, recommendations, summary
24. Preview quad repositions beside results panel
25. User reads results, presses B/Y to dismiss
26. Scan boxes reappear, ready for next analysis
```

---

## File Structure

```
e:/aurocrop/
├── api.py                          # FastAPI ML backend server
├── train_model.py                  # PyTorch model training script
├── tomato_model.pth                # Trained ripeness model (~44 MB)
├── requirements.txt                # Python dependencies
├── test_api.py                     # API test client (port 8001)
├── test.py                         # API test client (port 8000)
├── https_server.py                 # SSL wrapper for HTTPS serving
├── cert.pem                        # Self-signed SSL certificate
├── key.pem                         # SSL private key
├── aurocrop-ar.html                # WebXR AR interface (A-Frame)
├── aurocrop-demo-working.html      # Web demo interface (React)
├── README-WebXR.md                 # WebXR deployment guide
├── .gitignore                      # Version control exclusions
│
├── AuroCropQuest/                  # Unity 2022.3 LTS project
│   ├── Assets/
│   │   ├── Scripts/
│   │   │   ├── AuroCropManager.cs  # Main orchestrator
│   │   │   ├── CameraCapture.cs    # Passthrough frame capture
│   │   │   ├── APIClient.cs        # HTTP backend communication
│   │   │   ├── UIManager.cs        # All in-world UI rendering
│   │   │   └── PredictResult.cs    # API response data model
│   │   ├── Editor/
│   │   │   ├── SceneBuilder.cs     # Programmatic scene construction
│   │   │   ├── ProjectSetup.cs     # Automated project configuration
│   │   │   └── BuildScript.cs      # APK build automation
│   │   ├── Plugins/Android/
│   │   │   └── AndroidManifest.xml # Android/Quest permissions & config
│   │   ├── Scenes/
│   │   │   └── AuroCropMain.unity  # Main scene (generated)
│   │   └── Oculus/                 # Meta XR SDK configuration
│   ├── Packages/
│   │   └── manifest.json           # Unity package dependencies
│   └── ProjectSettings/            # Unity project settings
│
├── unity-quest-app/                # Setup helpers
│   ├── SETUP_GUIDE.md              # Manual setup instructions
│   └── setup_project.ps1           # Automated PowerShell setup
│
├── Data/                           # Training/validation data
├── Riped and Unriped Tomato Dataset/  # Source dataset
└── venv/                           # Python virtual environment
```

---

## What's in `.gitignore`

Excludes from version control:

- **Python**: `venv/`, `__pycache__/`, `*.egg-info/`
- **ML models**: `*.pth`, `*.pt`, `*.onnx` (too large for git)
- **Certificates**: `cert.pem`, `key.pem`, `*.crt` (secrets)
- **Datasets**: `Data/`, `Riped and Unriped Tomato Dataset/`
- **Unity build artifacts**: `Library/`, `Temp/`, `Logs/`, `Builds/`, `*.apk`
- **OS files**: `.DS_Store`, `Thumbs.db`
- **Logs**: `*.log`, `api_tunnel.log`

---

## API Response Schema

```json
{
  "isPlant": true,
  "isTomato": true,
  "developmentStage": "ripening",
  "harvestReady": true,
  "healthStatus": "healthy",
  "shelfLifeDays": 4,
  "bestByProduct": "fresh_market",
  "recommendations": [
    "Harvest within 1-2 days for optimal freshness",
    "Store at room temperature if selling within 2 days",
    "Refrigerate only if storage exceeds 3 days"
  ],
  "pestOrDisease": "none",
  "confidence": 92.3,
  "summary": "Ripe tomato detected with 92.3% confidence. Ready for harvest.",
  "ripenessLabel": "ripe"
}
```

---

## Current Limitations

1. **Binary classification only** — just ripe/unripe, no disease detection (the `pestOrDisease` field always returns `"none"`)
2. **Minimal training** — 5 epochs on ResNet18; accuracy could improve with more data/epochs
3. **No offline mode** — Quest app requires network connection to the backend
4. **Self-signed HTTPS** — browser warnings in WebXR mode
5. **Hardcoded API URL** — must be changed manually in Unity Inspector or code
6. **No result history** — each analysis is ephemeral
7. **Single crop support** — designed for tomatoes only (though the plant detection is generic)

---

## Key Technologies & Versions

| Component | Technology | Version |
|-----------|-----------|---------|
| ML Framework | PyTorch | 2.10.0 |
| Model Architecture | ResNet18 | ImageNet pretrained |
| Backend | FastAPI + Uvicorn | 0.135.1 / 0.41.0 |
| Image Processing | Pillow | 12.1.1 |
| Game Engine | Unity | 2022.3 LTS |
| XR SDK | Meta XR SDK | 85.0.0 |
| XR Loader | OpenXR | 1.16.1 |
| WebXR Framework | A-Frame | 1.5.0 |
| Web Frontend | React | 18 |
| Network Tunnel | LocalTunnel | latest |
| Target Devices | Meta Quest 2/3/Pro/3S | Horizon OS SDK 60-85 |
