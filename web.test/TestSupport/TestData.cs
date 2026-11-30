using System;

using Microsoft.Extensions.Logging.Abstractions;

using Models;

using Services;

namespace web.test.TestSupport;

/// <summary>Builds real services over small, hand-made data sets served by <see cref="StubHttpHandler"/>.</summary>
internal static class TestData
{
    public static MissionsService MissionsService(params Mission[] missions)
    {
        var http = new StubHttpHandler().ServeJson("data/missions.json", missions);
        return new MissionsService(http.CreateClient(), NullLogger<MissionsService>.Instance);
    }

    public static ArticlesService ArticlesService(Section<Article>[] sections, ArticleGroup[] groups, StubHttpHandler http = null)
    {
        http ??= new StubHttpHandler();
        http.ServeJson("data/sections.json", sections).ServeJson("data/articles.json", groups);
        return new ArticlesService(http.CreateClient(), NullLogger<ArticlesService>.Instance);
    }

    public static VideoService VideoService(VideoGroup[] groups, StubHttpHandler http = null)
    {
        http ??= new StubHttpHandler();
        http.ServeJson("data/videos.json", groups);
        return new VideoService(http.CreateClient(), NullLogger<VideoService>.Instance);
    }

    public static PhotoService PhotoService(PhotoAlbum[] albums, Photographer[] photographers = null, StubHttpHandler http = null)
    {
        http ??= new StubHttpHandler();
        http.ServeJson("data/photos.json", albums);
        http.ServeJson("data/photos/photographers.json", photographers ?? new[] { Photographer("p") });
        return new PhotoService(http.CreateClient(), NullLogger<PhotoService>.Instance);
    }

    public static Photographer Photographer(string reference, string permissionGranted = "2026-11-29") => new()
    {
        Reference = reference,
        Name = $"Person {reference}",
        PermissionGranted = permissionGranted,
    };

    public static Photo Photo(string reference, string missionRef = null, string photographerRef = "p", params string[] related) => new()
    {
        Reference = reference,
        Title = $"Photo {reference}",
        File = $"{reference}.jpg",
        Original = $"{reference}.jpg",
        Width = 1600,
        Height = 1200,
        PhotographerRef = photographerRef,
        MissionRef = missionRef,
        Related = related,
    };

    /// <summary>An album whose photos are wired up as PhotoService would leave them (Album and Photographer set).</summary>
    public static PhotoAlbum Album(string reference, params Photo[] photos)
    {
        var album = new PhotoAlbum { Reference = reference, Title = $"Album {reference}", Photos = photos };
        foreach (var photo in photos)
        {
            photo.Album = album;
            photo.Photographer ??= Photographer(photo.PhotographerRef ?? "p");
        }
        return album;
    }

    public static Video Video(string reference, string series = null, string missionRef = null, params string[] related) => new()
    {
        Reference = reference,
        Title = $"Video {reference}",
        Series = series,
        YouTubeVideoId = $"yt-{reference}",
        MissionRef = missionRef,
        Related = related,
    };

    public static Mission Mission(string reference, params string[] related) => new()
    {
        Reference = reference,
        Name = $"Mission {reference}",
        StartDate = new DateTime(1994, 6, 10),
        EndDate = new DateTime(1994, 6, 12),
        Related = related,
    };

    public static Article Article(string reference, string missionRef = null, string[] related = null, params Article[] children) => new()
    {
        Reference = reference,
        Title = $"Title of {reference}",
        MissionRef = missionRef,
        Related = related ?? Array.Empty<string>(),
        Children = children,
    };

    public static Section<Article> Section(string reference, params Section<Article>[] children) => new()
    {
        Reference = reference,
        Title = $"Section {reference}",
        Children = children,
    };

    public static ArticleGroup Group(string reference, params Article[] articles) => new()
    {
        Reference = reference,
        Articles = articles,
    };
}
