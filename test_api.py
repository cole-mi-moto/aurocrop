import requests

url = "http://127.0.0.1:8001/predict"
file_path = r"Riped and Unriped Tomato Dataset\Images\riped_tomato_1.jpeg"

try:
    with open(file_path, "rb") as f:
        files = {"file": f}
        response = requests.post(url, files=files)
        print(response.json())
except Exception as e:
    print(f"Error: {e}")
