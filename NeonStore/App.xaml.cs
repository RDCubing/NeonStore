using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.Foundation;
using Windows.Foundation.Collections;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Data;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.Web.Http;
using Windows.UI.ApplicationSettings;
using Windows.System;
using Newtonsoft.Json;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;
using Windows.UI.Popups;
using Windows.Storage;

namespace NeonStore
{
    sealed partial class App : Application
    {
        public static bool HasPendingUpdate { get; set; } = false;
        public static NeonStoreUpdateInfo PendingUpdateInfo { get; set; } = null;

        public App()
        {
            this.InitializeComponent();
            this.Suspending += OnSuspending;
        }

        public void StartLiveTiles()
        {
            UpdateRandomTopAppTile();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
#if DEBUG
            if (System.Diagnostics.Debugger.IsAttached)
            {
                this.DebugSettings.EnableFrameRateCounter = true;
            }
#endif

            Frame rootFrame = Window.Current.Content as Frame;

            if (rootFrame == null)
            {
                rootFrame = new Frame();
                rootFrame.Language = Windows.Globalization.ApplicationLanguages.Languages[0];
                rootFrame.NavigationFailed += OnNavigationFailed;

                if (e.PreviousExecutionState == ApplicationExecutionState.Terminated)
                {
                    // TODO: Load state from previously suspended application
                }

                Window.Current.Content = rootFrame;
            }

            var localSettings = ApplicationData.Current.LocalSettings.Values;
            if (!localSettings.ContainsKey("AutoUpdate"))
                localSettings["AutoUpdate"] = true;
            if (!localSettings.ContainsKey("Toast"))
                localSettings["Toast"] = true;
            if (!localSettings.ContainsKey("HolidayThemes"))
                localSettings["HolidayThemes"] = true;

            ThemeManager.ApplyAccent();
            SettingsPane.GetForCurrentView().CommandsRequested += OnCommandsRequested;

            if (rootFrame.Content == null)
            {
                rootFrame.Navigate(typeof(Splash), e.Arguments);
            }

            Window.Current.Activate();

            // Non-blocking background helper sync
            var _ = SyncBundledHelperAsync();
        }

        private async Task SyncBundledHelperAsync()
        {
            try
            {
                var installedLocation = Windows.ApplicationModel.Package.Current.InstalledLocation;
                IStorageItem pkgItem = await installedLocation.TryGetItemAsync("NeonStore.Helper.exe");
                StorageFile packagedHelper = pkgItem as StorageFile;
                if (packagedHelper == null)
                    return;

                StorageFolder pictures = KnownFolders.PicturesLibrary;
                StorageFolder neonStoreFolder = await pictures.CreateFolderAsync(
                    "NeonStore",
                    CreationCollisionOption.OpenIfExists);

                var pkgProps = await packagedHelper.GetBasicPropertiesAsync();
                IStorageItem existingItem = await neonStoreFolder.TryGetItemAsync("NeonStore.Helper.exe");
                StorageFile existingHelper = existingItem as StorageFile;

                if (existingHelper != null)
                {
                    var existingProps = await existingHelper.GetBasicPropertiesAsync();
                    if (existingProps.Size == pkgProps.Size &&
                        existingProps.DateModified >= pkgProps.DateModified)
                    {
                        return; // Already up to date
                    }
                }

                await packagedHelper.CopyAsync(
                    neonStoreFolder,
                    "NeonStore.Helper.exe",
                    NameCollisionOption.ReplaceExisting);
            }
            catch
            {
                // Likely locked because helper is currently running; will retry on next launch
            }
        }

        public void RefreshLiveTiles()
        {
            UpdateRandomTopAppTile();
        }

        private void UpdateRandomTopAppTile()
        {
            var catalog = NeonStoreService.NeonStore;
            if (catalog == null || catalog.Count == 0)
                return;

            var topApps = catalog
                .Where(a => a.TopApp == "Yes")
                .ToList();

            if (topApps.Count == 0)
                topApps = catalog.ToList();

            var updater = TileUpdateManager.CreateTileUpdaterForApplication();
            updater.EnableNotificationQueue(true);
            updater.Clear();

            Random random = new Random();

            var localSettings = ApplicationData.Current.LocalSettings;
            bool alternateOrder = (bool)(localSettings.Values["TileAlternateState"] ?? false);
            localSettings.Values["TileAlternateState"] = !alternateOrder;

            Func<AppItem> pickDistinctApp = () => topApps[random.Next(topApps.Count)];

            Action<string> pushSingleAppTile = (tag) =>
            {
                var singleApp = pickDistinctApp();
                TileService.UpdateTile(singleApp, tag);
            };

            Action<string> pushCategoryTile = (tag) =>
            {
                var categories = catalog
                    .Select(a => a.Category)
                    .Where(c => !string.IsNullOrEmpty(c))
                    .Distinct()
                    .ToList();

                if (categories.Count > 0)
                {
                    string randomCat = categories[random.Next(categories.Count)];
                    var categoryApps = catalog
                        .Where(a => a.Category == randomCat)
                        .OrderBy(_ => random.Next())
                        .Take(3)
                        .ToList();

                    TileService.UpdateTopAppsTile(categoryApps, randomCat, tag);
                }
                else
                {
                    pushSingleAppTile(tag);
                }
            };

            // 4 main rotating tiles in alternating order
            if (!alternateOrder)
            {
                pushSingleAppTile("Queue1");
                pushCategoryTile("Queue2");
                pushSingleAppTile("Queue3");
                pushCategoryTile("Queue4");
            }
            else
            {
                pushCategoryTile("Queue1");
                pushSingleAppTile("Queue2");
                pushCategoryTile("Queue3");
                pushSingleAppTile("Queue4");
            }

            // Additional 5th queue item when updates are available
            int updateCount = PackageLookupService.GetAvailableUpdateCount(catalog);
            if (updateCount > 0)
            {
                TileService.UpdateUpdatesAvailableTile(updateCount, "QueueUpdates");
            }
        }

