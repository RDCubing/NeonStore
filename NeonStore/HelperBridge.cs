using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.System;

namespace NeonStore
{
    public static class HelperBridge
    {
        private static readonly TimeSpan HeartbeatMaxAge = TimeSpan.FromSeconds(20);
        private static readonly Uri LoopbackDispatchUri = new Uri("http://127.0.0.1:28391/neonstore/dispatch");
        private static readonly Uri LoopbackHealthUri = new Uri("http://127.0.0.1:28391/neonstore/health");

        private static readonly HttpClient LoopbackClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(2)
        };

        public static async Task<bool> IsDaemonAliveAsync(StorageFolder neonFolder)
        {
            try
            {
                using (var resp = await LoopbackClient.GetAsync(LoopbackHealthUri))
                {
                    if (resp.IsSuccessStatusCode)
                        return true;
                }
            }
            catch
            {
                // Fall back to heartbeat file check below
            }

            if (neonFolder == null)
                return false;

            try
            {
                IStorageItem item = await neonFolder.TryGetItemAsync("helper.alive");
                StorageFile aliveFile = item as StorageFile;
                if (aliveFile == null)
                    return false;

                var props = await aliveFile.GetBasicPropertiesAsync();
                return (DateTimeOffset.UtcNow - props.DateModified) < HeartbeatMaxAge;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[HelperBridge.IsDaemonAliveAsync] " + ex.ToString());
                return false;
            }
        }

        public static async Task<bool> EnsureDaemonAsync(StorageFolder neonFolder, int waitMs = 3500)
        {
            if (await IsDaemonAliveAsync(neonFolder))
                return true;

            try
            {
                string pfn = Package.Current.Id.FamilyName;
                string wakeUri = string.Format(
                    "neonstore-helper://daemon?pfn={0}",
                    Uri.EscapeDataString(pfn));
                await Launcher.LaunchUriAsync(new Uri(wakeUri));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[HelperBridge.EnsureDaemonAsync] " + ex.ToString());
                return false;
            }

            int elapsed = 0;
            while (elapsed < waitMs)
            {
                await Task.Delay(250);
                elapsed += 250;
                if (await IsDaemonAliveAsync(neonFolder))
                    return true;
            }

            return false;
        }

        public static async Task DispatchAsync(
            StorageFolder neonFolder,
            string action,
            string taskId,
            Uri fallbackUri,
            string extraJsonFields = null,
            bool wakeIfMissing = true)
        {
            try
            {
                bool alive = await IsDaemonAliveAsync(neonFolder);
                if (!alive && wakeIfMissing)
                {
                    alive = await EnsureDaemonAsync(neonFolder);
                }

                if (alive)
                {
                    string pfn = string.Empty;
                    try { pfn = Package.Current.Id.FamilyName; } catch { }

                    string baseFields = string.IsNullOrWhiteSpace(extraJsonFields)
                        ? string.Empty
                        : extraJsonFields + ",";

                    string payload = string.Format(
                        "{{\"action\":\"{0}\",\"taskId\":\"{1}\",{2}\"pfn\":\"{3}\"}}",
                        EscapeJson(action),
                        EscapeJson(taskId),
                        baseFields,
                        EscapeJson(pfn));

                    using (var content = new StringContent(payload, Encoding.UTF8, "application/json"))
                    using (var resp = await LoopbackClient.PostAsync(LoopbackDispatchUri, content))
                    {
                        if (resp.IsSuccessStatusCode)
                        {
                            System.Diagnostics.Debug.WriteLine("[HelperBridge.DispatchAsync] Sent IPC over loopback: " + action + " (" + taskId + ")");
                            return;
                        }
                    }

                    throw new Exception("Loopback dispatch returned non-success status.");
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[HelperBridge.DispatchAsync] IPC failed, falling back: " + ex.ToString());
            }

            if (fallbackUri != null)
            {
                System.Diagnostics.Debug.WriteLine("[HelperBridge.DispatchAsync] URI fallback: " + fallbackUri.ToString());
                await Launcher.LaunchUriAsync(fallbackUri);
            }
        }

        public static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            return value
                .Replace("\\", "\\\\")
                .Replace("\"", "\\\"")
                .Replace("\r", "\\r")
                .Replace("\n", "\\n")
                .Replace("\t", "\\t");
        }
    }
}