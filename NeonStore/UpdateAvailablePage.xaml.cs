using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Popups;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Navigation;
using Windows.Web.Http;

namespace NeonStore
{
    public class NeonStoreUpdateInfo
    {
        public string LatestVersion { get; set; }
        public string DownloadUrl { get; set; }
        public string Changelog { get; set; }
        public string FileName { get; set; }
    }

    public sealed partial class UpdateAvailablePage : Page
    {
        private NeonStoreUpdateInfo _updateInfo;
        private StorageFile _downloadedFile;

        public UpdateAvailablePage()
        {
            this.InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _updateInfo = e.Parameter as NeonStoreUpdateInfo;

            var v = Package.Current.Id.Version;
            string currentVer = string.Format("{0}.{1}.{2}.{3}", v.Major, v.Minor, v.Build, v.Revision);

            if (_updateInfo != null && !string.IsNullOrWhiteSpace(_updateInfo.LatestVersion))
            {
                VersionSubtitleText.Text = string.Format(
                    "Installed: v{0}  →  Available: v{1}",
                    currentVer,
                    _updateInfo.LatestVersion);
            }
            else
            {
                VersionSubtitleText.Text = string.Format("Installed: v{0}", currentVer);
            }
        }

        private void Page_Loaded(object sender, RoutedEventArgs e)
        {
            bool reduceMotion = (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;
            if (!reduceMotion)
            {
                PageEnterStoryboard.Begin();
            }
            else
            {
                RootSlideTransform.X = 0;
                RootContentGrid.Opacity = 1;
            }
        }

        private void ShowPanel(FrameworkElement targetPanel, bool spinGlyph)
        {
            AvailablePanel.Visibility = targetPanel == AvailablePanel ? Visibility.Visible : Visibility.Collapsed;
            DownloadingPanel.Visibility = targetPanel == DownloadingPanel ? Visibility.Visible : Visibility.Collapsed;
            ReadyPanel.Visibility = targetPanel == ReadyPanel ? Visibility.Visible : Visibility.Collapsed;

            bool reduceMotion = (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;
            if (!reduceMotion)
            {
                PanelTransitionStoryboard.Begin();
                if (spinGlyph)
                    GlyphSpinStoryboard.Begin();
                else
                    GlyphSpinStoryboard.Stop();
            }
            else
            {
                GlyphSpinStoryboard.Stop();
                StatePanelsHost.Opacity = 1;
                StatePanelTransform.Y = 0;
            }

            if (!spinGlyph)
            {
                GlyphRotate.Angle = 0;
            }
        }

        private async void DownloadUpdateBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_updateInfo == null || string.IsNullOrWhiteSpace(_updateInfo.DownloadUrl))
            {
                await new MessageDialog("Update download URL is missing.", "Update Error").ShowAsync();
                return;
            }

            ShowPanel(DownloadingPanel, spinGlyph: true);
            DownloadStatusText.Text = "Downloading update...";
            UpdateProgressBar.Value = 0;
            DownloadBytesText.Text = string.Empty;

            try
            {
                Uri uri = new Uri(_updateInfo.DownloadUrl);
                string fileName = !string.IsNullOrWhiteSpace(_updateInfo.FileName)
                    ? _updateInfo.FileName
                    : Path.GetFileName(uri.LocalPath);

                if (string.IsNullOrWhiteSpace(fileName))
                    fileName = "NeonStore-Update.appx";

                StorageFolder neonFolder = await KnownFolders.PicturesLibrary.CreateFolderAsync(
                    "NeonStore",
                    CreationCollisionOption.OpenIfExists);

                _downloadedFile = await neonFolder.CreateFileAsync(
                    fileName,
                    CreationCollisionOption.ReplaceExisting);

                var client = new HttpClient();
                var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
                ulong totalBytes = response.Content.Headers.ContentLength ?? 0;

                using (var input = await response.Content.ReadAsInputStreamAsync())
                using (var output = await _downloadedFile.OpenAsync(FileAccessMode.ReadWrite))
                using (var reader = new DataReader(input))
                using (var writer = new DataWriter(output))
                {
                    const uint bufferSize = 8192;
                    ulong downloadedBytes = 0;

                    while (true)
                    {
                        uint loaded = await reader.LoadAsync(bufferSize);
                        if (loaded == 0)
                            break;

                        byte[] bytes = new byte[loaded];
                        reader.ReadBytes(bytes);
                        writer.WriteBytes(bytes);
                        await writer.StoreAsync();

                        downloadedBytes += loaded;
                        if (totalBytes > 0)
                        {
                            double pct = (double)downloadedBytes / totalBytes * 100.0;
                            UpdateProgressBar.Value = pct;
                            DownloadBytesText.Text = string.Format(
                                "{0:F1} MB / {1:F1} MB ({2:F0}%)",
                                downloadedBytes / 1024d / 1024d,
                                totalBytes / 1024d / 1024d,
                                pct);
                        }
                    }

                    await writer.FlushAsync();
                }

                UpdateProgressBar.Value = 100;
                ShowPanel(ReadyPanel, spinGlyph: false);
            }
            catch (Exception ex)
            {
                ShowPanel(AvailablePanel, spinGlyph: false);
                await new MessageDialog("Failed to download update:\n\n" + ex.Message, "Download Error").ShowAsync();
            }
        }

        private async void InstallAndExitBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadedFile == null)
                return;

            await Launcher.LaunchFileAsync(_downloadedFile);
            Application.Current.Exit();
        }

        private async void SaveAs_Click(object sender, RoutedEventArgs e)
        {
            if (_downloadedFile == null)
                return;

            string ext = Path.GetExtension(_downloadedFile.Name);
            if (string.IsNullOrWhiteSpace(ext))
                ext = ".appx";

            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.Downloads,
                SuggestedFileName = Path.GetFileNameWithoutExtension(_downloadedFile.Name)
            };
            picker.FileTypeChoices.Add("App Package", new List<string> { ext });

            StorageFile target = await picker.PickSaveFileAsync();
            if (target != null)
            {
                await _downloadedFile.CopyAndReplaceAsync(target);
            }
        }

        private async void ChangelogBtn_Click(object sender, RoutedEventArgs e)
        {
            string notes = (_updateInfo != null && !string.IsNullOrWhiteSpace(_updateInfo.Changelog))
                ? _updateInfo.Changelog
                : "No changelog notes were provided for this release.";

            string title = (_updateInfo != null && !string.IsNullOrWhiteSpace(_updateInfo.LatestVersion))
                ? string.Format("What's new in v{0}", _updateInfo.LatestVersion)
                : "What's new";

            var dialog = new MessageDialog(notes, title);
            dialog.Commands.Add(new UICommand("Close"));
            await dialog.ShowAsync();
        }

        private void NotNowBtn_Click(object sender, RoutedEventArgs e)
        {
            if (this.Frame.CanGoBack)
            {
                this.Frame.GoBack();
            }
            else
            {
                this.Frame.Navigate(typeof(MainPage));
                this.Frame.BackStack.Clear();
            }
        }
    }
}