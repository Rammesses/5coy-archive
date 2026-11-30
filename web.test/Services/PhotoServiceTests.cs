using System;
using System.Linq;
using System.Threading.Tasks;

using FluentAssertions;

using Models;

using NUnit.Framework;

using web.test.TestSupport;

using static web.test.TestSupport.TestData;

namespace web.test.Services;

public class PhotoServiceTests
{
    private static PhotoAlbum Inline(string reference, params Photo[] photos)
        => new() { Reference = reference, Title = $"Album {reference}", Photos = photos };

    [Test]
    public async Task Loads_inline_photos_and_photos_from_an_album_Data_file_and_links_photographers()
    {
        var http = new StubHttpHandler().ServeJson("/data/photos/ic.json", new[] { Photo("b"), Photo("c") });
        var service = PhotoService(new[]
        {
            Inline("ooc", Photo("a")),
            new PhotoAlbum { Reference = "ic", Title = "IC", Data = "/data/photos/ic.json" },
        }, http: http);

        (await service.GetAllPhotos()).Select(p => p.Reference).Should().Equal("a", "b", "c");
        var c = await service.GetPhoto("ic", "c");
        c.Album.Reference.Should().Be("ic");
        c.Photographer.Name.Should().Be("Person p");
        (await service.GetPhoto("ooc", "c")).Should().BeNull();
    }

    [Test]
    public async Task Hides_photos_without_a_permitted_photographer_or_a_File()
    {
        var noFile = Photo("no-file");
        noFile.File = null;
        var service = PhotoService(
            new[] { Inline("g", Photo("ok"), Photo("no-permission", photographerRef: "q"), Photo("unknown", photographerRef: "x"), Photo("stub", photographerRef: null), noFile) },
            new[] { Photographer("p"), Photographer("q", permissionGranted: null) });

        (await service.GetAllPhotos()).Select(p => p.Reference).Should().Equal("ok");
        (await service.GetAlbum("g")).Photos.Should().HaveCount(1);
    }

    [Test]
    public async Task Photo_data_is_fetched_once_and_cached()
    {
        var http = new StubHttpHandler();
        var service = PhotoService(new[] { Inline("g", Photo("a")) }, http: http);

        await service.GetAllPhotos();
        await service.GetPhoto("g", "a");
        await service.GetRelatedPhotos("x");

        http.RequestsFor("data/photos.json").Should().Be(1);
        http.RequestsFor("data/photos/photographers.json").Should().Be(1);
    }

    [Test]
    public async Task A_missing_photographers_file_hides_everything_rather_than_failing()
    {
        var http = new StubHttpHandler().ServeJson("data/photos.json", new[] { Inline("g", Photo("a")) });
        var service = new global::Services.PhotoService(http.CreateClient(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<global::Services.PhotoService>.Instance);

        (await service.GetAllPhotos()).Should().BeEmpty();
        (await service.GetAlbums()).Select(a => a.Reference).Should().Equal("g");
    }

    [Test]
    public async Task GetItemsByMissionRef_and_GetRelatedPhotos_match_their_own_fields()
    {
        var service = PhotoService(new[] { Inline("g",
            Photo("from-m", missionRef: "m"),
            Photo("about-m", null, "p", "m", "art"),
            Photo("other")) });

        (await service.GetItemsByMissionRef("m")).Select(p => p.Reference).Should().Equal("from-m");
        (await service.GetRelatedPhotos("m")).Select(p => p.Reference).Should().Equal("about-m");
        (await service.GetRelatedPhotos("art")).Select(p => p.Reference).Should().Equal("about-m");
        (await service.GetItemsByMissionRef(null)).Should().BeEmpty();
    }
}

public class PhotoModelTests
{
    [Test]
    public void Media_paths_sit_under_the_album_folder_and_are_escaped()
    {
        var photo = Album("in-character", Photo("a b")).Photos[0];
        photo.Original = "a b.png";

        photo.Url.Should().Be("/photo/in-character/a b");
        photo.ThumbnailPath.Should().Be("/media/Photos/in-character/thumb/a%20b.jpg");
        photo.WebPath.Should().Be("/media/Photos/in-character/web/a%20b.jpg");
        photo.OriginalPath.Should().Be("/media/Photos/in-character/original/a%20b.png");
    }

    [Test]
    public void Titles_and_alt_text_fall_back_sensibly()
    {
        var photo = new Photo { Reference = "r" };
        photo.DisplayTitle.Should().Be("r");
        photo.AltText.Should().Be("r");
        photo.OriginalPath.Should().BeNull();

        photo.Title = "T";
        photo.AltText.Should().Be("T");
        photo.Alt = "A marine on watch";
        photo.AltText.Should().Be("A marine on watch");
    }

    [Test]
    public void Profile_link_shows_only_once_checked()
    {
        var who = new Photographer { Name = "N", ProfileUrl = "https://www.facebook.com/someone" };
        who.ShowProfileLink.Should().BeFalse();
        who.ProfileUrlChecked = "2026-11-29";
        who.ShowProfileLink.Should().BeTrue();
    }

    [Test]
    public void Groups_by_mission_in_date_order_then_other_photos()
    {
        var early = Mission("2491-12_a");
        early.StartDate = new DateTime(1991, 12, 6);
        var late = Mission("2494-06_b");

        var groups = PhotoGrouping.ByMission(new[]
        {
            Photo("1", "2494-06_b"),
            Photo("2"),
            Photo("3", "2491-12_a"),
            Photo("4", "unknown-mission"),
            Photo("5", "2494-06_b"),
        }, new[] { late, early });

        groups.Select(g => g.Mission?.Reference).Should().Equal("2491-12_a", "2494-06_b", null);
        groups.Select(g => string.Join(",", g.Photos.Select(p => p.Reference))).Should().Equal("3", "1,5", "2,4");
        groups.Last().Title.Should().Be(PhotoGroup.OtherTitle);
        groups[0].Title.Should().Be(early.LinkText);
    }

    [Test]
    public void No_other_group_when_every_photo_has_a_mission()
    {
        PhotoGrouping.ByMission(new[] { Photo("1", "m") }, new[] { Mission("m") })
            .Should().ContainSingle().Which.Mission.Reference.Should().Be("m");
        PhotoGrouping.ByMission(Array.Empty<Photo>(), null).Should().BeEmpty();
    }
}
