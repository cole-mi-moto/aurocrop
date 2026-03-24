# ============================================================
# AuroCrop Quest 3 - Automated Project Setup
# ============================================================
# This script automates SETUP_GUIDE.md steps 1-16 via Unity CLI.
#
# Prerequisites:
#   - Unity 2022.3 LTS installed via Unity Hub
#   - Android Build Support module installed in Unity
#   - Android SDK/NDK configured
#
# Usage:
#   .\setup_project.ps1
#   .\setup_project.ps1 -UnityPath "C:\Program Files\Unity\Hub\Editor\2022.3.17f1\Editor\Unity.exe"
#   .\setup_project.ps1 -ProjectPath "D:\MyUnityProjects\AuroCropQuest"
#   .\setup_project.ps1 -SkipBuild   # Setup only, don't build APK
# ============================================================

param(
    [string]$UnityPath = "",
    [string]$ProjectPath = "",
    [switch]$SkipBuild,
    [switch]$Help
)

$ErrorActionPreference = "Stop"
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path

# ---------------------------------------------
# Help
# ---------------------------------------------
if ($Help) {
    Write-Host @"
AuroCrop Quest 3 - Automated Setup Script

USAGE:
  .\setup_project.ps1 [-UnityPath <path>] [-ProjectPath <path>] [-SkipBuild]

PARAMETERS:
  -UnityPath     Path to Unity.exe (auto-detected from Unity Hub if omitted)
  -ProjectPath   Where to create the Unity project (default: .\AuroCropQuest)
  -SkipBuild     Skip the APK build step
  -Help          Show this help

EXAMPLES:
  .\setup_project.ps1
  .\setup_project.ps1 -UnityPath "C:\Program Files\Unity\Hub\Editor\2022.3.17f1\Editor\Unity.exe"
  .\setup_project.ps1 -ProjectPath "D:\Projects\AuroCropQuest" -SkipBuild
"@
    exit 0
}

# ---------------------------------------------
# Auto-detect Unity Editor
# ---------------------------------------------
function Find-UnityEditor {
    $hubBase = "$env:ProgramFiles\Unity\Hub\Editor"
    if (Test-Path $hubBase) {
        $versions = Get-ChildItem $hubBase -Directory | Sort-Object Name -Descending
        foreach ($v in $versions) {
            $exe = Join-Path $v.FullName "Editor\Unity.exe"
            if (Test-Path $exe) {
                # Prefer 2022.3.x LTS
                if ($v.Name -match "^2022\.3") {
                    return $exe
                }
            }
        }
        # Fallback to newest version
        foreach ($v in $versions) {
            $exe = Join-Path $v.FullName "Editor\Unity.exe"
            if (Test-Path $exe) { return $exe }
        }
    }
    return $null
}

if (-not $UnityPath) {
    Write-Host "[Setup] Auto-detecting Unity Editor..." -ForegroundColor Cyan
    $UnityPath = Find-UnityEditor
    if (-not $UnityPath) {
        Write-Host "[Setup] ERROR: Unity Editor not found. Please specify -UnityPath." -ForegroundColor Red
        exit 1
    }
}

if (-not (Test-Path $UnityPath)) {
    Write-Host "[Setup] ERROR: Unity Editor not found at: $UnityPath" -ForegroundColor Red
    exit 1
}

Write-Host "[Setup] Using Unity: $UnityPath" -ForegroundColor Green

# ---------------------------------------------
# Set project path
# ---------------------------------------------
if (-not $ProjectPath) {
    $ProjectPath = Join-Path (Split-Path $ScriptDir) "AuroCropQuest"
}

$ProjectPath = [System.IO.Path]::GetFullPath($ProjectPath)
Write-Host "[Setup] Project path: $ProjectPath" -ForegroundColor Green

