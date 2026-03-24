# AuroCrop Quest 3 — Unity Setup Guide (SPEED RUN)
# =============================================
# Time estimate: ~1.5 hours from start to APK on headset
# Prerequisite: Unity 2022.3 LTS already installed on this PC

# ============================================================
# PHASE 1: CREATE PROJECT & INSTALL META SDK (20 min)
# ============================================================

## Step 1: Create New Unity Project
1. Open Unity Hub → "New Project"
2. Template: **3D (URP)** or **3D Core** — either works
3. Project name: `AuroCropQuest`
4. Click **Create project**

## Step 2: Switch to Android Platform
1. `File → Build Settings`
2. Select **Android** in the platform list
3. Click **Switch Platform** (wait for reimport)
4. Leave this window open for now

## Step 3: Install Meta XR SDK
1. `Window → Package Manager`
2. Click the **+** button (top-left) → **Add package by name**
3. Add these packages ONE AT A TIME (wait for each to finish):
   ```
   com.meta.xr.sdk.all
   ```
   - If that doesn't work (version issue), add these individually:
   ```
   com.meta.xr.sdk.core
   com.meta.xr.sdk.interaction
   com.meta.xr.sdk.platform
   ```
4. When prompted to restart the editor or enable backends, click **Yes**

## Step 4: Install TextMeshPro (if not already)
1. In Package Manager, search for **TextMeshPro**
2. If not installed, click **Install**
3. When prompted to **Import TMP Essential Resources**, click **Import**

## Step 5: Configure XR Plugin
1. `Edit → Project Settings → XR Plug-in Management`
2. Click the **Android tab** (robot icon)
3. Check ✅ **Oculus** (or **Meta Quest** depending on SDK version)
4. Under `XR Plug-in Management → Oculus` (sub-item):
   - Target Devices: check **Quest 3**

## Step 6: Configure Android Player Settings
1. `Edit → Project Settings → Player` → click the **Android tab**
2. Under **Other Settings**:
   - Minimum API Level: **Android 10.0 (API level 29)**  ← IMPORTANT
   - Target API Level: **Automatic (highest installed)**
   - Scripting Backend: **IL2CPP**
   - Target Architectures: check **ARM64** only (uncheck ARMv7)
   - Package Name: `com.aurocrop.questapp`
3. Under **Resolution and Presentation**:
   - Default Orientation: **Landscape Left**


# ============================================================
# PHASE 2: COPY FILES INTO PROJECT (5 min)
# ============================================================

## Step 7: Copy the C# Scripts
1. In your Unity project folder, find `Assets/`
2. Create folder: `Assets/Scripts/`
3. Copy ALL files from the `Scripts/` folder of this package into `Assets/Scripts/`:
   - `AuroCropManager.cs`
   - `APIClient.cs`
   - `CameraCapture.cs`
   - `UIManager.cs`
   - `PredictResult.cs`

## Step 8: Copy the Android Manifest
1. Create folder: `Assets/Plugins/Android/`
2. Copy `Plugins/Android/AndroidManifest.xml` into `Assets/Plugins/Android/`

> After copying, switch back to Unity. It will compile the scripts (watch the bottom spinner).
> If you see errors about `OVRInput` not found, that means Meta XR SDK didn't install — go back to Step 3.


# ============================================================
# PHASE 3: BUILD THE SCENE (30 min)
# ============================================================

## Step 9: Set Up the XR Camera Rig
1. In your scene, **DELETE** the default `Main Camera` and `Directional Light`
2. In the Project panel, search for `OVRCameraRig` prefab
3. Drag `OVRCameraRig` into the scene Hierarchy
4. Select the `OVRCameraRig` in the Hierarchy:
   - In the Inspector, find the **OVR Manager** component
   - Set **Tracking Origin Type** → `Floor Level`
   - Check ✅ **Passthrough Support** → set to `Required`
   - Check ✅ **Insight Passthrough** → `Enabled`

## Step 10: Add Passthrough Layer
1. Select `OVRCameraRig` in the hierarchy
2. Click **Add Component** → search for `OVR Passthrough Layer`
3. Configure it:
   - **Placement**: `Underlay`
   - **Projection Surface**: leave as `Reconstructed` (default)
4. On the `OVRCameraRig`, find the camera under 
   `TrackingSpace → CenterEyeAnchor` 
5. Select `CenterEyeAnchor`:
   - Set **Clear Flags** → `Solid Color`
   - Set **Background** → `black with alpha = 0` (RGBA: 0, 0, 0, 0)

## Step 11: Create the Manager GameObject
1. In Hierarchy: `Right-click → Create Empty`
2. Rename it to `AuroCropManager`
3. Add these components (click Add Component for each):
   - `AuroCropManager` (script)
   - `APIClient` (script)
   - `CameraCapture` (script)

