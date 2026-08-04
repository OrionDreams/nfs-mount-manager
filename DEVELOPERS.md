# Developer Guide

## Project purpose

NFSMountManager is a Linux desktop application for discovering and managing systemd NFS mount and automount units, with optional bindfs UID/GID mapping.

## Architectural authority

The project’s architectural decisions are defined by these two root documents:

- [`CSHARP-DOTNET-AVALONIA-MVVM.md`](./CSHARP-DOTNET-AVALONIA-MVVM.md) is the base standard. It governs .NET 10, Avalonia, MVVM structure, Linux portability, AXAML/code-behind separation, CommunityToolkit.Mvvm usage, UI-thread handling, and release packaging.
- [`CSHARP-DOTNET-RUST-FFI-EXTENSION.MD`](./CSHARP-DOTNET-RUST-FFI-EXTENSION.MD) is an extension of the base standard for any future Rust integration. It governs the `extern "C"` boundary, Rust `cdylib` output, allocation ownership, explicit cleanup, .NET `LibraryImport`, UTF-8 marshalling, and Rust-before-.NET build ordering. The filename currently uses an uppercase `.MD` extension.

When this guide and either architecture note disagree, stop and resolve the discrepancy before implementing a new architectural direction. Do not introduce Rust-specific code merely because the extension note exists; it applies only when a Rust module is actually part of the feature.

## Solution structure

| Project | Responsibility | Boundary |
| --- | --- | --- |
| `NFSMountManager.Domain` | Immutable models, enums, and validation | No UI, process, or systemd concerns |
| `NFSMountManager.Application` | Use cases, contracts, and mount-plan generation | Depends on Domain; describes work without performing privileged writes |
| `NFSMountManager.Infrastructure` | systemd discovery, settings, process execution, identity lookup, and helper client | Adapts operating-system services to Application contracts |
| `NFSMountManager.Helper` | Narrow privileged operations launched through `pkexec` | Revalidates requests, preflights NFS/bindfs mounts, writes units atomically, verifies units, reloads systemd, and controls units in an explicit order |
| `NFSMountManager.App` | Avalonia UI and ViewModels | Remains unprivileged and communicates through Application/Infrastructure contracts |
| `NFSMountManager.Tests` | Unit tests for domain validation and application behavior | Must remain deterministic and avoid real system changes |

The GUI must never write `/etc/systemd/system` directly. The helper is the security boundary, not merely a convenience wrapper: it must validate paths and operations again before performing privileged work.

## C# and Avalonia conventions

- Target .NET 10 and keep the project Linux-first and cross-platform where practical.
- Keep AXAML declarative and code-behind brainless apart from initialization.
- Use compiled bindings with `x:DataType` where applicable.
- Use `[ObservableProperty]` and `[RelayCommand]` from CommunityToolkit.Mvvm instead of hand-written notification boilerplate.
- Keep asynchronous work non-blocking. Marshal updates that must occur on the UI thread through Avalonia’s UI dispatcher.
- Prefer explicit interfaces at application/infrastructure boundaries and immutable domain records for data passed between layers.
- Treat system command output, unit files, paths, and helper payloads as external input. Validate, escape, and handle failure explicitly.

## Native extension conventions

If a Rust low-level module is introduced, apply both architecture notes. The Rust crate must produce a `cdylib`; exported functions must use C ABI; Rust-owned allocations must have explicit release functions; and C# must use source-generated `LibraryImport` declarations with UTF-8 marshalling. The build must produce the native library before the .NET publish step and copy it into the runtime output.

## Build and test

Use the checked-in solution rather than relying on implicit project discovery:

```bash
dotnet restore NFSMountManager.slnx
dotnet build NFSMountManager.slnx -c Release
dotnet test NFSMountManager.slnx -c Release
```

The project treats warnings as errors. Fix the underlying issue instead of suppressing a warning. Packaging and runtime changes should also be checked against `packaging/arch/PKGBUILD`, the desktop entry, and the polkit policy.

## Change checklist

Before handing off a change:

- confirm the change belongs in the correct layer;
- preserve the helper privilege boundary;
- update tests for changed validation or plan-generation behavior;
- run the Release build and tests;
- update `PROJECT_NOTES.md` when the implementation checkpoint or known limitations change;
- document any new architectural decision in the appropriate architecture note rather than hiding it in implementation code.
