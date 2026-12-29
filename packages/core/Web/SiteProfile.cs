using System.Text.RegularExpressions;
using NtePlanner.Core.Model;

namespace NtePlanner.Core.Web;

/// <summary>
/// The little we say about a site: where it starts and how its addresses look. If the addresses change,
/// <see cref="PageFinder"/> looks for pages with a character's name in them instead.
/// </summary>
public sealed record SiteProfile(BuildSource Source, string Name, Uri Home)
{
    /// <summary>True for sites that only answer a real browser.</summary>
    public bool Browser { get; init; }
    /// <summary>Overview pages, read for links if the sitemap has too little.</summary>
    public Uri[] Overviews { get; init; } = [];
    /// <summary>Address path of a character's build page, the name in group "name".</summary>
    public required Regex CharacterPage { get; init; }
    /// <summary>Address path of pages about teams. Group "name" if the page belongs to one character.</summary>
    public Regex? TeamPage { get; init; }

    /// <summary>Tier lists we know of, for sites whose sitemap and overviews do not name them. One that is gone does no harm.</summary>
    public Uri[] TierPages { get; init; } = [];

    static Regex Path(string pattern) => new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static readonly IReadOnlyList<SiteProfile> All =
    [
        new(BuildSource.Prydwen, "Prydwen", new("https://www.prydwen.gg/neverness-to-everness"))
        {
            Browser = true,
            Overviews = [new("https://www.prydwen.gg/neverness-to-everness/characters")],
            CharacterPage = Path("^/neverness-to-everness/characters/(?<name>[^/]+)/?$"),
            TierPages = [new("https://www.prydwen.gg/neverness-to-everness/tier-list"), new("https://www.prydwen.gg/neverness-to-everness/team-tier-list")],
        },
        new(BuildSource.Kaiden, "Kaiden.gg", new("https://www.kaiden.gg/nte/"))
        {
            Overviews = [new("https://www.kaiden.gg/nte/characters/"), new("https://www.kaiden.gg/nte/teams/")],
            CharacterPage = Path("^/nte/characters/(?!tier-list)(?<name>[^/]+)/?$"),
            TeamPage = Path("^/nte/teams/[^/]+/?$"),
        },
        new(BuildSource.NteBuild, "ntebuild.com", new("https://www.ntebuild.com/"))
        {
            Overviews = [new("https://www.ntebuild.com/characters"), new("https://www.ntebuild.com/best-teams")],
            CharacterPage = Path("^/characters/(?<name>[^/]+)/build/?$"),
            TeamPage = Path("^/best-teams/?$"),
        },
        new(BuildSource.IcyVeins, "Icy Veins", new("https://www.icy-veins.com/neverness-to-everness/"))
        {
            Browser = true,
            CharacterPage = Path("^/neverness-to-everness/(?<name>[^/]+?)-guide-best-builds/?$"),
            TeamPage = Path("^/neverness-to-everness/(?<name>[^/]+?)-teams/?$"),
            TierPages = [new("https://www.icy-veins.com/neverness-to-everness/tier-list")],
        },
    ];
}
