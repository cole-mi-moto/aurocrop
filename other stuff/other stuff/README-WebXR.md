# AuroCrop WebXR (AR/VR) Setup Guide

This guide explains how to successfully run the AuroCrop AI Model in AR Passthrough on a Meta Quest Headset, specifically bypassing local network isolation (like University Wi-Fi or Mobile Hotspots) using an internet tunnel.

## Why Do We Need a Tunnel?
When you connect your laptop and your VR headset to a mobile hotspot or a strict public Wi-Fi network, the network often prevents the two devices from communicating directly with each other (Client / AP Isolation). 
To bypass this, we use **LocalTunnel** to expose the backend API to the public internet securely, allowing the headset to reach the laptop.

---

## 🚀 How to Run the AR Application

### 1. Start the Secure Backend AI Server
WebXR requires a secure HTTPS context to allow camera access. The backend Python API is configured to host both the AI Model **and** the HTML website on the exact same port to prevent cross-origin errors.

Open your first terminal and run:
```powershell
.\venv\Scripts\activate
uvicorn api:app --reload --port 8001 --ssl-keyfile key.pem --ssl-certfile cert.pem
```

### 2. Start the LocalTunnel
Now we need to expose Port `8001` to the internet. 

Open a **second** terminal and run:
```powershell
npx -y localtunnel --port 8001 --local-https --allow-invalid-cert --subdomain aurocrop-backend-10123
```
*Note: You can change `aurocrop-backend-10123` to any unique name you want, just make sure to update the URL when you connect!*

### 3. Connect from the VR Headset (Meta Quest)
1. Turn on your headset and open the built-in **Meta Quest Browser**.
2. Navigate to your tunnel URL + the HTML file name. For example:
   `https://aurocrop-backend-10123.loca.lt/aurocrop-ar.html`

### 4. Bypass the IP Security Screen (CRITICAL STEP)
Because LocalTunnel generates public URLs, it requires an anti-phishing password the very first time you load the page.
1. When the page loads, it will ask for an "Endpoint IP" (Password).
2. It will tell you your IP at the bottom of the screen (e.g., `41.210.143.51`). **Copy that IP Address into the password box and submit.**
3. *Note: If you are using a mobile hotspot, your laptop and your headset share the exact same external IP.*

### 5. Enter AR Mode
1. Once the `aurocrop-ar.html` page loads, click the little **VR/AR Goggles Icon** in the bottom right corner of the website.
2. The browser will ask for camera permissions. Click **Allow**.
3. You will now see your physical room. **Point your controller at a real plant and pull the trigger!** The 3D UI board will pop up with the AI's ripeness analysis.

---

## Troubleshooting
- **"Site can't be reached"**: Check your second terminal. LocalTunnel might have crashed or the subdomain you chose is already in use by someone else. Pick a new `--subdomain` flag and try again.
- **"Network Error / Can't connect to AI Model"**: This happens if the backend and frontend are hosted on different URLs. Uvicorn (`api.py`) handles serving the HTML perfectly now, so make sure you are loading the `.html` file *through* the `8001` LocalTunnel URL, rather than running a separate web server.
- **Trigger does nothing**: Make sure you aren't accidentally pointing at existing UI elements. The trigger only fires the camera snapshot if you are pointing the laser at the physical room.

