using System;
using System.Diagnostics;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace NeonStore
{
    public static class BadgeService
    {
        public static void UpdateCount(int count)
        {
            if (count <= 0)
            {
                Clear();
                return;
            }

            try
            {
                var badgeXml = BadgeUpdateManager.GetTemplateContent(
                    BadgeTemplateType.BadgeNumber);

                var badgeElement =
                    (XmlElement)badgeXml.SelectSingleNode("/badge");

                if (badgeElement != null)
                {
                    badgeElement.SetAttribute("value", count.ToString());
                }

                var badge = new BadgeNotification(badgeXml);

                BadgeUpdateManager
                    .CreateBadgeUpdaterForApplication()
                    .Update(badge);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("BadgeService.UpdateCount ERROR: " + ex.Message);
            }
        }

        public static void Clear()
        {
            try
            {
                BadgeUpdateManager
                    .CreateBadgeUpdaterForApplication()
                    .Clear();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("BadgeService.Clear ERROR: " + ex.Message);
            }
        }

        public static void SyncUpdateCount(int count)
        {
            UpdateCount(count);
        }
    }
}