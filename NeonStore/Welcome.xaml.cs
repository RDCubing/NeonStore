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

// The Blank Page item template is documented at http://go.microsoft.com/fwlink/?LinkId=234238

namespace NeonStore
{
    /// <summary>
    /// An empty page that can be used on its own or navigated to within a Frame.
    /// </summary>
    public sealed partial class Welcome : Page
    {
        public Welcome()
        {
            this.InitializeComponent();
        }

        private void GetStarted_Click(object sender, RoutedEventArgs e)
        {
            GridFadeOutStoryboard.Completed += FadeOutStoryboard_Completed;
            GridFadeOutStoryboard.Begin();
        }

        private void FadeOutStoryboard_Completed(object sender, object e)
        {
            Windows.Storage.ApplicationData.Current.LocalSettings.Values["HasOpened"] = true;

            var frame = Window.Current.Content as Frame;
            if (frame == null) return;

            if (App.HasPendingUpdate && App.PendingUpdateInfo != null)
            {
                var info = App.PendingUpdateInfo;
                App.HasPendingUpdate = false;
                App.PendingUpdateInfo = null;
                frame.Navigate(typeof(UpdateAvailablePage), info);
            }
            else
            {
                frame.Navigate(typeof(MainPage));
            }

            frame.BackStack.Clear();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);

            System.Diagnostics.Debug.WriteLine("WELCOME PAGE LOADED");
            GridFadeInStoryboard.Begin();
        }
    }
}
