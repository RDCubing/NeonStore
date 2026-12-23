using System;
using System.Diagnostics;
using Windows.Networking.Connectivity;
using Windows.UI.Xaml.Controls;

namespace NeonStore
{
    public static class NavigationErrorHelper
    {
        public const string DefaultOfflineMessage =
            "We weren't able to connect to NeonStore. This might have happened because of a server problem or the network connection timed out. Please wait a few minutes and ";

        public const string DefaultLoadErrorMessage =
            "We weren't able to load NeonStore right now. Please wait a few minutes and ";

        public const string DefaultCapabilityErrorMessage =
            "NeonStore does not have network capability permission to load the catalog. Please ";

        public static bool HasLiveCatalog()
        {
            return NeonStoreService.NeonStore != null && NeonStoreService.NeonStore.Count > 0;
        }

        public static bool HasConnectionProfile()
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile == null)
                return false;

            var level = profile.GetNetworkConnectivityLevel();
            return level == NetworkConnectivityLevel.InternetAccess ||
                   level == NetworkConnectivityLevel.ConstrainedInternetAccess;
        }

        public static string GetMessageForException(Exception ex, bool isLoadContext = false)
        {
            if (ex is UnauthorizedAccessException)
                return DefaultCapabilityErrorMessage;

            return isLoadContext ? DefaultLoadErrorMessage : DefaultOfflineMessage;
        }

        public static bool TryNavigateToError(
            Frame frame,
            string message,
            int? hresult = null,
            Type retryPageType = null,
            object retryParameter = null,
            bool clearBackStackOnRetry = true)
        {
            if (frame == null || frame.CurrentSourcePageType == typeof(ErrorPage))
                return false;

            var ctx = new ErrorPage.ErrorContext
            {
                Message = string.IsNullOrWhiteSpace(message) ? DefaultOfflineMessage : message,
                HResult = hresult ?? unchecked((int)0x80072EE7),
                RetryPageType = retryPageType ?? typeof(MainPage),
                RetryParameter = retryParameter,
                ClearBackStackOnRetry = clearBackStackOnRetry
            };

            bool navigated = frame.Navigate(typeof(ErrorPage), ctx);
            if (!navigated)
            {
                Debug.WriteLine("NavigationErrorHelper: Frame.Navigate returned false.");
            }
            return navigated;
        }

        public static bool TryNavigateForException(
            Frame frame,
            Exception ex,
            Type retryPageType = null,
            bool isLoadContext = false)
        {
            return TryNavigateToError(
                frame,
                GetMessageForException(ex, isLoadContext),
                ex != null ? ex.HResult : unchecked((int)0x80072EE7),
                retryPageType ?? typeof(MainPage),
                null,
                true);
        }
    }
}