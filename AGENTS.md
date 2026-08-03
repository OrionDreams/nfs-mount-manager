# Agent Instructions

## Before changing code

Read the following files from the repository root:

1. `DEVELOPERS.md` for the project architecture, boundaries, coding standards, and verification commands.
2. `PROJECT_NOTES.md` for the current implementation checkpoint and known follow-up work.
3. `CSHARP-DOTNET-AVALONIA-MVVM.md` for the required .NET 10, Avalonia, MVVM, Linux, and packaging conventions.

When work touches the Rust/native boundary, also read `CSHARP-DOTNET-RUST-FFI-EXTENSION.MD`. The uppercase `.MD` extension is intentional in the current working tree; use the exact case on case-sensitive filesystems.

## Repository rules

- Preserve existing user changes and keep edits narrowly scoped to the requested work.
- Keep the UI layer unprivileged. Operations that write systemd unit files or change system services belong behind the privileged helper boundary.
- Keep Avalonia views in AXAML and keep code-behind limited to view initialization. Put behavior in ViewModels or the appropriate application/infrastructure service.
- Use CommunityToolkit.Mvvm source generators for observable properties and commands.
- Keep Linux and cross-platform behavior portable: use .NET abstractions and `Path.Combine`; do not introduce Windows-only paths, registry access, or AppData assumptions.
- Treat all input crossing into the helper or native boundary as untrusted and validate it again at that boundary.
- Do not add Rust FFI until the native module and its build/copy lifecycle are defined. When it is added, follow the C-linkage, ownership, UTF-8, `LibraryImport`, and build-order rules in the FFI architecture note.

## Verification

From the repository root, prefer the explicit solution file:

```bash
dotnet restore NFSMountManager.slnx
dotnet build NFSMountManager.slnx -c Release
dotnet test NFSMountManager.slnx -c Release
```

If restore fails because multiple MSBuild nodes are contending for the same intermediate files, retry serially with `-m:1 --disable-parallel`. Do not hide compiler warnings or errors to make a build appear clean.
