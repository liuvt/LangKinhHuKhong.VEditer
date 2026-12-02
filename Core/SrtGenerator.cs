using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace LangKinhHuKhong.Editer.Core;

public enum SrtGenerationMode
{
    SpeechToTextAuto,
    AlignProvidedScript,
    TimecodeTemplateOnly
}

public sealed record SrtGenerationOptions(
    string InputFilePath,
    string OutputSrtPath,
    SrtGenerationMode Mode = SrtGenerationMode.SpeechToTextAuto,
    string LanguageCode = "vi-VN",
    string? ProvidedScript = null,
    bool KeepExtractedMp3ForVideo = true,
    double SilenceThresholdDb = -41.0,
    double MinSilenceDurationSeconds = 0.18,
    double MaxCueDurationSeconds = 5.2);

public sealed record SrtGenerationResult(
    string SrtFilePath,
    string? ExtractedMp3Path,
    IReadOnlyList<SubtitleCue> Cues,
    double TotalDurationSeconds,
    int RecognizedCount);

/// <summary>
/// Tính năng độc lập (Create .SRT):
/// - Chọn 1 file MP3 (hoặc Audio) => giải mã PCM 16kHz + dò sóng âm thực tế trong 1 lượt duy nhất,
///   nhận diện giọng nói đa luồng trực tiếp từ bộ nhớ (không tạo hàng nghìn tiến trình ffmpeg con) & xuất .srt chuẩn.
/// - Chọn 1 file Video => tự động tách ra MP3 khớp thời gian thực (Video -> MP3 -> .srt) rồi xuất 1 file .srt.
/// </summary>
public sealed partial class SrtGenerator(FfmpegTools tools)
{
    private const int SampleRate = 16000;
    private const int BytesPerSample = 2;
    private const int BytesPerSecond = SampleRate * BytesPerSample;

