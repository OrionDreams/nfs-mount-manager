# Project Notes

This file records the current implementation checkpoint for maintainers and coding agents. It is a working handoff document, not a replacement for the architectural standards in [`DEVELOPERS.md`](./DEVELOPERS.md).

## Checkpoint — 2026-08-04

- The .NET 10 solution builds in Release with zero warnings and the test suite passes after the architecture refactor checkpoint.
- The Avalonia build previously reported `AVLN5001` for `TextBox.Watermark`; the current AXAML uses `PlaceholderText`.
- The repository contains the two architecture notes supplied by the project owner:
  - [`CSHARP-DOTNET-AVALONIA-MVVM.md`](./CSHARP-DOTNET-AVALONIA-MVVM.md)
  - [`CSHARP-DOTNET-RUST-FFI-EXTENSION.MD`](./CSHARP-DOTNET-RUST-FFI-EXTENSION.MD)
- The Rust FFI note is architectural guidance only at this checkpoint. No Rust crate, `Cargo.toml`, native library, or Rust/.NET build wiring is currently present in the repository.
- Root developer instructions have now been added in [`AGENTS.md`](./AGENTS.md) and [`DEVELOPERS.md`](./DEVELOPERS.md).
- The application is still intentionally Linux-first and currently publishes `linux-x64` single-file, self-contained App and Helper artifacts.

## Current implementation

Implemented in the prototype:

- discovery of mount and automount units under `/etc/systemd/system`;
- grouping of compatible direct NFS and bindfs-backed unit pairs;
- generation of direct NFS or four-unit bindfs mount plans;
- local UID/GID detection and remote identity suggestions;
- configurable raw and visible mount roots;
- start, stop, enable, and disable operations;
- rebuilding complete mount unit sets from their discovered configuration, including temporary adoption of unmanaged unit files;
- adding managed mount paths to Dolphin's user Places from the per-mount action menu;
- in-memory rollback of overwritten managed unit content without persistent backup files;
- `systemd-escape` and `systemd-analyze verify` integration;
- privileged helper invocation through `pkexec`;
- Arch packaging, desktop entry, and polkit policy scaffolding;
- validation tests and unit-plan/application test coverage currently present in the solution.

Refactoring completed at this checkpoint:

- domain validation rejects control-character injection, invalid NFS sources, invalid modes, and bindfs path collisions;
- plan generation validates escaped unit names and escapes systemd percent values;
- infrastructure uses XDG configuration paths, atomic settings writes, defensive process execution, and tolerant systemd discovery;
- the helper revalidates deserialized requests, rejects unsafe paths and symlinks, refuses unmanaged overwrites, and rolls back partial unit-file updates;
- the unprivileged client resolves the helper from `NFS_MOUNT_MANAGER_HELPER_PATH`, accepts the legacy `NFSMOUNTMANAGER_HELPER_PATH`, then checks `/usr/libexec/nfs-mount-manager-helper` and the current directory;
- the Avalonia composition root uses a dedicated DI registration module and the ViewModel handles async failures and UI-thread collection updates explicitly.

## Current mount-creation workflow

- The unprivileged app writes every generated unit to a unique directory under `~/.nfs-mount-manager` before invoking the helper. These staged files are retained when creation fails so the exact generated content can be inspected.
- Before touching `/etc/systemd/system`, the privileged helper performs a temporary preflight under `/tmp/nfs-mount-manager/<unique-id>`: it mounts the NFS export and, for bindfs plans, the bindfs layer as well. Successful preflight mounts are unmounted and cleaned up before continuing.
- The helper then copies only the planned unit files atomically, runs `systemd-analyze verify`, runs `systemctl daemon-reload`, verifies again, and explicitly enables/starts the raw NFS automount before the bindfs automount. Failures disable attempted automounts, restore/remove the planned unit files, and reload systemd.
- Rebuild requests regenerate the complete unit set, verify that the requested unit names and existing files match the mount, atomically replace those files, reload systemd, and restart the automounts so changed dependencies apply immediately. This temporarily allows adopting unmanaged units by replacing them with generated NFSMountManager-managed units.
- Bindfs unit generation uses `DefaultDependencies=no`; the bindfs mount binds to the raw NFS mount with `BindsTo=` and explicit shutdown ordering. NFS network ordering remains on the `.mount` unit rather than the `.automount` unit.
- The bindfs visible automount remains independent from the raw NFS `.mount`; only the matching bindfs `.mount` pulls in and follows the raw mount. This avoids stopping the visible automount when the raw mount is restarted or recovered.
- Bindfs-backed raw automounts use `TimeoutIdleSec=0` because browsing through bindfs does not reliably keep the raw automount's idle timer active. The visible bindfs automount still uses the configured idle timeout.
- NFS and systemd failures are augmented with mount-unit status details. The Avalonia UI presents these messages in a read-only, copyable text box and includes the staging directory path.

## Known systemd verification consideration

`systemd-analyze verify` evaluates the host systemd dependency graph, not only the text of the newly generated unit. Consequently, a host-level ordering cycle can mention unrelated boot services and can also affect verification of an existing known-working mount. The helper still treats a verification failure as fatal and rolls back the newly written units; the staged files remain available for diagnosis.

## Explicitly out of scope for the current prototype

- broad unmanaged-unit editing beyond the temporary rebuild/adoption path;
- destructive removal of units or mount directories;
- a live journal viewer;
- non-Arch packaging recipes;
- Rust native-module integration.

## Next verification steps

Run these from the repository root after any code change:

```bash
dotnet restore NFSMountManager.slnx
dotnet build NFSMountManager.slnx -c Release
dotnet test NFSMountManager.slnx -c Release
```

If the restore phase fails without useful diagnostics because of parallel MSBuild activity, retry with:

```bash
dotnet restore NFSMountManager.slnx -m:1 --disable-parallel
dotnet build NFSMountManager.slnx -c Release --no-restore -m:1
```

Before introducing Rust work, decide whether the uppercase `.MD` extension should be normalized to lowercase and update all references consistently. Do not create a second copy of the architecture note with a different case.

## Change log for this checkpoint

- Added `AGENTS.md` with repository operating rules and verification commands.
- Added `DEVELOPERS.md` with layer boundaries and references to the owner-supplied architecture notes.
- Added this `PROJECT_NOTES.md` checkpoint.
