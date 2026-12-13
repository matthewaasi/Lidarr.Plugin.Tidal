using NLog;
using NzbDrone.Core.DecisionEngine.Specifications;
using NzbDrone.Core.Indexers.Tidal;
using NzbDrone.Core.IndexerSearch.Definitions;
using NzbDrone.Core.Music;
using NzbDrone.Core.Parser.Model;

var rule = new TidalCompleteReleaseSpecification(LogManager.GetCurrentClassLogger());

Album EditionSet(bool anyReleaseOk, params (int Count, bool Monitored)[] editions) =>
    new Album
    {
        AnyReleaseOk = anyReleaseOk,
        AlbumReleases = editions.Select(e => new AlbumRelease
        {
            TrackCount = e.Count,
            Monitored = e.Monitored
        }).ToList()
    };

void Check(string name, long count, Album album, bool accepted, string reason = null, bool allowIncomplete = false, SearchCriteriaBase criteria = null)
{
    var subject = new RemoteAlbum
    {
        Release = new TidalReleaseInfo { TrackCount = count, AllowIncompleteReleases = allowIncomplete },
        Albums = new List<Album> { album }
    };
    var result = rule.IsSatisfiedBy(subject, criteria);
    if (result.Accepted != accepted || (reason != null && !(result.Reason?.Contains(reason) ?? false)))
    {
        throw new Exception($"{name}: expected accepted={accepted}, got accepted={result.Accepted}, reason={result.Reason}");
    }

    Console.WriteLine($"PASS: {name}");
}

var pinned = EditionSet(false, (12, true), (8, false));
Check("exact count", 12, pinned, true);
Check("too few for pinned edition", 8, pinned, false, "Incomplete release: Tidal lists 8 tracks");
Check("too many for pinned edition", 13, pinned, false, "Oversized release: Tidal lists 13 tracks");
Check("allow incomplete override", 8, pinned, true, allowIncomplete: true);
Check("override does not bypass oversized rejection", 15, pinned, false, "Oversized release", allowIncomplete: true);
var flexible = EditionSet(true, (12, true), (8, false), (15, false));
Check("shortest eligible edition", 8, flexible, true);
Check("longest eligible edition", 15, flexible, true);
Check("count between known editions", 9, flexible, true);
Check("below every eligible edition", 7, flexible, false, "shortest eligible album edition has 8");
Check("above every eligible edition", 16, flexible, false, "largest eligible album edition has 15");
Check("single", 1, EditionSet(false, (1, true)), true);
Check("unknown catalog count", 0, pinned, true);
Check("unknown eligible edition count", 5, EditionSet(true, (12, true), (0, false)), true);
Check("no eligible editions", 8, EditionSet(false, (12, false)), true);
Check("missing release metadata", 8, new Album(), true);
var artistSearch = new ArtistSearchCriteria { Albums = new List<Album> { pinned, flexible } };
Check("artist search uses mapped album", 8, pinned, false, "Incomplete release", criteria: artistSearch);
var other = new RemoteAlbum { Release = new ReleaseInfo(), Albums = new List<Album> { pinned } };
if (!rule.IsSatisfiedBy(other, null).Accepted)
{
    throw new Exception("Non-Tidal releases must be unaffected.");
}
Console.WriteLine("PASS: non-Tidal release");
other.Release = new TidalReleaseInfo { TrackCount = 3 };
other.Albums.Add(flexible);
if (!rule.IsSatisfiedBy(other, null).Accepted)
{
    throw new Exception("Ambiguous album mappings must not be rejected on track count.");
}
Console.WriteLine("PASS: ambiguous album mapping");

await TidalCountryChecks.Run();
