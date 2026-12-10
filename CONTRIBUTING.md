# Contributing to PlayAsTV

Thanks for helping. This project values **honest research** over hype.

## Before you open a PR or issue

1. Read the [Honest status](README.md#honest-status) section.  
2. Read [Do not retest](README.md#do-not-retest--proven-dead-ends).  
3. Reproduce [GTA VI refusal](README.md#reproduce-the-gta-vi-refusal) and the Fortnite sanity check.

### Pull requests that will be closed quickly

- “Force `SAMSUNGTV` / console device type” with only UA / header / JS changes  
- Claiming GTA VI cloud “works” without a redactable proof of `gsToken.devicetype`
  in the allow-list  
- Commits that include cookies, WebView2 profiles, tokens, or personal logs  

### Valuable contributions

- Better diagnostics / anonymized export  
- Docs and translations  
- Support for other cloud titles as probes  
- Build / CI / packaging improvements  
- Controllers / UX polish  
- **Counter-evidence**: GTA VI streaming with a forgeable `devicetype` — document
  redacted evidence only (`devicetype` value + endpoint statuses)

## Development

```powershell
dotnet build -c Release
dotnet run -c Release -- --profil=fortnite
```

Do not commit `%LOCALAPPDATA%\PlayAsTV\`, `*.log`, or filled `xsts_token` values.

## Code of honesty

Say clearly what works and what does not. Fortnite success must never be implied
as GTA VI success.
