# Example anonymized run (illustrative)

Synthetic excerpt matching signals observed on a GTA VI refusal run.
**No real tokens, cookies, or account identifiers.**

```text
Démarrage de PlayAsTV.
Dossier de données WebView2 : %LOCALAPPDATA%\PlayAsTV\webview2
profil=gta spoof=true js_bridge=true

NAV https://www.xbox.com/.../grand-theft-auto-vi/...
NAV https://play.xbox.com/stream/9NL3WWNZLZZN/...

pont-resolu getCurrentApplication → appId=org.tizen.xbox packageId=org.tizen.xbox
pont-service appId=org.tizen.xbox.Service

GSSV POST .../v2/login/user  status=200  (gsToken present; devicetype not SAMSUNGTV)
GSSV POST .../v5/sessions/cloud/play  status=400
session-app status=400
reponse={"code":"DeviceTypeNotAllowed","statusCode":400,"message":"User is not allowed to play title GRANDTHEFTAUTOVI. Auth Status Code: DeviceTypeNotAllowed"}

message-ui: Ce jeu n'est pas disponible sur cet appareil. Impossible de démarrer votre session de streaming de jeu.

FLUX demarre=false  (no /stream/ + video for a successful GTA session)
```

Contrast with a Fortnite success (same client):

```text
profil=fortnite
GSSV POST .../v5/sessions/cloud/play  status=200|202
url contains /stream/
video.length >= 1
FLUX demarre=true
```
