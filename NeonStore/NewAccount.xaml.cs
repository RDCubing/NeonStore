using NeonStore.Common;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Popups;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Media.Imaging;
using Windows.UI.Xaml.Navigation;

namespace NeonStore
{
    public sealed partial class NewAccount : Page
    {
        private NavigationHelper navigationHelper;
        private DispatcherTimer _sessionTimer;

        // 4 reviews per page
        private const int PageSize = 4;
        private int _currentReviewPage = 1;
        private int _totalReviewPages = 1;
        private List<Review> _userReviews = new List<Review>();
        private string _lastLoadedUserKey = null;
        private bool _isLoadingReviews = false;

        public NavigationHelper NavigationHelper
        {
            get { return this.navigationHelper; }
        }

        public NewAccount()
        {
            this.InitializeComponent();
            this.navigationHelper = new NavigationHelper(this);
            Window.Current.Activated += Current_Activated;
        }

        private async void Current_Activated(object sender, Windows.UI.Core.WindowActivatedEventArgs e)
        {
            if (e.WindowActivationState == Windows.UI.Core.CoreWindowActivationState.Deactivated)
                return;

            bool expired = await AuthService.LogoutIfExpired();
            var currentUserKey = GetCurrentUserKey();

            if (AuthService.IsLoggedIn && !expired)
            {
                if (_sessionTimer == null)
                    StartSessionCountdown();

                // Already loaded this user — do not refresh UI or re-fetch reviews
                if (string.Equals(_lastLoadedUserKey, currentUserKey, StringComparison.OrdinalIgnoreCase))
                    return;

                _lastLoadedUserKey = currentUserKey;
                await AuthService.SyncProfileAsync();
                UpdateUI();
                await LoadUserReviewsAsync();
            }
            else if (_lastLoadedUserKey != null)
            {
                // Only reset UI if we previously had a logged-in user
                _lastLoadedUserKey = null;
                UpdateUI();
            }
        }

        private string GetCurrentUserKey()
        {
            var userId = ApplicationData.Current.LocalSettings.Values["userId"] as string;
            var username = ApplicationData.Current.LocalSettings.Values["username"] as string;
            return string.Format("{0}|{1}", userId ?? string.Empty, username ?? string.Empty);
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e)
        {
            bool reduceMotion = (bool?)ApplicationData.Current.LocalSettings.Values["ReduceMotion"] ?? false;
            if (!reduceMotion)
            {
                SlideInStoryboard.Begin();
            }
            else
            {
                MainPanelTransform.X = 0;
                MainContentGrid.Opacity = 1;
            }

            bool expired = await AuthService.LogoutIfExpired();
            UpdateUI();

            if (AuthService.IsLoggedIn && !expired)
            {
                StartSessionCountdown();

                bool synced = await AuthService.SyncProfileAsync();
                if (synced)
                {
                    UpdateUI();
                }
                _lastLoadedUserKey = GetCurrentUserKey();
                await LoadUserReviewsAsync();
            }
        }

        private void Page_Unloaded(object sender, RoutedEventArgs e)
        {
            StopSessionCountdown();
            Window.Current.Activated -= Current_Activated;
        }

