namespace LangKinhHuKhong.Editer.Core;

public sealed record FfmpegTools(string Ffmpeg, string Ffprobe);

public static class FfmpegLocator
{
    public static FfmpegTools Find()
    {
        var paths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Runtime"),
            Path.Combine(AppContext.BaseDirectory, "Runtime", "bin"),
            Path.Combine(AppContext.BaseDirectory, "Runtime", "ffmpeg"),
            Path.Combine(AppContext.BaseDirectory, "Runtime", "ffmpeg", "bin"),
            AppContext.BaseDirectory,
            Path.Combine(AppContext.BaseDirectory, "ffmpeg"),
            Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", "bin"),
            Path.Combine(AppContext.BaseDirectory, "tools", "bin")
        };

        foreach (var directory in paths)
        {
            var ffmpeg = Path.Combine(directory, "ffmpeg.exe");
            var ffprobe = Path.Combine(directory, "ffprobe.exe");
            if (File.Exists(ffmpeg) && File.Exists(ffprobe))
                return new FfmpegTools(ffmpeg, ffprobe);
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var path in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = path.Trim().Trim('"');
            if (directory.Length == 0) continue;
            try
            {
                var ffmpeg = Path.Combine(directory, "ffmpeg.exe");
                var ffprobe = Path.Combine(directory, "ffprobe.exe");
                if (File.Exists(ffmpeg) && File.Exists(ffprobe))
                    return new FfmpegTools(Path.GetFullPath(ffmpeg), Path.GetFullPath(ffprobe));
            }
            catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException) { }
        }
        throw new FileNotFoundException(
            "Không tìm thấy FFmpeg và FFprobe. Hãy đặt ffmpeg.exe và ffprobe.exe " +
            "vào thư mục Runtime (hoặc cạnh file .exe của ứng dụng), hoặc thêm vào PATH của Windows.");
    }

    public static string? TryFindYtDlp()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidates = new List<string>
        {
            Path.Combine(baseDir, "Runtime", "yt-dlp.exe"),
            Path.Combine(baseDir, "Runtime", "bin", "yt-dlp.exe"),
            Path.Combine(baseDir, "yt-dlp.exe"),
            Path.Combine(baseDir, "tools", "yt-dlp.exe"),
            Path.Combine(baseDir, "tools", "bin", "yt-dlp.exe")
        };

        // Hỗ trợ cả khi chạy trực tiếp từ bin\Release\net8.0-windows trong môi trường dev
        try
        {
            var dir = new DirectoryInfo(baseDir);
            for (var depth = 0; depth < 4 && dir?.Parent is not null; depth++)
            {
                dir = dir.Parent;
                candidates.Add(Path.Combine(dir.FullName, "Runtime", "yt-dlp.exe"));
            }
        }
        catch { }

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var part in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = part.Trim().Trim('"');
            if (directory.Length == 0) continue;
            try
            {
                var exe = Path.Combine(directory, "yt-dlp.exe");
                if (File.Exists(exe))
                    return Path.GetFullPath(exe);
            }
            catch { }
        }

        return null;
    }

    public static string FindYtDlp() =>
        TryFindYtDlp() ?? throw new FileNotFoundException(
            "Không tìm thấy yt-dlp.exe. Hãy đặt tệp yt-dlp.exe vào thư mục Runtime cạnh ứng dụng.");
}
