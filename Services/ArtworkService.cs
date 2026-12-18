using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;

namespace soundCloudArchiver.Services;

public class ArtworkService
{
    private readonly HttpClient _http;
    private readonly string _artworkPath;
    private static readonly Uri FallbackUrl = new(
        "https://i1.sndcdn.com/avatars-4oLYo9NB9XBQQ11s-2Kdzzg-t500x500.jpg"
    );
    private Bitmap? _fallbackBitmap;

    public string FallbackFilePath => Path.Combine(_artworkPath, "_fallback.jpg");

    public ArtworkService(string artworkPath)
    {
        _http = new HttpClient();
        _artworkPath = artworkPath;
    }

    public async Task<string> FetchAndSaveArtwork(string title, Uri? url)
    {
        var safeName = string.Concat(title.Split(Path.GetInvalidFileNameChars()));
        var artworkPath = Path.Combine(_artworkPath, safeName + ".jpg");

        if (File.Exists(artworkPath))
            return artworkPath;

        if (url == null)
        {
            await EnsureFallbackFile();
            return FallbackFilePath;
        }

        try
        {
            var bytes = await _http.GetByteArrayAsync(url);
            await File.WriteAllBytesAsync(artworkPath, bytes);
        }
        catch (HttpRequestException)
        {
            await EnsureFallbackFile();
            return FallbackFilePath;
        }

        return artworkPath;
    }

    public async Task<Bitmap?> FetchBitmap(Uri? url)
    {
        try
        {
            var bytes = await _http.GetByteArrayAsync(url ?? FallbackUrl);
            return new Bitmap(new MemoryStream(bytes));
        }
        catch (HttpRequestException)
        {
            _fallbackBitmap ??= await LoadOrFetchFallbackBitmap();
            return _fallbackBitmap;
        }
    }

    private async Task EnsureFallbackFile()
    {
        if (!File.Exists(FallbackFilePath))
        {
            var bytes = await _http.GetByteArrayAsync(FallbackUrl);
            await File.WriteAllBytesAsync(FallbackFilePath, bytes);
        }
    }

    private async Task<Bitmap?> LoadOrFetchFallbackBitmap()
    {
        if (File.Exists(FallbackFilePath))
            return new Bitmap(FallbackFilePath);

        try
        {
            await EnsureFallbackFile();
            return new Bitmap(FallbackFilePath);
        }
        catch
        {
            return null;
        }
    }

    // Embeds the cover and title/artist tags into the mp3 so music players show them.
    // Rewrites through a temp file because ffmpeg cannot edit in place.
    public static async Task EmbedIntoMp3(
        string mp3Path,
        string artworkPath,
        string title,
        string artist
    )
    {
        if (!File.Exists(mp3Path) || !File.Exists(artworkPath))
            return;

        var tmpPath = mp3Path + ".tmp.mp3";
        var psi = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (
            var arg in new[]
            {
                "-v",
                "error",
                "-y",
                "-i",
                mp3Path,
                "-i",
                artworkPath,
                "-map",
                "0:a",
                "-map",
                "1:v",
                "-c",
                "copy",
                "-id3v2_version",
                "3",
                "-metadata",
                $"title={title}",
                "-metadata",
                $"artist={artist}",
                // Album = title makes each track its own album, so players don't lump
                // an artist's tracks together and fetch one wrong cover for all of them.
                "-metadata",
                $"album={title}",
                "-metadata:s:v",
                "title=Album cover",
                "-metadata:s:v",
                "comment=Cover (front)",
                "-disposition:v",
                "attached_pic",
                tmpPath,
            }
        )
            psi.ArgumentList.Add(arg);

        try
        {
            using var process = Process.Start(psi)!;
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            if (process.ExitCode == 0)
                File.Move(tmpPath, mp3Path, overwrite: true);
            else
                Console.WriteLine($"Failed to embed artwork into {mp3Path}: {stderr}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to embed artwork into {mp3Path}: {ex.Message}");
        }
        finally
        {
            if (File.Exists(tmpPath))
                File.Delete(tmpPath);
        }
    }

    public Bitmap? LoadBitmap(string path)
    {
        return File.Exists(path) ? new Bitmap(path) : null;
    }
}
