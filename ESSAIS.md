# Essais — streaming cloud GTA VI en se faisant passer pour une TV supportée

> **Point d’entrée :** [`README.md`](README.md) (anglais, vitrine GitHub).  
> **Lab notes EN :** [`RESEARCH.md`](RESEARCH.md).  
> Ce fichier reste le **carnet de labo en français** : chronologie, statuts HTTP, preuves.

Journal des pistes tentées pour obtenir une session de jeu en nuage sur GTA VI
(`GRANDTHEFTAUTOVI`, produit `9NL3WWNZLZZN`) depuis l'app WinForms/WebView2, et
conclusion technique.

Toute l'instrumentation décrite ici est **collecte seule** : rien n'est rédigé ni
partagé via `SecuriteJournal`. Les secrets (tokens, cookies) ne sont jamais
journalisés ; seuls des statuts, des présences booléennes et des aperçus (40–300
caractères) le sont. La chaîne d'auth C# (`device.auth` → MSA → XSTS → session)
a été retirée du client après avoir conclu : elle ne peut pas fabriquer un
`devicetype` attesté (`SAMSUNGTV` / console).

## Contexte

La page `play.xbox.com` classe le client en « TV supportée » via
`isSupportedTVBrowser`, mais la vraie porte est côté service : l'appel
`/v5/sessions/cloud/play` renvoie `DeviceTypeNotAllowed` tant que le `devicetype`
porté par le `gsToken` n'est pas dans la liste autorisée du titre. Pour GTA VI :

```json
"allowedDeviceTypes": ["XBOXONE", "SCARLETT", "SAMSUNGTV"]
```

## Chronologie

1. **Classification TV côté page (UA + GUID, cookie `px_TVMode`, `simulateTV`).**
   La page pouvait être amenée à se croire sur TV, mais `storepages` restait
   `Bayside` et `selectableServerTypes` vide : la classification visuelle ne
   change pas la décision du service. Écarté : agit sur l'affichage, pas sur
   l'autorisation.

2. **Rejeu du token de la page.** On a tenté de réinjecter le `XBL3.0` observé
   dans un XSTS signé par notre appareil. Rejeté : la partie après `;` est déjà
   un XSTS lié à la clé de preuve de la page, pas un *user token* brut.
   `XErr 2148916262`. Écarté : mauvais type de token.

3. **Frappe complète de la chaîne d'auth côté C#.** Approche retenue pour la
   suite :
   - `device.auth` (PoP, clé EC P-256, signature IEEE P-1363) → **200**, token
     d'appareil (JWE chiffré).
   - Token utilisateur MSA : le refresh token du cache MSAL appartient à un
     client **MSSTS (AAD v2)**. Échange sur
     `login.live.com/oauth20_token.srf` (legacy, `MBI_SSL`) → **400
     invalid_scope**. Échange v2 sur
     `login.microsoftonline.com/consumers/oauth2/v2.0/token`, scope
     `XboxLive.signin offline_access` → **400 AADSTS90023** (client SPA : il
     faut un en-tête `Origin`). Avec `Origin: https://www.xbox.com` → **200**.
   - `user.auth.xboxlive.com/user/authenticate` signé, `RpsTicket` = `d=<access
     token>` → **200**.
   - `xsts.auth.xboxlive.com/xsts/authorize` signé, `UserTokens=[user token]`,
     `DeviceToken=<token appareil>`, RelyingParty `http://gssv.xboxlive.com/` →
     **200** (Token XSTS chiffré, devicetype illisible côté client).
   - `login/user` (offering `CLOUDGAMING`) → **200**, `gsToken` **avec**
     `devicetype` (lisible en clair).

   Résultat clé : la chaîne fonctionne de bout en bout, mais le `devicetype`
   obtenu est **`Android`** (hérité du `DeviceType` de `device.auth`), absent de
   la liste autorisée de GTA VI → `DeviceTypeNotAllowed`.

4. **Balayage `DeviceType` à `device.auth` (branche signée PoP).** Valeurs
   `SAMSUNGTV`, `SamsungTV`, `SCARLETT`, `XBOXONE`, `Scarlett`, `XboxOne` →
   toutes **400** (corps vide). Ces valeurs ne font pas partie de l'énumération
   acceptée par `device.auth`. Écarté : type d'appareil non fabricable par cette
   voie.

5. **Branche console de `device.auth` (`TokenType: SP_JWT`, champs
   `Attestation`/`BootLog`/`Certificate`, sans signature).** `Scarlett` et
   `SAMSUNGTV` → **400** (corps vide) avec attestation factice. Écarté : exige
   une vraie attestation matérielle.

6. **Offering `xgpuconsole`.** `login/user` sur
   `xgpuconsole.gssv-play-prod.xboxlive.com` → **200**, mais `devicetype` reste
   `Android` et `/v2/titles` renvoie la **même** `allowedDeviceTypes`. Session →
   **400**. Écarté : l'offering ne relâche pas la restriction du titre.

