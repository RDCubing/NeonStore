using System;
using System.IO;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;

namespace NeonStore
{
    public static class HelperBackgroundRunner
    {
        private static readonly TimeSpan InventoryCacheMaxAge = TimeSpan.FromMinutes(5);

        public static async Task<string> TryReadCachedInventoryAsync(bool ignoreMaxAge = false)
        {
            try
            {
                StorageFolder pictures = KnownFolders.PicturesLibrary;
                IStorageItem folderItem = await pictures.TryGetItemAsync("NeonStore");
                StorageFolder neonFolder = folderItem as StorageFolder;
                if (neonFolder == null)
                    return null;

                IStorageItem item = await neonFolder.TryGetItemAsync("inventory.json");
                StorageFile file = item as StorageFile;
                if (file == null)
                    return null;

                if (!ignoreMaxAge)
                {
                    var props = await file.GetBasicPropertiesAsync();
                    if (DateTimeOffset.UtcNow - props.DateModified > InventoryCacheMaxAge)
                        return null;
                }

                return await FileIO.ReadTextAsync(file);
            }
            catch
            {
                return null;
            }
        }

        public static Task<bool> TryTriggerInventoryUriAsync(string taskId, bool allowDesktopSwitch)
        {
            if (!allowDesktopSwitch || string.IsNullOrWhiteSpace(taskId))
                return Task.FromResult(false);

            Uri uri = new Uri(string.Format(
                "neonstore-helper://inventory?taskId={0}",
                Uri.EscapeDataString(taskId)));

            return Launcher.LaunchUriAsync(uri).AsTask();
        }

        public static Task<bool> LaunchActionUriAsync(Uri actionUri, bool allowDesktopSwitch)
        {
            if (!allowDesktopSwitch || actionUri == null)
                return Task.FromResult(false);

            return Launcher.LaunchUriAsync(actionUri).AsTask();
        }
    }
}