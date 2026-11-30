using System;
using System.Linq;

using Bunit;

using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

using FluentAssertions;

using Models;

using Moq;

using NUnit.Framework;

using web.Pages;
using web.test.TestSupport;

using static web.test.TestSupport.TestData;

namespace web.test.Pages;

public class PhotoGalleryTests : ComponentTestBase
{
    [Test]
    public void Lists_each_album_with_a_preview_and_says_when_one_is_empty()
    {
        var photos = Enumerable.Range(1, PhotoGallery.PreviewCount + 2).Select(i => Photo($"p{i}")).ToArray();
        Photos.Setup(p => p.GetAlbums()).ReturnsAsync(new[] { Album("in-character", photos), Album("out-of-character") });
        Config["Media:BaseUrl"] = "https://media.example/";

        var cut = Ctx.Render<PhotoGallery>();

        cut.WaitForAssertion(() =>
        {
            cut.FindAll("section.photo-album h3 a").Select(a => a.GetAttribute("href"))
                .Should().Equal("/photos/in-character", "/photos/out-of-character");
            var first = cut.FindAll("section.photo-album")[0];
            first.QuerySelectorAll("li.photo-card").Should().HaveCount(PhotoGallery.PreviewCount);
            first.QuerySelector("li.photo-card img").GetAttribute("src")
                .Should().Be("https://media.example/media/Photos/in-character/thumb/p1.jpg");
            first.QuerySelector("p.photo-album-more").TextContent.Should().Contain("View all 10 photos");
            cut.FindAll("section.photo-album")[1].QuerySelector("p.photo-album-empty").Should().NotBeNull();
        });
    }
}

public class PhotoAlbumDetailTests : ComponentTestBase
{
    [Test]
    public void Groups_the_album_by_mission_with_mission_links()
    {
        var mission = Mission("2494-06_m");
        Missions.Setup(m => m.GetAllMissions()).ReturnsAsync(new[] { mission });
        Photos.Setup(p => p.GetAlbum("in-character"))
            .ReturnsAsync(Album("in-character", Photo("a"), Photo("b", "2494-06_m")));

        var cut = Ctx.Render<PhotoAlbumDetail>(p => p.Add(c => c.AlbumRef, "in-character"));

        cut.WaitForAssertion(() =>
        {
            var headings = cut.FindAll("section.photo-group h4");
            headings.Select(h => h.TextContent.Trim()).Should().Equal(mission.LinkText, PhotoGroup.OtherTitle);
            headings[0].QuerySelector("a").GetAttribute("href").Should().Be("/mission/2494-06_m");
            cut.FindAll("section.photo-group")[0].QuerySelector("a.photo-thumbnail").GetAttribute("href")
                .Should().Be("/photo/in-character/b");
        });
    }

    [Test]
    public void Says_so_when_the_album_does_not_exist()
    {
        var cut = Ctx.Render<PhotoAlbumDetail>(p => p.Add(c => c.AlbumRef, "nope"));

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("no photo album called 'nope'"));
    }
}

public class PhotoDetailTests : ComponentTestBase
{
    private IRenderedComponent<PhotoDetail> RenderPhoto(string album, string photo)
        => Ctx.Render<PhotoDetail>(p => p.Add(c => c.AlbumRef, album).Add(c => c.PhotoRef, photo));

    [Test]
    public void Shows_the_photo_caption_credit_download_and_mission()
    {
        var mission = Mission("m");
        var photo = Photo("b", "m");
        photo.Caption = "Sgt Turner on watch";
        photo.Taken = "1994-06";
        photo.Source = "Facebook group";
        var album = Album("in-character", Photo("a", "m"), photo, Photo("c", "m"));
        photo.Photographer.ProfileUrl = "https://www.facebook.com/someone";
        photo.Photographer.ProfileUrlChecked = "2026-11-29";
        Photos.Setup(p => p.GetAlbum("in-character")).ReturnsAsync(album);
        Missions.Setup(m => m.GetAllMissions()).ReturnsAsync(new[] { mission });

        var cut = RenderPhoto("in-character", "b");

        cut.WaitForAssertion(() =>
        {
            var img = cut.Find("figure.photo-figure img");
            img.GetAttribute("src").Should().Be("/media/Photos/in-character/web/b.jpg");
            img.GetAttribute("width").Should().Be("1600");
            cut.Find("figcaption.photo-caption").TextContent.Should().Be("Sgt Turner on watch");
            var credit = cut.Find("p.photo-credit");
            credit.QuerySelector("a").GetAttribute("href").Should().Be("https://www.facebook.com/someone");
            credit.TextContent.Should().Contain("Facebook group").And.Contain("taken 1994-06");
            cut.Find("a.photo-download").GetAttribute("href").Should().Be("/media/Photos/in-character/original/b.jpg");
            cut.Find(".page-mission a").GetAttribute("href").Should().Be("/mission/m");
            cut.Find("a.photo-previous").GetAttribute("href").Should().Be("/photo/in-character/a");
            cut.Find("a.photo-next").GetAttribute("href").Should().Be("/photo/in-character/c");
        });
    }

    [Test]
    public void Credit_is_plain_text_until_the_profile_link_is_checked()
    {
        var photo = Photo("a");
        var album = Album("ooc", photo);
        photo.Photographer.ProfileUrl = "https://www.facebook.com/someone";
        Photos.Setup(p => p.GetAlbum("ooc")).ReturnsAsync(album);

        var cut = RenderPhoto("ooc", "a");

        cut.WaitForAssertion(() =>
        {
            cut.Find("p.photo-credit").TextContent.Should().Contain("Person p");
            cut.Find("p.photo-credit").QuerySelector("a[href*='facebook']").Should().BeNull();
            cut.FindAll("nav.photo-nav").Should().BeEmpty();
        });
    }

    [Test]
    public void Arrow_keys_step_through_the_album()
    {
        var album = Album("ooc", Photo("a"), Photo("b"));
        Photos.Setup(p => p.GetAlbum("ooc")).ReturnsAsync(album);
        var nav = Ctx.Services.GetRequiredService<NavigationManager>();

        var cut = RenderPhoto("ooc", "a");
        cut.WaitForAssertion(() => cut.Find("div.photo-viewer"));
        cut.Find("div.photo-viewer").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });

        nav.Uri.Should().EndWith("/photo/ooc/b");
    }

    [Test]
    public void Says_so_when_the_photo_does_not_exist()
    {
        Photos.Setup(p => p.GetAlbum("ooc")).ReturnsAsync(Album("ooc"));

        var cut = RenderPhoto("ooc", "nope");

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("no photo called 'nope'"));
    }
}