# ---------------------------------------------
# Helper: Run Unity in batchmode
# ---------------------------------------------
function Invoke-Unity {
    param(
        [string]$Description,
        [string[]]$Arguments
    )
    $logFile = Join-Path $ProjectPath "Logs\unity_$($Description -replace ' ','_').log"
    $allArgs = @("-batchmode", "-quit", "-projectPath", $ProjectPath, "-logFile", $logFile) + $Arguments

    Write-Host ""
    Write-Host "---------------------------------------------" -ForegroundColor DarkGray
    Write-Host "[Setup] $Description" -ForegroundColor Yellow
    Write-Host "[Setup] Log: $logFile" -ForegroundColor DarkGray
    Write-Host "---------------------------------------------" -ForegroundColor DarkGray

    $process = Start-Process -FilePath $UnityPath -ArgumentList $allArgs -Wait -PassThru -NoNewWindow
    
    if ($process.ExitCode -ne 0) {
        Write-Host "[Setup] WARNING: Unity exited with code $($process.ExitCode)" -ForegroundColor Red
        if (Test-Path $logFile) {
            Write-Host "[Setup] Last 20 lines of log:" -ForegroundColor Red
            Get-Content $logFile -Tail 20 | ForEach-Object { Write-Host "  $_" -ForegroundColor DarkRed }
        }
        
        # Some exit codes are OK (e.g. package resolution restarts)
        $response = Read-Host "Continue anyway? (y/n)"
        if ($response -ne "y") { exit 1 }
    }
    else {
        Write-Host "[Setup] Done: $Description" -ForegroundColor Green
    }
}

# =============================================
# PHASE 1: Create Project
# =============================================
Write-Host ""
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "  PHASE 1: CREATE UNITY PROJECT" -ForegroundColor Cyan
Write-Host "===============================================" -ForegroundColor Cyan

if (-not (Test-Path $ProjectPath)) {
    Write-Host "[Setup] Creating new Unity project..." -ForegroundColor Yellow
    $logFile = Join-Path $env:TEMP "unity_create_project.log"
    $createArgs = @("-batchmode", "-quit", "-createProject", $ProjectPath, "-logFile", $logFile)
    $process = Start-Process -FilePath $UnityPath -ArgumentList $createArgs -Wait -PassThru -NoNewWindow
    
    if ($process.ExitCode -ne 0) {
        Write-Host "[Setup] ERROR: Failed to create project. Check log: $logFile" -ForegroundColor Red
        exit 1
    }
    Write-Host "[Setup] Project created at $ProjectPath" -ForegroundColor Green
}
else {
    Write-Host "[Setup] Project already exists at $ProjectPath" -ForegroundColor DarkYellow
}

# =============================================
# PHASE 2: Copy Files
# =============================================
Write-Host ""
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "  PHASE 2: COPY FILES INTO PROJECT" -ForegroundColor Cyan
Write-Host "===============================================" -ForegroundColor Cyan

# Ensure directories exist
$dirs = @(
    (Join-Path $ProjectPath "Assets\Scripts"),
    (Join-Path $ProjectPath "Assets\Editor"),
    (Join-Path $ProjectPath "Assets\Plugins\Android"),
    (Join-Path $ProjectPath "Packages")
)
foreach ($dir in $dirs) {
    if (-not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        Write-Host "[Setup] Created: $dir" -ForegroundColor DarkGray
    }
}

# Copy game scripts
Write-Host "[Setup] Copying C# scripts..." -ForegroundColor Yellow
$scriptsSource = Join-Path $ScriptDir "Scripts"
if (Test-Path $scriptsSource) {
    Copy-Item "$scriptsSource\*" -Destination (Join-Path $ProjectPath "Assets\Scripts") -Force -Recurse
    Write-Host "[Setup] Scripts copied to Assets/Scripts/" -ForegroundColor Green
}
else {
    Write-Host "[Setup] WARNING: Scripts folder not found at $scriptsSource" -ForegroundColor Red
}

# Copy editor scripts
Write-Host "[Setup] Copying Editor scripts..." -ForegroundColor Yellow
$editorSource = Join-Path $ScriptDir "Editor"
if (Test-Path $editorSource) {
    Copy-Item "$editorSource\*" -Destination (Join-Path $ProjectPath "Assets\Editor") -Force -Recurse
    Write-Host "[Setup] Editor scripts copied to Assets/Editor/" -ForegroundColor Green
}
else {
    Write-Host "[Setup] WARNING: Editor folder not found at $editorSource" -ForegroundColor Red
}

# Copy AndroidManifest.xml
Write-Host "[Setup] Copying AndroidManifest.xml..." -ForegroundColor Yellow
$manifestSource = Join-Path $ScriptDir "Plugins\Android\AndroidManifest.xml"
if (Test-Path $manifestSource) {
    Copy-Item $manifestSource -Destination (Join-Path $ProjectPath "Assets\Plugins\Android\AndroidManifest.xml") -Force
    Write-Host "[Setup] AndroidManifest.xml copied." -ForegroundColor Green
}
else {
    Write-Host "[Setup] WARNING: AndroidManifest.xml not found at $manifestSource" -ForegroundColor Red
}

