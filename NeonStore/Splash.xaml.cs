using System;
using System.Threading.Tasks;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace NeonStore
{
    public sealed partial class Splash : Page
    {
        private bool _started = false;
        private string[] messages =
        {
            "Did you know this was called GeekHub aka NanoStore in the first place?",
            "Special thanks to some of the GDCR staff for contributing to this app!",
            "Assets from 8.1, too lazy to edit..",
            "Ok...?",
            "This is another page, I swear!",
            "If you're still not a member of GDCR, then you're not supposed to use this.",
            "Hello world!",
            "We made this to not look like exactly like 8.1 Store, it's just to combine our style!",
            "GeekHub Server Managers: Jack/Xylo, Alex and Triple K!",
            "Downloading a great masterpiece...",
            "Damn bruh...",
            "Download Project 9600 now! It's the best!",
            "Most of the changes by Andrew, then other changes by Jack!",
            "Fun fact: our services will spindown before the month even ends...",
            "Our JSON uses GitHub and Gist technology, open but fast!"
        };

        public Splash()
        {
            this.InitializeComponent();
            UpdateWelcomeUserText();
            SetRandomLoadingText();
        }

        private void SetRandomLoadingText()
        {
            Random rnd = new Random();
            LoadingText.Text = messages[rnd.Next(messages.Length)];
        }

        private void UpdateWelcomeUserText()
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;

            string token = settings.Values["token"] as string;
            string username = settings.Values["username"] as string;

            if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(username))
            {
                WelcomeUserText.Text = "Welcome, " + username + "!";
                WelcomeUserText.Visibility = Visibility.Visible;
            }
            else
            {
                WelcomeUserText.Visibility = Visibility.Collapsed;
            }
        }

        protected override async void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (_started) return;
            _started = true;

            await RunStartupSequenceAsync();
        }

        private async Task RunStartupSequenceAsync()
        {
            var settings = Windows.Storage.ApplicationData.Current.LocalSettings;
            DateTime startTime = DateTime.UtcNow;

            bool catalogLoaded = false;
            int? catalogErrorHResult = null;
            Exception catalogError = null;

            try
            {
                await AuthService.LogoutIfExpired();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Startup AuthService ERROR: " + ex.Message);
            }

            try
            {
                await NeonStoreService.LoadAsync();
                catalogLoaded = NavigationErrorHelper.HasLiveCatalog();
            }
            catch (Exception ex)
            {
                catalogError = ex;
                catalogErrorHResult = ex.HResult;
                System.Diagnostics.Debug.WriteLine("Startup NeonStoreService ERROR: " + ex.Message);
            }

            var app = Application.Current as App;
            if (app != null)
            {
                try
                {
                    app.StartLiveTiles();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Startup StartLiveTiles ERROR: " + ex.Message);
                }
            }

            double elapsedMs = (DateTime.UtcNow - startTime).TotalMilliseconds;
            if (elapsedMs < 1800)
                await Task.Delay((int)(1800 - elapsedMs));

            bool opened = settings.Values.ContainsKey("HasOpened") &&
                          settings.Values["HasOpened"] is bool &&
                          (bool)settings.Values["HasOpened"];
            bool isFirstRun = !opened;
            bool autoUpdate = (bool?)settings.Values["AutoUpdate"] ?? true;

            if (autoUpdate && catalogLoaded)
            {
                try
                {
                    // Only navigate straight to UpdateAvailablePage if NOT first run
                    var updateResult = await AutoUpdateService.CheckAsync(navigateIfAvailable: !isFirstRun);
                    if (updateResult == UpdateResult.Available)
                    {
                        if (isFirstRun)
                        {
                            App.HasPendingUpdate = true;
                            Frame.Navigate(typeof(Welcome));
                            ClearBackStackSafe();
                            return;
                        }

                        ClearBackStackSafe();
                        return;
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine("Startup AutoUpdate ERROR: " + ex.Message);
                }
            }

            if (isFirstRun)
            {
                Frame.Navigate(typeof(Welcome));
            }
            else if (!catalogLoaded)
            {
                string message = catalogError != null
                    ? NavigationErrorHelper.GetMessageForException(catalogError, isLoadContext: false)
                    : NavigationErrorHelper.DefaultOfflineMessage;

                NavigationErrorHelper.TryNavigateToError(
                    Frame,
                    message,
                    catalogErrorHResult,
                    typeof(MainPage),
                    null,
                    clearBackStackOnRetry: true);
            }
            else
            {
                Frame.Navigate(typeof(MainPage));
            }

            ClearBackStackSafe();
        }

        private void ClearBackStackSafe()
        {
            try
            {
                if (Frame != null && Frame.BackStack != null)
                    Frame.BackStack.Clear();
            }
            catch
            {
                // Ignore if BackStack is not supported on this build
            }
        }
    }
}