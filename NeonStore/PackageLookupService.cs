using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Storage;
using Windows.System;

namespace NeonStore
{
    public enum AppInstallState
    {
        NotInstalled,
        UpdateAvailable,
        UpToDate,
        InstalledNewer
    }

    public class InstalledPackageEntry
    {
        public string name { get; set; }
        public string familyName { get; set; }
        public string fullName { get; set; }
        public string version { get; set; }
    }

    public class InstalledAppStatus
    {
        public AppInstallState State { get; set; }
        public InstalledPackageEntry InstalledPackage { get; set; }
        public Version InstalledVersion { get; set; }
        public Version CatalogVersion { get; set; }

        public string InstalledVersionText =>
            InstalledVersion != null
                ? string.Format("{0}.{1}.{2}.{3}", InstalledVersion.Major, InstalledVersion.Minor, InstalledVersion.Build, InstalledVersion.Revision)
                : string.Empty;

        public string InstalledPackageFullName =>
            InstalledPackage != null ? InstalledPackage.fullName : string.Empty;
    }

    public static class PackageLookupService
    {
        private static readonly Dictionary<string, InstalledPackageEntry> _byPackageId =
            new Dictionary<string, InstalledPackageEntry>(StringComparer.OrdinalIgnoreCase);

        private static DateTime _lastLoadUtc = DateTime.MinValue;
        private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(2);

        public static void InvalidateCache()
        {
            _byPackageId.Clear();
            _lastLoadUtc = DateTime.MinValue;
            BadgeService.Clear();
        }

        /// <summary>
        /// Triggers neonstore-helper://inventory?taskId=... and waits for inventory_{taskId}.json.
        /// Falls back to a cached inventory.json if the helper does not respond.
        /// </summary>
        public static async Task<bool> RefreshInventoryAsync(bool force = false)
        {
            if (!force && _byPackageId.Count > 0 && (DateTime.UtcNow - _lastLoadUtc) < CacheTtl)
                return true;

            try
            {
                StorageFolder pictures = KnownFolders.PicturesLibrary;
                StorageFolder neonFolder = await pictures.CreateFolderAsync(
                    "NeonStore",
                    CreationCollisionOption.OpenIfExists);

                string taskId = Guid.NewGuid().ToString("N");
                string inventoryFileName = string.Format("inventory_{0}.json", taskId);
                string statusFileName = string.Format("status_{0}.txt", taskId);
                var fallbackUri = new Uri(string.Format("neonstore-helper://inventory?taskId={0}", Uri.EscapeDataString(taskId)));

                // <-- PUT IT HERE (replaces direct Launcher.LaunchUriAsync)
                await HelperBridge.DispatchAsync(
                    neonFolder,
                    action: "inventory",
                    taskId: taskId,
                    fallbackUri: fallbackUri,
                    wakeIfMissing: true);

                // Poll up to 8 seconds for helper response
                DateTime start = DateTime.UtcNow;
                StorageFile inventoryFile = null;

                while ((DateTime.UtcNow - start).TotalSeconds < 8)
                {
                    await Task.Delay(250);

                    IStorageItem item = await neonFolder.TryGetItemAsync(inventoryFileName);
                    if (item is StorageFile)
                    {
                        inventoryFile = (StorageFile)item;
                        break;
                    }
                }

                if (inventoryFile != null)
                {
                    string json = await FileIO.ReadTextAsync(inventoryFile);
                    LoadFromJson(json);

                    // Clean up temp files
                    try { await inventoryFile.DeleteAsync(StorageDeleteOption.PermanentDelete); } catch { }
                    try
                    {
                        IStorageItem statusItem = await neonFolder.TryGetItemAsync(statusFileName);
                        if (statusItem != null)
                            await statusItem.DeleteAsync(StorageDeleteOption.PermanentDelete);
                    }
                    catch { }

                    return true;
                }

                // Fallback to shared inventory.json if present
                IStorageItem fallbackItem = await neonFolder.TryGetItemAsync("inventory.json");
                if (fallbackItem is StorageFile)
                {
                    string json = await FileIO.ReadTextAsync((StorageFile)fallbackItem);
                    LoadFromJson(json);
                    return true;
                }
            }
            catch
            {
                // Helper not registered or access denied
            }

            return false;
        }

