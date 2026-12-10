# Research notes — GTA VI cloud as a “supported TV”

> **Start here for handoff:** [`README.md`](README.md) (Layer A vs B, do-not-retry
> table, 5-minute repro, privacy).  
> This file is the **lab notebook**: chronology, HTTP status table, evidence.  
> French original: [`ESSAIS.md`](ESSAIS.md).

Attempts to obtain a GTA VI cloud session (`GRANDTHEFTAUTOVI`, Store product
`9NL3WWNZLZZN`) from the WinForms/WebView2 client, and the technical conclusion.

All instrumentation described here is **collect-only**. Secrets (tokens, cookies)
are never written in full via `SecuriteJournal`; only statuses, boolean presence,
and short previews. The C# auth probe chain (`device.auth` → MSA → XSTS → session)
was **removed from the client** after proving it cannot mint an attested
`devicetype` (`SAMSUNGTV` / console).

## Context

`play.xbox.com` can classify the client as a “supported TV” via
`isSupportedTVBrowser`, but the real gate is the service: 
`/v5/sessions/cloud/play` returns `DeviceTypeNotAllowed` unless the `devicetype`
carried by `gsToken` is in the title allow-list. For GTA VI:

```json
"allowedDeviceTypes": ["XBOXONE", "SCARLETT", "SAMSUNGTV"]
```

## Chronology

1. **Front-only TV classification (UA + GUID, `px_TVMode` cookie, `simulateTV`).**  
   The page could believe it was on TV, but `storepages` stayed `Bayside` and
   `selectableServerTypes` stayed empty: visual classification does not change
   the service decision. Dropped: display ≠ authorization.

2. **Replay of the page token.** Re-injecting the observed `XBL3.0` into an XSTS
   signed by our device failed. After `;` the value is already an XSTS bound to
   the page’s proof key, not a raw user token. `XErr 2148916262`. Dropped: wrong
   token type.

3. **Full C# auth chain.** Retained as the reference approach for *other* titles:
   - `device.auth` (PoP, EC P-256, IEEE P-1363) → **200**, encrypted device token.
   - MSA: MSAL refresh is MSSTS (AAD v2). Legacy `login.live.com` `MBI_SSL` →
     **400 invalid_scope**. v2 token endpoint without `Origin` → **400 AADSTS90023**.
     With `Origin: https://www.xbox.com` → **200**.
   - `user.auth.xboxlive.com/user/authenticate` with `RpsTicket=d=<access>` → **200**.
   - `xsts.auth.xboxlive.com/xsts/authorize` with user + device tokens, RP
     `http://gssv.xboxlive.com/` → **200** (encrypted XSTS; `devicetype` not
     readable client-side).
   - `login/user` (`CLOUDGAMING`) → **200**, `gsToken` with readable `devicetype`.

   Key result: chain works end-to-end, but `devicetype` is **`Android`** (from
   `device.auth`), not in GTA VI’s allow-list → `DeviceTypeNotAllowed`.

4. **`DeviceType` sweep on PoP `device.auth`.** Values `SAMSUNGTV`, `SamsungTV`,
   `SCARLETT`, `XBOXONE`, `Scarlett`, `XboxOne` → all **400** (empty body). Not in
   the accepted enum. Dropped: non-forgeable via this path.

5. **Console branch (`TokenType: SP_JWT`, Attestation/BootLog/Certificate, no PoP
   sig).** `Scarlett` / `SAMSUNGTV` with fake attestation → **400** empty body.
   Dropped: real hardware attestation required.

6. **Offering `xgpuconsole`.** `login/user` → **200**, but `devicetype` stays
   `Android` and `/v2/titles` returns the **same** allow-list. Session → **400**.
   Dropped: offering does not relax the title restriction.

7. **`x-ms-device-info` variants** (Samsung TV, console, firmware, …) → still
   **400** `DeviceTypeNotAllowed`. Dropped: descriptive header only.

8. **Extra session body fields** (`deviceType`, `deviceTypes:["SAMSUNGTV"]`) →
   **400** `DeviceTypeNotAllowed`. Unknown fields ignored (non-strict). Dropped.

9. **Alternate TV offerings** (`xgputv`, `xgpusamsungtv`, `samsungtv`) →
   **403 OfferingAccessDenied**. Dropped: reserved to real TV/console apps.

## Observed status table

| Step | Status |
| --- | --- |
| `device.auth` DeviceType=Android | 200 |
| `device.auth` SAMSUNGTV/Scarlett/XBOXONE… (PoP) | 400 (empty body) |
| `device.auth` SP_JWT console (fake attestation) | 400 (empty body) |
| MSA v2 (`Origin: https://www.xbox.com`) | 200 |
| `user/authenticate` (`RpsTicket d=…`) | 200 |
| `xsts/authorize` (UserTokens + DeviceToken) | 200 |
| `login/user` CLOUDGAMING | 200, `devicetype=Android` |
| `login/user` xgpuconsole | 200, `devicetype=Android` |
| `login/user` xgputv / xgpusamsungtv / samsungtv | 403 `OfferingAccessDenied` |
| `/v5/sessions/cloud/play` (all variants) | 400 `DeviceTypeNotAllowed` |

## Conclusion

GTA VI cloud is restricted to **attested** devices (Xbox consoles, Samsung TV via
Samsung provisioning). The check uses the **signed** `devicetype` in `gsToken`,
inherited from `device.auth`’s `DeviceType`.

- Forgeable `DeviceType` values via public `device.auth` are consumer types such as
  `Win32`, `Android`, `iOS` — none are in GTA VI’s allow-list.
- `SAMSUNGTV` / `SCARLETT` / `XBOXONE` are not forgeable: PoP rejects them (400
  empty body); console branch requires real attestation.
- TV offerings are **403 OfferingAccessDenied**.

All pure client-side paths for this title are exhausted. The reconstructed auth
chain remains useful for titles whose allow-list includes a forgeable type
(e.g. `Android`).

## Refusal confirmed by the product UI

Reference run id (local only, not in git): `run-20261210-010825-tizen8-console`.

The Tizen bridge was completed to return real-looking values (not empty proxies):
`getCurrentApplication` (`appId` / `name` / `appInfo` with `packageId`),
`getPropertyValue("BUILD")`, `webapis.productinfo.*`, `filesystem.openFile`,
`launchAppControl`, app-info listeners, `getAppsContext`. Resolutions logged as
`pont-resolu`.

With `appInfo.packageId = org.tizen.xbox`, the page launches the background
service as **`org.tizen.xbox.Service`** (`pont-service`). A manual Play click
triggered the stream attempt.

The app itself then called:

```text
POST …/v5/sessions/cloud/play  →  400
SESSION-APP  status=400
```

```json
{
  "code": "DeviceTypeNotAllowed",
  "statusCode": 400,
  "message": "User is not allowed to play title GRANDTHEFTAUTOVI. Auth Status Code: DeviceTypeNotAllowed"
}
```

Exact UI (`message-ui`):

> Ce jeu n'est pas disponible sur cet appareil. Impossible de démarrer votre session de streaming de jeu.

(Preceded briefly by a “searching for a nearby gaming device…” style message.)

So the refusal is not only a C# probe hypothesis: it is the **shipping Xbox page
behaviour** against this client.

## What would actually unblock GTA VI

- **Samsung TV 2021+** with attested Xbox Cloud Gaming app (`SAMSUNGTV`)
- **Xbox console** (One / Series)
- **PC / Android cloud entitlement** for the title (allow-list change)

Until `allowedDeviceTypes` includes a forgeable type, no WebView2 spoof can start
GTA VI cloud.
