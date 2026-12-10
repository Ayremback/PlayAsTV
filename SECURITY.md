# Security & privacy

PlayAsTV is a local Windows client that opens Xbox web properties inside WebView2.

## Reporting

If you find a vulnerability in **this repository’s code** (e.g. accidental secret
logging), open a private report or an issue **without** pasting secrets.

## Account safety

- No Microsoft / Xbox credentials are shipped in this repo.
- Sign-in cookies live only under `%LOCALAPPDATA%\PlayAsTV\` on the machine that
  runs the app.
- Never commit logs, WebView2 profiles, or a non-empty `xsts_token`.

## Scope

This project does **not** provide or accept contributions that bypass hardware
attestation or steal sessions.
