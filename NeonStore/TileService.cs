using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Windows.ApplicationModel.Core;
using Windows.Data.Xml.Dom;
using Windows.UI.Core;
using Windows.UI.Notifications;

namespace NeonStore
{
    public static class TileService
    {
        private static readonly HashSet<string> _ratingFetchInFlight =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string FormatReviewOrFree(AppItem app)
        {
            if (app != null && app.ReviewCount > 0)
            {
                string noun = app.ReviewCount == 1 ? "review" : "reviews";

                if (app.AverageRating > 0)
                {
                    return string.Format(
                        CultureInfo.InvariantCulture,
                        "{0:0.0} avg ({1} {2})",
                        app.AverageRating,
                        app.ReviewCount,
                        noun);
                }

                return string.Format("{0} {1}", app.ReviewCount, noun);
            }

            return "Free";
        }

        private static string FormatStarLine(AppItem app)
        {
            if (app == null || app.ReviewCount <= 0)
                return "Free";

            int rounded = (int)Math.Round(app.AverageRating, MidpointRounding.AwayFromZero);
            if (rounded < 0) rounded = 0;
            if (rounded > 5) rounded = 5;

            string stars = new string('\u2605', rounded) + new string('\u2606', 5 - rounded);
            string noun = app.ReviewCount == 1 ? "rating" : "ratings";
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}", stars, app.ReviewCount, noun);
        }

        private static void AppendExtraLargeTileText(XmlDocument largeTileXml, string text, int id)
        {
            if (largeTileXml == null || string.IsNullOrEmpty(text))
                return;

            var bindings = largeTileXml.GetElementsByTagName("binding");
            if (bindings.Length == 0)
                return;

            XmlElement extraText = largeTileXml.CreateElement("text");
            extraText.SetAttribute("id", id.ToString(CultureInfo.InvariantCulture));
            extraText.InnerText = text;
            bindings.Item(0).AppendChild(extraText);
        }