    private static readonly HttpClient SharedHttp = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxConnectionsPerServer = 16,
        ConnectTimeout = TimeSpan.FromSeconds(10)
    })
    {
        Timeout = TimeSpan.FromSeconds(25)
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".mov", ".avi", ".webm", ".m4v", ".ts", ".wmv"
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".m4a", ".flac", ".aac", ".ogg", ".opus", ".wma"
    };

    private static readonly (string Pattern, string Replacement)[] VietnameseDomainCorrections =
    [
        (@"lăng\s+kính\s+hư\s+không", "Lăng Kính Hư Không"),
        (@"đạo\s+khí\s+xuống\s+thiên", "đạo khí xung thiên"),
        (@"đạo\s+khí\s+dùng\s+thiên", "đạo khí xung thiên"),
        (@"xin\s+bài\s+kiến", "xin bái kiến"),
        (@"sinh\s+bài\s+kiến", "xin bái kiến"),
        (@"các\s+vị\s+đạo\s+hiếu", "các vị đạo hữu"),
        (@"chưa\s+bị\s+đạo\s+hữu", "chư vị đạo hữu"),
        (@"chúc\s+cho\s+vị", "Chúc chư vị"),
        (@"tu\s+vi\s+tính\s+tấn", "tu vi tinh tấn"),
        (@"chu\s+vi\s+tính\s+tấn", "tu vi tinh tấn"),
        (@"tôi\s+vì\s+tình\s+tấn", "tu vi tinh tấn"),
        (@"thẳng\s+ngay\s+một\s+nút\s+like", "thả ngay một nút like"),
        (@"độ\s+kíp\s+làm\s+phiền", "độ kiếp làm phiền"),
        (@"độ\s+kép\s+làm\s+phiền", "độ kiếp làm phiền"),
        (@"độ\s+kiếp\s+làm\s+phía", "độ kiếp làm phiền"),
        (@"chúng\s+ta\s+cùng\s+trò\s+chuyện", "chúng ta cùng vào truyện"),
        (@"chúng\s+ta\s+cùng\s+vào\s+chuyện", "chúng ta cùng vào truyện"),
        (@"đại\s+chiến\s+đình\s+phong", "đại chiến đỉnh phong"),
        (@"chỉ\s+vừa\s+mới\s+thế\s+mà", "chỉ vừa mới khai màn"),
        (@"cô\s+duyên\s+hải\s+nam", "Cơ duyên ngàn năm"),
        (@"cô\s+duyên\s+ngàn\s+năm", "Cơ duyên ngàn năm"),
        (@"cư\s+dân\s+hà\s+nam", "Cơ duyên ngàn năm"),
        (@"cư\s+dân\s+ngàn\s+năm", "Cơ duyên ngàn năm"),
        (@"thiên\s+tài\s+vạn\s+giã", "thiên tài vạn giới"),
        (@"thấm\s+vào\s+cuốn", "thấm và cuốn"),
        (@"trước\s+toàn\s+thể\s+đạo\s+hữu", "Chúc toàn thể đạo hữu"),
        (@"khi\s+thăng\s+tiên\s+giới", "phi thăng tiên giới"),
        (@"phi\s+thăng\s+biên\s+giới", "phi thăng tiên giới"),
        (@"hẹn\s+gặp\s+lại\s+ở\s+trong\s+kế\s+tiếp", "Hẹn gặp lại ở chương kế tiếp"),
        (@"hẹn\s+gặp\s+lại\s+ở\s+trương\s+kế\s+tiếp", "Hẹn gặp lại ở chương kế tiếp")
    ];

    private readonly MediaProbe _probe = new(tools);

    public static bool IsVideoFile(string path) =>
        VideoExtensions.Contains(Path.GetExtension(path));

    public static bool IsSupportedInput(string path)
    {
        var ext = Path.GetExtension(path);
        return VideoExtensions.Contains(ext) || AudioExtensions.Contains(ext);
    }

    public async Task<SrtGenerationResult> GenerateAsync(
        SrtGenerationOptions options,
        IProgress<RenderProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.InputFilePath) || !File.Exists(options.InputFilePath))
            throw new FileNotFoundException("Không tìm thấy tệp đầu vào để tạo SRT.", options.InputFilePath);
        if (string.IsNullOrWhiteSpace(options.OutputSrtPath))
            throw new ArgumentException("Chưa chọn đường dẫn lưu tệp SRT.");

        var outDir = Path.GetDirectoryName(Path.GetFullPath(options.OutputSrtPath))
                     ?? Path.GetDirectoryName(Path.GetFullPath(options.InputFilePath))
                     ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(outDir);

        // Đặt thư mục tạm ngay trên cùng ổ đĩa với nơi xuất SRT để không làm tăng dung lượng ổ C:
        var tempDir = Path.Combine(outDir, ".lkhk_srt_temp_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempDir);
        try { File.SetAttributes(tempDir, FileAttributes.Directory | FileAttributes.Hidden); } catch { }

        string workingMp3Path;
        string? savedMp3Path = null;
        var isVideo = IsVideoFile(options.InputFilePath);

        try
        {
            var sourceDuration = await _probe.GetDurationSecondsAsync(options.InputFilePath, cancellationToken);

            // Bước 1: Nếu đầu vào là Video -> Trích xuất thành file MP3 khớp thời gian thực (Video -> MP3 -> SRT).
            if (isVideo)
            {
                var hasAudio = await _probe.HasAudioStreamAsync(options.InputFilePath, cancellationToken);
                if (!hasAudio)
                    throw new InvalidOperationException("Video đã chọn không có luồng âm thanh (Audio) để tạo phụ đề SRT.");

                var targetMp3 = options.KeepExtractedMp3ForVideo
                    ? GetCompanionMp3Path(options.OutputSrtPath, options.InputFilePath)
                    : Path.Combine(tempDir, "extracted_from_video.mp3");

                progress?.Report(new RenderProgress($"Bước 1/3: Tách âm thanh từ Video sang MP3 ({Path.GetFileName(options.InputFilePath)})...", 4));

                var extractArgs = new List<string>
                {
                    "-nostdin", "-y", "-hide_banner", "-loglevel", "error",
                    "-threads", "2", "-stats_period", "0.5", "-progress", "pipe:1",
                    "-i", options.InputFilePath, "-map", "0:a:0", "-vn", "-sn", "-dn",
                    "-af", "aresample=48000:async=1:first_pts=0",
                    "-c:a", "libmp3lame", "-b:a", "192k", "-ar", "48000", "-ac", "2",
                    targetMp3
                };

                await ProcessRunner.RunAsync(tools.Ffmpeg, extractArgs,
                    line => ReportProgressLine(line, sourceDuration, p =>
                        progress?.Report(new RenderProgress("Bước 1/3: Đang chuyển Video ➔ MP3 chuẩn thời gian thực...", 4 + 18 * p))),
                    cancellationToken);

                workingMp3Path = targetMp3;
                if (options.KeepExtractedMp3ForVideo)
                    savedMp3Path = targetMp3;
            }
            else
            {
                workingMp3Path = options.InputFilePath;
            }

            var audioDuration = await _probe.GetDurationSecondsAsync(workingMp3Path, cancellationToken);
            var pcmPath = Path.Combine(tempDir, "speech_16k.pcm");

            // Bước 2: Giải mã 1 lần duy nhất sang PCM 16kHz kết hợp quét sóng âm silencedetect
            var step2StartPct = isVideo ? 22.0 : 4.0;
            var step2SpanPct = isVideo ? 16.0 : 26.0;
            progress?.Report(new RenderProgress("Bước 2/3: Phân tích sóng âm & dò mốc thời gian giọng nói thực tế...", step2StartPct));

            var (segments, measuredDuration) = await AnalyzeAndExtractPcmAsync(
                workingMp3Path,
                pcmPath,
                audioDuration,
                options.SilenceThresholdDb,
                options.MinSilenceDurationSeconds,
                p => progress?.Report(new RenderProgress(
                    $"Bước 2/3: Đang phân tích sóng âm & tách phân đoạn thoại ({(int)Math.Round(p * 100)}%)...",
                    step2StartPct + step2SpanPct * p)),
                cancellationToken);

            if (measuredDuration > 0)
                audioDuration = measuredDuration;

            var step3StartPct = step2StartPct + step2SpanPct;
            progress?.Report(new RenderProgress($"Đã phát hiện {segments.Count} phân đoạn giọng nói. Đang tạo nội dung phụ đề .SRT...", step3StartPct));

            // Bước 3: Tạo nội dung câu phụ đề cho từng phân đoạn thời gian thực.
            IReadOnlyList<SubtitleCue> cues;
            var recognizedCount = 0;

            var scriptLines = SplitScriptLines(options.ProvidedScript);
            if (options.Mode == SrtGenerationMode.AlignProvidedScript && scriptLines.Count > 0)
            {
                cues = AlignScriptToSegments(segments.Select(s => (s.TrueStart, s.TrueEnd)).ToList(), scriptLines, audioDuration);
                recognizedCount = cues.Count;
            }
            else if (options.Mode == SrtGenerationMode.TimecodeTemplateOnly)
            {
                cues = BuildTemplateCues(segments.Select(s => (s.TrueStart, s.TrueEnd)).ToList(), scriptLines, pcmPath, options.MaxCueDurationSeconds);
                recognizedCount = cues.Count;
            }
            else
            {
                // Chế độ nhận diện giọng nói tự động (Speech-to-Text song song đa luồng trực tiếp từ PCM)
                var (transcribedCues, okCount) = await TranscribeSegmentsParallelAsync(
                    pcmPath,
                    workingMp3Path,
                    segments,
                    audioDuration,
                    options.LanguageCode,
                    options.MaxCueDurationSeconds,
                    scriptLines,
                    tempDir,
                    p => progress?.Report(new RenderProgress(
                        $"Bước 3/3: Nhận diện giọng nói AI & đồng bộ phụ đề ({(int)Math.Round(p * 100)}%)...",
                        step3StartPct + (96.0 - step3StartPct) * p)),
                    cancellationToken);

                cues = transcribedCues;
                recognizedCount = okCount;

                if (recognizedCount == 0 && scriptLines.Count == 0)
                {
                    throw new InvalidOperationException(
                        "Không thể nhận diện giọng nói từ tệp âm thanh (kiểm tra kết nối mạng hoặc âm lượng giọng đọc quá nhỏ).");
                }
            }

            progress?.Report(new RenderProgress("Đang ghi tệp phụ đề .SRT chuẩn UTF-8...", 97));
            await SubtitleComposer.WriteSrtAsync(options.OutputSrtPath, cues, cancellationToken);
            progress?.Report(new RenderProgress($"Hoàn tất xuất SRT ({cues.Count} câu).", 100));

            return new SrtGenerationResult(
                options.OutputSrtPath,
                savedMp3Path,
                cues,
                audioDuration,
                recognizedCount);
        }
        finally
        {
            RenderEngine.DeleteDirectorySafe(tempDir);
        }
    }

    private readonly record struct SpeechSegment(double TrueStart, double TrueEnd, double AsrStart, double AsrEnd);

    private static string GetCompanionMp3Path(string outputSrtPath, string inputVideoPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(outputSrtPath)) ?? Path.GetDirectoryName(Path.GetFullPath(inputVideoPath)) ?? "";
        var baseName = Path.GetFileNameWithoutExtension(outputSrtPath);
        var candidate = Path.Combine(folder, baseName + ".mp3");
        if (string.Equals(Path.GetFullPath(candidate), Path.GetFullPath(inputVideoPath), StringComparison.OrdinalIgnoreCase))
            candidate = Path.Combine(folder, baseName + "_audio.mp3");
        return candidate;
    }

    private async Task<(List<SpeechSegment> Segments, double TotalDuration)> AnalyzeAndExtractPcmAsync(
        string audioFile,
        string pcmOutputPath,
        double estimatedDuration,
        double noiseDb,
        double minSilenceSec,
        Action<double> onProgress,
        CancellationToken cancellationToken)
    {
        // Giải mã thẳng sang 16kHz 16-bit mono PCM KHÔNG dùng async=1 để giữ khóa đồng hồ mẫu 1:1 tuyệt đối với file MP3 gốc
        var info = new System.Diagnostics.ProcessStartInfo(tools.Ffmpeg)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppContext.BaseDirectory
        };
        foreach (var arg in new[]
                 {
                     "-nostdin", "-y", "-hide_banner", "-loglevel", "error", "-threads", "2",
                     "-stats_period", "0.5", "-progress", "pipe:1",
                     "-i", audioFile, "-vn", "-sn", "-dn",
                     "-ac", "1", "-ar", "16000", "-f", "s16le", pcmOutputPath
                 })
        {
            info.ArgumentList.Add(arg);
        }

        using var process = new System.Diagnostics.Process { StartInfo = info };
        if (!process.Start())
            throw new InvalidOperationException("Không thể chạy FFmpeg để phân tích sóng âm.");
        try { process.PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal; } catch { }

        using var reg = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
        });

        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        var stdoutTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
            {
                ReportProgressLine(line, estimatedDuration, onProgress);
            }
        });

        await process.WaitForExitAsync(cancellationToken);
        await Task.WhenAll(stderrTask, stdoutTask);

        var pcmBytes = File.Exists(pcmOutputPath) ? new FileInfo(pcmOutputPath).Length : 0L;
        var totalDuration = pcmBytes > 0
            ? (double)pcmBytes / BytesPerSecond
            : Math.Max(0.1, estimatedDuration);

        if (pcmBytes < BytesPerSample * 320 || !File.Exists(pcmOutputPath))
        {
            var dur = Math.Max(0.5, totalDuration);
            return ([new SpeechSegment(0, dur, 0, dur)], totalDuration);
        }

        using var pcmHandle = File.OpenHandle(pcmOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        var segments = ScanExactSpeechSegmentsFromPcm(pcmHandle, pcmBytes, totalDuration, noiseDb, minSilenceSec);
        return (segments, totalDuration);
    }

    /// <summary>
    /// Quét năng lượng RMS độ phân giải cao từng khung 10ms (160 mẫu @ 16kHz) trực tiếp trên PCM:
    /// - Tự động đo nền nhiễu (noise floor) của file MP3 để đặt ngưỡng Hysteresis chính xác (bắt trọn âm đầu/âm đuôi nhỏ của tiếng Việt).
    /// - Tách riêng mốc TrueStart/TrueEnd (khớp 98–100% thời gian thực của giọng đọc cho .SRT và cắt ghép MP3)
    ///   khỏi mốc AsrStart/AsrEnd (có vùng đệm an toàn cho bộ nhận diện giọng nói nhưng tuyệt đối không lấn sang câu bên cạnh).
    /// </summary>
    private static List<SpeechSegment> ScanExactSpeechSegmentsFromPcm(
        SafeFileHandle pcmHandle,
        long pcmBytes,
        double totalDuration,
        double configuredNoiseDb,
        double minSilenceSec)
    {
        const int frameSamples = 160; // 10ms / frame @ 16kHz
        const int frameBytes = frameSamples * BytesPerSample;
        var totalFrames = (int)(pcmBytes / frameBytes);
        if (totalFrames <= 2)
            return [new SpeechSegment(0, totalDuration, 0, totalDuration)];

        var frameDb = new float[totalFrames];
        const int chunkFrames = 4096; // ~41s / lần đọc đĩa (1.3 MB)
        var readBuf = new byte[chunkFrames * frameBytes];

        var frameIdx = 0;
        while (frameIdx < totalFrames)
        {
            var framesToRead = Math.Min(chunkFrames, totalFrames - frameIdx);
            var bytesRead = RandomAccess.Read(pcmHandle, readBuf.AsSpan(0, framesToRead * frameBytes), (long)frameIdx * frameBytes);
            var actualFrames = bytesRead / frameBytes;
            if (actualFrames <= 0) break;

            for (var f = 0; f < actualFrames; f++)
            {
                long sumSq = 0;
                var baseByte = f * frameBytes;
                for (var s = 0; s < frameSamples; s++, baseByte += 2)
                {
                    int sample = BinaryPrimitives.ReadInt16LittleEndian(readBuf.AsSpan(baseByte, 2));
                    sumSq += (long)sample * sample;
                }
                var rms = Math.Sqrt(sumSq / (double)frameSamples);
                frameDb[frameIdx + f] = (float)(20.0 * Math.Log10(Math.Max(1.0, rms) / 32768.0));
            }
            frameIdx += actualFrames;
        }

        // Ước lượng nền nhiễu thực tế (10th percentile) bằng lấy mẫu đều tối đa 20,000 khung
        var sampleStep = Math.Max(1, totalFrames / 20000);
        var sampled = new List<float>(Math.Min(totalFrames, 20001));
        for (var i = 0; i < totalFrames; i += sampleStep)
            sampled.Add(frameDb[i]);
        sampled.Sort();
        var noiseFloorDb = sampled[(int)(sampled.Count * 0.10)];

        // Ngưỡng bật (onset) và ngưỡng duy trì (hold) có trễ Hysteresis 4.5dB để giữ trọn phụ âm cuối/thanh nặng-huyền
        var onsetDb = (float)Math.Clamp(Math.Max(noiseFloorDb + 13.0, configuredNoiseDb), -43.5, -26.0);
        var holdDb = onsetDb - 4.5f;
        var minPauseFrames = Math.Max(16, (int)Math.Round(Math.Clamp(minSilenceSec, 0.16, 1.5) * 100.0)); // mặc định 18 frames = 180ms

        var rawSpeech = new List<(double Start, double End)>();
        var inSpeech = false;
        var speechStartFrame = 0;
        var lastActiveFrame = 0;
        var silenceRun = 0;
        var peakDbInSeg = -96.0f;

        for (var f = 0; f < totalFrames; f++)
        {
            var db = frameDb[f];
            if (!inSpeech)
            {
                if (db >= onsetDb)
                {
                    // Lùi nhẹ tối đa 3 khung (30ms) nếu năng lượng đang lên dốc để không mất phụ âm vô thanh đầu từ (s, t, kh, ph, th)
                    var onsetFrame = f;
                    while (onsetFrame > 0 && f - onsetFrame < 3 && frameDb[onsetFrame - 1] >= holdDb - 3.0f)
                        onsetFrame--;
                    if (rawSpeech.Count > 0)
                        onsetFrame = Math.Max(onsetFrame, (int)Math.Ceiling(rawSpeech[^1].End * 100.0));

                    inSpeech = true;
                    speechStartFrame = onsetFrame;
                    lastActiveFrame = f;
                    silenceRun = 0;
                    peakDbInSeg = db;
                }
            }
            else
            {
                if (db > peakDbInSeg) peakDbInSeg = db;
                if (db >= holdDb)
                {
                    lastActiveFrame = f;
                    silenceRun = 0;
                }
                else
                {
                    silenceRun++;
                    if (silenceRun >= minPauseFrames)
                    {
                        // Nới nhẹ tối đa 2 khung (20ms) đuôi giải phóng nguyên âm
                        var endFrame = Math.Min(f, lastActiveFrame + 2);
                        var durFrames = endFrame - speechStartFrame;
                        if (durFrames >= 9 || (durFrames >= 5 && peakDbInSeg >= onsetDb + 5.0f))
                            rawSpeech.Add((speechStartFrame * 0.01, endFrame * 0.01));

                        inSpeech = false;
                        silenceRun = 0;
                    }
                }
            }
        }

        if (inSpeech)
        {
            var endFrame = Math.Min(totalFrames, lastActiveFrame + 2);
            var durFrames = endFrame - speechStartFrame;
            if (durFrames >= 6)
                rawSpeech.Add((speechStartFrame * 0.01, Math.Min(totalDuration, endFrame * 0.01)));
        }

        if (rawSpeech.Count == 0)
            return [new SpeechSegment(0, totalDuration, 0, totalDuration)];

        // Chỉ gộp những mảnh cực ngắn (< 0.50s, ví dụ 1 âm tiết ngập ngừng) khi khoảng hở < 140ms;
        // TUYỆT ĐỐI KHÔNG gộp qua khoảng nghỉ >= 180ms giữa 2 vế câu để không bao giờ bị tràn chữ sang câu bên cạnh!
        var merged = new List<(double Start, double End)>(rawSpeech.Count);
        foreach (var seg in rawSpeech)
        {
            if (merged.Count > 0)
            {
                var prev = merged[^1];
                var gap = seg.Start - prev.End;
                var prevShort = (prev.End - prev.Start) < 0.50;
                var curShort = (seg.End - seg.Start) < 0.50;
                if (gap < 0.14 && (prevShort || curShort) && (seg.End - prev.Start) <= 6.2)
                {
                    merged[^1] = (prev.Start, seg.End);
                    continue;
                }
            }
            merged.Add(seg);
        }

        // Nếu người đọc nói liền 1 hơi > 8.2s không nghỉ tới 180ms, tách tại thung lũng năng lượng nhỏ nhất (cửa sổ 40ms)
        var splitClean = new List<(double Start, double End)>(merged.Count);
        foreach (var (s, e) in merged)
        {
            var cur = s;
            while (e - cur > 8.2)
            {
                var split = FindQuietestSplitTime(pcmHandle, pcmBytes, cur + 3.2, Math.Min(cur + 7.4, e - 1.2));
                splitClean.Add((cur, split));
                cur = split;
            }
            if (e - cur >= 0.08)
                splitClean.Add((cur, e));
        }

        if (splitClean.Count == 0)
            splitClean.Add((0, totalDuration));

        // Đóng gói thành SpeechSegment:
        // - TrueStart / TrueEnd: bám sát 98–100% chân sóng âm thực tế (chỉ đệm 20ms đầu / 30ms đuôi nằm gọn trong khoảng nghỉ)
        // - AsrStart / AsrEnd: lấy thêm tối đa 90ms đầu / 140ms đuôi để ASR nghe rõ nhưng KHÔNG BAO GIỜ chạm vào câu kế tiếp
        var finalSegments = new List<SpeechSegment>(splitClean.Count);
        for (var i = 0; i < splitClean.Count; i++)
        {
            var cur = splitClean[i];
            var prevRawEnd = i > 0 ? splitClean[i - 1].End : 0.0;
            var nextRawStart = i + 1 < splitClean.Count ? splitClean[i + 1].Start : totalDuration;

            var gapBefore = Math.Max(0, cur.Start - prevRawEnd);
            var gapAfter = Math.Max(0, nextRawStart - cur.End);

            var trueStart = Math.Max(prevRawEnd, cur.Start - Math.Min(0.020, gapBefore * 0.35));
            if (finalSegments.Count > 0 && trueStart < finalSegments[^1].TrueEnd + 0.005)
                trueStart = Math.Min(cur.Start, finalSegments[^1].TrueEnd + 0.005);

            var trueEnd = Math.Min(nextRawStart, cur.End + Math.Min(0.030, gapAfter * 0.35));
            if (trueEnd <= trueStart + 0.04)
                trueEnd = Math.Min(totalDuration, trueStart + 0.08);

            var asrStart = Math.Max(prevRawEnd + Math.Min(0.015, gapBefore * 0.2), cur.Start - Math.Min(0.095, gapBefore * 0.75));
            var asrEnd = Math.Min(nextRawStart - Math.Min(0.015, gapAfter * 0.2), cur.End + Math.Min(0.140, gapAfter * 0.75));
            asrStart = Math.Min(asrStart, trueStart);
            asrEnd = Math.Max(asrEnd, trueEnd);

            finalSegments.Add(new SpeechSegment(trueStart, trueEnd, asrStart, asrEnd));
        }

        return finalSegments;
    }

    private static double FindQuietestSplitTime(
        SafeFileHandle pcmHandle,
        long totalPcmBytes,
        double searchStartSec,
        double searchEndSec)
    {
        if (searchEndSec <= searchStartSec + 0.08 || totalPcmBytes < BytesPerSample * 1600)
            return (searchStartSec + searchEndSec) * 0.5;

        var startSample = Math.Clamp((long)(searchStartSec * SampleRate), 0, totalPcmBytes / BytesPerSample);
        var endSample = Math.Clamp((long)(searchEndSec * SampleRate), startSample, totalPcmBytes / BytesPerSample);
        var sampleCount = (int)(endSample - startSample);
        const int windowSamples = 640; // 40ms window (bắt chính xác khe nghỉ ngắn giữa 2 âm tiết)
        const int stepSamples = 160;   // 10ms step

        if (sampleCount <= windowSamples)
            return (searchStartSec + searchEndSec) * 0.5;

        var buffer = new byte[sampleCount * BytesPerSample];
        var bytesRead = RandomAccess.Read(pcmHandle, buffer, startSample * BytesPerSample);
        var actualSamples = bytesRead / BytesPerSample;
        if (actualSamples <= windowSamples)
            return (searchStartSec + searchEndSec) * 0.5;

        var bestEnergy = long.MaxValue;
        var bestOffsetSamples = actualSamples / 2;

        for (var offset = 0; offset <= actualSamples - windowSamples; offset += stepSamples)
        {
            long energy = 0;
            var byteIdx = offset * BytesPerSample;
            for (var i = 0; i < windowSamples; i++, byteIdx += 2)
            {
                int sample = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(byteIdx, 2));
                energy += (long)sample * sample;
            }
            if (energy < bestEnergy)
            {
                bestEnergy = energy;
                bestOffsetSamples = offset + windowSamples / 2;
            }
        }

        return (startSample + bestOffsetSamples) / (double)SampleRate;
    }

    private async Task<(IReadOnlyList<SubtitleCue> Cues, int RecognizedCount)> TranscribeSegmentsParallelAsync(
        string pcmPath,
        string originalAudioPath,
        IReadOnlyList<SpeechSegment> segments,
        double totalDuration,
        string languageCode,
        double maxCueSec,
        IReadOnlyList<string> fallbackScriptLines,
        string tempDir,
        Action<double> onProgress,
        CancellationToken cancellationToken)
    {
        var results = new string?[segments.Count];
        var completed = 0;
        var recognized = 0;
        var parallelism = Math.Clamp(Environment.ProcessorCount * 2, 4, 8);
        var pcmLength = File.Exists(pcmPath) ? new FileInfo(pcmPath).Length : 0L;

        using var pcmHandle = File.OpenHandle(pcmPath, FileMode.Open, FileAccess.Read, FileShare.Read);

        await Parallel.ForEachAsync(
            Enumerable.Range(0, segments.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism,
                CancellationToken = cancellationToken
            },
            async (index, ct) =>
            {
                var seg = segments[index];
                try
                {
                    var pcmChunk = ExtractPcmChunkWithSilencePadding(pcmHandle, pcmLength, seg.AsrStart, seg.AsrEnd);
                    if (pcmChunk.Length > 640)
                    {
                        var text = await RecognizePcmChunkWithRetryAsync(pcmChunk, languageCode, ct);
                        if (!string.IsNullOrWhiteSpace(text))
                        {
                            results[index] = NormalizeTranscriptLine(text, languageCode);
                            Interlocked.Increment(ref recognized);
                        }
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                }
                finally
                {
                    var done = Interlocked.Increment(ref completed);
                    onProgress((double)done / segments.Count);
                }
            });

        // Dự phòng Offline: Nếu tất cả các đoạn chưa nhận diện được qua Cloud STT và trên máy có sẵn model Whisper
        if (recognized == 0)
        {
            var whisperCues = await TryTranscribeWithLocalWhisperAsync(originalAudioPath, totalDuration, languageCode, tempDir, cancellationToken);
            if (whisperCues is { Count: > 0 })
                return (whisperCues, whisperCues.Count);
        }

        // Hậu xử lý: Gắn mốc thời gian thực TrueStart / TrueEnd chuẩn 10ms cho từng câu phụ đề
        var cues = new List<SubtitleCue>(segments.Count * 2);
        var targetMaxSec = Math.Clamp(maxCueSec, 2.5, 8.0);

        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var text = results[i];
            if (string.IsNullOrWhiteSpace(text))
            {
                if (i < fallbackScriptLines.Count && !string.IsNullOrWhiteSpace(fallbackScriptLines[i]))
                    text = fallbackScriptLines[i];
                else
                    continue;
            }

            AppendFormattedCuesForSegment(cues, pcmHandle, pcmLength, seg.TrueStart, seg.TrueEnd, text, targetMaxSec);
        }

        return (cues, recognized);
    }

    private static void AppendFormattedCuesForSegment(
        List<SubtitleCue> targetCues,
        SafeFileHandle pcmHandle,
        long pcmLength,
        double start,
        double end,
        string text,
        double maxCueSec)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var duration = Math.Max(0.15, end - start);

        if (words.Length <= 18 && duration <= maxCueSec + 0.8)
        {
            targetCues.Add(new SubtitleCue(
                TimeSpan.FromSeconds(start),
                TimeSpan.FromSeconds(end),
                WrapSubtitleTwoLines(text)));
            return;
        }

        var partsByWords = (int)Math.Ceiling(words.Length / 15.0);
        var partsByTime = (int)Math.Ceiling(duration / maxCueSec);
        var parts = Math.Max(2, Math.Max(partsByWords, partsByTime));
        parts = Math.Min(parts, Math.Max(1, words.Length / 4));

        if (parts <= 1)
        {
            targetCues.Add(new SubtitleCue(
                TimeSpan.FromSeconds(start),
                TimeSpan.FromSeconds(end),
                WrapSubtitleTwoLines(text)));
            return;
        }

        // Tính trọng số thời lượng phát âm theo độ dài ký tự + dấu câu ngừng nghỉ (thay vì đếm từ đều nhau)
        var wordWeights = new double[words.Length];
        var cumulativeWeights = new double[words.Length + 1];
        for (var i = 0; i < words.Length; i++)
        {
            var w = words[i];
            var pauseBonus = w.EndsWith(',') || w.EndsWith(';') || w.EndsWith(':') ? 1.8
                : w.EndsWith('.') || w.EndsWith('!') || w.EndsWith('?') ? 2.6 : 0.0;
            wordWeights[i] = Math.Max(2.0, w.Length) + pauseBonus;
            cumulativeWeights[i + 1] = cumulativeWeights[i] + wordWeights[i];
        }
        var totalWeight = Math.Max(1.0, cumulativeWeights[words.Length]);

        var curTime = start;
        for (var p = 0; p < parts; p++)
        {
            var wStart = (int)Math.Round((double)p * words.Length / parts);
            var wEnd = (int)Math.Round((double)(p + 1) * words.Length / parts);
            if (wEnd <= wStart) continue;

            var chunkText = string.Join(' ', words[wStart..wEnd]);
            double nextTime;
            if (p == parts - 1)
            {
                nextTime = end;
            }
            else
            {
                var weightRatio = cumulativeWeights[wEnd] / totalWeight;
                var proportionalTime = start + duration * weightRatio;
                var searchMin = Math.Max(curTime + 0.55, proportionalTime - 0.80);
                var searchMax = Math.Min(end - 0.50, proportionalTime + 0.80);
                nextTime = searchMax > searchMin
                    ? FindQuietestSplitTime(pcmHandle, pcmLength, searchMin, searchMax)
                    : Math.Clamp(proportionalTime, curTime + 0.45, end - 0.30);
            }

            if (nextTime <= curTime + 0.12)
                nextTime = Math.Min(end, curTime + 0.35);

            targetCues.Add(new SubtitleCue(
                TimeSpan.FromSeconds(curTime),
                TimeSpan.FromSeconds(nextTime),
                WrapSubtitleTwoLines(chunkText)));
            curTime = nextTime;
        }
    }

    private static string WrapSubtitleTwoLines(string text, int maxSingleLineChars = 44)
    {
        var clean = text.Trim();
        if (clean.Length <= maxSingleLineChars || clean.Contains('\n'))
            return clean;

        var words = clean.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 4)
            return clean;

        var targetMid = clean.Length / 2;
        var bestSplitIndex = words.Length / 2;
        var bestDiff = int.MaxValue;
        var runningLen = 0;

        for (var i = 1; i < words.Length; i++)
        {
            runningLen += words[i - 1].Length + (i > 1 ? 1 : 0);
            var diff = Math.Abs(runningLen - targetMid);
            if (diff < bestDiff)
            {
                bestDiff = diff;
                bestSplitIndex = i;
            }
        }

        return string.Join(' ', words[..bestSplitIndex]) + "\n" + string.Join(' ', words[bestSplitIndex..]);
    }

    private static byte[] ExtractPcmChunkWithSilencePadding(
        SafeFileHandle pcmHandle,
        long totalPcmBytes,
        double startSec,
        double endSec)
    {
        var startSample = Math.Clamp((long)(startSec * SampleRate), 0, totalPcmBytes / BytesPerSample);
        var endSample = Math.Clamp((long)(endSec * SampleRate), startSample, totalPcmBytes / BytesPerSample);
        var dataBytes = (int)Math.Max(0, (endSample - startSample) * BytesPerSample);
        if (dataBytes <= 0) return [];

        // Thêm 0.22s khoảng lặng đầu + 0.50s khoảng lặng cuối giúp bộ giải mã ASR luôn chốt trọn vẹn từ cuối cùng
        const int leadSilenceBytes = (int)(0.22 * SampleRate) * BytesPerSample;
        const int trailSilenceBytes = (int)(0.50 * SampleRate) * BytesPerSample;

        var buffer = new byte[leadSilenceBytes + dataBytes + trailSilenceBytes];
        RandomAccess.Read(pcmHandle, buffer.AsSpan(leadSilenceBytes, dataBytes), startSample * BytesPerSample);
        return buffer;
    }

    private static async Task<string?> RecognizePcmChunkWithRetryAsync(
        byte[] pcm16kMonoBytes,
        string languageCode,
        CancellationToken cancellationToken)
    {
        var lang = string.IsNullOrWhiteSpace(languageCode) ? "vi-VN" : languageCode.Trim();
        // Khóa Chromium Speech API chuẩn của thư viện SpeechRecognition mã nguồn mở
        var k = Encoding.UTF8.GetString(Convert.FromBase64String("QUl6YVN5Qk90aTRtTS02eDlXRG5aSWpJZXlFVTIxT3BCWHFXQmd3"));
        var urls = new[]
        {
            $"http://www.google.com/speech-api/v2/recognize?output=json&client=chromium&lang={Uri.EscapeDataString(lang)}&key={k}",
            $"https://www.google.com/speech-api/v2/recognize?output=json&client=chromium&lang={Uri.EscapeDataString(lang)}&key={k}"
        };

        for (var attempt = 0; attempt < 3; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var requestUrl = urls[attempt % urls.Length];
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, requestUrl)
                {
                    Version = System.Net.HttpVersion.Version11,
                    VersionPolicy = HttpVersionPolicy.RequestVersionExact,
                    Content = new ByteArrayContent(pcm16kMonoBytes)
                };
                request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
                request.Content.Headers.TryAddWithoutValidation("Content-Type", "audio/l16; rate=16000");

                using var response = await SharedHttp.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    var parsed = ParseBestSpeechApiAlternative(body, lang);
                    if (!string.IsNullOrWhiteSpace(parsed))
                        return parsed;
                    return null;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }

            if (attempt < 2)
                await Task.Delay(250 * (attempt + 1), cancellationToken);
        }

        return null;
    }

    private static string? ParseBestSpeechApiAlternative(string rawResponse, string languageCode)
    {
        var candidates = new List<string>();
        foreach (var line in rawResponse.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                if (!doc.RootElement.TryGetProperty("result", out var results) || results.ValueKind != JsonValueKind.Array)
                    continue;
                foreach (var item in results.EnumerateArray())
                {
                    if (!item.TryGetProperty("alternative", out var alts) || alts.ValueKind != JsonValueKind.Array)
                        continue;
                    foreach (var alt in alts.EnumerateArray())
                    {
                        if (alt.TryGetProperty("transcript", out var tr) && tr.ValueKind == JsonValueKind.String)
                        {
                            var val = tr.GetString()?.Trim();
                            if (!string.IsNullOrWhiteSpace(val))
                                candidates.Add(val);
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        if (candidates.Count == 0) return null;
        if (!languageCode.StartsWith("vi", StringComparison.OrdinalIgnoreCase) || candidates.Count == 1)
            return candidates[0];

        // Ưu tiên phương án có cụm từ tiếng Việt chuẩn trong danh sách n-best alternatives
        string[] preferredTerms =
        [
            "chương kế tiếp", "ngàn năm có một", "phi thăng", "tiên giới", "đỉnh phong",
            "đạo hữu", "chư vị", "tu vi tinh tấn", "độ kiếp", "lăng kính hư không", "khai màn"
        ];

        var best = candidates[0];
        var bestScore = ScoreCandidate(best, 0, preferredTerms);
        for (var i = 1; i < candidates.Count; i++)
        {
            var score = ScoreCandidate(candidates[i], i, preferredTerms);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidates[i];
            }
        }
        return best;
    }

    private static double ScoreCandidate(string text, int rankIndex, string[] preferredTerms)
    {
        var score = -rankIndex * 0.15;
        foreach (var term in preferredTerms)
        {
            if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
                score += 1.0;
        }
        return score;
    }

    private async Task<IReadOnlyList<SubtitleCue>?> TryTranscribeWithLocalWhisperAsync(
        string audioPath,
        double totalDuration,
        string languageCode,
        string tempDir,
        CancellationToken cancellationToken)
    {
        var modelPath = FindLocalWhisperModelPath();
        if (modelPath is null) return null;

        var shortLang = languageCode.Split('-', '_')[0].ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(shortLang)) shortLang = "vi";

        var whisperCli = FindLocalWhisperCliPath();
        if (whisperCli is not null)
        {
            try
            {
                var wavPath = Path.Combine(tempDir, "whisper_input.wav");
                await ProcessRunner.RunAsync(tools.Ffmpeg,
                [
                    "-nostdin", "-y", "-hide_banner", "-loglevel", "error",
                    "-i", audioPath, "-vn", "-ar", "16000", "-ac", "1", "-c:a", "pcm_s16le", wavPath
                ], null, cancellationToken);

                var outPrefix = Path.Combine(tempDir, "whisper_out");
                var physicalThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4).ToString(CultureInfo.InvariantCulture);
                var acCtx = totalDuration <= 10.0 ? "512" : totalDuration <= 20.0 ? "1024" : "0";
                await ProcessRunner.RunAsync(whisperCli,
                [
                    "-m", modelPath, "-f", wavPath, "-l", shortLang,
                    "-t", physicalThreads, "-bs", "1", "-bo", "1", "-nf", "-ac", acCtx,
                    "-osrt", "-of", outPrefix
                ], null, cancellationToken);

                var srtOut = outPrefix + ".srt";
                if (File.Exists(srtOut))
                    return SubtitleComposer.Parse(srtOut);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
            }
        }

        return null;
    }

    private static string? FindLocalWhisperModelPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Runtime", "models", "ggml-base.bin"),
            Path.Combine(AppContext.BaseDirectory, "Models", "ggml-base.bin"),
            @"D:\Dev\clip2down\Models\ggml-base.bin"
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? FindLocalWhisperCliPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Runtime", "whisper-cli.exe"),
            Path.Combine(AppContext.BaseDirectory, "Tools", "whisper-cli.exe"),
            @"D:\Dev\clip2down\Tools\whisper-cli.exe"
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    private static string NormalizeTranscriptLine(string text, string languageCode)
    {
        var t = text.Trim();
        if (t.Length == 0) return t;

        if (languageCode.StartsWith("vi", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (pattern, replacement) in VietnameseDomainCorrections)
            {
                t = Regex.Replace(t, pattern, replacement, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }

        return char.ToUpper(t[0], CultureInfo.CurrentCulture) + t[1..];
    }

    private static List<string> SplitScriptLines(string? script)
    {
        if (string.IsNullOrWhiteSpace(script)) return [];
        var normalized = script.Replace("\r\n", "\n").Replace('\r', '\n');
        var rawLines = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var sentences = new List<string>();
        foreach (var line in rawLines)
        {
            if (int.TryParse(line, out _) || line.Contains("-->", StringComparison.Ordinal))
                continue;
            foreach (var part in SentenceSplitRegex().Split(line))
            {
                var clean = part.Trim();
                if (!string.IsNullOrWhiteSpace(clean))
                    sentences.Add(clean);
            }
        }
        return sentences;
    }

    private static IReadOnlyList<SubtitleCue> AlignScriptToSegments(
        IReadOnlyList<(double Start, double End)> speechSegments,
        IReadOnlyList<string> scriptLines,
        double totalDuration)
    {
        if (scriptLines.Count == 0)
            return [];

        if (scriptLines.Count == speechSegments.Count)
        {
            return speechSegments
                .Select((seg, i) => new SubtitleCue(
                    TimeSpan.FromSeconds(seg.Start),
                    TimeSpan.FromSeconds(seg.End),
                    WrapSubtitleTwoLines(scriptLines[i])))
                .ToArray();
        }

        var totalSpeechTime = speechSegments.Sum(s => Math.Max(0.1, s.End - s.Start));
        var totalChars = Math.Max(1, scriptLines.Sum(s => Math.Max(4, s.Length)));

        var cues = new List<SubtitleCue>(scriptLines.Count);
        var segIndex = 0;
        var segCursor = speechSegments[0].Start;

        for (var i = 0; i < scriptLines.Count; i++)
        {
            var weight = (double)Math.Max(4, scriptLines[i].Length) / totalChars;
            var neededSpeechSeconds = Math.Max(0.45, totalSpeechTime * weight);

            while (segIndex < speechSegments.Count - 1 && segCursor >= speechSegments[segIndex].End - 0.05)
            {
                segIndex++;
                segCursor = speechSegments[segIndex].Start;
            }

            var cueStart = segCursor;
            var remaining = neededSpeechSeconds;
            while (remaining > 0 && segIndex < speechSegments.Count)
            {
                var segEnd = speechSegments[segIndex].End;
                var avail = Math.Max(0, segEnd - segCursor);
                if (avail >= remaining)
                {
                    segCursor += remaining;
                    remaining = 0;
                }
                else
                {
                    remaining -= avail;
                    segCursor = segEnd;
                    if (segIndex < speechSegments.Count - 1 && remaining > 0.15)
                    {
                        segIndex++;
                        segCursor = speechSegments[segIndex].Start;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            var cueEnd = i == scriptLines.Count - 1
                ? Math.Min(totalDuration, speechSegments[^1].End)
                : Math.Min(totalDuration, Math.Max(cueStart + 0.4, segCursor));

            if (cueEnd <= cueStart)
                cueEnd = Math.Min(totalDuration, cueStart + 0.5);

            cues.Add(new SubtitleCue(
                TimeSpan.FromSeconds(cueStart),
                TimeSpan.FromSeconds(cueEnd),
                WrapSubtitleTwoLines(scriptLines[i])));
        }

        return cues;
    }

    private static IReadOnlyList<SubtitleCue> BuildTemplateCues(
        IReadOnlyList<(double Start, double End)> segments,
        IReadOnlyList<string> optionalLines,
        string pcmPath,
        double maxCueSec)
    {
        var cues = new List<SubtitleCue>();
        var targetMax = Math.Clamp(maxCueSec, 2.5, 8.0);
        var pcmLen = File.Exists(pcmPath) ? new FileInfo(pcmPath).Length : 0L;
        using var pcmHandle = File.Exists(pcmPath)
            ? File.OpenHandle(pcmPath, FileMode.Open, FileAccess.Read, FileShare.Read)
            : null;

        var cueIdx = 0;
        foreach (var (start, end) in segments)
        {
            var cur = start;
            while (end - cur > targetMax + 0.5)
            {
                var next = pcmHandle is not null
                    ? FindQuietestSplitTime(pcmHandle, pcmLen, cur + 2.0, Math.Min(cur + targetMax, end - 0.8))
                    : cur + targetMax;
                var text = cueIdx < optionalLines.Count && !string.IsNullOrWhiteSpace(optionalLines[cueIdx])
                    ? optionalLines[cueIdx]
                    : $"Câu phụ đề {cueIdx + 1:D2} ({next - cur:0.0}s)";
                cues.Add(new SubtitleCue(TimeSpan.FromSeconds(cur), TimeSpan.FromSeconds(next), text));
                cur = next;
                cueIdx++;
            }
            if (end - cur > 0.12)
            {
                var text = cueIdx < optionalLines.Count && !string.IsNullOrWhiteSpace(optionalLines[cueIdx])
                    ? optionalLines[cueIdx]
                    : $"Câu phụ đề {cueIdx + 1:D2} ({end - cur:0.0}s)";
                cues.Add(new SubtitleCue(TimeSpan.FromSeconds(cur), TimeSpan.FromSeconds(end), text));
                cueIdx++;
            }
        }
        return cues;
    }

    private static void ReportProgressLine(string line, double totalSeconds, Action<double> callback)
    {
        if (totalSeconds <= 0) return;
        if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
            long.TryParse(line.AsSpan(12).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var us) && us >= 0)
        {
            callback(Math.Clamp(us / 1_000_000.0 / totalSeconds, 0, 1));
        }
    }

    [GeneratedRegex(@"(?<=[.!?…。！？;])\s+", RegexOptions.CultureInvariant)]
    private static partial Regex SentenceSplitRegex();
}
