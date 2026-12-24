# SRLab.FikaHandRecovery

A client-side recovery plugin for stuck hands and inventory operations in SPT raids played with Fika.

When a raid leaves your character unable to use weapons or items, press `End` to rebuild the local hands controller and clear stale inventory state. In multiplayer the plugin also asks the Fika host to clear the corresponding observed-player state.

The BepInEx GUID and plugin assembly remain `com.srlab.handRecovery` / `SRLab.HandRecovery.dll` for upgrade compatibility.

## Compatibility

| Plugin | SPT | Side | Fika |
|---|---|---|---|
| `2.0.0` | `5.0.0` | Client | `3.0.0` |
| `1.0.1` | `4.1.x` | Client | `2.x` |

Version `1.0.1` is preserved in the `v1.0.1` tag. The two generations use different runtimes and are not interchangeable.

## Behavior

- One recovery attempt per key press, with a cooldown and an option to disable the hotkey. The in-flight guard is released even if an attempt ends early.
- Waits briefly for an in-flight Fika callback before clearing stale local state.
- Clears pending client operation and proceed callbacks. If Fika's private callback table cannot be accessed, the log reports that diagnostics and clearing for it are unavailable.
- Removes active local inventory events from the end of the list, isolating individual removal failures, and stops pending inventory processes.
- Destroys the previous hands controller once and creates a fresh empty-hands controller.
- Restores the last equipped weapon or knife when possible, then verifies that a usable hands controller is active.
- Sends an empty-hands state to other clients and requests Fika's inventory resynchronization.
- On a joined client, sends a dedicated host request. The host verifies that the packet's `NetId` belongs to the sending peer, applies a per-player request interval, then clears the observed player's active inventory events and stops pending processes.
- Client replies are accepted only for pending request IDs. Stale or unsolicited replies are ignored, and request/reply state is reset when the Fika network session changes. If no host acknowledgement arrives in time, local recovery still continues.
- Logs the local controller, process, active-event, and Fika callback state when diagnostics are enabled. Notification failures are silent unless diagnostics are enabled.

## Requirements

- An SPT `5.0.0` client running Fika `3.0.0`.
- The official Fika release supplies Fika and its BepInEx dependencies. `Fika.Core.dll` is not bundled with this plugin.
- The same `SRLab.HandRecovery.dll` build on every participating client, and on the Fika host to enable host-side cleanup. A dedicated headless host does not need the input component created for a local player, but loading the plugin there enables replies to clients' recovery requests.

## Installation

1. Install the official Fika `3.0.0` client release.
2. Create `BepInEx/plugins/SRLab.HandRecovery/` in the SPT client directory.
3. Place `SRLab.HandRecovery.dll` in that directory.
4. Keep only one copy of the assembly under `BepInEx/plugins`.

This is a client plugin. It does not belong in the SPT server's `user/mods` directory.

If `HandsAreNotBusy` is also installed, it may already use the `End` key. The plugin logs a warning when both are loaded; configure different keys or keep only one enabled.

## Configuration

The plugin creates a BepInEx configuration file on first load. Existing `Recovery` and `Diagnostics` section names are retained from `1.0.1`.

| Section | Key | Default | Purpose |
|---|---|---|---|
| `Recovery` | `Enabled` | `true` | Enable the recovery hotkey. |
| `Recovery` | `Key` | `End` | Key that starts one recovery attempt. |
| `Recovery` | `CallbackWaitSeconds` | `1.5` | Maximum wait for an in-flight Fika callback before clearing queues. |
| `Recovery` | `HostResyncEnabled` | `true` | Ask the host to clear its corresponding observed-player state. Disable when the host does not run this plugin. |
| `Recovery` | `HostResyncSeconds` | `2.5` | Maximum wait for the host acknowledgement. |
| `Recovery` | `VerificationSeconds` | `2.0` | Maximum wait for a usable hands controller to become active. |
| `Recovery` | `CooldownSeconds` | `3.0` | Minimum time between attempts. |
| `Diagnostics` | `LogState` | `true` | Include controller, queue, and process details in the BepInEx log. |

Accepted ranges are `0–30` seconds for `CallbackWaitSeconds`, `0.5–30` for `HostResyncSeconds` and `VerificationSeconds`, and `1–60` for `CooldownSeconds`.

Recovery modifies live player state. Use it only when the character is actually stuck, and inspect `BepInEx/LogOutput.log` if it reports a failed restoration.

## Building

Requirements: .NET SDK 10 and Fika `3.0.0` from the official release.

`Fika.Core.dll` is a compile-time reference and is never copied to the output. Either place it at `refs/Fika.Core.dll` under the repository root or pass its path explicitly:

```powershell
dotnet build .\SRLab.HandRecovery.csproj -c Release `
  -p:FikaCoreDll="C:\path\to\Fika\BepInEx\plugins\Fika\Fika.Core.dll"
```

The repository's `NuGet.Config` uses nuget.org together with the SP-Tushonka feed for the SPT client packages. Output:

```text
bin/Release/SRLab.HandRecovery.dll
```

The project enables .NET analyzers, code-style enforcement and warnings-as-errors. Formatting can be checked with:

```powershell
dotnet format .\SRLab.HandRecovery.csproj whitespace --verify-no-changes
dotnet format .\SRLab.HandRecovery.csproj style --verify-no-changes --severity info
dotnet format .\SRLab.HandRecovery.csproj analyzers --verify-no-changes --severity info
```

## Verification status

`2.0.0` compiles with zero warnings and errors against the official Fika `3.0.0` assembly. Its plugin registration, network packet registration, IL2CPP component injection, controller rebuild, and inventory cleanup paths are implemented for SPT `5.0.0` / Fika `3.0.0`.

Compilation and static API checks do not replace an in-raid test. When reporting a failure, include the `[HandRecovery]` lines and any exception from `BepInEx/LogOutput.log`, the SPT and Fika versions, and whether the session was single-player, host, or joined client.

## License

MIT. See [LICENSE](LICENSE).
