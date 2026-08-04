using NFSMountManager.Domain;

namespace NFSMountManager.Application;

public interface IMountDiscoveryService { Task<IReadOnlyList<DiscoveredMount>> DiscoverAsync(CancellationToken ct = default); }
public interface ISettingsService { Task<AppSettings> LoadAsync(CancellationToken ct = default); Task SaveAsync(AppSettings settings, CancellationToken ct = default); }
public interface IIdentityService { Task<(uint Uid, uint Gid)> GetCurrentIdentityAsync(CancellationToken ct = default); Task<RemoteIdentitySuggestion?> SuggestRemoteIdentityAsync(string remote, CancellationToken ct = default); }
public interface IPrivilegedHelperClient { Task<HelperResponse> ExecuteAsync(HelperRequest request, CancellationToken ct = default); }
public interface IMountPlanBuilder { Task<MountPlan> BuildAsync(CreateMountRequest request, CancellationToken ct = default); }
public interface IDolphinPlacesService { Task<DolphinPlacesResult> AddAsync(string path, string title, CancellationToken ct = default); }
public sealed record DolphinPlacesResult(bool Added);
