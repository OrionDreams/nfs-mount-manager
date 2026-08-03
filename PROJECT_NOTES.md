# Project Notes

This file records the current implementation checkpoint for maintainers and coding agents. It is a working handoff document, not a replacement for the architectural standards in [`DEVELOPERS.md`](./DEVELOPERS.md).

## Checkpoint — 2026-08-04

- The .NET 10 solution builds in Release after resolving initial syntax, nullable-analysis, xUnit import, entry-point, and Avalonia namespace issues.
- The Avalonia build previously reported `AVLN5001` for `TextBox.Watermark`; the current AXAML uses `PlaceholderText`.
- The repository contains the two architecture notes supplied by the project owner:
  - [`CSHARP-DOTNET-AVALONIA-MVVM.md`](./CSHARP-DOTNET-AVALONIA-MVVM.md)
  - [`CSHARP-DOTNET-RUST-FFI-EXTENSION.MD`](./CSHARP-DOTNET-RUST-FFI-EXTENSION.MD)
- The Rust FFI note is architectural guidance only at this checkpoint. No Rust crate, `Cargo.toml`, native library, or Rust/.NET build wiring is currently present in the repository.
- Root developer instructions have now been added in [`AGENTS.md`](./AGENTS.md) and [`DEVELOPERS.md`](./DEVELOPERS.md).

## Current implementation

Implemented in the prototype:

- discovery of mount and automount units under `/etc/systemd/system`;
- grouping of compatible direct NFS and bindfs-backed unit pairs;
- generation of direct NFS or four-unit bindfs mount plans;
- local UID/GID detection and remote identity suggestions;
- configurable raw and visible mount roots;
- start, stop, enable, and disable operations;
- backups before overwriting managed unit files;
- `systemd-escape` and `systemd-analyze verify` integration;
- privileged helper invocation through `pkexec`;
- Arch packaging, desktop entry, and polkit policy scaffolding;
- validation tests and unit-plan/application test coverage currently present in the solution.

## Explicitly out of scope for the current prototype

- adopting or editing unmanaged units;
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
