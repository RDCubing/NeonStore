using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Web.Http;

namespace NeonStore
{
    public class ReviewSummary
    {
        public int Count { get; set; }
        public double AverageRating { get; set; }

        public string DisplayText
        {
            get
            {
                if (Count <= 0)
                    return "No reviews";

                return string.Format(
                    CultureInfo.InvariantCulture,
                    "★ {0:0.0} ({1})",
                    AverageRating,
                    Count);
            }
        }
    }

    public static class ReviewService
    {
        private static HttpClient client = new HttpClient();
        private const string BaseApiUrl = "https://gdcr.dankassassin368.com/ns-status/reviews";

        private static readonly Dictionary<string, ReviewSummary> _summaryCache =
            new Dictionary<string, ReviewSummary>(StringComparer.OrdinalIgnoreCase);

        public static async Task<string> GetReviews(string appId)
        {
            string url = $"{BaseApiUrl}/{appId}?t={DateTime.UtcNow.Ticks}";

            var response = await client.GetAsync(new System.Uri(url));
            string result = await response.Content.ReadAsStringAsync();

            System.Diagnostics.Debug.WriteLine("[GET REVIEWS] " + result);
            return result;
        }

        public static async Task<ReviewSummary> GetReviewSummaryAsync(string appId, bool forceRefresh = false)
        {
            if (string.IsNullOrWhiteSpace(appId))
                return new ReviewSummary();

            ReviewSummary cached;
            if (!forceRefresh && _summaryCache.TryGetValue(appId, out cached))
                return cached;

            var summary = new ReviewSummary();
            try
            {
                string json = await GetReviews(appId);
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var arr = JArray.Parse(json);
                    var ratings = new List<double>();

                    foreach (var item in arr)
                    {
                        double val;
                        if (double.TryParse(
                                item["rating"]?.ToString(),
                                NumberStyles.Any,
                                CultureInfo.InvariantCulture,
                                out val))
                        {
                            if (val > 5.0 && val <= 10.0) val = val / 2.0;
                            else if (val > 10.0) val = (val / 100.0) * 5.0;

                            ratings.Add(val);
                        }
                    }

                    summary.Count = arr.Count;
                    summary.AverageRating = ratings.Count > 0 ? ratings.Average() : 0.0;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[REVIEW SUMMARY ERROR] " + appId + ": " + ex.Message);
            }

            _summaryCache[appId] = summary;
            return summary;
        }

        public static async Task PopulateAppRatingsAsync(IEnumerable<AppItem> apps, bool forceRefresh = false)
        {
            if (apps == null)
                return;

            var distinctApps = apps
                .Where(a => a != null && !string.IsNullOrWhiteSpace(a.Id))
                .GroupBy(a => a.Id)
                .Select(g => g.ToList())
                .ToList();

            var tasks = distinctApps.Select(async group =>
            {
                string appId = group[0].Id;
                var summary = await GetReviewSummaryAsync(appId, forceRefresh);

                foreach (var app in group)
                {
                    app.ReviewCount = summary.Count;
                    app.AverageRating = summary.AverageRating;
                }
            });

            await Task.WhenAll(tasks);
        }

        public static void InvalidateSummaryCache(string appId = null)
        {
            if (string.IsNullOrWhiteSpace(appId))
                _summaryCache.Clear();
            else
                _summaryCache.Remove(appId);
        }

        public static async Task<string> SubmitReview(string token, string jsonBody)
        {
            var request = new HttpRequestMessage(
                HttpMethod.Post,
                new System.Uri(BaseApiUrl)
            );

            request.Content = new HttpStringContent(
                jsonBody,
                Windows.Storage.Streams.UnicodeEncoding.Utf8,
                "application/json"
            );

            request.Headers.Authorization =
                new Windows.Web.Http.Headers.HttpCredentialsHeaderValue("Bearer", token);

            var response = await client.SendRequestAsync(request);
            string result = await response.Content.ReadAsStringAsync();

            System.Diagnostics.Debug.WriteLine("[POST REVIEW] " + result);
            return result;
        }

        public static async Task<bool> DeleteReview(string token, string reviewId)
        {
            try
            {
                var request = new HttpRequestMessage(
                    HttpMethod.Delete,
                    new System.Uri($"{BaseApiUrl}/{reviewId}")
                );

                request.Headers.Authorization =
                    new Windows.Web.Http.Headers.HttpCredentialsHeaderValue("Bearer", token);

                var response = await client.SendRequestAsync(request);
                string result = await response.Content.ReadAsStringAsync();

                System.Diagnostics.Debug.WriteLine($"[DELETE REVIEW {reviewId}] {response.StatusCode} - {result}");

                return response.IsSuccessStatusCode;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[DELETE REVIEW ERROR] {ex.Message}");
                return false;
            }
        }

        private static string CacheBuster()
        {
            return DateTime.UtcNow.Ticks.ToString();
        }
    }
}