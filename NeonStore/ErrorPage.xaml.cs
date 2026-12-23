using NeonStore.Common;
using System;
using Windows.Networking.Connectivity;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;

namespace NeonStore
{
    public sealed partial class ErrorPage : Page
    {
        private NavigationHelper navigationHelper;
        private ObservableDictionary defaultViewModel = new ObservableDictionary();
        private ErrorContext _errorContext;

        public sealed class ErrorContext
        {
            public string Message { get; set; }
            public int? HResult { get; set; }
            public Type RetryPageType { get; set; }
            public object RetryParameter { get; set; }
            public bool ClearBackStackOnRetry { get; set; }
        }

        public ObservableDictionary DefaultViewModel
        {
            get { return this.defaultViewModel; }
        }

        public NavigationHelper NavigationHelper
        {
            get { return this.navigationHelper; }
        }

        public ErrorPage()
        {
            this.InitializeComponent();
            this.navigationHelper = new NavigationHelper(this);
            this.navigationHelper.LoadState += navigationHelper_LoadState;
            this.navigationHelper.SaveState += navigationHelper_SaveState;
        }

        private void navigationHelper_LoadState(object sender, LoadStateEventArgs e)
        {
        }

        private void navigationHelper_SaveState(object sender, SaveStateEventArgs e)
        {
        }

        #region NavigationHelper registration

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            navigationHelper.OnNavigatedTo(e);

            _errorContext = e.Parameter as ErrorContext;

            string msg = e.Parameter as string;
            if (_errorContext == null && !string.IsNullOrWhiteSpace(msg))
            {
                _errorContext = new ErrorContext { Message = msg };
            }

            if (_errorContext == null)
            {
                _errorContext = new ErrorContext
                {
                    Message = "We weren't able to connect to NeonStore. This might have happened because of a server problem or the network connection timed out. Please wait a few minutes and ",
                    HResult = unchecked((int)0x80072EE7),
                    RetryPageType = typeof(MainPage),
                    ClearBackStackOnRetry = true
                };
            }

            if (!string.IsNullOrWhiteSpace(_errorContext.Message))
            {
                string text = _errorContext.Message;
                if (!text.EndsWith(" ") && text.IndexOf("try again", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    text += " ";
                }
                ErrorBodyRun.Text = text;
            }

            if (_errorContext.HResult.HasValue)
            {
                ErrorCodeRun.Text = string.Format(" (0x{0:X8})", unchecked((uint)_errorContext.HResult.Value));
            }
            else
            {
                ErrorCodeRun.Text = string.Empty;
            }
        }

        protected override void OnNavigatedFrom(NavigationEventArgs e)
        {
            navigationHelper.OnNavigatedFrom(e);
        }

        #endregion

        private void RetryLink_Click(object sender, RoutedEventArgs e)
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            bool hasInternet = profile != null &&
                               profile.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess;

            if (!hasInternet)
            {
                ErrorCodeRun.Text = " (0x80072EE7)";
                return;
            }

            if (_errorContext != null && _errorContext.RetryPageType != null)
            {
                Frame.Navigate(_errorContext.RetryPageType, _errorContext.RetryParameter);

                if (_errorContext.ClearBackStackOnRetry)
                {
                    Frame.BackStack.Clear();
                }
                return;
            }

            if (Frame.CanGoBack)
            {
                Frame.GoBack();
            }
            else
            {
                Frame.Navigate(typeof(MainPage));
                Frame.BackStack.Clear();
            }
        }
    }
}