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
        Assert.Single(plan.AutomountUnitsToEnable);
        Assert.Contains("What=server:/exports/files%%20", plan.Units[0].Content);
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
        Assert.Equal(2, plan.AutomountUnitsToEnable.Count);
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
