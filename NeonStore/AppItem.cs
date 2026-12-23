using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.ComponentModel;

namespace NeonStore
{
    public class AppItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string propertyName)
        {
            var handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }
        public string Title { get; set; }
        public string Id { get; set; }
        public string packageId { get; set; }
        public string Subtitle { get; set; }
        public string Publisher { get; set; }
        public string ImagePath { get; set; }
        public string DetailImagePath { get; set; }
        public string Version { get; set; }
        public string Framework { get; set; }
        public string TopApp { get; set; }
        public string Description { get; set; }
        public string DownloadUrl { get; set; }
        public string SourceUrl { get; set; }
        public string Category { get; set; }
        private int _reviewCount;
        public int ReviewCount
        {
            get { return _reviewCount; }
            set
            {
                if (_reviewCount != value)
                {
                    _reviewCount = value;
                    OnPropertyChanged("ReviewCount");
                    OnPropertyChanged("RatingSummaryText");
                }
            }
        }

        private double _averageRating;
        public double AverageRating
        {
            get { return _averageRating; }
            set
            {
                if (Math.Abs(_averageRating - value) > 0.001)
                {
                    _averageRating = value;
                    OnPropertyChanged("AverageRating");
                    OnPropertyChanged("RatingSummaryText");
                }
            }
        }

        public string RatingSummaryText
        {
            get
            {
                if (ReviewCount <= 0)
                    return "No reviews";

                return string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "★ {0:0.0} ({1})",
                    AverageRating,
                    ReviewCount);
            }
        }
    }
}
