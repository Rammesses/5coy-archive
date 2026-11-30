using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using Models;

namespace Services;

public interface IPhotoService
{
    /// <summary>The albums in <c>data/photos.json</c>, each holding only the photos that can be shown.</summary>
    Task<PhotoAlbum[]> GetAlbums();

    Task<PhotoAlbum> GetAlbum(string albumRef);

    /// <summary>Every photo that can be shown, in data order.</summary>
    Task<Photo[]> GetAllPhotos();

    Task<Photo> GetPhoto(string albumRef, string photoRef);

    /// <summary>Photos whose MissionRef is the mission.</summary>
    Task<Photo[]> GetItemsByMissionRef(string missionRef);

    /// <summary>Photos whose Related list names <paramref name="reference"/> (an article or mission Reference).</summary>
    Task<Photo[]> GetRelatedPhotos(string reference);
}

/// <summary>
/// Loads the photo catalog. A photo is only shown when its photographer is in
/// <c>photographers.json</c> with a PermissionGranted date and it has a rendition File: new stubs
/// written by <c>prepare_photos.py</c> stay hidden until they've been filled in.
/// </summary>
public class PhotoService : IPhotoService
{
    public const string AlbumsUrl = "data/photos.json";
    public const string PhotographersUrl = "data/photos/photographers.json";

    private readonly HttpClient httpClient;
    private readonly ILogger logger;

    private PhotoAlbum[] albumData = null;

    public PhotoService(HttpClient httpClient, ILogger<PhotoService> logger)
    {
        this.httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public async Task<PhotoAlbum[]> GetAlbums()
    {
        await EnsureDataLoaded();
        return albumData;
    }

    public async Task<PhotoAlbum> GetAlbum(string albumRef)
        => (await GetAlbums()).FirstOrDefault(a => a.Reference == albumRef);

    public async Task<Photo[]> GetAllPhotos()
        => (await GetAlbums()).SelectMany(a => a.Photos).ToArray();

    public async Task<Photo> GetPhoto(string albumRef, string photoRef)
        => (await GetAlbum(albumRef))?.Photos.FirstOrDefault(p => p.Reference == photoRef);

    public async Task<Photo[]> GetItemsByMissionRef(string missionRef)
    {
        if (string.IsNullOrEmpty(missionRef))
            return Array.Empty<Photo>();

        return (await GetAllPhotos()).Where(p => p.MissionRef == missionRef).ToArray();
    }

    public async Task<Photo[]> GetRelatedPhotos(string reference)
    {
        if (string.IsNullOrEmpty(reference))
            return Array.Empty<Photo>();

        return (await GetAllPhotos()).Where(p => p.Related?.Contains(reference) == true).ToArray();
    }

    private async Task EnsureDataLoaded()
    {
        if (albumData != null)
            return;

        var loaded = await TryGet<PhotoAlbum[]>(AlbumsUrl) ?? Array.Empty<PhotoAlbum>();
        var photographers = (await TryGet<Photographer[]>(PhotographersUrl) ?? Array.Empty<Photographer>())
            .Where(p => !string.IsNullOrEmpty(p.Reference))
            .GroupBy(p => p.Reference)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var album in loaded)
        {
            var photos = new List<Photo>(album.Photos ?? Array.Empty<Photo>());
            if (!string.IsNullOrEmpty(album.Data))
            {
                var more = await TryGet<Photo[]>(album.Data);
                if (more != null)
                    photos.AddRange(more);
            }

            var shown = new List<Photo>();
            foreach (var photo in photos)
            {
                photo.Album = album;
                photographers.TryGetValue(photo.PhotographerRef ?? string.Empty, out var who);
                photo.Photographer = who;

                if (who?.HasPermission == true && !string.IsNullOrEmpty(photo.File))
                    shown.Add(photo);
                else
                    logger.LogDebug("Photo {Album}/{Photo} hidden: no photographer permission or no File", album.Reference, photo.Reference);
            }
            album.Photos = shown.ToArray();
        }

        lock (this)
        {
            albumData ??= loaded;
        }
    }

    private async Task<T> TryGet<T>(string url) where T : class
    {
        try
        {
            return await httpClient.GetFromJsonAsync<T>(url);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Couldn't load {Url}", url);
            return null;
        }
    }
}
