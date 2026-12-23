using NeonStore.Common;
using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace NeonStore
{
    public class AppUpdateItem
    {
        public string AppName { get; set; }
        public string LogoUrl { get; set; }
        public string VersionSummary { get; set; }
        public object App { get; set; }
    }

    public sealed partial class AppUpdates : Page
    {
        private NavigationHelper navigationHelper;
        private ObservableDictionary defaultViewModel = new ObservableDictionary();
        private ObservableCollection<AppUpdateItem> _availableUpdates = new ObservableCollection<AppUpdateItem>();

        public ObservableDictionary DefaultViewModel
        {
            get { return this.defaultViewModel; }
        }

        public NavigationHelper NavigationHelper
        {
            get { return this.navigationHelper; }
        }

        public AppUpdates()
        {
            this.InitializeComponent();
            this.navigationHelper = new NavigationHelper(this);
            this.navigationHelper.LoadState += navigationHelper_LoadState;
            this.navigationHelper.SaveState += navigationHelper_SaveState;

            UpdatesListView.ItemsSource = _availableUpdates;

            var v = Package.Current.Id.Version;
            CurrentVersionText.Text = string.Format("Installed version: v{0}.{1}.{2}.{3}", v.Major, v.Minor, v.Build, v.Revision);
        }

        private async void navigationHelper_LoadState(object sender, LoadStateEventArgs e)
        {
            bool reduceMotion = (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;
            if (!reduceMotion)
            {
                ContentEnterStoryboard.Begin();
            }
            else
            {
                ContentSlideTransform.X = 0;
                MainContentGrid.Opacity = 1;
            }

            await ScanInstalledAppsAsync(forceRefresh: false);
        }

        private void navigationHelper_SaveState(object sender, SaveStateEventArgs e)
        {
        }

        // NeonStore self-update check (merged from Updates.xaml.cs)
        private async void CheckForUpdates_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CheckSelfUpdateBtn.IsEnabled = false;
                UpdateProgressRing.Visibility = Visibility.Visible;
                UpdateProgressRing.IsActive = true;

                UpdateStatusText.Text = "Connecting...";
                await Task.Delay(400);

                UpdateStatusText.Text = "Downloading update metadata...";
                await Task.Delay(400);

                var result = await AutoUpdateService.CheckAsync(navigateIfAvailable: true);

                if (result == UpdateResult.Available)
                {
                    UpdateStatusText.Text = "Update available!";
                }
                else if (result == UpdateResult.UpToDate)
                {
                    UpdateStatusText.Text = "You're running the latest version.";
                }
                else
                {
                    UpdateStatusText.Text = "Update check failed.";
                }
            }
            catch (Exception ex)
            {
                UpdateStatusText.Text = "Update check failed.";
                await new MessageDialog(ex.Message, "Update Error").ShowAsync();
            }
            finally
            {
                UpdateProgressRing.IsActive = false;
                UpdateProgressRing.Visibility = Visibility.Collapsed;
                CheckSelfUpdateBtn.IsEnabled = true;
            }
        }

        private async void ScanAppsBtn_Click(object sender, RoutedEventArgs e)
        {
            await ScanInstalledAppsAsync(forceRefresh: true);
            PackageLookupService.SyncBadge(NeonStoreService.NeonStore);
        }

        private async Task ScanInstalledAppsAsync(bool forceRefresh)
        {
            bool reduceMotion = (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;

            try
            {
                ScanAppsBtn.IsEnabled = false;
                AppScanStatusText.Text = "Scanning installed apps...";
                _availableUpdates.Clear();

                if (!reduceMotion)
                    ScanGlyphSpinStoryboard.Begin();

                await PackageLookupService.RefreshInventoryAsync(forceRefresh);

                foreach (var app in NeonStoreService.NeonStore)
                {
                    var status = PackageLookupService.GetAppStatus(app);
                    if (status != null && status.State == AppInstallState.UpdateAvailable)
                    {
                        string installedVer = (status.InstalledPackage != null && !string.IsNullOrWhiteSpace(status.InstalledPackage.version))
                            ? status.InstalledPackage.version.Trim()
                            : status.InstalledVersionText;

                        string availableVer = app.Version != null ? app.Version.Trim() : string.Empty;

                        _availableUpdates.Add(new AppUpdateItem
                        {
                            AppName = app.Title,
                            LogoUrl = app.ImagePath,
                            VersionSummary = string.Format(
                                "Installed: v{0}  →  Available: v{1}",
                                installedVer,
                                availableVer),
                            App = app
                        });
                    }
                }

                if (_availableUpdates.Count == 0)
                {
                    AppScanStatusText.Text = "All installed NeonStore apps are up to date.";
                }
                else if (_availableUpdates.Count == 1)
                {
                    AppScanStatusText.Text = "1 app update available.";
                }
                else
                {
                    AppScanStatusText.Text = string.Format("{0} app updates available.", _availableUpdates.Count);
                }
            }
            catch (Exception ex)
            {
                AppScanStatusText.Text = "Could not scan installed apps: " + ex.Message;
            }
            finally
            {
                ScanGlyphSpinStoryboard.Stop();
                ScanGlyphRotate.Angle = 0;
                ScanAppsBtn.IsEnabled = true;
            }
        }

        private void UpdatesListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            var item = e.ClickedItem as AppUpdateItem;
            if (item != null && item.App != null)
            {
                this.Frame.Navigate(typeof(SelectedApp), item.App);
            }
        }

        private void OpenAppUpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            if (btn != null && btn.Tag != null)
            {
                this.Frame.Navigate(typeof(SelectedApp), btn.Tag);
            }
        }

        #region NavigationHelper registration

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            navigationHelper.OnNavigatedTo(e);
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            navigationHelper.OnNavigatedFrom(e);
        }

        #endregion
    }
}