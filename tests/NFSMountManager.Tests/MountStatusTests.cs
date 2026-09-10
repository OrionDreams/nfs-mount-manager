using NFSMountManager.Domain;
using Xunit;

namespace NFSMountManager.Tests;

public sealed class MountStatusTests
{
    [Fact]
    public void Reports_created_when_units_and_directories_are_present_but_disabled()
    {
        var mount = CreateDirectMount(
            isCreated: true,
            isMounted: false,
            automountFileState: "disabled");

        Assert.False(mount.IsEnabled);
        Assert.False(mount.IsRunning);
        Assert.Equal(MountStatus.Created, mount.Status);
        Assert.Equal("Created", mount.StatusLabel);
        Assert.False(mount.ShowCreateAction);
        Assert.True(mount.ShowUnitActions);
        Assert.True(mount.CanRestart);
        Assert.False(mount.CanStop);
        Assert.True(mount.CanDelete);
        Assert.True(mount.CanRebuild);
        Assert.True(mount.CanEnable);
        Assert.False(mount.CanDisable);
    }

    [Fact]
    public void Reports_enabled_when_the_direct_mount_automount_is_enabled()
    {
        var mount = CreateDirectMount(
            isCreated: true,
            isMounted: false,
            automountFileState: "enabled");

        Assert.True(mount.IsEnabled);
        Assert.False(mount.IsRunning);
        Assert.Equal(MountStatus.Enabled, mount.Status);
        Assert.True(mount.CanRestart);
        Assert.True(mount.CanStop);
        Assert.True(mount.CanDelete);
        Assert.False(mount.CanEnable);
        Assert.True(mount.CanDisable);
    }

    [Fact]
    public void Allows_temporary_rebuild_for_unmanaged_direct_mounts_with_discovered_remote()
    {
        var mount = new DiscoveredMount(
            "share",
            "/mnt/share",
            null,
            "server:/export",
            false,
            false,
            "mnt-share.mount",
            "mnt-share.automount",
            null,
            null,
            CreateMountState(isActive: false))
        {
            IsCreated = true,
            AutomountStates = [CreateAutomountState("mnt-share.automount", "enabled")]
        };

        Assert.False(mount.ManagedByApp);
        Assert.True(mount.CanRebuild);
        Assert.False(mount.CanDelete);
    }

    [Fact]
    public void Reports_running_when_the_visible_mount_is_active()
    {
        var mount = CreateDirectMount(
            isCreated: true,
            isMounted: true,
            automountFileState: "enabled");

        Assert.True(mount.IsEnabled);
        Assert.True(mount.IsRunning);
        Assert.Equal(MountStatus.Running, mount.Status);
        Assert.True(mount.CanRestart);
        Assert.True(mount.CanStop);
        Assert.True(mount.CanDelete);
        Assert.False(mount.CanEnable);
        Assert.True(mount.CanDisable);
    }

    [Fact]
    public void Requires_both_bindfs_automounts_to_be_enabled()
    {
        var mount = new DiscoveredMount(
            "share",
            "/mnt/share",
            "/mnt/.raw/share",
            "server:/export",
            true,
            true,
            "mnt-share.mount",
            "mnt-share.automount",
            "mnt-raw-share.mount",
            "mnt-raw-share.automount",
            CreateMountState(isActive: false))
        {
            IsCreated = true,
            AutomountStates =
            [
                CreateAutomountState("mnt-share.automount", "enabled"),
                CreateAutomountState("mnt-raw-share.automount", "disabled")
            ],
            Mapping = new IdentityMapping(1000, 1000, 2000, 2000)
        };

        Assert.False(mount.IsEnabled);
        Assert.True(mount.CanRebuild);
        Assert.Equal(MountStatus.Created, mount.Status);
    }

    [Fact]
    public void Reports_not_created_when_required_files_or_directories_are_missing()
    {
        var mount = CreateDirectMount(
            isCreated: false,
            isMounted: false,
            automountFileState: "enabled");

        Assert.False(mount.IsEnabled);
        Assert.Equal(MountStatus.NotCreated, mount.Status);
        Assert.Equal("Not created", mount.StatusLabel);
        Assert.True(mount.ShowCreateAction);
        Assert.False(mount.ShowUnitActions);
        Assert.False(mount.CanRestart);
        Assert.False(mount.CanStop);
        Assert.False(mount.CanDelete);
        Assert.False(mount.CanEnable);
        Assert.False(mount.CanDisable);
    }

    private static DiscoveredMount CreateDirectMount(bool isCreated, bool isMounted, string automountFileState) =>
        new(
            "share",
            "/mnt/share",
            null,
            "server:/export",
            false,
            true,
            "mnt-share.mount",
            "mnt-share.automount",
            null,
            null,
            CreateMountState(isMounted))
        {
            IsCreated = isCreated,
            AutomountStates = [CreateAutomountState("mnt-share.automount", automountFileState)]
        };

    private static UnitState CreateMountState(bool isActive) =>
        new("mnt-share.mount", isActive ? "active" : "inactive", isActive ? "mounted" : "dead", "disabled");

    private static UnitState CreateAutomountState(string name, string unitFileState) =>
        new(name, "inactive", "dead", unitFileState);
}
