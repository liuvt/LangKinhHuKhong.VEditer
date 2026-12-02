using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace LangKinhHuKhong.Editer.Core;

public sealed record Mp3SrtEditOptions(
    string InputAudioPath,
    IReadOnlyList<SubtitleCue> SourceCues,
    IReadOnlySet<int> DeletedCueIndices,
    string OutputAudioPath,
    string OutputSrtPath);

public sealed record Mp3SrtEditResult(
    string OutputAudioPath,
    string OutputSrtPath,
    IReadOnlyList<SubtitleCue> RemainingCues,
    double OriginalDurationSeconds,
    double OutputDurationSeconds,
    int DeletedCueCount,
    int KeptSegmentCount);

/// <summary>
/// Bộ xử lý chuyên dụng cho màn hình "Edit MP3 + .SRT":
/// - Tìm kiếm vị trí cần xóa theo Danh sách Số thứ tự (ID) .SRT (hỗ trợ nhập nhiều ID, dải ID kiểu 5-12, hoặc nạp từ file .txt)
///   hoặc tìm theo từ khóa nội dung (không phân biệt hoa/thường & hỗ trợ bỏ dấu tiếng Việt).
/// - Xóa bỏ các ID đã chọn trên cả file .SRT lẫn vị trí âm thanh tương ứng trên file MP3 gốc.
/// - Ghép lại thành 1 file MP3 duy nhất bằng chế độ Stream Copy (-c:a copy) giữ nguyên 100% chất lượng, bitrate, tần số mẫu của file gốc.
/// - Đo chính xác thời lượng khung MP3 thực tế của từng đoạn giữ lại để tính lại mốc thời gian .SRT mới khớp 100% (0ms tích lũy sai số).
/// </summary>
public sealed partial class Mp3SrtEditor(FfmpegTools tools)
{
    private readonly MediaProbe _probe = new(tools);

    /// <summary>
    /// Phân tích chuỗi nhập nhiều ID .SRT, ví dụ: "1, 4, 8-12; 25 30..33" hoặc nhiều dòng từ file .txt.
    /// </summary>
    public static (HashSet<int> Ids, List<string> InvalidTokens) ParseIdSelectionExpression(string? expression)
    {
        var ids = new HashSet<int>();
        var invalid = new List<string>();
        if (string.IsNullOrWhiteSpace(expression))
            return (ids, invalid);

        var normalized = expression
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace('–', '-')
            .Replace('—', '-')
            .Replace("..", "-");

        var tokens = TokenSplitRegex().Split(normalized);
        foreach (var rawToken in tokens)
        {
            var token = rawToken.Trim().TrimStart('#');
            if (string.IsNullOrWhiteSpace(token))
                continue;

            var dashIdx = token.IndexOf('-', StringComparison.Ordinal);
            if (dashIdx > 0 && dashIdx < token.Length - 1)
            {
                var leftPart = token[..dashIdx].Trim().TrimStart('#');
                var rightPart = token[(dashIdx + 1)..].Trim().TrimStart('#');
                if (int.TryParse(leftPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var startId) &&
                    int.TryParse(rightPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var endId) &&
                    startId > 0 && endId > 0)
                {
                    var lo = Math.Min(startId, endId);
                    var hi = Math.Max(startId, endId);
                    if (hi - lo > 50000)
                    {
                        invalid.Add(rawToken);
                        continue;
                    }
                    for (var id = lo; id <= hi; id++)
                        ids.Add(id);
                    continue;
                }
            }

            if (int.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var singleId) && singleId > 0)
            {
                ids.Add(singleId);
            }
            else
            {
                invalid.Add(rawToken);
            }
        }