        void OnNavigationFailed(object sender, NavigationFailedEventArgs e)
        {
            throw new Exception("Failed to load Page " + e.SourcePageType.FullName);
        }

        private void OnSuspending(object sender, SuspendingEventArgs e)
        {
            var deferral = e.SuspendingOperation.GetDeferral();
            deferral.Complete();
        }

        protected override async void OnActivated(IActivatedEventArgs args)
        {
            base.OnActivated(args);

            if (args.Kind == ActivationKind.Protocol)
            {
                var protocolArgs = (ProtocolActivatedEventArgs)args;
                Uri uri = protocolArgs.Uri;

                if (uri.Host.Equals("auth", StringComparison.OrdinalIgnoreCase))
                {
                    var decoder = new Windows.Foundation.WwwFormUrlDecoder(uri.Query);

                    string token = null;
                    string username = null;
                    string avatar = null;

                    foreach (var entry in decoder)
                    {
                        if (entry.Name == "token") token = entry.Value;
                        else if (entry.Name == "username") username = Uri.UnescapeDataString(entry.Value);
                        else if (entry.Name == "avatar") avatar = Uri.UnescapeDataString(entry.Value);
                    }

                    if (!string.IsNullOrEmpty(token))
                    {
                        AuthService.SaveSession(token, username, avatar);
                        await AuthService.SyncProfileAsync();

                        Window.Current.Activate();

                        await new MessageDialog(
                            $"Welcome back, {AuthService.CurrentUsername}!",
                            "Discord Sign In Successful"
                        ).ShowAsync();
                    }
                }
            }
        }

        private void OnCommandsRequested(
            Windows.UI.ApplicationSettings.SettingsPane sender,
            Windows.UI.ApplicationSettings.SettingsPaneCommandsRequestedEventArgs args)
        {
            args.Request.ApplicationCommands.Clear();

            args.Request.ApplicationCommands.Add(
                new SettingsCommand("openWelcome", "What's New", (p) =>
                {
                    var frame = Window.Current.Content as Frame;
                    if (frame != null)
                        frame.Navigate(typeof(Welcome));
                }));

            args.Request.ApplicationCommands.Add(
                new SettingsCommand("openuploader", "App Uploader", (p) =>
                {
                    var frame = Window.Current.Content as Frame;
                    if (frame != null)
                        frame.Navigate(typeof(UploaderPage));
                }));

            args.Request.ApplicationCommands.Add(
                new SettingsCommand("updates", "Updates", (p) =>
                {
                    var frame = Window.Current.Content as Frame;
                    if (frame != null)
                        frame.Navigate(typeof(AppUpdates));
                }));

            args.Request.ApplicationCommands.Add(
                new Windows.UI.ApplicationSettings.SettingsCommand(
                    "downloads",
                    "Downloads",
                    handler => { new Downloads().Show(); }));

            args.Request.ApplicationCommands.Add(
                new Windows.UI.ApplicationSettings.SettingsCommand(
                    "settings",
                    "Settings",
                    handler => { new Personalization().Show(); }));

            args.Request.ApplicationCommands.Add(
                new SettingsCommand("account", "Account", (p) =>
                {
                    var frame = Window.Current.Content as Frame;
                    if (frame != null)
                        frame.Navigate(typeof(NewAccount));
                }));

            args.Request.ApplicationCommands.Add(
                new Windows.UI.ApplicationSettings.SettingsCommand(
                    "feedback",
                    "Send Feedback",
                    handler => { new Feedback().Show(); }));

            args.Request.ApplicationCommands.Add(
                new Windows.UI.ApplicationSettings.SettingsCommand(
                    "about",
                    "About",
                    handler => { new About().Show(); }));
        }
    }
}