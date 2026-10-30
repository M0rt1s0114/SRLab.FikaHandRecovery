# SRLab.FikaHandRecovery

Client-side recovery for stuck EFT hand controllers, with explicit support for
Fika's strict inventory synchronization.

Requires `Fika.Core` 2.x. The same DLL must be installed on every client and on
the Fika host or headless host.

The plugin assembly and BepInEx GUID remain `SRLab.HandRecovery` for upgrade
compatibility.

## Behavior

- One recovery attempt per key press with a configurable cooldown.
- Waits briefly for an in-flight Fika callback before clearing stale local state.
- Clears active local inventory events and resets the current process state.
- Destroys the old hands controller exactly once and rebuilds empty hands.
- Clears stale Fika client operation and proceed callbacks.
- Reuses Fika's existing `ProceedRequest`/`ProceedResponse` packets with a reserved
  callback-ID range, so an older host does not receive an unknown packet type.
- The host clears stale active inventory events and detaches tracked operation
  handlers for that player, then acknowledges the recovery.
- Broadcasts an empty-hands state and the existing Fika inventory ID resync request.
- Restores the last equipped weapon or knife without discarding it.
- Verifies that a usable hands controller was restored.
- Falls back to local recovery if the host plugin is absent or does not acknowledge
  within the configured timeout.

## Configuration

- `Recovery/Enabled`
- `Recovery/Key` (default `End`)
- `Recovery/CallbackWaitSeconds`
- `Recovery/HostResyncEnabled`
- `Recovery/HostResyncSeconds`
- `Recovery/VerificationSeconds`
- `Recovery/CooldownSeconds`
- `Diagnostics/LogState`

## Current Scope

Install the same DLL on every Fika client and on the Fika host or headless host.
The SPT server itself does not need a mod. Without the host plugin, the client
still performs local recovery but cannot detach host-side tracked operation state.

Do not run this plugin alongside HandsAreNotBusy while both use the `End` key.
The plugin logs a warning when both are loaded.

Keep only one copy of `SRLab.HandRecovery.dll` under `BepInEx/plugins`.

## Build

```powershell
dotnet build .\SRLab.HandRecovery.csproj -c Release
```

Set `TarkovDir` to the SPT client root:

```powershell
dotnet build .\SRLab.HandRecovery.csproj -c Release -p:TarkovDir="C:\path\to\SPT"
```

The `SPT_CLIENT_ROOT` environment variable can be used instead of passing
`TarkovDir` for every build.

## Code quality

The project enables .NET analyzers, code-style enforcement, and warnings as
errors. Run the formatting gates before packaging:

```powershell
dotnet format .\SRLab.HandRecovery.csproj style --verify-no-changes --severity info
dotnet format .\SRLab.HandRecovery.csproj whitespace --verify-no-changes
dotnet format .\SRLab.HandRecovery.csproj analyzers --verify-no-changes --severity info
```
