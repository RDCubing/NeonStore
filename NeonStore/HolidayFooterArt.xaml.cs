using System;
using System.Collections.Generic;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace NeonStore.Controls
{
    public enum HolidayTheme
    {
        None,
        NewYear,
        Valentines,
        Spring,
        Halloween,
        Christmas
    }

    public sealed partial class HolidayFooterArt : UserControl
    {
        public const string HolidayThemesSettingKey = "HolidayThemes";

        // One-line test override: set to e.g. HolidayTheme.Halloween to preview, or null for automatic date detection
        public static HolidayTheme? DebugOverrideTheme { get; set; }

        private static readonly List<WeakReference<HolidayFooterArt>> LiveInstances =
            new List<WeakReference<HolidayFooterArt>>();

        public static bool IsHolidayThemesEnabled
        {
            get
            {
                var values = ApplicationData.Current.LocalSettings.Values;
                object val;
                if (values.TryGetValue(HolidayThemesSettingKey, out val) && val is bool)
                    return (bool)val;

                return true; // Enabled by default
            }
            set
            {
                ApplicationData.Current.LocalSettings.Values[HolidayThemesSettingKey] = value;
            }
        }

        public HolidayFooterArt()
        {
            this.InitializeComponent();
            RegisterInstance(this);

            this.Loaded += OnLoaded;
            this.Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            SyncWithAppAccent();
            RefreshHolidayTheme();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            PruneInstances(this);
        }

        public static void NotifySettingsChanged()
        {
            for (int i = LiveInstances.Count - 1; i >= 0; i--)
            {
                HolidayFooterArt target;
                if (LiveInstances[i].TryGetTarget(out target))
                {
                    target.SyncWithAppAccent();
                    target.RefreshHolidayTheme();
                }
                else
                {
                    LiveInstances.RemoveAt(i);
                }
            }
        }

        public static void SetAccentColorForAll(Color accentColor)
        {
            for (int i = LiveInstances.Count - 1; i >= 0; i--)
            {
                HolidayFooterArt target;
                if (LiveInstances[i].TryGetTarget(out target))
                {
                    target.SetAccentColor(accentColor);
                }
                else
                {
                    LiveInstances.RemoveAt(i);
                }
            }
        }

        public void SyncWithAppAccent()
        {
            if (Application.Current == null || Application.Current.Resources == null)
                return;

            object appBrushObj;
            if (Application.Current.Resources.TryGetValue("AccentBrush", out appBrushObj))
            {
                var appBrush = appBrushObj as SolidColorBrush;
                if (appBrush != null)
                    SetAccentColor(appBrush.Color);
            }
        }

        public void SetAccentColor(Color accentColor)
        {
            object brushObj;
            if (Resources.TryGetValue("HolidayAccentBrush", out brushObj))
            {
                var brush = brushObj as SolidColorBrush;
                if (brush != null)
                    brush.Color = accentColor;
            }
        }

        public static HolidayTheme DetectHoliday(DateTime date)
        {
            int month = date.Month;
            int day = date.Day;

            if (month == 1 && day >= 1 && day <= 7)
                return HolidayTheme.NewYear;

            if (month == 2 && day >= 10 && day <= 14)
                return HolidayTheme.Valentines;

            if (month == 4 && day >= 1 && day <= 10)
                return HolidayTheme.Spring;

            if (month == 10 && day >= 24 && day <= 31)
                return HolidayTheme.Halloween;

            if (month == 12)
                return HolidayTheme.Christmas;

            return HolidayTheme.None;
        }

        public void RefreshHolidayTheme()
        {
            if (!IsHolidayThemesEnabled)
            {
                RootHolidayGrid.Visibility = Visibility.Collapsed;
                return;
            }

            HolidayTheme theme = DebugOverrideTheme.HasValue
                ? DebugOverrideTheme.Value
                : DetectHoliday(DateTime.Now);

            ApplyTheme(theme);
        }

        public void ApplyHolidayForDate(DateTime date)
        {
            if (!IsHolidayThemesEnabled)
            {
                RootHolidayGrid.Visibility = Visibility.Collapsed;
                return;
            }

            ApplyTheme(DetectHoliday(date));
        }

        private void ApplyTheme(HolidayTheme theme)
        {
            ChristmasArt.Visibility = Visibility.Collapsed;
            NewYearArt.Visibility = Visibility.Collapsed;
            ValentinesArt.Visibility = Visibility.Collapsed;
            SpringArt.Visibility = Visibility.Collapsed;
            HalloweenArt.Visibility = Visibility.Collapsed;

            switch (theme)
            {
                case HolidayTheme.Christmas:
                    ChristmasArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.NewYear:
                    NewYearArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Valentines:
                    ValentinesArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Spring:
                    SpringArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                case HolidayTheme.Halloween:
                    HalloweenArt.Visibility = Visibility.Visible;
                    RootHolidayGrid.Visibility = Visibility.Visible;
                    break;
                default:
                    RootHolidayGrid.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private static void RegisterInstance(HolidayFooterArt instance)
        {
            for (int i = LiveInstances.Count - 1; i >= 0; i--)
            {
                HolidayFooterArt existing;
                if (!LiveInstances[i].TryGetTarget(out existing))
                {
                    LiveInstances.RemoveAt(i);
                }
                else if (ReferenceEquals(existing, instance))
                {
                    return;
                }
            }

            LiveInstances.Add(new WeakReference<HolidayFooterArt>(instance));
        }

        private static void PruneInstances(HolidayFooterArt removeTarget)
        {
            for (int i = LiveInstances.Count - 1; i >= 0; i--)
            {
                HolidayFooterArt target;
                if (!LiveInstances[i].TryGetTarget(out target) || ReferenceEquals(target, removeTarget))
                {
                    LiveInstances.RemoveAt(i);
                }
            }
        }
    }
}