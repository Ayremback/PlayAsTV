---
name: Device-type / unlock claim
about: You believe GTA VI (or allow-list) behaviour changed — prove it
labels: research
---

**Read first**
- [ ] I read README “Do not retest”
- [ ] I reproduced stock `DeviceTypeNotAllowed` with `--profil=gta` before claiming a fix

**Claim**
What exactly changed? (new `devicetype`, allow-list entry, offering, …)

**Evidence (redacted)**
- `login/user` status + **devicetype value only** (no full token)
- `/v5/sessions/cloud/play` status + error code if any
- Whether Fortnite still works as control

**What you tried**
List endpoints / profile changes. Do **not** paste secrets.

**Why this is not a Layer-A-only spoof**
Explain how Layer B (`gsToken` signed `devicetype`) is affected.
