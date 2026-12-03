using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using LangKinhHuKhong.Editer.UI;

namespace LangKinhHuKhong.Editer;

internal static class Program
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [STAThread]
    private static int Main(string[] args)
    {
        ConfigureRuntimeDirectory();
        if (args.Length >= 2 && string.Equals(args[0], "--generate-srt", StringComparison.OrdinalIgnoreCase))
        {
            var input = Path.GetFullPath(args[1]);
            var output = args.Length >= 3 ? Path.GetFullPath(args[2]) : Path.ChangeExtension(input, ".srt");
            var lang = args.Length >= 4 ? args[3] : "vi-VN";
            var tools = Core.FfmpegLocator.Find();
            var gen = new Core.SrtGenerator(tools);
            var res = gen.GenerateAsync(new Core.SrtGenerationOptions(input, output, Core.SrtGenerationMode.SpeechToTextAuto, lang), null, CancellationToken.None)
                .GetAwaiter().GetResult();
            return res.Cues.Count > 0 ? 0 : 1;
        }
        if (args.Length >= 6 && string.Equals(args[0], "--edit-mp3-srt", StringComparison.OrdinalIgnoreCase))
        {
            var inAudio = Path.GetFullPath(args[1]);
            var inSrt = Path.GetFullPath(args[2]);
            var idExpr = args[3];
            var outAudio = Path.GetFullPath(args[4]);
            var outSrt = Path.GetFullPath(args[5]);

            var cues = Core.SubtitleComposer.Parse(inSrt, sortByStartTime: false);
            var (targetIds, _) = Core.Mp3SrtEditor.ParseIdSelectionExpression(idExpr);
            var delIndices = new HashSet<int>();
            for (var i = 0; i < cues.Count; i++)
            {
                var cid = cues[i].OriginalId > 0 ? cues[i].OriginalId : i + 1;
                if (targetIds.Contains(cid))
                    delIndices.Add(i);
            }

            var tools = Core.FfmpegLocator.Find();
            var editor = new Core.Mp3SrtEditor(tools);
            var res = editor.ExecuteCutAndMergeAsync(
                    new Core.Mp3SrtEditOptions(inAudio, cues, delIndices, outAudio, outSrt),
                    null,
                    CancellationToken.None)
                .GetAwaiter().GetResult();
            return res.RemainingCues.Count > 0 ? 0 : 1;
        }
        if (args.Length >= 5 && string.Equals(args[0], "--download", StringComparison.OrdinalIgnoreCase))
        {
            var kind = args[1].Equals("mp4", StringComparison.OrdinalIgnoreCase)
                ? Core.DownloadMediaKind.Mp4MaxQuality
                : Core.DownloadMediaKind.Mp3MaxQuality;
            var concurrency = args[2] == "1"
                ? Core.DownloadConcurrencyMode.SequentialSingleThread
                : Core.DownloadConcurrencyMode.ParallelTwoThreads;
            var outDir = Path.GetFullPath(args[3]);
            var urls = args.Skip(4).SelectMany(Core.MediaDownloader.ExtractUrlsFromText).ToList();
            var tools = Core.FfmpegLocator.Find();
            var ytDlp = Core.FfmpegLocator.FindYtDlp();
            var downloader = new Core.MediaDownloader(tools, ytDlp);
            var okCount = 0;
            var reqs = urls.Select((u, idx) => new Core.DownloadRequestItem(idx, u, kind)).ToList();
            downloader.RunBatchAsync(reqs, outDir, concurrency, allowPlaylist: false, u =>
            {
                if (u.State == Core.DownloadItemState.Completed)
                    Interlocked.Increment(ref okCount);
            }, CancellationToken.None).GetAwaiter().GetResult();
            return okCount == reqs.Count && reqs.Count > 0 ? 0 : 1;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm());
        return 0;
    }

    private static void ConfigureRuntimeDirectory()
    {
        try
        {
            var legacyTemp = Path.Combine(Path.GetTempPath(), "LangKinhHuKhong.Editer");
            if (Directory.Exists(legacyTemp))
                Directory.Delete(legacyTemp, recursive: true);
        }
        catch { }

        var runtimeDir = Path.Combine(AppContext.BaseDirectory, "Runtime");
        try
        {
            Directory.CreateDirectory(runtimeDir);
            SetDllDirectory(runtimeDir);

            var runtimeBin = Path.Combine(runtimeDir, "bin");
            var currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            var additions = Directory.Exists(runtimeBin)
                ? $"{runtimeDir}{Path.PathSeparator}{runtimeBin}"
                : runtimeDir;
            Environment.SetEnvironmentVariable("PATH", $"{additions}{Path.PathSeparator}{currentPath}");
        }
        catch
        {
            // Không chặn khởi động nếu thư mục cài đặt ở chế độ chỉ đọc.
        }

        AssemblyLoadContext.Default.Resolving += (_, assemblyName) =>
        {
            if (string.IsNullOrWhiteSpace(assemblyName.Name)) return null;
            var candidate = Path.Combine(runtimeDir, assemblyName.Name + ".dll");
            return File.Exists(candidate)
                ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate)
                : null;
        };
    }
}