7. **Variantes de l'en-tête `x-ms-device-info`** (Samsung TV, console, firmware,
   etc.), cinq valeurs → toutes **400** `DeviceTypeNotAllowed`. Écarté :
   l'en-tête est descriptif, le contrôle se fait sur le `devicetype` du token.

8. **Champs ajoutés au corps de session** (`deviceType`,
   `deviceTypes:["SAMSUNGTV"]`) → **400** `DeviceTypeNotAllowed`. Le
   désérialiseur ignore les champs inconnus (non strict). Écarté : sans effet.

9. **Offerings TV alternatifs** (`xgputv`, `xgpusamsungtv`, `samsungtv`) →
   **403 `OfferingAccessDenied`**. Écarté : accès réservé aux vraies apps
   TV/console attestées.

## Statuts observés (synthèse)

| Étape | Statut |
| --- | --- |
| `device.auth` DeviceType=Android | 200 |
| `device.auth` SAMSUNGTV/Scarlett/XBOXONE… (PoP) | 400 (corps vide) |
| `device.auth` SP_JWT console (attestation factice) | 400 (corps vide) |
| MSA v2 (`Origin: https://www.xbox.com`) | 200 |
| `user/authenticate` (`RpsTicket d=…`) | 200 |
| `xsts/authorize` (UserTokens + DeviceToken) | 200 |
| `login/user` CLOUDGAMING | 200, `devicetype=Android` |
| `login/user` xgpuconsole | 200, `devicetype=Android` |
| `login/user` xgputv / xgpusamsungtv / samsungtv | 403 `OfferingAccessDenied` |
| `/v5/sessions/cloud/play` (toutes variantes) | 400 `DeviceTypeNotAllowed` |

## Conclusion

Le streaming de GTA VI est restreint à des appareils dont l'identité est
**attestée** (consoles Xbox, Samsung TV via provisioning Samsung). Le contrôle
se joue sur le `devicetype` **signé** dans le `gsToken`, lui-même hérité du
`DeviceType` de `device.auth`.

- Les seules valeurs de `DeviceType` fabricables via `device.auth` sont
  `Win32`, `Android`, `iOS` (et autres de l'énumération grand public) ; aucune
  n'est dans `allowedDeviceTypes` de GTA VI.
- `SAMSUNGTV`/`SCARLETT`/`XBOXONE` ne sont pas fabricables : la branche PoP les
  refuse (400 corps vide), la branche console exige une attestation réelle.
- Les offerings TV (`xgputv`, `xgpusamsungtv`, `samsungtv`) sont en **403
  `OfferingAccessDenied`**.

Toutes les voies purement côté client sont donc épuisées pour ce titre. La
chaîne d'authentification reconstruite (MSA v2 → `user/authenticate` → XSTS
signé → `login/user` avec `devicetype`) reste fonctionnelle et réutilisable pour
tout titre dont `allowedDeviceTypes` inclut un type fabricable (ex. `Android`).

## Refus confirmé par l'app

Run de référence : `run-20261210-010825-tizen8-console.txt`.

Le pont Tizen a été complété pour renvoyer de vraies valeurs (plus de Proxy
vides) : `getCurrentApplication` (`appId`/`name`/`appInfo` avec `packageId`),
`getPropertyValue("BUILD")`, `webapis.productinfo.*`, `filesystem.openFile`,
`launchAppControl`, `addAppInfoEventListener` / `removeAppInfoEventListener`,
`getAppsContext`. Chaque résolution est journalisée en `pont-resolu`.

Avec `appInfo.packageId = org.tizen.xbox`, la page lance le service d'arrière-plan
sous l'appId **`org.tizen.xbox.Service`** (`pont-service` observé). Un clic
manuel (ou un CTA) a déclenché la tentative de stream.

L'app elle-même a alors appelé :

```
POST …/v5/sessions/cloud/play  →  400
SESSION-APP  statut=400
```

Corps API :

```json
{"code":"DeviceTypeNotAllowed","statusCode":400,"message":"User is not allowed to play title GRANDTHEFTAUTOVI. Auth Status Code: DeviceTypeNotAllowed"}
```

Message UI exact capturé (`message-ui`) :

> Ce jeu n'est pas disponible sur cet appareil. Impossible de démarrer votre session de streaming de jeu.

(Précédé brièvement de « Recherche d'un appareil de gaming disponible à proximité… ».)

Le refus n'est donc plus seulement une hypothèse de sondes C# : c'est le
comportement produit de la page Xbox face à ce client.

## Ce qui débloquerait

- **TV Samsung 2021+** (Tizen avec app Xbox Cloud Gaming attestée `SAMSUNGTV`) :
  le `device.auth` console/TV et l'offering TV passent alors côté service.
- **Console Xbox** (One / Series) : `XBOXONE` / `SCARLETT` sont dans
  `allowedDeviceTypes`.
- **Portage PC** du titre (ou ouverture cloud PC / Android) : tant que
  `allowedDeviceTypes` n'inclut pas un type fabricable (`Win32`/`Android`/`iOS`),
  aucun client WebView2/spoof ne peut démarrer GTA VI en cloud.