# Copy manifest.json (package dependencies)
Write-Host "[Setup] Copying package manifest..." -ForegroundColor Yellow
$pkgManifestSource = Join-Path $ScriptDir "Packages\manifest.json"
if (Test-Path $pkgManifestSource) {
    Copy-Item $pkgManifestSource -Destination (Join-Path $ProjectPath "Packages\manifest.json") -Force
    Write-Host "[Setup] Packages/manifest.json copied (Meta XR SDK + TMP)." -ForegroundColor Green
}
else {
    Write-Host "[Setup] WARNING: Packages/manifest.json not found at $pkgManifestSource" -ForegroundColor Red
}

# =============================================
# PHASE 3: Configure Project Settings
# =============================================
Write-Host ""
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "  PHASE 3: CONFIGURE PROJECT (via Unity CLI)" -ForegroundColor Cyan
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "[Setup] This step opens Unity, resolves packages, and configures settings."
Write-Host "[Setup] First run may take 5-15 minutes for package resolution." -ForegroundColor DarkYellow

Invoke-Unity -Description "Configure Project Settings" -Arguments @(
    "-executeMethod", "ProjectSetup.Configure",
    "-buildTarget", "Android"
)

# =============================================
# PHASE 4: Build Scene
# =============================================
Write-Host ""
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "  PHASE 4: BUILD SCENE (via Unity CLI)" -ForegroundColor Cyan
Write-Host "===============================================" -ForegroundColor Cyan

Invoke-Unity -Description "Build Scene" -Arguments @(
    "-executeMethod", "SceneBuilder.BuildScene",
    "-buildTarget", "Android"
)

# =============================================
# PHASE 5: Build APK (optional)
# =============================================
if (-not $SkipBuild) {
    Write-Host ""
    Write-Host "===============================================" -ForegroundColor Cyan
    Write-Host "  PHASE 5: BUILD APK" -ForegroundColor Cyan
    Write-Host "===============================================" -ForegroundColor Cyan

    Invoke-Unity -Description "Build APK" -Arguments @(
        "-executeMethod", "BuildScript.Build",
        "-buildTarget", "Android"
    )

    $apkPath = Join-Path $ProjectPath "Builds\AuroCrop.apk"
    if (Test-Path $apkPath) {
        $apkSize = [math]::Round((Get-Item $apkPath).Length / 1MB, 1)
        Write-Host ""
        Write-Host "===============================================" -ForegroundColor Green
        Write-Host "  BUILD COMPLETE - $apkSize MB" -ForegroundColor Green
        Write-Host "  APK: $apkPath" -ForegroundColor Green
        Write-Host "===============================================" -ForegroundColor Green

        # Offer to install via ADB
        Write-Host ""
        $install = Read-Host "Install APK to connected Quest 3 via ADB? (y/n)"
        if ($install -eq "y") {
            Write-Host "[Setup] Installing via ADB..." -ForegroundColor Yellow
            adb install -r $apkPath
            if ($LASTEXITCODE -eq 0) {
                Write-Host "[Setup] APK installed! Find it in Quest App Library -> Unknown Sources -> AuroCrop" -ForegroundColor Green
            }
            else {
                Write-Host "[Setup] ADB install failed. Make sure Quest 3 is connected with developer mode enabled." -ForegroundColor Red
            }
        }
    }
    else {
        Write-Host "[Setup] WARNING: APK not found at expected path." -ForegroundColor Red
    }
}
else {
    Write-Host ""
    Write-Host '[Setup] Skipping APK build (use -SkipBuild:$false to build).' -ForegroundColor DarkYellow
}

# =============================================
# Done
# =============================================
Write-Host ""
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host "  SETUP COMPLETE" -ForegroundColor Cyan
Write-Host "===============================================" -ForegroundColor Cyan
Write-Host ""
Write-Host "Next steps:" -ForegroundColor Yellow
Write-Host "  1. Open the project in Unity Hub to verify the scene"
Write-Host "  2. Select AuroCropManager -> set API URL in the APIClient component"
Write-Host "  3. Start your backend:  uvicorn api:app --reload --port 8001 --host 0.0.0.0"
Write-Host "  4. On Quest 3: App Library -> Unknown Sources -> AuroCrop"
Write-Host ""
