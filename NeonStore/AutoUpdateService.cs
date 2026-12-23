using System;
using System.IO;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.ApplicationModel;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.Web.Http;

namespace NeonStore
{
    public enum UpdateResult
    {
        Available,
        UpToDate,
        Failed
    }

    public class AutoUpdateService
    {
        public static async Task<UpdateResult> CheckAsync(bool navigateIfAvailable = true)
        {
            try
            {
                string updateUrl =
                    "https://raw.githubusercontent.com/RDCubing/geekhubapi/main/update.json?t="
                    + DateTime.UtcNow.Ticks;

                HttpClient client = new HttpClient();
                string json = await client.GetStringAsync(new Uri(updateUrl));

                UpdateInfo update = JsonConvert.DeserializeObject<UpdateInfo>(json);
                if (update == null || string.IsNullOrWhiteSpace(update.Version) || string.IsNullOrWhiteSpace(update.DownloadUrl))
                    return UpdateResult.Failed;

                Version current = GetAppVersion();
                Version latest;
                if (!PackageLookupService.TryParseNormalizedVersion(update.Version, out latest))
                    return UpdateResult.Failed;

                if (latest > current)
                {
                    var navInfo = new NeonStoreUpdateInfo
                    {
                        LatestVersion = update.Version,
                        DownloadUrl = update.DownloadUrl,
                        Changelog = update.Message,
                        FileName = Path.GetFileName(new Uri(update.DownloadUrl).LocalPath)
                    };

                    App.PendingUpdateInfo = navInfo;

                    if (navigateIfAvailable)
                    {
                        var rootFrame = Window.Current.Content as Frame;
                        if (rootFrame != null)
                        {
                            if (rootFrame.Content is Welcome)
                            {
                                App.HasPendingUpdate = true;
                            }
                            else if (rootFrame.CurrentSourcePageType != typeof(UpdateAvailablePage))
                            {
                                rootFrame.Navigate(typeof(UpdateAvailablePage), navInfo);
                            }
                        }
                    }

                    return UpdateResult.Available;
                }

                return UpdateResult.UpToDate;
            }
            catch
            {
                return UpdateResult.Failed;
            }
        }

        private static Version GetAppVersion()
        {
            var v = Package.Current.Id.Version;
            return new Version(v.Major, v.Minor, v.Build, v.Revision);
        }
    }
}