        private async void UpdateUI()
        {
            var username = ApplicationData.Current.LocalSettings.Values["username"] as string;
            var avatarUrl = ApplicationData.Current.LocalSettings.Values["avatar"] as string;

            if (!string.IsNullOrEmpty(username) && AuthService.IsLoggedIn)
            {
                ProfilePanel.Visibility = Visibility.Visible;
                SignedOutPanel.Visibility = Visibility.Collapsed;
                SignOutButton.Visibility = Visibility.Visible;
                LoginStatusText.Text = "Logged in as " + username;

                if (!string.IsNullOrEmpty(avatarUrl))
                {
                    try
                    {
                        if (avatarUrl.Contains("cdn.discordapp.com") && !avatarUrl.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                        {
                            avatarUrl = avatarUrl.Split('?')[0] + ".png?size=128";
                        }

                        ProfileAvatarBrush.ImageSource = new BitmapImage(new Uri(avatarUrl));
                        ProfileAvatarContainer.Visibility = Visibility.Visible;
                    }
                    catch
                    {
                        ProfileAvatarContainer.Visibility = Visibility.Collapsed;
                    }
                }
                else
                {
                    ProfileAvatarBrush.ImageSource = null;
                    ProfileAvatarContainer.Visibility = Visibility.Collapsed;
                }

                UpdateExpiryCountdown();

                int reviewCount = await AuthService.GetUserReviewCountAsync();
                UserReviewCountText.Text = reviewCount.ToString();
            }
            else
            {
                StopSessionCountdown();

                ProfilePanel.Visibility = Visibility.Collapsed;
                ProfileAvatarContainer.Visibility = Visibility.Collapsed;
                ProfileAvatarBrush.ImageSource = null;
                SignOutButton.Visibility = Visibility.Collapsed;
                SignedOutPanel.Visibility = Visibility.Visible;
                UserReviewCountText.Text = "0";

                _userReviews.Clear();
                ReviewsGrid.ItemsSource = null;
                PaginationPanel.Visibility = Visibility.Collapsed;
                EmptyStatePanel.Visibility = Visibility.Visible;
                EmptyStateTitleText.Text = "Sign in to view reviews";
                EmptyStateSubtitleText.Text = "Your submitted app reviews will appear here.";
            }
        }

        // --- Inline Sign In / Register Tab Switcher ---
        private void SignInTabBtn_Click(object sender, RoutedEventArgs e)
        {
            SignInFormPanel.Visibility = Visibility.Visible;
            RegisterFormPanel.Visibility = Visibility.Collapsed;
            SignInTabBtn.Foreground = (Brush)Application.Current.Resources["AccentBrush"];
            RegisterTabBtn.Foreground = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));
        }

        private void RegisterTabBtn_Click(object sender, RoutedEventArgs e)
        {
            SignInFormPanel.Visibility = Visibility.Collapsed;
            RegisterFormPanel.Visibility = Visibility.Visible;
            RegisterTabBtn.Foreground = (Brush)Application.Current.Resources["AccentBrush"];
            SignInTabBtn.Foreground = new SolidColorBrush(Color.FromArgb(153, 255, 255, 255));
        }

        // --- Session Countdown ---
        private void StartSessionCountdown()
        {
            StopSessionCountdown();
            UpdateExpiryCountdown();

            _sessionTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _sessionTimer.Tick += SessionTimer_Tick;
            _sessionTimer.Start();
        }

        private void StopSessionCountdown()
        {
            if (_sessionTimer != null)
            {
                _sessionTimer.Stop();
                _sessionTimer = null;
            }
        }

        private async void SessionTimer_Tick(object sender, object e)
        {
            if (AuthService.IsTokenExpired())
            {
                StopSessionCountdown();
                await AuthService.LogoutIfExpired();
                UpdateUI();
            }
            else
            {
                UpdateExpiryCountdown();
            }
        }

        private void UpdateExpiryCountdown()
        {
            SessionExpiryText.Text = "Expires: " + AuthService.GetFormattedRemainingTokenTime();
        }

        // --- Auth Handlers ---
        private async void DiscordSignIn_Click(object sender, RoutedEventArgs e)
        {
            bool launched = await AuthService.LoginWithDiscordAsync();
            if (launched)
            {
                await new MessageDialog(
                    "Discord sign-in has opened in your default browser. Complete your login there to continue.",
                    "Opening Browser").ShowAsync();
            }
            else
            {
                await new MessageDialog(
                    "Could not open the browser for Discord sign in.",
                    "Sign In Failed").ShowAsync();
            }
        }

        private async void Login_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string result = await AuthService.Login(UsernameBox.Text, PasswordBox.Password);
                JObject obj = JObject.Parse(result);

