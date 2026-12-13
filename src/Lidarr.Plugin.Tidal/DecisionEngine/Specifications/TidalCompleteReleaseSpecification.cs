using System.Linq;
using NLog;
using NzbDrone.Core.Indexers.Tidal;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Parser.Model;

namespace NzbDrone.Core.DecisionEngine.Specifications
{
    public class TidalCompleteReleaseSpecification : IDecisionEngineSpecification
    {
        private readonly Logger _logger;

        public TidalCompleteReleaseSpecification(Logger logger)
        {
            _logger = logger;
        }

        public SpecificationPriority Priority => SpecificationPriority.Default;
        public RejectionType Type => RejectionType.Permanent;

        public Decision IsSatisfiedBy(RemoteAlbum subject, SearchCriteriaBase searchCriteria)
        {
            // A Tidal search result corresponds to one album. Do not apply its
            // count to another indexer's releases or to an ambiguous album match.
            if (subject?.Release is not TidalReleaseInfo release ||
                release.TrackCount <= 0 || subject.Albums?.Count != 1)
            {
                return Decision.Accept();
            }

            // The decision engine has already mapped the result to an album.
            // This also works for artist searches without confusing two editions
            // of different albums returned in the same response.
            var album = subject.Albums[0];
            var eligibleReleases = album?.AlbumReleases?.Value
                ?.Where(r => r != null && (r.Monitored || album.AnyReleaseOk))
                .ToList();

            // If any eligible count is unknown, neither boundary is reliable.
            if (eligibleReleases == null || eligibleReleases.Count == 0 ||
                eligibleReleases.Any(r => r.TrackCount <= 0))
            {
                return Decision.Accept();
            }

            var minimum = eligibleReleases.Min(r => r.TrackCount);
            var maximum = eligibleReleases.Max(r => r.TrackCount);

            if (release.TrackCount > maximum)
            {
                var reason = $"Oversized release: Tidal lists {release.TrackCount} tracks, but the largest eligible album edition has {maximum}.";
                _logger.Debug(reason);
                return Decision.Reject(reason);
            }

            if (!release.AllowIncompleteReleases && release.TrackCount < minimum)
            {
                var reason = $"Incomplete release: Tidal lists {release.TrackCount} tracks, but the shortest eligible album edition has {minimum}.";
                _logger.Debug(reason);
                return Decision.Reject(reason);
            }

            return Decision.Accept();
        }
    }
}
