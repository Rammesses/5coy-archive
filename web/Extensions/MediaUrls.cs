using System;

using Microsoft.Extensions.Configuration;

namespace Extensions
{
    /// <summary>Resolves a /media/... path against <c>Media:BaseUrl</c>, as the PDF buttons do.</summary>
    public static class MediaUrls
    {
        public static string Resolve(IConfiguration configuration, string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;

            var mediaBaseUrl = configuration?["Media:BaseUrl"];
            return string.IsNullOrEmpty(mediaBaseUrl)
                ? path
                : new Uri(new Uri(mediaBaseUrl), path).ToString();
        }
    }
}