        private static void EnsureRatingsAndRefreshTile(
            IList<AppItem> apps,
            string headerTitle,
            string tag,
            bool isTopAppsTile)
        {
            if (apps == null || apps.Count == 0)
                return;

            var missing = new List<AppItem>();
            var ids = new List<string>();

            for (int i = 0; i < apps.Count; i++)
            {
                AppItem app = apps[i];
                if (app != null && app.ReviewCount <= 0 && !string.IsNullOrWhiteSpace(app.Id))
                {
                    missing.Add(app);
                    ids.Add(app.Id.Trim());
                }
            }

            if (missing.Count == 0)
                return;

            string lockKey = (tag ?? "tile") + ":" + string.Join(",", ids.ToArray());
            lock (_ratingFetchInFlight)
            {
                if (!_ratingFetchInFlight.Add(lockKey))
                    return;
            }

            Task.Run(async () =>
            {
                try
                {
                    await ReviewService.PopulateAppRatingsAsync(missing, forceRefresh: false);

                    var dispatcher = CoreApplication.MainView.CoreWindow.Dispatcher;
                    await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                    {
                        if (isTopAppsTile)
                            UpdateTopAppsTileCore(apps, headerTitle, tag);
                        else
                            UpdateTileCore(apps[0], tag);
                    });
                }
                catch
                {
                    // Ignore background rating fetch failures
                }
                finally
                {
                    lock (_ratingFetchInFlight)
                    {
                        _ratingFetchInFlight.Remove(lockKey);
                    }
                }
            });
        }

        public static void UpdateTile(AppItem project, string tag = "SingleApp")
        {
            if (project == null) return;

            UpdateTileCore(project, tag);
            EnsureRatingsAndRefreshTile(new[] { project }, null, tag, isTopAppsTile: false);
        }

        private static void UpdateTileCore(AppItem project, string tag)
        {
            string img = project.ImagePath;
            string ratingOrFree = FormatReviewOrFree(project);

            // Medium Tile
            XmlDocument mediumTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare150x150PeekImageAndText04);
            var mediumText = mediumTileXml.GetElementsByTagName("text");
            if (mediumText.Length > 0) mediumText[0].InnerText = project.Title ?? "";

            var mediumImage = mediumTileXml.GetElementsByTagName("image").Item(0);
            if (mediumImage != null && !string.IsNullOrEmpty(img))
                ((XmlElement)mediumImage).SetAttribute("src", img);

            // Wide Tile
            XmlDocument wideTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileWide310x150SmallImageAndText02);
            var wideImage = wideTileXml.GetElementsByTagName("image").Item(0);
            if (wideImage != null && !string.IsNullOrEmpty(img))
                ((XmlElement)wideImage).SetAttribute("src", img);

            var wideText = wideTileXml.GetElementsByTagName("text");
            if (wideText.Length > 0) wideText[0].InnerText = project.Title ?? "";
            if (wideText.Length > 1) wideText[1].InnerText = project.Subtitle ?? "";
            if (wideText.Length > 2) wideText[2].InnerText = ratingOrFree;

            // Large Tile
            XmlDocument largeTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare310x310SmallImageAndText01);
            var imageNode = largeTileXml.GetElementsByTagName("image").Item(0);
            if (imageNode != null && !string.IsNullOrEmpty(project.ImagePath))
                ((XmlElement)imageNode).SetAttribute("src", project.ImagePath);

            var textNodes = largeTileXml.GetElementsByTagName("text");
            if (textNodes.Length > 0) textNodes[0].InnerText = project.Title ?? "";
            if (textNodes.Length > 1) textNodes[1].InnerText = project.Description ?? "";
            if (textNodes.Length > 2) textNodes[2].InnerText = ratingOrFree;
            AppendExtraLargeTileText(largeTileXml, FormatStarLine(project), 4);

            // Combine
            IXmlNode visualNode = mediumTileXml.GetElementsByTagName("visual").Item(0);
            visualNode.AppendChild(mediumTileXml.ImportNode(wideTileXml.GetElementsByTagName("binding").Item(0), true));
            visualNode.AppendChild(mediumTileXml.ImportNode(largeTileXml.GetElementsByTagName("binding").Item(0), true));

            TileNotification tile = new TileNotification(mediumTileXml) { Tag = tag };
            TileUpdateManager.CreateTileUpdaterForApplication().Update(tile);
        }

        public static void UpdateTopAppsTile(IList<AppItem> apps, string headerTitle = "Best rated", string tag = "TopAppsList")
        {
            if (apps == null || apps.Count == 0) return;

            UpdateTopAppsTileCore(apps, headerTitle, tag);
            EnsureRatingsAndRefreshTile(apps, headerTitle, tag, isTopAppsTile: true);
        }

        private static void UpdateTopAppsTileCore(IList<AppItem> apps, string headerTitle, string tag)
        {
            AppItem featuredApp = apps[0];
            string featuredRatingOrFree = FormatReviewOrFree(featuredApp);

            // Medium Tile
            XmlDocument mediumTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare150x150PeekImageAndText04);
            var mediumText = mediumTileXml.GetElementsByTagName("text");
            if (mediumText.Length > 0) mediumText[0].InnerText = featuredApp.Title ?? "";

            var mediumImage = mediumTileXml.GetElementsByTagName("image").Item(0);
            if (mediumImage != null && !string.IsNullOrEmpty(featuredApp.ImagePath))
                ((XmlElement)mediumImage).SetAttribute("src", featuredApp.ImagePath);

            // Wide Tile
            XmlDocument wideTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileWide310x150SmallImageAndText02);
            var wideImage = wideTileXml.GetElementsByTagName("image").Item(0);
            if (wideImage != null && !string.IsNullOrEmpty(featuredApp.ImagePath))
                ((XmlElement)wideImage).SetAttribute("src", featuredApp.ImagePath);

            var wideText = wideTileXml.GetElementsByTagName("text");
            if (wideText.Length > 0) wideText[0].InnerText = featuredApp.Title ?? "";
            if (wideText.Length > 1) wideText[1].InnerText = featuredApp.Subtitle ?? "";
            if (wideText.Length > 2) wideText[2].InnerText = featuredRatingOrFree;

            // Large Tile (3-item summary)
            XmlDocument largeTileXml = TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare310x310SmallImagesAndTextList05);
            var textElements = largeTileXml.GetElementsByTagName("text");
            var imageElements = largeTileXml.GetElementsByTagName("image");

            if (textElements.Length > 0) textElements[0].InnerText = headerTitle;

            int count = Math.Min(apps.Count, 3);
            for (int i = 0; i < count; i++)
            {
                int titleIdx = 1 + (i * 2);
                int subtitleIdx = 2 + (i * 2);

                if (titleIdx < textElements.Length) textElements[titleIdx].InnerText = apps[i].Title ?? "";
                if (subtitleIdx < textElements.Length) textElements[subtitleIdx].InnerText = FormatReviewOrFree(apps[i]);

                if (i < imageElements.Length && !string.IsNullOrEmpty(apps[i].ImagePath))
                    ((XmlElement)imageElements[i]).SetAttribute("src", apps[i].ImagePath);
            }
            AppendExtraLargeTileText(largeTileXml, FormatStarLine(featuredApp), 8);

            // Combine
            IXmlNode visualNode = mediumTileXml.GetElementsByTagName("visual").Item(0);
            visualNode.AppendChild(mediumTileXml.ImportNode(wideTileXml.GetElementsByTagName("binding").Item(0), true));
            visualNode.AppendChild(mediumTileXml.ImportNode(largeTileXml.GetElementsByTagName("binding").Item(0), true));

            TileNotification tile = new TileNotification(mediumTileXml) { Tag = tag };
            TileUpdateManager.CreateTileUpdaterForApplication().Update(tile);
        }

        public static void UpdateUpdatesAvailableTile(int count, string tag = "UpdatesAvailable")
        {
            var updater = TileUpdateManager.CreateTileUpdaterForApplication();
            updater.EnableNotificationQueue(true);

            if (count <= 0)
            {
                try { updater.RemoveFromSchedule(null); } catch { }
                return;
            }

            string headline = count == 1
                ? "1 update available"
                : string.Format("{0} updates available", count);

            const string subtitle = "Open NeonStore to install";

            // Medium Tile (text-only)
            XmlDocument mediumTileXml =
                TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare150x150Text04);
            var mediumText = mediumTileXml.GetElementsByTagName("text");
            if (mediumText.Length > 0) mediumText[0].InnerText = headline;

            // Wide Tile (text-only)
            XmlDocument wideTileXml =
                TileUpdateManager.GetTemplateContent(TileTemplateType.TileWide310x150Text03);
            var wideText = wideTileXml.GetElementsByTagName("text");
            if (wideText.Length > 0) wideText[0].InnerText = headline;

            // Large Tile (text-only)
            XmlDocument largeTileXml =
                TileUpdateManager.GetTemplateContent(TileTemplateType.TileSquare310x310Text09);
            var largeText = largeTileXml.GetElementsByTagName("text");
            if (largeText.Length > 0) largeText[0].InnerText = headline;
            if (largeText.Length > 1) largeText[1].InnerText = subtitle;

            // Combine bindings into mediumTileXml visual node
            IXmlNode visualNode = mediumTileXml.GetElementsByTagName("visual").Item(0);
            visualNode.AppendChild(mediumTileXml.ImportNode(wideTileXml.GetElementsByTagName("binding").Item(0), true));
            visualNode.AppendChild(mediumTileXml.ImportNode(largeTileXml.GetElementsByTagName("binding").Item(0), true));

            TileNotification tile = new TileNotification(mediumTileXml) { Tag = tag };
            updater.Update(tile);
        }
    }
}