                if (obj["token"] != null)
                {
                    PasswordBox.Password = "";
                    UpdateUI();
                    StartSessionCountdown();
                    _lastLoadedUserKey = GetCurrentUserKey();
                    await LoadUserReviewsAsync();

                    await new MessageDialog(
                        "Welcome, " + (AuthService.CurrentUsername ?? UsernameBox.Text) + "!",
                        "Login successful").ShowAsync();
                }
                else
                {
                    await new MessageDialog(
                        obj["error"]?.ToString() ?? "Login failed",
                        "Login failed").ShowAsync();
                }
            }
            catch (Exception ex)
            {
                await new MessageDialog("Login error: " + ex.Message, "Login error").ShowAsync();
            }
        }

        private async void Register_Click(object sender, RoutedEventArgs e)
        {
            if (RegPasswordBox.Password != ConfirmPasswordBox.Password)
            {
                await new MessageDialog("Passwords do not match", "Registration error").ShowAsync();
                return;
            }

            string result = await AuthService.Register(
                EmailBox.Text,
                RegUsernameBox.Text,
                RegPasswordBox.Password);

            JObject obj = JObject.Parse(result);

            if (obj["success"] != null)
            {
                UsernameBox.Text = RegUsernameBox.Text;
                RegPasswordBox.Password = "";
                ConfirmPasswordBox.Password = "";
                SignInTabBtn_Click(this, null);

                await new MessageDialog(
                    "Account created! You can now sign in.",
                    "Registration successful").ShowAsync();
            }
            else
            {
                await new MessageDialog(
                    obj["error"]?.ToString() ?? "Registration failed",
                    "Registration failed").ShowAsync();
            }
        }

        private void ConfirmSignOut_Click(object sender, RoutedEventArgs e)
        {
            AuthService.Logout();
            StopSessionCountdown();
            _lastLoadedUserKey = null;
            UsernameBox.Text = "";
            PasswordBox.Password = "";
            UpdateUI();
        }

        private void CancelSignOut_Click(object sender, RoutedEventArgs e)
        {
            var flyout = SignOutButton.Flyout;
            if (flyout != null) flyout.Hide();
        }

        // --- User Reviews & 4-per-Page Pagination ---
        private async System.Threading.Tasks.Task LoadUserReviewsAsync()
        {
            if (_isLoadingReviews)
                return;

            _isLoadingReviews = true;

            try
            {
                _userReviews.Clear();
                ReviewsGrid.ItemsSource = null;
                PaginationPanel.Visibility = Visibility.Collapsed;

                // Show loading status immediately instead of blank / empty state
                EmptyStatePanel.Visibility = Visibility.Visible;
                EmptyStateTitleText.Text = "Loading reviews...";
                EmptyStateSubtitleText.Text = "Checking your submitted app reviews.";

                var currentUserId = ApplicationData.Current.LocalSettings.Values["userId"] as string;
                var currentUsername = ApplicationData.Current.LocalSettings.Values["username"] as string;

                if (string.IsNullOrEmpty(currentUserId) && string.IsNullOrEmpty(currentUsername))
                    return;

                // Deduplicate apps by Id so we never fetch the same app's reviews twice
                var apps = NeonStoreService.NeonStore
                    .Where(a => !string.IsNullOrEmpty(a.Id))
                    .GroupBy(a => a.Id)
                    .Select(g => g.First())
                    .ToList();

                // Fetch all apps in parallel
                var fetchTasks = apps.Select(async app =>
                {
                    var found = new List<Review>();
                    try
                    {
                        string json = await ReviewService.GetReviews(app.Id);
                        if (string.IsNullOrWhiteSpace(json)) return found;

                        var arr = JArray.Parse(json);
                        foreach (var item in arr)
                        {
                            string uid = item["userId"]?.ToString();
                            string uname = item["username"]?.ToString();

                            bool isMine = (!string.IsNullOrEmpty(currentUserId) && uid == currentUserId) ||
                                          (!string.IsNullOrEmpty(currentUsername) && string.Equals(uname, currentUsername, StringComparison.OrdinalIgnoreCase));

                            if (!isMine) continue;

                            string rawAvatar = item["avatar"]?.ToString();
                            DateTime created, updated;
                            DateTime.TryParse(item["createdAt"]?.ToString(), out created);
                            DateTime.TryParse(item["updatedAt"]?.ToString(), out updated);

                            found.Add(new Review
                            {
                                _id = item["_id"]?.ToString(),
                                userId = uid,
                                username = uname,
                                avatar = string.IsNullOrWhiteSpace(rawAvatar) ? null : rawAvatar,
                                rating = int.Parse(item["rating"]?.ToString() ?? "0"),
                                comment = item["comment"]?.ToString(),
                                appId = item["appId"]?.ToString(),
                                createdAt = created,
                                updatedAt = updated
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("[REVIEW FETCH FAILED] " + app.Id + ": " + ex.Message);
                    }
                    return found;
                }).ToList();

                var results = await System.Threading.Tasks.Task.WhenAll(fetchTasks);

                // Flatten, deduplicate by _id (or appId|userId|comment fallback), and sort newest first
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var uniqueReviews = new List<Review>();

                foreach (var batch in results)
                {
                    foreach (var r in batch)
                    {
                        string key = !string.IsNullOrEmpty(r._id)
                            ? r._id
                            : string.Format("{0}|{1}|{2}", r.appId, r.userId, r.comment);

                        if (seen.Add(key))
                        {
                            uniqueReviews.Add(r);
                        }
                    }
                }

                _userReviews = uniqueReviews
                    .OrderByDescending(r => r.updatedAt)
                    .ToList();

                UserReviewCountText.Text = _userReviews.Count.ToString();

                if (_userReviews.Count == 0)
                {
                    EmptyStatePanel.Visibility = Visibility.Visible;
                    EmptyStateTitleText.Text = "No reviews yet";
                    EmptyStateSubtitleText.Text = "Your submitted app reviews will appear here.";
                    ReviewsGrid.ItemsSource = null;
                    PaginationPanel.Visibility = Visibility.Collapsed;
                    return;
                }

                EmptyStatePanel.Visibility = Visibility.Collapsed;
                _totalReviewPages = Math.Max(1, (int)Math.Ceiling((double)_userReviews.Count / PageSize));
                _currentReviewPage = 1;
                DisplayCurrentReviewPage();
            }
            catch (Exception ex)
            {
                EmptyStatePanel.Visibility = Visibility.Visible;
                EmptyStateTitleText.Text = "Could not load reviews";
                EmptyStateSubtitleText.Text = ex.Message;
                System.Diagnostics.Debug.WriteLine("[LOAD USER REVIEWS ERROR] " + ex.Message);
            }
            finally
            {
                _isLoadingReviews = false;
            }
        }

        private void DisplayCurrentReviewPage()
        {
            if (_userReviews.Count == 0)
            {
                ReviewsGrid.ItemsSource = null;
                PaginationPanel.Visibility = Visibility.Collapsed;
                return;
            }

            _totalReviewPages = Math.Max(1, (int)Math.Ceiling((double)_userReviews.Count / PageSize));
            if (_currentReviewPage > _totalReviewPages) _currentReviewPage = _totalReviewPages;
            if (_currentReviewPage < 1) _currentReviewPage = 1;

            ReviewsGrid.ItemsSource = _userReviews
                .Skip((_currentReviewPage - 1) * PageSize)
                .Take(PageSize)
                .ToList();

            PaginationPanel.Visibility = _totalReviewPages > 1 ? Visibility.Visible : Visibility.Collapsed;
            PageIndicatorText.Text = string.Format("Page {0} of {1}", _currentReviewPage, _totalReviewPages);
            PrevPageBtn.IsEnabled = _currentReviewPage > 1;
            NextPageBtn.IsEnabled = _currentReviewPage < _totalReviewPages;
        }

        private void PrevPageBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentReviewPage > 1)
            {
                _currentReviewPage--;
                DisplayCurrentReviewPage();
            }
        }

        private void NextPageBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_currentReviewPage < _totalReviewPages)
            {
                _currentReviewPage++;
                DisplayCurrentReviewPage();
            }
        }

        private void ReviewsGrid_ItemClick(object sender, ItemClickEventArgs e)
        {
            var review = e.ClickedItem as Review;
            if (review != null)
            {
                ReviewDetailModal.Show(review);
            }
        }

        // --- Metro Edge-to-Edge Review Modal ---
        private class ReviewDetailModal
        {
            private Popup _popup;

            public static ReviewDetailModal Show(Review review)
            {
                if (review == null) return null;

                var modal = new ReviewDetailModal();
                var bounds = Window.Current.Bounds;

                var rootGrid = new Grid
                {
                    Width = bounds.Width,
                    Height = bounds.Height,
                    Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0))
                };

                Brush bannerBackground = new SolidColorBrush(Color.FromArgb(255, 20, 20, 24));
                if (Application.Current.Resources.ContainsKey("AccentBrush"))
                {
                    var accentBrush = Application.Current.Resources["AccentBrush"] as SolidColorBrush;
                    if (accentBrush != null)
                    {
                        Color c = accentBrush.Color;
                        bannerBackground = new SolidColorBrush(Color.FromArgb(255, (byte)(c.R * 0.35), (byte)(c.G * 0.35), (byte)(c.B * 0.35)));
                    }
                }

                var fullWidthBanner = new Border
                {
                    Width = bounds.Width,
                    Background = bannerBackground,
                    BorderThickness = new Thickness(0),
                    Padding = new Thickness(0, 32, 0, 32),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var contentStack = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Width = Math.Min(bounds.Width - 48, 720),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(24, 0, 24, 0)
                };

                var headerGrid = new Grid { Margin = new Thickness(0, 0, 0, 16) };
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var avatarContainer = new Grid { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0) };
                avatarContainer.Children.Add(new Image { Source = new BitmapImage(new Uri("ms-appx:///Assets/user-200.png")), Stretch = Stretch.UniformToFill, Width = 56, Height = 56 });
                if (!string.IsNullOrWhiteSpace(review.avatar))
                {
                    try { avatarContainer.Children.Add(new Image { Source = new BitmapImage(new Uri(review.avatar)), Stretch = Stretch.UniformToFill, Width = 56, Height = 56 }); } catch { }
                }

                var metaStack = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
                metaStack.Children.Add(new TextBlock
                {
                    Text = review.username ?? "Anonymous",
                    FontFamily = new FontFamily("Segoe UI Light"),
                    FontSize = 26,
                    FontWeight = FontWeights.Light,
                    Foreground = new SolidColorBrush(Colors.White),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });

                var accentFg = Application.Current.Resources.ContainsKey("AccentBrush") ? Application.Current.Resources["AccentBrush"] as Brush : new SolidColorBrush(Colors.White);
                var bylineStack = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                bylineStack.Children.Add(new TextBlock { Text = "★", FontSize = 14, Foreground = accentFg, VerticalAlignment = VerticalAlignment.Center });
                bylineStack.Children.Add(new TextBlock { Text = review.rating.ToString(), FontFamily = new FontFamily("Segoe UI"), FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = accentFg, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                bylineStack.Children.Add(new TextBlock { Text = "•", FontFamily = new FontFamily("Segoe UI"), FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(255, 120, 120, 120)), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
                bylineStack.Children.Add(new TextBlock { Text = review.updatedAt.ToString("MMM d, yyyy"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, Foreground = new SolidColorBrush(Color.FromArgb(255, 180, 180, 185)), VerticalAlignment = VerticalAlignment.Center });
                metaStack.Children.Add(bylineStack);

                Grid.SetColumn(avatarContainer, 0);
                Grid.SetColumn(metaStack, 1);
                headerGrid.Children.Add(avatarContainer);
                headerGrid.Children.Add(metaStack);

                var commentScroll = new ScrollViewer
                {
                    MaxHeight = 280,
                    HorizontalScrollMode = ScrollMode.Disabled,
                    VerticalScrollMode = ScrollMode.Auto,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Margin = new Thickness(0, 0, 0, 24),
                    Content = new TextBlock
                    {
                        Text = review.comment ?? string.Empty,
                        FontFamily = new FontFamily("Segoe UI"),
                        FontSize = 15,
                        LineHeight = 22,
                        Foreground = new SolidColorBrush(Color.FromArgb(255, 220, 220, 220)),
                        TextWrapping = TextWrapping.Wrap,
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    }
                };

                var closeButton = new Button { Content = "Close", MinWidth = 120, FontFamily = new FontFamily("Segoe UI"), FontSize = 14, HorizontalAlignment = HorizontalAlignment.Left };
                closeButton.Click += (s, args) => modal.Close();

                contentStack.Children.Add(headerGrid);
                contentStack.Children.Add(commentScroll);
                contentStack.Children.Add(closeButton);

                fullWidthBanner.Child = contentStack;
                rootGrid.Children.Add(fullWidthBanner);

                rootGrid.Tapped += (s, args) => { if (args.OriginalSource == rootGrid) modal.Close(); };

                modal._popup = new Popup { Child = rootGrid, IsOpen = true };
                return modal;
            }

            public void Close()
            {
                if (_popup != null)
                {
                    _popup.IsOpen = false;
                    _popup = null;
                }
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