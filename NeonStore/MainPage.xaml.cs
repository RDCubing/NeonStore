using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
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
using Windows.Storage;
using Windows.UI.Popups;

namespace NeonStore
{
    public sealed partial class MainPage : Page
    {
        private bool _isRedirectingToError = false;

        public MainPage()
        {
            this.InitializeComponent();
            this.DataContext = new MainViewModel();
        }

        public void SetHeaderText(string text)
        {
            TitleText.Text = text;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _isRedirectingToError = false;

            if (!NavigationErrorHelper.HasConnectionProfile() && !NavigationErrorHelper.HasLiveCatalog())
            {
                NavigateToErrorPage(NavigationErrorHelper.DefaultOfflineMessage);
            }
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            if (_isRedirectingToError)
                return;

            bool useStore =
                (bool?)ApplicationData.Current.LocalSettings.Values["UseStoreHeader"] ?? false;

            SetHeaderText(useStore ? "Store" : "NeonStore");

            bool reduceMotion =
                (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;

            if (!reduceMotion)
            {
                SlideInStoryboard.Begin();
            }
            else
            {
                MainPanelTransform.X = 0;
            }

            bool catalogLoaded = NavigationErrorHelper.HasLiveCatalog();
            Exception lastError = null;

            if (!catalogLoaded)
            {
                try
                {
                    await NeonStoreService.LoadAsync();
                    catalogLoaded = NavigationErrorHelper.HasLiveCatalog();
                }
                catch (Exception ex)
                {
                    lastError = ex;
                    System.Diagnostics.Debug.WriteLine("Page_Loaded LoadAsync ERROR: " + ex.Message);
                }
            }

            if (!catalogLoaded && (!NavigationErrorHelper.HasConnectionProfile() || lastError != null))
            {
                string message = lastError != null
                    ? NavigationErrorHelper.GetMessageForException(lastError, isLoadContext: true)
                    : NavigationErrorHelper.DefaultOfflineMessage;

                NavigateToErrorPage(
                    message,
                    lastError != null ? lastError.HResult : unchecked((int)0x80072EE7));
                return;
            }

            await LoadHomeAppUpdatesAsync(forceRefresh: false);

            var allApps = (NeonStoreService.NeonStore ?? Enumerable.Empty<AppItem>())
                .Concat(TopApp.TopApps ?? Enumerable.Empty<AppItem>());
            var _ = ReviewService.PopulateAppRatingsAsync(allApps, forceRefresh: false);
        }

        private async System.Threading.Tasks.Task LoadHomeAppUpdatesAsync(bool forceRefresh)
        {
            try
            {
                await PackageLookupService.RefreshInventoryAsync(forceRefresh);
                PackageLookupService.SyncBadge(NeonStoreService.NeonStore);
                var updates = new List<AppItem>();
                if (NeonStoreService.NeonStore != null)
                {
                    foreach (var app in NeonStoreService.NeonStore)
                    {
                        var status = PackageLookupService.GetAppStatus(app);
                        if (status != null && status.State == AppInstallState.UpdateAvailable)
                        {
                            updates.Add(app);
                            if (updates.Count >= 6)
                                break;
                        }
                    }
                }

                if (updates.Count > 0)
                {
                    HomeUpdatesGridView.ItemsSource = updates;
                    HomeUpdatesSection.Visibility = Visibility.Visible;
                }
                else
                {
                    HomeUpdatesGridView.ItemsSource = null;
                    HomeUpdatesSection.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("HomeUpdates ERROR: " + ex.Message);
                HomeUpdatesSection.Visibility = Visibility.Collapsed;
            }
        }

        public TextBlock TitleTextControl => TitleText;

        private void GoToApps_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            this.Frame.Navigate(typeof(Apps));
        }

        private void UpApps_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            this.Frame.Navigate(typeof(UploaderPage));
        }

        private void Pub_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            this.Frame.Navigate(typeof(Publishers));
        }

