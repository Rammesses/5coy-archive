// Local media server for 5coy-archive development.
//
// Serves the local mirror of s3://5coy-cmc/media (../5coy-media) at /media/*, the way the live
// site's Cloudflare worker serves the bucket, so `make run-local` can use local PDFs and photos.
//
//   dotnet run --project local-dev/local-media-server -- --MediaRoot=../5coy-media [--urls=http://localhost:8090]
//
// MediaRoot   folder served at /media (required to exist). Photos are under Photos/ in it, where
//             `make photos` puts them, so they show here before they're uploaded.
//
// PdfUrls in the archive data are written S3-style, with '+' for a space, so '+' in a request
// path is treated as a space before the file is looked up (a literal '+' must be sent as %2B).

using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;

var builder = WebApplication.CreateBuilder(args);

var mediaRoot = FullPath(builder.Configuration["MediaRoot"] ?? "../5coy-media");
if (!Directory.Exists(mediaRoot))
{
    Console.Error.WriteLine($"MediaRoot '{mediaRoot}' doesn't exist. Pass --MediaRoot=<path to the 5coy-media mirror>.");
    return 1;
}

builder.Services.AddCors(o => o.AddDefaultPolicy(policy => policy
    .AllowAnyOrigin()
    .WithMethods("GET", "HEAD")
    .AllowAnyHeader()
    // The PDF viewer makes range requests across origins and needs to read these.
    .WithExposedHeaders("Accept-Ranges", "Content-Range", "Content-Length")));

var app = builder.Build();

app.UseCors();

// '+' means a space in the S3-style URLs the data uses.
app.Use((context, next) =>
{
    var path = context.Request.Path.Value;
    if (path != null && path.Contains('+'))
        context.Request.Path = new PathString(path.Replace('+', ' '));
    return next(context);
});

var contentTypes = new FileExtensionContentTypeProvider();

void Serve(string requestPath, string folder) => app.UseStaticFiles(new StaticFileOptions
{
    RequestPath = requestPath,
    FileProvider = new PhysicalFileProvider(folder),
    ContentTypeProvider = contentTypes,
    // Always revalidate, so a re-run of `make photos` or a fresh sync shows straight away.
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
});

Serve("/media", mediaRoot);

app.MapGet("/", () => Results.Text($"5coy-archive local media server\n/media -> {mediaRoot}\n"));

app.Lifetime.ApplicationStarted.Register(() => app.Logger.LogInformation("Serving {MediaRoot} at /media", mediaRoot));

app.Run();
return 0;

static string FullPath(string path) => Path.GetFullPath(path);
