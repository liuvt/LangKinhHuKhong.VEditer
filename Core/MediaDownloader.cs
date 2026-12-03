using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LangKinhHuKhong.Editer.Core;

public enum DownloadMediaKind
{
    Mp3MaxQuality,
    Mp4MaxQuality
}

public enum DownloadConcurrencyMode
{
    ParallelTwoThreads = 2,
    SequentialSingleThread = 1
}

public enum DownloadItemState
{
    Queued,
    Probing,
    Downloading,
    PostProcessing,
    Completed,
    Failed,
    Canceled
}

public sealed record DownloadItemUpdate(
    int QueueIndex,
    DownloadMediaKind Kind,
    DownloadItemState State,
    double Percent,
    string StatusText,
    string? ResolvedTitle = null,
    string? SourcePlatform = null,
    string? DurationText = null,
    string? SpeedAndEta = null,
    IReadOnlyList<string>? SavedFiles = null,
    string? ErrorMessage = null);

public sealed record DownloadRequestItem(
    int QueueIndex,
    string Url,
    DownloadMediaKind Kind);

/// <summary>
/// Bộ tải đa nguồn sử dụng trực tiếp yt-dlp.exe kết hợp ffmpeg.exe trong thư mục Runtime:
/// - Chấp nhận bất kỳ URL nào từ hơn 1.800 nền tảng (YouTube, TikTok, Douyin, Bilibili, Facebook, SoundCloud, Vimeo, X, link trực tiếp...).
/// - Tải MP3 chuẩn tối đa (-f bestaudio/best -x --audio-format mp3 --audio-quality 0 => 320kbps/VBR0)
///   hoặc Video MP4 chất lượng tối đa (-f bestvideo*+bestaudio/best --merge-output-format mp4 => 4K/2K/1080p).
/// - Điều phối hàng đợi chuẩn xác theo thứ tự từ trên xuống với 2 chế độ: Tối đa 2 luồng song song hoặc Tuần tự 1 luồng.
/// </summary>
public sealed partial class MediaDownloader(FfmpegTools ffmpegTools, string ytDlpPath)
{
    public string YtDlpExecutable => ytDlpPath;

    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        var outText = await ProcessRunner.RunAsync(ytDlpPath, ["--version"], null, ct);
        return outText.Trim();
    }

    public static List<string> ExtractUrlsFromText(string? rawInput)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(rawInput))
            return result;

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in UrlExtractRegex().Matches(rawInput))
        {
            var cleaned = m.Value.Trim().TrimEnd(',', ';', ')', ']', '>', '"', '\'', '.');
            if (Uri.TryCreate(cleaned, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                if (seen.Add(cleaned))
                    result.Add(cleaned);
            }
        }

        return result;
    }

    public static string DetectPlatformFromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return "Web";

        var host = uri.Host.ToLowerInvariant();
        if (host.Contains("youtube.com") || host.Contains("youtu.be") || host.Contains("music.youtube.com"))
            return "YouTube";
        if (host.Contains("tiktok.com"))
            return "TikTok";
        if (host.Contains("douyin.com") || host.Contains("iesdouyin.com"))
            return "Douyin";
        if (host.Contains("bilibili.com") || host.Contains("b23.tv"))
            return "Bilibili";
        if (host.Contains("facebook.com") || host.Contains("fb.watch"))
            return "Facebook";
        if (host.Contains("soundcloud.com"))
            return "SoundCloud";
        if (host.Contains("instagram.com"))
            return "Instagram";
        if (host.Contains("twitter.com") || host.Contains("x.com"))
            return "X/Twitter";
        if (host.Contains("vimeo.com"))
            return "Vimeo";
        if (host.Contains("zingmp3.vn"))
            return "ZingMP3";
        if (host.Contains("nhaccuatui.com"))
            return "NhacCuaTui";
        if (host.Contains("dailymotion.com") || host.Contains("dai.ly"))
            return "Dailymotion";
        if (host.Contains("twitch.tv"))
            return "Twitch";

        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        if (ext is ".mp3" or ".wav" or ".m4a" or ".flac" or ".ogg" or ".aac")
            return "Direct Audio";
        if (ext is ".mp4" or ".mkv" or ".mov" or ".webm" or ".m3u8")
            return "Direct Video";

        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    /// <summary>
    /// Tự động nhận diện người dùng muốn tải MP3 hay MP4 nếu chọn chế độ Tự nhận diện từ Link:
    /// - Các link âm thanh chuyên biệt (SoundCloud, ZingMP3, NhacCuaTui, music.youtube.com, đuôi .mp3/.m4a/.wav/.flac) => MP3.
    /// - Các link đuôi .mp4/.mkv/.mov/.webm => MP4.
    /// - Còn lại dùng định dạng mặc định người dùng đang chọn trên thanh công cụ.
    /// </summary>
    public static DownloadMediaKind DetectPreferredKindFromUrl(string url, DownloadMediaKind fallbackKind)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return fallbackKind;

        var host = uri.Host.ToLowerInvariant();
        var ext = Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
        var query = uri.Query.ToLowerInvariant();

        if (ext is ".mp3" or ".wav" or ".m4a" or ".flac" or ".aac" or ".ogg" ||
            host.Contains("soundcloud.com") ||
            host.Contains("zingmp3.vn") ||
            host.Contains("nhaccuatui.com") ||
            host.Contains("music.youtube.com") ||
            query.Contains("format=mp3"))
        {
            return DownloadMediaKind.Mp3MaxQuality;
        }

        if (ext is ".mp4" or ".mkv" or ".mov" or ".webm")
        {
            return DownloadMediaKind.Mp4MaxQuality;
        }

        return fallbackKind;
    }

    public async Task RunBatchAsync(
        IReadOnlyList<DownloadRequestItem> items,
        string outputDirectory,
        DownloadConcurrencyMode concurrencyMode,
        bool allowPlaylist,
        Action<DownloadItemUpdate> onItemUpdate,
        CancellationToken cancellationToken)
    {
        if (items.Count == 0) return;

        var fullOutDir = Path.GetFullPath(outputDirectory);
        Directory.CreateDirectory(fullOutDir);

        // Giới hạn chặt chẽ: chỉ 1 luồng (tuần tự) hoặc tối đa 2 luồng song song theo đúng thứ tự hàng đợi
        var workerCount = concurrencyMode == DownloadConcurrencyMode.ParallelTwoThreads
            ? Math.Min(2, items.Count)
            : 1;

        var nextCursor = -1;
        var fileMoveLock = new object();

        var workers = new Task[workerCount];
        for (var w = 0; w < workerCount; w++)
        {
            workers[w] = Task.Run(async () =>
            {
                while (!cancellationToken.IsCancellationRequested)
                {
                    var idx = Interlocked.Increment(ref nextCursor);
                    if (idx >= items.Count)
                        break;

                    var req = items[idx];
                    await DownloadSingleItemInternalAsync(
                        req,
                        fullOutDir,
                        allowPlaylist,
                        fileMoveLock,
                        onItemUpdate,
                        cancellationToken);
                }
            }, cancellationToken);
        }

        await Task.WhenAll(workers);
    }

    private async Task DownloadSingleItemInternalAsync(
        DownloadRequestItem item,
        string outputDir,
        bool allowPlaylist,
        object fileMoveLock,
        Action<DownloadItemUpdate> onItemUpdate,
        CancellationToken cancellationToken)
    {
        var kindLabel = item.Kind == DownloadMediaKind.Mp3MaxQuality ? "MP3 chuẩn tối đa" : "Video MP4 tối đa";
        var initialPlatform = DetectPlatformFromUrl(item.Url);

        onItemUpdate(new DownloadItemUpdate(
            item.QueueIndex,
            item.Kind,
            DownloadItemState.Probing,
            2.0,
            $"🔍 Đang đọc link ({kindLabel})...",
            SourcePlatform: initialPlatform));

        // Tạo thư mục tạm riêng biệt cho từng link ngay trên cùng ổ đĩa Output để 2 luồng song song không bao giờ đụng file .part
        var jobTempDir = Path.Combine(outputDir, $".lkhk_dl_{Guid.NewGuid():N}"[..20]);
        Directory.CreateDirectory(jobTempDir);
        try { File.SetAttributes(jobTempDir, FileAttributes.Directory | FileAttributes.Hidden); } catch { }

        var ffmpegDir = Path.GetDirectoryName(Path.GetFullPath(ffmpegTools.Ffmpeg)) ?? AppContext.BaseDirectory;
        string? resolvedTitle = null;
        string? resolvedPlatform = initialPlatform;
        string? durationText = null;
        var lastPercent = 2.0;
        var reportedAfterMoveFiles = new List<string>();
        var errorLines = new List<string>();

        try
        {
            var args = new List<string>
            {
                "--ffmpeg-location", ffmpegDir,
                "--no-update",
                "--no-quiet",
                "--progress",
                "--newline",
                "--no-colors",
                "--encoding", "utf-8",
                "--windows-filenames",
                "--trim-filenames", "160",
                "--no-mtime",
                "--no-check-certificates",
                "--retries", "5",
                "--fragment-retries", "5",
                "--concurrent-fragments", "4",
                allowPlaylist ? "--yes-playlist" : "--no-playlist",
                "--progress-template", "download:LKHK_PROG|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
                "--print", "before_dl:LKHK_META|%(extractor_key)s|%(title)s|%(duration_string)s",
                "--print", "after_move:LKHK_FILE|%(filepath)s"
            };

            if (item.Kind == DownloadMediaKind.Mp3MaxQuality)
            {
                // Chế độ MP3 chuẩn tối đa: chọn luồng âm thanh bitrate cao nhất và xuất MP3 chất lượng bậc 0 (320kbps / VBR0)
                args.AddRange([
                    "-f", "bestaudio/best",
                    "-x",
                    "--audio-format", "mp3",
                    "--audio-quality", "0"
                ]);
            }
            else
            {
                // Chế độ Video MP4 chất lượng tối đa: tải luồng hình độ phân giải cao nhất (4K/2K/1080p) + âm thanh tốt nhất,
                // đóng gói chuẩn MP4 với âm thanh AAC 256kbps tương thích 100% mọi trình phát và màn hình Render Video
                args.AddRange([
                    "-f", "bestvideo*+bestaudio/best",
                    "--merge-output-format", "mp4",
                    "--remux-video", "mp4",
                    "--ppa", "Merger+ffmpeg_o:-c:a aac -b:a 256k"
                ]);
            }

            args.AddRange([
                "-P", jobTempDir,
                "-o", "%(title).150B.%(ext)s",
                "--",
                item.Url
            ]);

            var psi = new ProcessStartInfo(ytDlpPath)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = jobTempDir
            };
            foreach (var a in args)
                psi.ArgumentList.Add(a);

            using var proc = new Process { StartInfo = psi };
            if (!proc.Start())
                throw new InvalidOperationException("Không thể khởi chạy yt-dlp.exe.");

            try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }

            using var cancelReg = cancellationToken.Register(() =>
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            });

            var lastUiReportTick = 0L;

            var stdoutTask = Task.Run(async () =>
            {
                while (await proc.StandardOutput.ReadLineAsync() is { } rawLine)
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0) continue;

                    if (line.StartsWith("LKHK_META|", StringComparison.Ordinal))
                    {
                        var parts = line.Split('|', 4);
                        if (parts.Length >= 4)
                        {
                            if (!string.IsNullOrWhiteSpace(parts[1]) && !parts[1].Equals("NA", StringComparison.OrdinalIgnoreCase))
                                resolvedPlatform = parts[1].Equals("Generic", StringComparison.OrdinalIgnoreCase) ? initialPlatform : parts[1];
                            if (!string.IsNullOrWhiteSpace(parts[2]) && !parts[2].Equals("NA", StringComparison.OrdinalIgnoreCase))
                                resolvedTitle = parts[2].Trim();
                            if (!string.IsNullOrWhiteSpace(parts[3]) && !parts[3].Equals("NA", StringComparison.OrdinalIgnoreCase))
                                durationText = parts[3].Trim();

                            onItemUpdate(new DownloadItemUpdate(
                                item.QueueIndex,
                                item.Kind,
                                DownloadItemState.Downloading,
                                Math.Max(lastPercent, 5.0),
                                $"⬇ Bắt đầu tải {kindLabel}...",
                                ResolvedTitle: resolvedTitle,
                                SourcePlatform: resolvedPlatform,
                                DurationText: durationText));
                        }
                        continue;
                    }

                    if (line.StartsWith("LKHK_FILE|", StringComparison.Ordinal))
                    {
                        var pathPart = line["LKHK_FILE|".Length..].Trim();
                        if (!string.IsNullOrWhiteSpace(pathPart))
                            reportedAfterMoveFiles.Add(pathPart);
                        continue;
                    }

                    if (line.StartsWith("LKHK_PROG|", StringComparison.Ordinal))
                    {
                        var now = Environment.TickCount64;
                        if (now - lastUiReportTick < 180)
                            continue;
                        lastUiReportTick = now;

                        var parts = line.Split('|', 4);
                        if (parts.Length >= 4)
                        {
                            var pctRaw = parts[1].Trim().TrimEnd('%').Trim();
                            if (double.TryParse(pctRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedPct))
                                lastPercent = Math.Clamp(parsedPct * 0.90, lastPercent, 92.0);

                            var speed = parts[2].Trim();
                            var eta = parts[3].Trim();
                            var speedEta = BuildSpeedEtaLabel(speed, eta);

                            onItemUpdate(new DownloadItemUpdate(
                                item.QueueIndex,
                                item.Kind,
                                DownloadItemState.Downloading,
                                lastPercent,
                                $"⬇ Đang tải {(item.Kind == DownloadMediaKind.Mp3MaxQuality ? "MP3" : "MP4")} ({lastPercent / 0.90:0.0}%)...",
                                ResolvedTitle: resolvedTitle,
                                SourcePlatform: resolvedPlatform,
                                DurationText: durationText,
                                SpeedAndEta: speedEta));
                        }
                        continue;
                    }

                    if (line.Contains("[ExtractAudio]", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("[Merger]", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("[VideoRemuxer]", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("[Fixup", StringComparison.OrdinalIgnoreCase))
                    {
                        lastPercent = Math.Max(lastPercent, 94.0);
                        var postMsg = item.Kind == DownloadMediaKind.Mp3MaxQuality
                            ? "⚙ Đang chuyển sang MP3 320kbps chuẩn tối đa..."
                            : "⚙ Đang đóng gói Video MP4 chất lượng tối đa...";

                        onItemUpdate(new DownloadItemUpdate(
                            item.QueueIndex,
                            item.Kind,
                            DownloadItemState.PostProcessing,
                            lastPercent,
                            postMsg,
                            ResolvedTitle: resolvedTitle,
                            SourcePlatform: resolvedPlatform,
                            DurationText: durationText));
                    }
                }
            });

            var stderrTask = Task.Run(async () =>
            {
                while (await proc.StandardError.ReadLineAsync() is { } errLine)
                {
                    var trimmed = errLine.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("WARNING:", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (errorLines.Count < 12)
                        errorLines.Add(trimmed);
                }
            });

            await proc.WaitForExitAsync(cancellationToken);
            await Task.WhenAll(stdoutTask, stderrTask);
            cancellationToken.ThrowIfCancellationRequested();

            if (proc.ExitCode != 0)
            {
                var detail = errorLines.Count > 0
                    ? string.Join(" | ", errorLines.Select(CleanYtDlpError))
                    : $"yt-dlp trả về mã {proc.ExitCode}";
                throw new InvalidOperationException(detail);
            }

            // Thu thập tệp hoàn chỉnh trong jobTempDir và di chuyển nguyên tử ra OutputDirectory
            var targetExt = item.Kind == DownloadMediaKind.Mp3MaxQuality ? ".mp3" : ".mp4";
            var candidateFiles = reportedAfterMoveFiles
                .Where(File.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (candidateFiles.Count == 0)
            {
                candidateFiles = Directory.EnumerateFiles(jobTempDir, "*", SearchOption.TopDirectoryOnly)
                    .Where(f => !f.EndsWith(".part", StringComparison.OrdinalIgnoreCase) &&
                                !f.EndsWith(".ytdl", StringComparison.OrdinalIgnoreCase) &&
                                !f.EndsWith(".temp", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f.EndsWith(targetExt, StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(f => new FileInfo(f).Length)
                    .ToList();
            }

            if (candidateFiles.Count == 0)
                throw new InvalidOperationException("Không tìm thấy tệp đầu ra sau khi tải.");

            var finalMovedFiles = new List<string>(candidateFiles.Count);
            long totalBytes = 0;

            lock (fileMoveLock)
            {
                foreach (var tempFile in candidateFiles)
                {
                    var desiredName = Path.GetFileName(tempFile);
                    var destPath = GetUniqueDestinationPath(outputDir, desiredName);
                    File.Move(tempFile, destPath);
                    finalMovedFiles.Add(destPath);
                    totalBytes += new FileInfo(destPath).Length;
                }
            }

            var sizeMb = totalBytes / (1024.0 * 1024.0);
            var finalTitle = resolvedTitle ?? Path.GetFileNameWithoutExtension(finalMovedFiles[0]);
            var doneLabel = finalMovedFiles.Count == 1
                ? $"✅ Hoàn tất {(item.Kind == DownloadMediaKind.Mp3MaxQuality ? "MP3" : "MP4")} ({sizeMb:0.1} MB)"
                : $"✅ Hoàn tất {finalMovedFiles.Count} tệp ({sizeMb:0.1} MB)";

            onItemUpdate(new DownloadItemUpdate(
                item.QueueIndex,
                item.Kind,
                DownloadItemState.Completed,
                100.0,
                doneLabel,
                ResolvedTitle: finalTitle,
                SourcePlatform: resolvedPlatform,
                DurationText: durationText,
                SpeedAndEta: $"{sizeMb:0.1} MB",
                SavedFiles: finalMovedFiles));
        }
        catch (OperationCanceledException)
        {
            onItemUpdate(new DownloadItemUpdate(
                item.QueueIndex,
                item.Kind,
                DownloadItemState.Canceled,
                0,
                "⏹ Đã hủy tải",
                ResolvedTitle: resolvedTitle,
                SourcePlatform: resolvedPlatform,
                DurationText: durationText));
            throw;
        }
        catch (Exception ex)
        {
            onItemUpdate(new DownloadItemUpdate(
                item.QueueIndex,
                item.Kind,
                DownloadItemState.Failed,
                0,
                $"❌ Lỗi: {ShortenText(ex.Message, 95)}",
                ResolvedTitle: resolvedTitle,
                SourcePlatform: resolvedPlatform,
                DurationText: durationText,
                ErrorMessage: ex.Message));
        }
        finally
        {
            RenderEngine.DeleteDirectorySafe(jobTempDir);
        }
    }

    public async Task<string> UpdateYtDlpBinaryAsync(CancellationToken ct)
    {
        var output = await ProcessRunner.RunAsync(ytDlpPath, ["-U"], null, ct);
        return string.IsNullOrWhiteSpace(output) ? "Đã kiểm tra cập nhật yt-dlp." : output.Trim();
    }

    private static string BuildSpeedEtaLabel(string speed, string eta)
    {
        var hasSpeed = !string.IsNullOrWhiteSpace(speed) && !speed.Contains("Unknown", StringComparison.OrdinalIgnoreCase) && speed != "NA";
        var hasEta = !string.IsNullOrWhiteSpace(eta) && !eta.Contains("Unknown", StringComparison.OrdinalIgnoreCase) && eta != "NA";
        if (hasSpeed && hasEta) return $"{speed} • ETA {eta}";
        if (hasSpeed) return speed;
        if (hasEta) return $"ETA {eta}";
        return "";
    }

    private static string CleanYtDlpError(string raw)
    {
        const string prefix = "ERROR:";
        return raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? raw[prefix.Length..].Trim()
            : raw;
    }

    private static string ShortenText(string text, int maxLen) =>
        text.Length <= maxLen ? text : text[..(maxLen - 3)] + "...";

    private static string GetUniqueDestinationPath(string folder, string fileName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var baseName = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var safeBase = new string(baseName.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (string.IsNullOrWhiteSpace(safeBase))
            safeBase = "media_" + DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        var candidate = Path.Combine(folder, safeBase + ext);
        for (var i = 2; File.Exists(candidate); i++)
            candidate = Path.Combine(folder, $"{safeBase}_{i}{ext}");
        return candidate;
    }

    [GeneratedRegex(@"https?://[^\s""'<>]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlExtractRegex();
}
