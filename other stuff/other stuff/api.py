import torchvision
from torchvision.models import ResNet18_Weights
import io
import torch
import torch.nn as nn
from PIL import Image
from fastapi import FastAPI, File, UploadFile
from fastapi.middleware.cors import CORSMiddleware
from torchvision import transforms, models

app = FastAPI()

# Allow your frontend to call the API (CORS)
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],  # Allow Quest app, LocalTunnel, and local network
    allow_methods=["*"],
    allow_headers=["*"],
)

# IMPORTANT: ImageFolder sorts class names alphabetically.
# Since your folders are: ripe, unripe -> classes will be ["ripe", "unripe"]
CLASSES = ["ripe", "unripe"]

device = torch.device("cuda" if torch.cuda.is_available() else "cpu")

# ---- GENERAL IMAGE DETECTOR (ImageNet) ----
detector_weights = ResNet18_Weights.DEFAULT
detector = models.resnet18(weights=detector_weights).to(device)
detector.eval()

detector_preprocess = detector_weights.transforms()
imagenet_labels = detector_weights.meta["categories"]

TOMATO_KEYWORDS = ["tomato"]
PLANT_KEYWORDS = [
    "plant", "leaf", "tree", "flower", "vegetable", "fruit", 
    "greenhouse", "pot", "vine", "bell pepper", "corn", "strawberry", 
    "earthstar", "mushroom", "daisy", "rose", "garden", "crop",
    "granny smith", "orange", "lemon", "fig", "acorn squash",
    "banana", "apple", "pineapple", "cucumber", "zucchini",
    "gourds", "squash", "pumpkin", "bucket", "basket"
]

# ---- RIPENESS MODEL (YOUR TRAINED MODEL) ----
model = models.resnet18(pretrained=False)
model.fc = nn.Linear(model.fc.in_features, 2)

model.load_state_dict(torch.load("tomato_model.pth", map_location=device))
model.to(device)
model.eval()

preprocess = transforms.Compose([
    transforms.Resize((224, 224)),
    transforms.ToTensor(),
])

def detect_tomato_or_plant(img: Image.Image):
    x = detector_preprocess(img).unsqueeze(0).to(device)

    with torch.no_grad():
        logits = detector(x)
        probs = torch.softmax(logits, dim=1)[0]

    # Get the top 5 probabilities instead of just top 1 to be more forgiving
    top_probs, top_idxs = torch.topk(probs, 5)

    is_tomato = False
    is_plantish = False
    detected_label = imagenet_labels[int(top_idxs[0])].lower()
    detected_conf = float(top_probs[0].item() * 100)

    for i in range(5):
        label = imagenet_labels[int(top_idxs[i])].lower()
        if any(k in label for k in TOMATO_KEYWORDS):
            is_tomato = True
        if any(k in label for k in PLANT_KEYWORDS):
            is_plantish = True

    # If the model thinks it's a plant but not explicitly a tomato, 
    # let's proceed to the actual ripeness model anyway since ImageNet
    # is often bad at distinguishing generic plant leaves.
    if is_plantish:
        is_tomato = True

    return is_tomato, is_plantish, detected_label, detected_conf

@app.get("/")
def root():
    return {"status": "ok", "message": "Tomato ripeness model API is running."}

@app.post("/predict")
async def predict(file: UploadFile = File(...)):
    img_bytes = await file.read()
    img = Image.open(io.BytesIO(img_bytes)).convert("RGB")

    # First check if image looks like tomato or plant
    is_tomato, is_plantish, detected_label, detected_conf = detect_tomato_or_plant(img)

    if not is_tomato:
        return {
            "isPlant": bool(is_plantish),
            "isTomato": False,
            "developmentStage": "not_applicable",
            "harvestReady": False,
            "healthStatus": "healthy",
            "shelfLifeDays": 0,
            "bestByProduct": "not_suitable",
            "recommendations": [
                f"The image looks like: {detected_label} ({detected_conf:.1f}% confidence).",
                "Please upload a clear tomato fruit or tomato plant image."
            ],
            "pestOrDisease": "none",
            "confidence": round(detected_conf, 2),
            "summary": "The uploaded image does not appear to be a tomato.",
            "ripenessLabel": "unknown"
        }

    # If it IS a tomato, run your ripeness classifier
    x = preprocess(img).unsqueeze(0).to(device)

    with torch.no_grad():
        logits = model(x)
        probs = torch.softmax(logits, dim=1).cpu().numpy()[0]

    pred_idx = int(probs.argmax())
    label = CLASSES[pred_idx]
    confidence_pct = float(probs[pred_idx] * 100)

    is_ripe = (label == "ripe")

    result = {
        "isPlant": True,
        "isTomato": True,
        "developmentStage": "ripening" if is_ripe else "fruiting",
        "harvestReady": True if is_ripe else False,
        "healthStatus": "healthy",
        "shelfLifeDays": 4 if is_ripe else 10,
        "bestByProduct": "fresh_market" if is_ripe else "tomato_sauce",
        "recommendations": (
            [
                "Harvest now for best flavor and market quality.",
                "Handle carefully to avoid bruising.",
                "Store at room temperature away from direct sunlight."
            ]
            if is_ripe else
            [
                "Allow more time to ripen until fruits start turning red.",
                "Avoid overwatering during late fruiting.",
                "Recheck again in 2–3 days."
            ]
        ),
        "pestOrDisease": "none",
        "confidence": round(confidence_pct, 2),
        "summary": (
            "Tomato appears ripe. Recommended to harvest."
            if is_ripe else
            "Tomato appears unripe. Allow more time to ripen."
        ),
        "ripenessLabel": label
    }

    return result

from fastapi.staticfiles import StaticFiles
app.mount("/", StaticFiles(directory="."), name="static")