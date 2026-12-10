# Changelog

All notable changes to this project are documented in this file.

## [1.0.0] — 2026-12-10

### Honest status

- **Fortnite** (Xbox cloud): end-to-end streaming works with the Tizen spoof client.
- **GTA VI** (Xbox cloud): **does not work**. Service returns `DeviceTypeNotAllowed`
  (`allowedDeviceTypes`: `XBOXONE`, `SCARLETT`, `SAMSUNGTV`).

### Added

- PlayAsTV branding (formerly internal name `XboxTVClient`).
- English README (TL;DR, “people try vs proved”, app reference), `RESEARCH.md`,
  `CONTRIBUTING.md`, MIT license, CI, pinned findings issue.
- Win-x64 release zip on GitHub Releases.
- Profiles for Fortnite / GTA VI / Tizen variants.
- Tizen JS bridge (`js_bridge`), request capture, UI refusal message capture.
- Privacy-oriented logging (`SecuriteJournal`) and `.gitignore` for local sessions.
- English configuration error messages; F12 closed by default (no auto overlays).

### Removed

- Dead `device.auth` probe chain from the client (fully documented in `RESEARCH.md`;
  it proved the wall but cannot mint attested `SAMSUNGTV` / console device types).
- Auto-click on Play/Jouer CTAs.
