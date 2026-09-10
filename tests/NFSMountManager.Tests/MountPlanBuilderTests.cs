using NFSMountManager.Application;
using NFSMountManager.Domain;
using Xunit;

namespace NFSMountManager.Tests;

public sealed class MountPlanBuilderTests
{
    [Fact]
    public async Task Builds_direct_mount_plan_with_validated_unit_names()
    {
        var builder = new MountPlanBuilder(new FakeEscaper());
        var request = new CreateMountRequest(
            "server:/exports/files%20",
            "files",
            MountMode.ExactServerIdentity,
            new(),
            null);

        var plan = await builder.BuildAsync(request);

        Assert.Equal(2, plan.Units.Count);
        Assert.Equal("mnt-files.automount", plan.NfsAutomountUnit);
        Assert.Null(plan.BindFsAutomountUnit);
        Assert.Contains("What=server:/exports/files%%20", plan.Units[0].Content);
        Assert.Contains("After=network-online.target", plan.Units[0].Content);
        Assert.Contains("Wants=network-online.target", plan.Units[0].Content);
        Assert.Contains("Type=nfs4", plan.Units[0].Content);
        Assert.Contains("Options=noexec,nosuid,nodev,vers=4.1,nofail,soft,", plan.Units[0].Content);
        Assert.Contains("[Install]\nWantedBy=multi-user.target", plan.Units[0].Content);
        Assert.Contains("Description=Automount files", plan.Units[1].Content);
        Assert.DoesNotContain("After=network-online.target", plan.Units[1].Content);
    }

    [Fact]
    public async Task Builds_four_unit_bindfs_plan()
    {
        var builder = new MountPlanBuilder(new FakeEscaper());
        var request = new CreateMountRequest(
            "server:/exports/files",
            "files",
            MountMode.BindFsMapping,
            new(),
            new(1000, 1000, 2000, 2000));

        var plan = await builder.BuildAsync(request);

        Assert.Equal(4, plan.Units.Count);
        Assert.Equal(2, plan.Directories.Count);
        Assert.Equal("mnt-.raw-files.automount", plan.NfsAutomountUnit);
        Assert.Equal("mnt-files.automount", plan.BindFsAutomountUnit);
        Assert.Contains("Description=NFS files (RAW. See the mapped ones)", plan.Units[0].Content);
        Assert.Contains("Type=nfs4", plan.Units[0].Content);
        Assert.Contains("Description=Automount files (RAW)", plan.Units[1].Content);
        Assert.Contains("TimeoutIdleSec=0", plan.Units[1].Content);
        Assert.DoesNotContain("After=network-online.target", plan.Units[1].Content);
        Assert.Contains("Description=Mapped files", plan.Units[2].Content);
        Assert.Contains("DefaultDependencies=no", plan.Units[2].Content);
        Assert.Contains("Conflicts=umount.target", plan.Units[2].Content);
        Assert.Contains("BindsTo=mnt-.raw-files.mount", plan.Units[2].Content);
        Assert.Contains("After=mnt-.raw-files.mount", plan.Units[2].Content);
        Assert.Contains("Type=fuse.bindfs", plan.Units[2].Content);
        Assert.Contains("Options=map=2000/1000:@2000/@1000", plan.Units[2].Content);
        Assert.Contains("[Install]\nWantedBy=multi-user.target", plan.Units[2].Content);
        Assert.Contains("DefaultDependencies=no", plan.Units[3].Content);
        Assert.DoesNotContain("Requires=mnt-.raw-files.mount", plan.Units[3].Content);
        Assert.Contains("After=local-fs-pre.target", plan.Units[3].Content);
        Assert.DoesNotContain("mnt-.raw-files.mount", plan.Units[3].Content);
        Assert.Contains("Before=umount.target", plan.Units[3].Content);
        Assert.Contains("Conflicts=umount.target", plan.Units[3].Content);
        Assert.Contains("Description=Mapped files", plan.Units[3].Content);
        Assert.Contains("TimeoutIdleSec=300", plan.Units[3].Content);
    }

    private sealed class FakeEscaper : ISystemdEscaper
    {
        public Task<string> EscapeAsync(string path, string suffix, CancellationToken ct = default)
        {
            var normalized = path.Trim('/').Replace('/', '-');
            return Task.FromResult($"{normalized}.{suffix}");
        }
    }
}
