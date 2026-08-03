using System.Text.Json;
using NFSMountManager.Application;
using NFSMountManager.Domain;
using NFSMountManager.Infrastructure;

static async Task<int> RunAsync(string[] args)
{
    HelperResponse response;
    try
    {
        if (args.Length != 1) throw new ArgumentException("Expected one encoded request.");
        var json=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(args[0]));
        var request=JsonSerializer.Deserialize<HelperRequest>(json) ?? throw new InvalidDataException("Invalid request.");
        var runner=new ProcessRunner(); var builder=new MountPlanBuilder(new SystemdEscaper(runner));
        response=request.Operation switch
        {
            "create" => await CreateAsync(request.Create ?? throw new ArgumentException("Missing create payload."),builder,runner),
            "start" or "stop" or "enable" or "disable" => await UnitActionAsync(request.Operation,request.UnitName,runner),
            _ => throw new ArgumentException("Unsupported operation.")
        };
    }
    catch(Exception ex){response=new(false,ex.Message);}
    Console.WriteLine(JsonSerializer.Serialize(response));
    return response.Success?0:1;
}

static async Task<HelperResponse> CreateAsync(CreateMountRequest request,IMountPlanBuilder builder,IProcessRunner runner)
{
    var plan=await builder.BuildAsync(request); var written=new List<string>();
    foreach(var dir in plan.Directories) SecureCreateDirectory(dir);
    foreach(var unit in plan.Units)
    {
        var destination=Path.Combine("/etc/systemd/system",unit.Name);
        if(File.Exists(destination))
        {
            if(!request.OverwriteExisting) throw new IOException($"{destination} already exists.");
            File.Copy(destination,$"{destination}.nfsmountmanager-backup-{DateTime.UtcNow:yyyyMMddHHmmss}",false);
        }
        AtomicWrite(destination,unit.Content); written.Add(destination);
    }
    var verify=await runner.RunAsync("systemd-analyze",["verify",..written]);
    if(verify.ExitCode!=0) throw new InvalidOperationException(verify.Error);
    EnsureSuccess(await runner.RunAsync("systemctl",["daemon-reload"]));
    foreach(var unit in plan.AutomountUnitsToEnable) EnsureSuccess(await runner.RunAsync("systemctl",["enable","--now",unit]));
    return new(true,"Mount created.",written);
}

static async Task<HelperResponse> UnitActionAsync(string operation,string? unit,IProcessRunner runner)
{
    if(string.IsNullOrWhiteSpace(unit)||unit.Contains('/')||(!unit.EndsWith(".mount")&&!unit.EndsWith(".automount"))) throw new ArgumentException("Invalid unit name.");
    var args=operation switch {"start"=>new[]{"start",unit},"stop"=>new[]{"stop",unit},"enable"=>new[]{"enable",unit},"disable"=>new[]{"disable",unit},_=>throw new ArgumentOutOfRangeException()};
    var r=await runner.RunAsync("systemctl",args); EnsureSuccess(r); return new(true,$"{operation} completed for {unit}.");
}

static void SecureCreateDirectory(string path)
{
    var full=Path.GetFullPath(path); if(!full.StartsWith("/mnt/",StringComparison.Ordinal)&&full!="/mnt") throw new UnauthorizedAccessException("Mount directories must be below /mnt.");
    Directory.CreateDirectory(full);
}
static void AtomicWrite(string destination,string content)
{
    var temp=$"{destination}.tmp-{Guid.NewGuid():N}"; File.WriteAllText(temp,content); File.SetUnixFileMode(temp,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.GroupRead|UnixFileMode.OtherRead); File.Move(temp,destination,true);
}
static void EnsureSuccess(ProcessResult result){if(result.ExitCode!=0)throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.Error)?result.Output:result.Error);}

return await RunAsync(args);
