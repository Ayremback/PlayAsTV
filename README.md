# XboxTVClient

Client Windows (WinForms + WebView2, .NET 8) qui charge `play.xbox.com` en se
présentant comme une Samsung Smart TV (Tizen), pour explorer le cloud gaming Xbox
depuis un PC.

**Objectif initial :** streamer GTA VI en cloud comme une TV Samsung attestée.  
**État :** bloqué côté service Microsoft — voir ci-dessous et [ESSAIS.md](ESSAIS.md).

## Où je suis bloqué

GTA VI (`9NL3WWNZLZZN`) refuse la session avec :

```text
DeviceTypeNotAllowed
allowedDeviceTypes = ["XBOXONE", "SCARLETT", "SAMSUNGTV"]
```

Le contrôle se fait sur le `devicetype` **signé** dans le `gsToken`, hérité de
`device.auth`. Un spoof d’UA / d’en-têtes / d’APIs Tizen dans WebView2 ne change
pas ce token.

Message UI capturé :

> Ce jeu n'est pas disponible sur cet appareil. Impossible de démarrer votre session de streaming de jeu.

**Ce qui débloquerait vraiment :** une vraie TV Samsung 2021+ (app Xbox Cloud
attestée), une console Xbox, ou une ouverture cloud PC/Android du titre par
Microsoft / Rockstar.

## Ce qui fonctionne

| Sujet | Résultat |
| --- | --- |
| Fortnite (cloud) | Session OK, flux vidéo démarré (`/stream/` + `<video>`) |
| Auth Microsoft dans WebView2 | Connexion compte, cookies persistés |
| Spoof Tizen 8 (UA, `js_env`, `X-MS-Device-Info`) | Page classée « TV » côté UI |
| Pont Tizen (`js_bridge`) | `tizen.*` / `webapis.*` résolus ; service `org.tizen.xbox.Service` |
| Manettes DualSense | Via DS4Windows → pad virtuel Xbox 360 (XInput) visible par WebView2 |
| Journalisation | Statuts / présence de tokens, sans secrets en clair |

## Ce qui a été essayé (et échoué pour GTA VI)

Détail chronologique dans [ESSAIS.md](ESSAIS.md). En résumé :

1. Classification TV purement front (UA, cookie TV, `simulateTV`) → n’ouvre pas le stream.
2. Rejeu / réinjection de tokens XBL observés → mauvais type de jeton (`XErr`).
3. Chaîne auth C# complète (`device.auth` PoP → MSA v2 → user.auth → XSTS → `login/user`) → **200**, mais `devicetype=Android` seulement.
4. `DeviceType` `SAMSUNGTV` / `SCARLETT` / `XBOXONE` sur `device.auth` → **400** (non fabricables).
5. Branche console `SP_JWT` + attestation factice → **400** (attestation réelle requise).
6. Offerings TV (`xgputv`, `xgpusamsungtv`, …) → **403 OfferingAccessDenied**.
7. Variantes `x-ms-device-info`, champs `deviceType` dans la session → toujours `DeviceTypeNotAllowed`.
8. Mode `xsts_token` (remplacement du token `login/user` depuis le profil) → sans token attesté, aucun effet utile.
9. Pont Tizen complet + lancement service → la page tente quand même `/v5/sessions/cloud/play` → **400**.

## Prérequis

- Windows 10/11 x64
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (ou runtime si vous lancez un build publié)
- [WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)
- Compte Microsoft / Xbox avec accès cloud gaming selon le titre
- (Optionnel) DS4Windows + ViGEmBus pour une DualSense

## Build / lancement

```powershell
dotnet build -c Release
dotnet run -c Release -- --profil=fortnite
```

Profils utiles :

| Profil | Rôle |
| --- | --- |
| `fortnite` | Titre cloud qui **passe** (référence positive) |
| `gta` | GTA VI — refus `DeviceTypeNotAllowed` |
| `gta-token` | Comme `gta` + champ `xsts_token` (vide par défaut) |
| `tizen8-console` | UA Tizen + GUID console + pont Tizen |
| `gta-sans-spoof` | Même URL GTA, sans spoof (témoin) |
| `connexion` | Spoof off, pour se connecter proprement |
| `tizen7` / `tizen8` | Variantes UA |

Sans `--profil=…`, `config.json` est utilisé (par défaut aligné sur Fortnite).

Journaux : à côté de l’exécutable (`journal-*.log`). Les secrets sont filtrés
(`SecuriteJournal`).

## Structure

```text
Program.cs / MainForm.cs   UI WebView2, manettes, sonde JS d’état page
Spoof.cs / Inject.js       UA, en-têtes, environnement JS
PontTizen.cs               Pont tizen/webapis injecté (js_bridge)
CollecteDiagnostic.cs      Capture requêtes / messages UI / tokens (aperçus)
ObservateurRequetes.cs     Interception réseau WebView2
ConfigurationClient.cs     Chargement config.json / profils/*.json
ESSAIS.md                  Journal détaillé des pistes et conclusions
```

## Limites connues

- WebView2 ne voit pas toujours une DualSense HID native : passer par un pad
  XInput virtuel (DS4Windows).
- Spoof ≠ attestation : impossible d’obtenir `SAMSUNGTV` / `SCARLETT` /
  `XBOXONE` sans matériel / provisioning légitime.
- Ne pas committer de cookies, dumps de tokens, ni journaux contenant des
  sessions personnelles.

## Licence / usage

Projet expérimental / recherche personnelle. Respectez les conditions
d’utilisation Microsoft et Rockstar. Aucun contournement d’attestation matérielle
n’est fourni — précisément parce que c’est le mur rencontré.
