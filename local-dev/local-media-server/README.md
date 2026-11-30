# local-media-server

A small ASP.NET Core static file server for local development. It serves the local mirror of the
media bucket (`s3://5coy-cmc/media`, synced to `../5coy-media`) at `http://localhost:8090/media/*`,
which is where the live site's Cloudflare worker serves it from, so PDFs and photos load locally.

`make run-local` starts it alongside the site and points the site's `Media:BaseUrl` at it
(through `web/wwwroot/appsettings.Development.json`). `make run-local MEDIA=live` skips it and
uses the live media server, as before.

- `MediaRoot` (default `../5coy-media`): served at `/media`.
- `PhotosRoot` (optional, `make` passes `.photos-build`): served at `/media/photos` ahead of
  `MediaRoot`, so photos built by `make photos` can be checked before they're uploaded.
- `+` in a request path is read as a space, matching the S3-style `PdfUrl`s in the data.

It isn't in `5coy-archive.sln`, so the deploy workflows never build or publish it.
