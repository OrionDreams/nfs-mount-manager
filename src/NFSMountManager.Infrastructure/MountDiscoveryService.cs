using NFSMountManager.Application;
using NFSMountManager.Domain;

namespace NFSMountManager.Infrastructure;

public sealed class MountDiscoveryService(IProcessRunner runner) : IMountDiscoveryService
{
    private const string Root="/etc/systemd/system";
    public async Task<IReadOnlyList<DiscoveredMount>> DiscoverAsync(CancellationToken ct=default)
    {
        if(!Directory.Exists(Root)) return [];
        var files=Directory.EnumerateFiles(Root,"*.mount").Concat(Directory.EnumerateFiles(Root,"*.automount"));
        var parsed=files.Select(Parse).Where(x=>x is not null).Cast<ParsedUnit>().ToList();
        var list=new List<DiscoveredMount>();
        foreach(var m in parsed.Where(x=>x.Kind=="mount" && x.Where is not null))
        {
            var auto=parsed.FirstOrDefault(x=>x.Kind=="automount" && x.Where==m.Where);
            var bind=m.Type=="fuse.bindfs";
            var raw=bind?parsed.FirstOrDefault(x=>x.Kind=="mount" && x.Where==m.What):null;
            var rawAuto=raw is null?null:parsed.FirstOrDefault(x=>x.Kind=="automount" && x.Where==raw.Where);
            var state=await StateAsync(m.Name,ct);
            // list.Add(new(Path.GetFileName(m.Where),m.Where!,bind?m.What:null,bind?raw?.What:m.What,bind,m.Managed,m.Name,auto?.Name,raw?.Name,rawAuto?.Name,state));
            var visiblePath = m.Where!;
            var displayName = Path.GetFileName(visiblePath) ?? visiblePath;

            list.Add(new(
                displayName,
                visiblePath,
                bind ? m.What : null,
                bind ? raw?.What : m.What,
                bind,
                m.Managed,
                m.Name,
                auto?.Name,
                raw?.Name,
                rawAuto?.Name,
                state));
        }
        return list.OrderBy(x=>x.DisplayName,StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task<UnitState?> StateAsync(string name,CancellationToken ct)
    {
        var r=await runner.RunAsync("systemctl",["show",name,"--property=ActiveState,SubState,UnitFileState","--value"],ct);
        if(r.ExitCode!=0)return null; var p=r.Output.Split('\n',StringSplitOptions.RemoveEmptyEntries);
        return p.Length>=3?new(name,p[0],p[1],p[2]):null;
    }

    private static ParsedUnit? Parse(string file)
    {
        var lines=File.ReadAllLines(file); string? section=null,what=null,where=null,type=null;
        foreach(var raw in lines){var line=raw.Trim(); if(line.StartsWith('[')){section=line;continue;} var idx=line.IndexOf('='); if(idx<1)continue; var k=line[..idx];var v=line[(idx+1)..]; if(section=="[Mount]"){if(k=="What")what=v;if(k=="Where")where=v;if(k=="Type")type=v;} if(section=="[Automount]"&&k=="Where")where=v;}
        return new(Path.GetFileName(file),file.EndsWith(".automount")?"automount":"mount",what,where,type,lines.Any(x=>x.Contains("Managed-By=NFSMountManager",StringComparison.Ordinal)));
    }
    private sealed record ParsedUnit(string Name,string Kind,string? What,string? Where,string? Type,bool Managed);
}
