using System.Text;
using System.Text.Json;
using NFSMountManager.Domain;
using NFSMountManager.Infrastructure;

namespace NFSMountManager.Helper;

internal static class Program
{
    private static async Task<int> RunAsync(string[] args)
    {
        HelperResponse response;
        try
        {
            var request = DeserializeRequest(args);
            var runner = new ProcessRunner();
            var builder = new NFSMountManager.Application.MountPlanBuilder(new SystemdEscaper(runner));
            var service = new PrivilegedOperationService(runner, builder);
            response = await service.ExecuteAsync(request);
        }
        catch (Exception ex)
        {
            response = new(false, ex.Message);
        }

        Console.WriteLine(JsonSerializer.Serialize(response, HelperJsonContext.Default.HelperResponse));
        return response.Success ? 0 : 1;
    }

    private static HelperRequest DeserializeRequest(string[] args)
    {
        if (args.Length != 1 || string.IsNullOrWhiteSpace(args[0]))
            throw new ArgumentException("Expected one encoded request.");
        if (args[0].Length > 1_000_000)
            throw new ArgumentException("Encoded request is too large.");

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(args[0]);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("Encoded request is not valid base64.", ex);
        }

        var request = JsonSerializer.Deserialize(Encoding.UTF8.GetString(bytes), HelperJsonContext.Default.HelperRequest);
        return request ?? throw new InvalidDataException("Invalid request.");
    }

    public static async Task<int> Main(string[] args) => await RunAsync(args);
}
