using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Models;

/// <summary>
/// An album in <c>data/photos.json</c> (in-character or out-of-character). Like a video group, it
/// either inlines its <see cref="Photos"/> or points at a <see cref="Data"/> file holding a <c>Photo[]</c>.
/// The album's Reference is also its folder under <c>/media/photos/</c>.
/// </summary>
public class PhotoAlbum
{
    public string Reference { get; set; }
    public string Title { get; set; }
    public string Description { get; set; }
    public string Data { get; set; }
    public Photo[] Photos { get; set; } = Array.Empty<Photo>();

    public string Url => $"/photos/{Reference}";
}

/// <summary>
/// Someone whose photos are in the archive, from <c>data/photos/photographers.json</c>. A photo is
/// only shown once its photographer has given permission (<see cref="PermissionGranted"/>).
/// </summary>
public class Photographer
{
    public string Reference { get; set; }

    /// <summary>Real name, as credited (out of character).</summary>
    public string Name { get; set; }

    /// <summary>Their Facebook (or other) profile, linked from the credit.</summary>
    public string ProfileUrl { get; set; }

    /// <summary>
    /// Date (yyyy-mm-dd) the profile link was last checked as live. The credit is only a link when
    /// this is set, as with every other web link in the archive.
    /// </summary>
    public string ProfileUrlChecked { get; set; }

    /// <summary>Date (yyyy-mm-dd) they agreed to their photos being in the archive. No date, no photos.</summary>
    public string PermissionGranted { get; set; }

    public bool HasPermission => !string.IsNullOrWhiteSpace(PermissionGranted);

    public bool ShowProfileLink => !string.IsNullOrWhiteSpace(ProfileUrl) && !string.IsNullOrWhiteSpace(ProfileUrlChecked);
}

/// <summary>A photo shown in its album and on its own /photo/{album}/{Reference} page.</summary>
public class Photo
{
    public string Reference { get; set; }
    public string Title { get; set; }
    public string Caption { get; set; }

    /// <summary>Alt text: what the photo shows, for screen readers. Falls back to the Title.</summary>
    public string Alt { get; set; }

    /// <summary>When it was taken (yyyy-mm-dd, yyyy-mm or yyyy), out of character.</summary>
    public string Taken { get; set; }

    /// <summary>File name of the web and thumbnail renditions (always .jpg), e.g. "pegasus-001.jpg".</summary>
    public string File { get; set; }

    /// <summary>File name of the full-resolution original, which keeps its own format.</summary>
    public string Original { get; set; }

    /// <summary>Size of the web rendition, so the page can reserve space before it loads.</summary>
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>Reference into <c>photographers.json</c>.</summary>
    public string PhotographerRef { get; set; }

    /// <summary>Where it came from, e.g. "Joel's collection" or "Facebook group".</summary>
    public string Source { get; set; }

    /// <summary>The mission the photo is from (lists the photo on the mission page).</summary>
    public string MissionRef { get; set; }

    /// <summary>Article and mission References the photo relates to without being from that mission.</summary>
    public string[] Related { get; set; } = Array.Empty<string>();

    [JsonIgnore]
    public PhotoAlbum Album { get; set; }

    [JsonIgnore]
    public Photographer Photographer { get; set; }

    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? Reference : Title;

    public string AltText => string.IsNullOrWhiteSpace(Alt) ? DisplayTitle : Alt;

    public string Url => $"/photo/{Album?.Reference}/{Reference}";

    private string Root => $"/media/photos/{Uri.EscapeDataString(Album?.Reference ?? string.Empty)}";

    /// <summary>Media paths, resolved against <c>Media:BaseUrl</c> like PDFs are.</summary>
    public string ThumbnailPath => $"{Root}/thumb/{Uri.EscapeDataString(File ?? string.Empty)}";
    public string WebPath => $"{Root}/web/{Uri.EscapeDataString(File ?? string.Empty)}";
    public string OriginalPath => string.IsNullOrEmpty(Original) ? null : $"{Root}/original/{Uri.EscapeDataString(Original)}";
}

/// <summary>Photos under one heading on an album page: a mission, or "Other photos".</summary>
public sealed record PhotoGroup(Mission Mission, Photo[] Photos)
{
    public const string OtherTitle = "Other photos";

    public string Title => Mission?.LinkText ?? OtherTitle;
}

public static class PhotoGrouping
{
    /// <summary>
    /// Arranges photos the way an album shows them: one group per mission, in mission date order,
    /// then everything not from a known mission. Photos keep their data order within a group.
    /// Previous/next on the photo page follow this order too.
    /// </summary>
    public static PhotoGroup[] ByMission(IEnumerable<Photo> photos, IEnumerable<Mission> missions)
    {
        var byRef = (missions ?? Enumerable.Empty<Mission>())
            .Where(m => !string.IsNullOrEmpty(m.Reference))
            .GroupBy(m => m.Reference)
            .ToDictionary(g => g.Key, g => g.First());

        var list = (photos ?? Enumerable.Empty<Photo>()).ToList();

        var known = list.Where(p => p.MissionRef != null && byRef.ContainsKey(p.MissionRef))
            .GroupBy(p => p.MissionRef)
            .Select(g => new PhotoGroup(byRef[g.Key], g.ToArray()))
            .OrderBy(g => g.Mission.StartDate)
            .ThenBy(g => g.Mission.Reference, StringComparer.Ordinal);

        var other = list.Where(p => p.MissionRef == null || !byRef.ContainsKey(p.MissionRef)).ToArray();

        return other.Length == 0
            ? known.ToArray()
            : known.Append(new PhotoGroup(null, other)).ToArray();
    }

    /// <summary>The photos in display order (flattened groups).</summary>
    public static Photo[] InDisplayOrder(IEnumerable<Photo> photos, IEnumerable<Mission> missions)
        => ByMission(photos, missions).SelectMany(g => g.Photos).ToArray();
}
