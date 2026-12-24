# Changelog

## 2.0.0

- Port the client plugin to SPT 5.0.0 with Fika 3.0.0 and BepInEx 6 IL2CPP.
- Register a dedicated request/response protocol for host-side recovery, verify the sending peer's player identity, rate-limit host requests and accept replies only for pending requests.
- Clear pending client inventory and proceed callbacks before rebuilding empty hands, reporting when optional Fika callback internals are unavailable.
- Separate input and cooldown handling from the ordered recovery workflow so the lock is released on every exit path.
- Broadcast the empty-hands state and request Fika inventory resynchronization after local recovery.
- Restore the last equipped item when possible and verify that a usable controller becomes active.
- Keep the existing `com.srlab.handRecovery` GUID, configuration sections, default `End` hotkey and diagnostics option.

## 1.0.1

- Initial release for SPT 4.1.x and Fika 2.x.
