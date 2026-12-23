using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Windows.Web.Http;
using Windows.ApplicationModel.Core;
using Windows.UI.Core;

namespace NeonStore
{
    public static class NeonStoreService
    {
        public static ObservableCollection<AppItem> NeonStore { get; }
            = new ObservableCollection<AppItem>();

        public static ObservableCollection<AppItem> TopApps { get; }
            = new ObservableCollection<AppItem>();

        public static ObservableCollection<AppItem> OtherApps { get; }
            = new ObservableCollection<AppItem>();

        public static ObservableCollection<string> Categories { get; }
            = new ObservableCollection<string>();

        public static ObservableCollection<string> Publishers { get; }
            = new ObservableCollection<string>();

        public static int? LastErrorHResult { get; private set; }
        public static string LastErrorMessage { get; private set; }

        public static async Task LoadAsync()
        {
            try
            {
                Debug.WriteLine("NeonStoreService: Loading...");
                LastErrorHResult = null;
                LastErrorMessage = null;

                HttpClient client = new HttpClient();

                string url =
                    "https://raw.githubusercontent.com/RDCubing/geekhubapi/main/projects.json?t=" +
                    DateTime.UtcNow.Ticks;

                string json = await client.GetStringAsync(new Uri(url));

                RootObject data = JsonConvert.DeserializeObject<RootObject>(json);

                if (data?.NeonStore == null)
                {
                    Debug.WriteLine("NeonStore is NULL");
                    LastErrorMessage = "Catalog response was empty.";
                    throw new InvalidOperationException(LastErrorMessage);
                }

                Action applyCollections = () =>
                {
                    NeonStore.Clear();
                    TopApps.Clear();
                    OtherApps.Clear();
                    Categories.Clear();
                    Publishers.Clear();

                    foreach (var app in data.NeonStore)
                    {
                        NeonStore.Add(app);

                        if (app.TopApp == "Yes")
                            TopApps.Add(app);
                        else
                            OtherApps.Add(app);

                        if (!string.IsNullOrEmpty(app.Category))
                        {
                            if (!Categories.Contains(app.Category))
                                Categories.Add(app.Category);
                        }

                        if (!string.IsNullOrEmpty(app.Publisher))
                        {
                            if (!Publishers.Contains(app.Publisher))
                                Publishers.Add(app.Publisher);
                        }

                        Debug.WriteLine("Added: " + app.Title);
                    }
                };

                var window = CoreApplication.MainView?.CoreWindow;
                if (window != null)
                {
                    await window.Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => applyCollections());
                }
                else
                {
                    applyCollections();
                }

                Debug.WriteLine("NeonStoreService: Done ✔");
            }
            catch (Exception ex)
            {
                LastErrorHResult = ex.HResult;
                LastErrorMessage = ex.Message;
                Debug.WriteLine("NeonStoreService ERROR: " + ex.Message);
                throw;
            }
        }

        public static ObservableCollection<AppItem> GetAppsByPublisher(string publisherName)
        {
            if (string.IsNullOrEmpty(publisherName))
                return new ObservableCollection<AppItem>();

            var filtered = NeonStore
                .Where(a => string.Equals(a.Publisher, publisherName, StringComparison.OrdinalIgnoreCase))
                .ToList();

            return new ObservableCollection<AppItem>(filtered);
        }
    }
}