        private void TopApps_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            this.Frame.Navigate(typeof(TopApps));
        }

        private void CatApps_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            this.Frame.Navigate(typeof(CategoriesPage));
        }

        private void Settings_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            var flyout = new Personalization();
            flyout.Show();
        }

        private void CatGrid_ItemClick(object sender, ItemClickEventArgs e)
        {
            string category = e.ClickedItem as string;

            if (string.IsNullOrEmpty(category))
                return;

            Frame.Navigate(typeof(CategoryAppsPage), category);
        }

        private void AppsGrid_ItemClick(object sender, ItemClickEventArgs e)
        {
            var app = (AppItem)e.ClickedItem;

            AppState.SelectedApp = app;

            Frame.Navigate(typeof(SelectedApp), app);
        }

        private void QuoteTileLTS_Click(object sender, RoutedEventArgs e)
        {
            NavigateToApp("QuoteTile LTS");
        }

        private void LiveText_Click(object sender, RoutedEventArgs e)
        {
            NavigateToApp("Live Text 8.1");
        }

        private void QuoteTile_Click(object sender, RoutedEventArgs e)
        {
            NavigateToApp("QuoteTile");
        }

        private void Chris_Click(object sender, RoutedEventArgs e)
        {
            NavigateToApp("ChrisRLillo Music");
        }

        private void OctoStore_Click(object sender, RoutedEventArgs e)
        {
            NavigateToApp("OctoStore");
        }

        private void Accounts_Click(object sender, RoutedEventArgs e)
        {
            var flyout = new Account();
            flyout.Show();
        }

        private void Downloads_Click(object sender, RoutedEventArgs e)
        {
            var flyout = new Downloads();
            flyout.Show();
        }

        private void CategoryList_ItemClick(object sender, ItemClickEventArgs e)
        {
            string category = e.ClickedItem as string;
            if (!string.IsNullOrWhiteSpace(category))
            {
                Frame.Navigate(typeof(Apps), "Category:" + category);
            }
        }

        private void NavigateToApp(string id)
        {
            var app = NeonStoreService.NeonStore?
                .FirstOrDefault(a =>
                    string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a.Title, id, StringComparison.OrdinalIgnoreCase));

            if (app == null)
            {
                System.Diagnostics.Debug.WriteLine(id + " not found");
                return;
            }

            AppState.SelectedApp = app;
            Frame.Navigate(typeof(SelectedApp), app);
        }

        private void Tile_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            string targetId = button?.Tag as string;

            if (!string.IsNullOrEmpty(targetId))
            {
                NavigateToApp(targetId);
            }
        }

        private async void Refresh_Click(object sender, RoutedEventArgs e)
        {
            var btn = sender as Button;
            try
            {
                if (btn != null)
                    btn.IsEnabled = false;

                System.Diagnostics.Debug.WriteLine("NeonStore: Manual refresh triggered");

                await NeonStoreService.LoadAsync();
                await LoadHomeAppUpdatesAsync(forceRefresh: true);
                PackageLookupService.SyncBadge(NeonStoreService.NeonStore);
                var allApps = (NeonStoreService.NeonStore ?? Enumerable.Empty<AppItem>())
                    .Concat(TopApp.TopApps ?? Enumerable.Empty<AppItem>());
                var _ = ReviewService.PopulateAppRatingsAsync(allApps, forceRefresh: true);

                System.Diagnostics.Debug.WriteLine("NeonStore: Refresh complete ✔");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Refresh ERROR: " + ex.Message);

                if (!NavigationErrorHelper.HasLiveCatalog())
                {
                    NavigateToErrorPage(
                        NavigationErrorHelper.GetMessageForException(ex, isLoadContext: false),
                        ex.HResult);
                }
                else
                {
                    try
                    {
                        await new MessageDialog(
                            "Couldn't refresh the catalog right now. Showing cached items.",
                            "Refresh Failed").ShowAsync();
                    }
                    catch { }
                }
            }
            finally
            {
                if (btn != null)
                    btn.IsEnabled = true;
            }
        }

        private void NavigateToErrorPage(string message, int? hresult = null)
        {
            _isRedirectingToError = NavigationErrorHelper.TryNavigateToError(
                Frame,
                message,
                hresult,
                typeof(MainPage),
                null,
                clearBackStackOnRetry: true);
        }

        private void SeeAllUpdates_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(typeof(AppUpdates));
        }
    }
}