## Step 12: Create the Results UI Panel
1. In Hierarchy: `Right-click → UI → Canvas`
2. Select the Canvas, in Inspector:
   - **Render Mode**: `World Space`
   - **Width**: `800`, **Height**: `600`
   - **Scale**: `0.001, 0.001, 0.001` (so it's 0.8m × 0.6m in world)
   - Set **Position**: `0, 1.5, 2` (temporarily in front of you)
3. Under the Canvas, create the UI structure:

### Create the Results Panel:
   a. Right-click Canvas → `UI → Panel`
      - Rename to `ResultsPanel`
      - Image color: `(31, 41, 55, 230)` — dark semi-transparent
   
   b. Right-click ResultsPanel → `UI → Text - TextMeshPro` — rename to `TitleText`
      - Text: "AI Analysis Complete!"
      - Font Size: 36
      - Color: `#84CC16` (lime green)
      - Alignment: Center
      - Anchor/position near the top of the panel
   
   c. Create 5 more `Text - TextMeshPro` objects under ResultsPanel:
      - `StageText` — "Stage: ..." — Font Size 28, white, left-aligned
      - `HealthText` — "Health: ..." — Font Size 28, white, left-aligned
      - `ConfidenceText` — "Confidence: ..." — Font Size 24, gray, right-aligned
      - `ShelfLifeText` — "Shelf Life: ..." — Font Size 24, gray, right-aligned
      - `RecommendText` — Font Size 22, light gray, center — multi-line area at bottom

   d. Right-click ResultsPanel → `UI → Image` — rename to `StageIndicator`
      - Small rectangle or circle at top to show ripe/unripe color
      - Size: 20x20

4. ALSO create a `StatusText` TMP text **outside** ResultsPanel but still under Canvas
   - This is the top status bar ("Ready", "Analyzing...", etc.)
   - Position it at the very top of the canvas

### Create the UIManager:
5. Create an empty child of Canvas, rename to `UIController`
6. Add the `UIManager` script component to it
7. **WIRE UP ALL REFERENCES**: Drag and drop each text/panel into the corresponding slot on UIManager:
   - `Results Canvas` → the Canvas
   - `Results Panel` → ResultsPanel
   - `Status Text` → StatusText
   - `Title Text` → TitleText
   - `Stage Text` → StageText
   - `Health Text` → HealthText
   - `Confidence Text` → ConfidenceText
   - `Shelf Life Text` → ShelfLifeText
   - `Recommend Text` → RecommendText
   - `Stage Indicator` → StageIndicator

## Step 13: Wire Up the Manager
1. Select the `AuroCropManager` GameObject
2. Drag these into the Inspector slots:
   - `Camera Capture` → drag itself (it's on the same object)
   - `API Client` → drag itself
   - `UI Manager` → drag the `UIController` object from the Canvas

## Step 14: Configure the API URL ⚠️ IMPORTANT
1. Select the `AuroCropManager` GameObject
2. Find the **API Client** component in Inspector
3. Set **API URL** to your backend URL:
   - If using LocalTunnel: `https://aurocrop-backend-10123.loca.lt/predict`
   - If on same network: `http://<LAPTOP_IP>:8001/predict`
4. Check ✅ **Using Local Tunnel** if applicable


# ============================================================
# PHASE 4: BUILD & DEPLOY (15 min)
# ============================================================

## Step 15: Enable Developer Mode on Quest 3
1. On your phone, open the **Meta Quest app**
2. Go to `Settings → (your headset) → Developer Mode → ON`
3. Connect Quest 3 to the PC via USB-C cable
4. Put on headset — click **Allow** when it asks about USB debugging

## Step 16: Build the APK
1. `File → Build Settings`
2. Click **Add Open Scenes** (add your scene)
3. Platform should be **Android** (from Step 2)
4. Check ✅ **Run Device**: should show your Quest 3
5. Click **Build and Run**
6. Save the APK as `AuroCrop.apk`
7. Wait for build to complete and auto-install

## Step 17: If Build And Run doesn't auto-install
1. Open a terminal/command prompt
2. Run:
   ```
   adb install -r AuroCrop.apk
   ```
3. On the Quest, find the app in:
   `App Library → Unknown Sources → AuroCrop`


# ============================================================
# PHASE 5: RUNNING THE FULL SYSTEM
# ============================================================

## On the laptop (where the AI model lives):
```powershell
# Terminal 1: Start the AI backend
cd d:\P\aurocrop\aurocrop
.\venv\Scripts\activate
uvicorn api:app --reload --port 8001 --host 0.0.0.0

# Terminal 2: Start LocalTunnel (if needed)
npx -y localtunnel --port 8001 --subdomain aurocrop-backend-10123
```

## On the Quest 3:
1. Launch **AuroCrop** from Unknown Sources
2. You'll see the passthrough real world through the headset
3. **Pull the trigger** on your controller while looking at a tomato plant
4. The app captures a photo → sends to your API → displays the results panel
5. Press **B** or **Y** button to dismiss the results panel


# ============================================================
# TROUBLESHOOTING
# ============================================================

## "Cannot reach backend" on startup
- Verify the API URL in the APIClient Inspector matches your actual running backend
- If using LocalTunnel, make sure Terminal 2 is running and shows the URL
- If on local network, use `http://<laptop-ip>:8001/predict` (not localhost!)

## "Camera permission denied"
- On Quest: Settings → Apps → AuroCrop → Permissions → Camera → Allow
- Rebuild with the AndroidManifest.xml in place

## OVRInput / OVRCameraRig not found (compile errors)
- The Meta XR SDK is not installed. Go back to Step 3
- Make sure you're on the Android platform (Step 2)

## Black screen / no passthrough
- Make sure CenterEyeAnchor camera background is (0,0,0,0) — fully transparent black
- Make sure OVRPassthroughLayer is set to Underlay
- Make sure Passthrough is enabled in OVRManager

## Build fails with "Gradle error"
- Project Settings → Player → Publishing Settings → Custom Gradle Template → check
- Make sure Minimum API Level is 29+
