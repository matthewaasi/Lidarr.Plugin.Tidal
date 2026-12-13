using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.Indexers.Tidal
{
    public class TidalReleaseInfo : ReleaseInfo
    {
        // Catalog metadata, not a guarantee that every track is playable.
        // A non-positive value means the track count is unknown.
        public long TrackCount { get; set; }

        public bool AllowIncompleteReleases { get; set; }
    }
}
