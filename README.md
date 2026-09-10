# NFSMountManager

A Linux desktop application for managing systemd NFS mount/automount units, including optional bindfs UID/GID mapping.

![NFSMountManager main application](presentation-media/app-main.jpg)

## Architecture

- `NFSMountManager.App`: Avalonia UI, MVVM, unprivileged.
- `NFSMountManager.Application`: use cases and interfaces.
- `NFSMountManager.Domain`: immutable domain models and validation.
- `NFSMountManager.Infrastructure`: systemd discovery, settings, process invocation.
- `NFSMountManager.Helper`: narrow privileged helper launched through `pkexec`.
- `NFSMountManager.Tests`: unit tests for validation and unit generation.

The GUI never writes `/etc/systemd/system` directly. It sends a JSON request to the helper, which validates paths and operations again, writes atomically, backs up existing files, verifies units with `systemd-analyze verify`, reloads systemd, and enables/starts automount units.

## Build

Requires .NET 10 SDK and Avalonia 12.

```bash
dotnet restore NFSMountManager.slnx
dotnet build NFSMountManager.slnx -c Release
dotnet test NFSMountManager.slnx -c Release
dotnet run --project src/NFSMountManager.App
```

If restore or build reports intermediate-file contention, retry serially with
`-m:1 --disable-parallel`.

For development, `tools/dev.sh` sets `NFS_MOUNT_MANAGER_HELPER_PATH` to the
built helper. The application uses that path when it exists, otherwise it
looks for the installed helper at `/usr/libexec/nfs-mount-manager-helper` and
then for `nfs-mount-manager-helper` in the current directory.

The Linux configuration is stored below `$XDG_CONFIG_HOME/NFSMountManager` when
`XDG_CONFIG_HOME` is absolute, or below `~/.config/NFSMountManager` otherwise.

## Dependencies  
`dotnet-runtime`, `bindfs`, `nfs-utils`, `polkit`, and `systemd`.

## Install on Arch/CachyOS

Build the package from `packaging/arch/PKGBUILD`.


## Current prototype scope

Implemented:

- read mount and automount units from `/etc/systemd/system`;
- group compatible unit pairs;
- create direct NFS pairs or four-unit bindfs configurations;
- local UID/GID detection;
- remote UID/GID suggestion from an already mounted matching export, with a warning;
- configurable raw and visible mount roots;
- start, stop, enable, and disable units;
- rebuild complete managed mount unit sets from their discovered configuration;
- backups before overwriting;
- `systemd-escape` and `systemd-analyze verify`;
- Polkit policy and native package scaffolding.

Not yet implemented: editing/adopting unmanaged units, destructive removal, live journal viewer, and non-Arch packaging recipes.