        private static void LoadFromJson(string json)
        {
            _byPackageId.Clear();

            if (string.IsNullOrWhiteSpace(json))
                return;

            var entries = JsonConvert.DeserializeObject<List<InstalledPackageEntry>>(json);
            if (entries == null)
                return;

            foreach (var entry in entries)
            {
                if (!string.IsNullOrWhiteSpace(entry.name))
                    _byPackageId[entry.name.Trim()] = entry;

                if (!string.IsNullOrWhiteSpace(entry.familyName))
                    _byPackageId[entry.familyName.Trim()] = entry;
            }

            _lastLoadUtc = DateTime.UtcNow;

            if (NeonStoreService.NeonStore != null && NeonStoreService.NeonStore.Count > 0)
            {
                int updateCount = GetAvailableUpdateCount(NeonStoreService.NeonStore);
                BadgeService.SyncUpdateCount(updateCount);
            }
        }

        public static InstalledAppStatus GetAppStatus(AppItem app)
        {
            if (app == null || string.IsNullOrWhiteSpace(app.packageId))
                return new InstalledAppStatus { State = AppInstallState.NotInstalled };

            InstalledPackageEntry pkg;
            if (!_byPackageId.TryGetValue(app.packageId.Trim(), out pkg))
                return new InstalledAppStatus { State = AppInstallState.NotInstalled };

            Version installedVer;
            Version catalogVer;

            TryParseNormalizedVersion(pkg.version, out installedVer);
            if (!TryParseNormalizedVersion(app.Version, out catalogVer) || installedVer == null)
            {
                return new InstalledAppStatus
                {
                    State = AppInstallState.UpToDate,
                    InstalledPackage = pkg,
                    InstalledVersion = installedVer
                };
            }

            int cmp = catalogVer.CompareTo(installedVer);
            AppInstallState state =
                cmp > 0 ? AppInstallState.UpdateAvailable :
                cmp == 0 ? AppInstallState.UpToDate :
                AppInstallState.InstalledNewer;

            return new InstalledAppStatus
            {
                State = state,
                InstalledPackage = pkg,
                InstalledVersion = installedVer,
                CatalogVersion = catalogVer
            };
        }

        public static int GetAvailableUpdateCount(IEnumerable<AppItem> catalog)
        {
            if (catalog == null)
                return 0;

            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;

            foreach (var app in catalog)
            {
                if (app == null)
                    continue;

                string key = !string.IsNullOrWhiteSpace(app.packageId)
                    ? app.packageId.Trim()
                    : (app.Id ?? app.Title ?? string.Empty).Trim();

                if (!string.IsNullOrEmpty(key) && !seenKeys.Add(key))
                    continue;

                var status = GetAppStatus(app);
                if (status != null && status.State == AppInstallState.UpdateAvailable)
                    count++;
            }

            return count;
        }

        public static int SyncBadge(IEnumerable<AppItem> catalog = null)
        {
            var source = catalog ?? NeonStoreService.NeonStore;
            int updateCount = GetAvailableUpdateCount(source);
            BadgeService.SyncUpdateCount(updateCount);

            var app = Windows.UI.Xaml.Application.Current as App;
            if (app != null)
            {
                app.RefreshLiveTiles();
            }

            return updateCount;
        }

        public static string FormatUpdateBadgeText(int updateCount)
        {
            if (updateCount <= 0)
                return string.Empty;

            return updateCount == 1
                ? "1 update available"
                : string.Format("{0} updates available", updateCount);
        }

        public static bool TryParseNormalizedVersion(string rawVersion, out Version normalized)
        {
            normalized = null;
            if (string.IsNullOrWhiteSpace(rawVersion))
                return false;

            string cleaned = rawVersion.Trim().TrimStart('v', 'V');
            int dashIndex = cleaned.IndexOf('-');
            if (dashIndex > 0)
                cleaned = cleaned.Substring(0, dashIndex);

            string[] parts = cleaned.Split('.');
            if (parts.Length == 0 || parts.Length > 4)
                return false;

            int[] nums = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                int val;
                if (!int.TryParse(parts[i], out val) || val < 0)
                    return false;
                nums[i] = val;
            }

            normalized = new Version(nums[0], nums[1], nums[2], nums[3]);
            return true;
        }
    }
}