        return (ids, invalid);
    }

    /// <summary>
    /// Tìm các dòng phụ đề khớp từ khóa (hỗ trợ cả tìm chính xác có dấu và tìm không dấu tiếng Việt, hoặc tìm theo mốc giờ / số ID).
    /// </summary>
    public static List<int> SearchCueIndices(IReadOnlyList<SubtitleCue> cues, string? keyword)
    {
        var matches = new List<int>();
        if (string.IsNullOrWhiteSpace(keyword) || cues.Count == 0)
            return matches;

        var q = keyword.Trim();
        var qFolded = FoldVietnamese(q);
        var idLookup = q.StartsWith('#') && int.TryParse(q[1..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var explicitId)
            ? explicitId
            : -1;

        for (var i = 0; i < cues.Count; i++)
        {
            var cue = cues[i];
            var effectiveId = cue.OriginalId > 0 ? cue.OriginalId : i + 1;
            if (idLookup > 0)
            {
                if (effectiveId == idLookup)
                    matches.Add(i);
                continue;
            }

            var timeStr = $"{SubtitleComposer.FormatSrtClock(cue.Start)} --> {SubtitleComposer.FormatSrtClock(cue.End)}";
            if (cue.Text.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                timeStr.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                effectiveId.ToString(CultureInfo.InvariantCulture) == q ||
                (qFolded.Length > 0 && FoldVietnamese(cue.Text).Contains(qFolded, StringComparison.Ordinal)))
            {
                matches.Add(i);
            }
        }

        return matches;
    }

    public static string FoldVietnamese(string input)
    {
        if (string.IsNullOrEmpty(input)) return "";
        var decomposed = input.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(ch switch
            {
                'đ' => 'd',
                'Đ' => 'd',
                _ => ch
            });
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// Trích xuất nhanh 1 đoạn WAV PCM ngắn ra thư mục tạm để người dùng nghe thử câu phụ đề trước/sau khi xóa.
    /// </summary>
    public async Task ExtractPreviewWavAsync(
        string inputAudioPath,
        double startSec,
        double endSec,
        string outputWavPath,
        CancellationToken cancellationToken)
    {
        var safeStart = Math.Max(0, startSec);
        var safeDur = Math.Clamp(endSec - safeStart, 0.20, 30.0);
        var args = new[]
        {
            "-nostdin", "-y", "-hide_banner", "-loglevel", "error",
            "-ss", safeStart.ToString("F4", CultureInfo.InvariantCulture),
            "-t", safeDur.ToString("F4", CultureInfo.InvariantCulture),
            "-i", inputAudioPath,
            "-vn", "-sn", "-dn",
            "-ac", "2", "-ar", "44100", "-c:a", "pcm_s16le",
            outputWavPath
        };
        await ProcessRunner.RunAsync(tools.Ffmpeg, args, null, cancellationToken);
    }

    public async Task<Mp3SrtEditResult> ExecuteCutAndMergeAsync(
        Mp3SrtEditOptions options,
        IProgress<RenderProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.InputAudioPath) || !File.Exists(options.InputAudioPath))
            throw new FileNotFoundException("Không tìm thấy tệp âm thanh gốc.", options.InputAudioPath);
        if (options.SourceCues.Count == 0)
            throw new ArgumentException("Danh sách phụ đề .SRT trống.");
        if (string.IsNullOrWhiteSpace(options.OutputAudioPath))
            throw new ArgumentException("Chưa chọn đường dẫn lưu tệp âm thanh đầu ra.");
        if (string.IsNullOrWhiteSpace(options.OutputSrtPath))
            throw new ArgumentException("Chưa chọn đường dẫn lưu tệp phụ đề .SRT đầu ra.");

        var fullInAudio = Path.GetFullPath(options.InputAudioPath);
        var fullOutAudio = Path.GetFullPath(options.OutputAudioPath);
        if (string.Equals(fullInAudio, fullOutAudio, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Đường dẫn tệp MP3 xuất ra phải khác tệp MP3 gốc để bảo vệ tệp gốc an toàn.");

        // Sắp xếp danh sách phụ đề theo thời gian tăng dần (vẫn giữ ánh xạ chỉ số đã đánh dấu xóa)
        var indexed = options.SourceCues
            .Select((cue, idx) => (Cue: cue, IsDeleted: options.DeletedCueIndices.Contains(idx)))
            .OrderBy(x => x.Cue.Start)
            .ThenBy(x => x.Cue.End)
            .ToArray();

        var deletedCount = indexed.Count(x => x.IsDeleted);
        if (deletedCount == indexed.Length)
            throw new InvalidOperationException("Bạn đã chọn xóa toàn bộ tất cả các câu phụ đề — không còn nội dung nào để ghép.");

        var outDir = Path.GetDirectoryName(fullOutAudio) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(outDir);

        var tempDir = Path.Combine(outDir, ".lkhk_mp3edit_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(tempDir);
        try { File.SetAttributes(tempDir, FileAttributes.Directory | FileAttributes.Hidden); } catch { }

        try
        {
            progress?.Report(new RenderProgress("Đang đọc thông tin thời lượng chính xác của tệp MP3 gốc...", 4));
            var totalDuration = await _probe.GetDurationSecondsAsync(fullInAudio, cancellationToken);

            // Nếu không xóa câu nào -> sao chép nguyên bản MP3 + đánh lại số thứ tự SRT sạch sẽ
            if (deletedCount == 0)
            {
                File.Copy(fullInAudio, fullOutAudio, overwrite: true);
                var cleanCues = indexed.Select((x, i) => x.Cue with { OriginalId = i + 1 }).ToArray();
                await SubtitleComposer.WriteSrtAsync(options.OutputSrtPath, cleanCues, cancellationToken);
                progress?.Report(new RenderProgress("Hoàn tất sao lưu nguyên bản MP3 + .SRT.", 100));
                return new Mp3SrtEditResult(fullOutAudio, options.OutputSrtPath, cleanCues, totalDuration, totalDuration, 0, 1);
            }

            // Bước 1: Tính các khoảng thời gian cần CẮT BỎ [CutStart, CutEnd] bảo toàn khoảng nghỉ tự nhiên giữa 2 câu giữ lại,
            // đảm bảo: prevKept.End <= CutStart <= firstDeleted.Start VÀ lastDeleted.End <= CutEnd <= nextKept.Start
            var cutIntervals = BuildNaturalCutIntervals(indexed, totalDuration);

            // Bước 2: Đảo các khoảng cắt thành danh sách các đoạn GIỮ LẠI [KeepStart, KeepEnd]
            var keepSegments = BuildComplementKeepSegments(cutIntervals, totalDuration);
            if (keepSegments.Count == 0)
                throw new InvalidOperationException("Không còn phân đoạn âm thanh hợp lệ nào sau khi cắt.");

            progress?.Report(new RenderProgress($"Đang tách {keepSegments.Count} phân đoạn âm thanh giữ nguyên chất lượng gốc (Lossless)...", 12));

            var ext = Path.GetExtension(fullInAudio);
            if (string.IsNullOrWhiteSpace(ext)) ext = ".mp3";
            var isMp3 = ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase);

            var chunkFiles = new string[keepSegments.Count];
            var actualChunkDurations = new double[keepSegments.Count];
            var completedChunks = 0;
            var parallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

            await Parallel.ForEachAsync(
                Enumerable.Range(0, keepSegments.Count),
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = parallelism,
                    CancellationToken = cancellationToken
                },
                async (segIdx, ct) =>
                {
                    var (ks, ke) = keepSegments[segIdx];
                    var chunkPath = Path.Combine(tempDir, $"keep_{segIdx:D5}{ext}");
                    var segDur = Math.Max(0.02, ke - ks);
                    var args = new List<string>
                    {
                        "-nostdin", "-y", "-hide_banner", "-loglevel", "error",
                        "-ss", ks.ToString("F6", CultureInfo.InvariantCulture),
                        "-t", segDur.ToString("F6", CultureInfo.InvariantCulture),
                        "-i", fullInAudio,
                        "-map", "0:a:0", "-vn", "-sn", "-dn",
                        "-c:a", "copy"
                    };
                    if (isMp3)
                    {
                        // Tắt Xing/ID3 ở các mảnh trung gian để khi ghép concat không bị chèn header rác vào giữa luồng MP3
                        args.AddRange(["-write_xing", "0", "-id3v2_version", "0"]);
                    }
                    args.Add(chunkPath);

                    await ProcessRunner.RunAsync(tools.Ffmpeg, args, null, ct, tempDir);
                    chunkFiles[segIdx] = chunkPath;
                    actualChunkDurations[segIdx] = File.Exists(chunkPath) && new FileInfo(chunkPath).Length > 0
                        ? await TryGetChunkDurationSafeAsync(chunkPath, ke - ks, ct)
                        : 0.0;

                    var done = Interlocked.Increment(ref completedChunks);
                    progress?.Report(new RenderProgress(
                        $"Đang tách đoạn giữ lại ({done}/{keepSegments.Count}) nguyên bản Lossless...",
                        12.0 + 58.0 * done / keepSegments.Count));
                });

            // Lọc các mảnh thực sự có dữ liệu âm thanh
            var validChunks = new List<(int OriginalKeepIdx, string FilePath, double KeepStart, double KeepEnd, double ActualDur)>();
            for (var i = 0; i < keepSegments.Count; i++)
            {
                if (actualChunkDurations[i] > 0.005 && File.Exists(chunkFiles[i]) && new FileInfo(chunkFiles[i]).Length > 0)
                {
                    validChunks.Add((i, chunkFiles[i], keepSegments[i].Start, keepSegments[i].End, actualChunkDurations[i]));
                }
            }

            if (validChunks.Count == 0)
                throw new InvalidOperationException("Không trích xuất được dữ liệu âm thanh hợp lệ từ tệp gốc.");

            // Bước 3: Ghép toàn bộ mảnh giữ lại thành 1 file MP3 duy nhất với -c:a copy + cập nhật bảng chỉ mục thời gian Xing chuẩn xác
            progress?.Report(new RenderProgress("Đang nối thành 1 tệp âm thanh duy nhất (giữ 100% chất lượng gốc)...", 74));
            var concatListPath = Path.Combine(tempDir, "keep_concat.ffconcat");
            var sbConcat = new StringBuilder("ffconcat version 1.0\n");
            foreach (var vc in validChunks)
            {
                var normPath = vc.FilePath.Replace('\\', '/').Replace("'", "'\\''");
                sbConcat.Append("file '").Append(normPath).Append("'\n");
            }
            await File.WriteAllTextAsync(concatListPath, sbConcat.ToString(), new UTF8Encoding(false), cancellationToken);

            var tempJoinedAudio = Path.Combine(tempDir, "joined_output" + ext);
            var joinArgs = new List<string>
            {
                "-nostdin", "-y", "-hide_banner", "-loglevel", "error",
                "-safe", "0", "-f", "concat", "-i", concatListPath,
                "-i", fullInAudio,
                "-map", "0:a:0", "-map_metadata", "1",
                "-vn", "-sn", "-dn",
                "-c:a", "copy"
            };
            if (isMp3)
                joinArgs.AddRange(["-write_xing", "1"]);
            joinArgs.Add(tempJoinedAudio);

            await ProcessRunner.RunAsync(tools.Ffmpeg, joinArgs, null, cancellationToken, tempDir);
            var finalDuration = await _probe.GetDurationSecondsAsync(tempJoinedAudio, cancellationToken);

            // Bước 4: Ánh xạ mốc thời gian từng câu .SRT giữ lại theo ĐÚNG thời lượng gói khung thực tế của từng đoạn MP3
            // => Tuyệt đối 0ms sai số tích lũy dù xóa 1 ID hay 500 ID trên file MP3 dài nhiều tiếng!
            progress?.Report(new RenderProgress("Đang đồng bộ lại mốc thời gian .SRT khớp 100% với tệp MP3 mới...", 90));
            var chunkOutStartOffsets = new double[validChunks.Count];
            var runningOutSec = 0.0;
            for (var i = 0; i < validChunks.Count; i++)
            {
                chunkOutStartOffsets[i] = runningOutSec;
                runningOutSec += validChunks[i].ActualDur;
            }

            var remappedCues = new List<SubtitleCue>(indexed.Length - deletedCount);
            foreach (var item in indexed)
            {
                if (item.IsDeleted) continue;

                var oldStart = item.Cue.Start.TotalSeconds;
                var oldEnd = item.Cue.End.TotalSeconds;
                var oldMid = (oldStart + oldEnd) * 0.5;

                // Tìm phân đoạn Keep chứa câu phụ đề này
                var bestChunkIdx = -1;
                var bestDist = double.MaxValue;
                for (var c = 0; c < validChunks.Count; c++)
                {
                    var vc = validChunks[c];
                    if (oldMid >= vc.KeepStart - 0.05 && oldMid <= vc.KeepEnd + 0.05)
                    {
                        bestChunkIdx = c;
                        break;
                    }
                    var dist = oldMid < vc.KeepStart ? vc.KeepStart - oldMid : oldMid - vc.KeepEnd;
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestChunkIdx = c;
                    }
                }

                if (bestChunkIdx < 0) continue;

                var targetChunk = validChunks[bestChunkIdx];
                var outBase = chunkOutStartOffsets[bestChunkIdx];
                var relStart = Math.Max(0.0, oldStart - targetChunk.KeepStart);
                var relEnd = Math.Min(targetChunk.ActualDur, Math.Max(relStart + 0.05, oldEnd - targetChunk.KeepStart));

                var newStart = Math.Clamp(outBase + relStart, 0.0, finalDuration);
                var newEnd = Math.Clamp(outBase + relEnd, Math.Min(finalDuration, newStart + 0.04), finalDuration);
                if (newEnd <= newStart) continue;

                remappedCues.Add(new SubtitleCue(
                    TimeSpan.FromSeconds(newStart),
                    TimeSpan.FromSeconds(newEnd),
                    item.Cue.Text,
                    remappedCues.Count + 1));
            }

            // Ghi ra đĩa an toàn
            if (File.Exists(fullOutAudio))
            {
                try { File.SetAttributes(fullOutAudio, FileAttributes.Normal); } catch { }
                File.Delete(fullOutAudio);
            }
            File.Move(tempJoinedAudio, fullOutAudio);
            await SubtitleComposer.WriteSrtAsync(options.OutputSrtPath, remappedCues, cancellationToken);

            progress?.Report(new RenderProgress(
                $"Hoàn tất xóa {deletedCount} vị trí! Còn lại {remappedCues.Count} câu ({TimeSpan.FromSeconds(finalDuration):hh\\:mm\\:ss}).",
                100));

            return new Mp3SrtEditResult(
                fullOutAudio,
                Path.GetFullPath(options.OutputSrtPath),
                remappedCues,
                totalDuration,
                finalDuration,
                deletedCount,
                validChunks.Count);
        }
        finally
        {
            RenderEngine.DeleteDirectorySafe(tempDir);
        }
    }

    private static List<(double Start, double End)> BuildNaturalCutIntervals(
        (SubtitleCue Cue, bool IsDeleted)[] sortedCues,
        double totalDuration)
    {
        var cuts = new List<(double Start, double End)>();
        var n = sortedCues.Length;
        var i = 0;

        while (i < n)
        {
            if (!sortedCues[i].IsDeleted)
            {
                i++;
                continue;
            }

            // Gom các câu bị đánh dấu xóa liên tiếp thành 1 khối cắt liền mạch [runStart .. runEnd]
            var runStart = i;
            var runEnd = i;
            while (runEnd + 1 < n && sortedCues[runEnd + 1].IsDeleted)
                runEnd++;

            var prevKeptEnd = runStart > 0 ? sortedCues[runStart - 1].Cue.End.TotalSeconds : 0.0;
            var nextKeptStart = runEnd + 1 < n ? sortedCues[runEnd + 1].Cue.Start.TotalSeconds : totalDuration;

            var firstDelStart = Math.Clamp(sortedCues[runStart].Cue.Start.TotalSeconds, prevKeptEnd, totalDuration);
            var lastDelEnd = Math.Clamp(sortedCues[runEnd].Cue.End.TotalSeconds, firstDelStart, Math.Max(firstDelStart, nextKeptStart));

            double cutStart;
            double cutEnd;

            if (runStart == 0 && runEnd == n - 1)
            {
                cutStart = 0;
                cutEnd = totalDuration;
            }
            else if (runStart == 0)
            {
                // Xóa câu mở đầu: cắt sạch từ 0s (nếu khoảng lặng đầu < 0.8s) và giữ lại 140ms nhịp vào êm trước câu đầu tiên còn lại
                cutStart = firstDelStart <= 0.80 ? 0.0 : firstDelStart - Math.Min(0.05, firstDelStart * 0.4);
                var gapAfter = Math.Max(0, nextKeptStart - lastDelEnd);
                cutEnd = nextKeptStart - Math.Min(0.14, gapAfter * 0.5);
                cutEnd = Math.Clamp(cutEnd, lastDelEnd, nextKeptStart);
            }
            else if (runEnd == n - 1)
            {
                // Xóa câu kết thúc: giữ lại ~160ms đuôi tự nhiên sau câu áp chót rồi cắt hết phần dư cuối file
                var gapBefore = Math.Max(0, firstDelStart - prevKeptEnd);
                cutStart = prevKeptEnd + Math.Min(0.16, gapBefore * 0.55);
                cutStart = Math.Clamp(cutStart, prevKeptEnd, firstDelStart);
                cutEnd = totalDuration;
            }
            else
            {
                // Xóa ở giữa file: loại bỏ 100% câu xóa + khoảng lặng thừa để không bị gấp đôi khoảng lặng,
                // giữ lại một nhịp nghỉ tự nhiên (~160–240ms) giữa câu trước và câu sau.
                var gapBefore = Math.Max(0, firstDelStart - prevKeptEnd);
                var gapAfter = Math.Max(0, nextKeptStart - lastDelEnd);

                var leadCut = Math.Min(0.045, gapBefore * 0.40);
                cutStart = Math.Clamp(firstDelStart - leadCut, prevKeptEnd, firstDelStart);

                var leftKeptPause = cutStart - prevKeptEnd;
                var targetTotalPause = Math.Clamp((gapBefore + gapAfter) * 0.50, 0.16, 0.26);
                var desiredRightPause = Math.Clamp(targetTotalPause - leftKeptPause, 0.02, gapAfter);
                cutEnd = Math.Clamp(nextKeptStart - desiredRightPause, lastDelEnd, nextKeptStart);
            }

            if (cutEnd > cutStart + 0.005)
            {
                if (cuts.Count > 0 && cutStart <= cuts[^1].End + 0.01)
                    cuts[^1] = (cuts[^1].Start, Math.Max(cuts[^1].End, cutEnd));
                else
                    cuts.Add((cutStart, cutEnd));
            }

            i = runEnd + 1;
        }

        return cuts;
    }

    private static List<(double Start, double End)> BuildComplementKeepSegments(
        IReadOnlyList<(double Start, double End)> cuts,
        double totalDuration)
    {
        var keeps = new List<(double Start, double End)>();
        var cursor = 0.0;

        foreach (var (cs, ce) in cuts.OrderBy(x => x.Start))
        {
            var clampedStart = Math.Clamp(cs, 0.0, totalDuration);
            var clampedEnd = Math.Clamp(ce, clampedStart, totalDuration);
            if (clampedStart - cursor >= 0.025)
                keeps.Add((cursor, clampedStart));
            cursor = Math.Max(cursor, clampedEnd);
        }

        if (totalDuration - cursor >= 0.025)
            keeps.Add((cursor, totalDuration));

        return keeps;
    }

    private async Task<double> TryGetChunkDurationSafeAsync(string chunkPath, double fallbackSec, CancellationToken ct)
    {
        try
        {
            return await _probe.GetDurationSecondsAsync(chunkPath, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Math.Max(0, fallbackSec);
        }
    }

    [GeneratedRegex(@"[,;\s|]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenSplitRegex();
}
