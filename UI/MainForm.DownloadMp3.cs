using System.Drawing;
using System.Reflection;
using System.Text;
using LangKinhHuKhong.Editer.Core;

namespace LangKinhHuKhong.Editer.UI;

public sealed partial class MainForm
{
    private sealed class DownloadQueueRow
    {
        public required string Url { get; init; }
        public DownloadMediaKind Kind { get; set; }
        public string SourcePlatform { get; set; } = "Web";
        public string DisplayTitle { get; set; } = "";
        public string? DurationText { get; set; }
        public DownloadItemState State { get; set; } = DownloadItemState.Queued;
        public double Percent { get; set; }
        public string SpeedAndEta { get; set; } = "";
        public string StatusText { get; set; } = "⏳ Chờ tải";
        public List<string> SavedFiles { get; set; } = [];
        public string? ErrorDetail { get; set; }
    }

    private readonly TextBox _dlUrlsBox = NewTextBox();
    private readonly TextBox _dlOutputFolderBox = NewTextBox();
    private readonly ComboBox _dlFormatCombo = NewCombo();
    private readonly ComboBox _dlConcurrencyCombo = NewCombo();
    private readonly CheckBox _dlAllowPlaylistChk = new();
    private readonly Label _dlEngineStatusLabel = NewLabel("Đang kiểm tra yt-dlp.exe...", 9f, Muted);
    private readonly Label _dlSummaryLabel = NewLabel("Chưa có link nào trong hàng đợi.", 9.5f, Muted, true);
    private readonly DataGridView _dlGrid = new();

    private readonly StudioButton _dlStartBtn = NewButton("🚀  BẮT ĐẦU TẢI NGAY", true);
    private readonly StudioButton _dlRetryFailedBtn = NewButton("🔄  THỬ LẠI LỖI", false);
    private readonly StudioButton _dlRemoveRowsBtn = NewButton("🗑  XÓA DÒNG CHỌN", false);
    private readonly StudioButton _dlClearDoneBtn = NewButton("🧹  DỌN MỤC XONG", false);
    private readonly StudioButton _dlPushToCreateSrtBtn = NewButton("📝  SANG CREATE .SRT", false);
    private readonly StudioButton _dlPushToEditMp3Btn = NewButton("✂️  SANG EDIT MP3+.SRT", false);
    private readonly StudioButton _dlPushToRenderBtn = NewButton("➕  SANG RENDER VIDEO", false);
    private readonly StudioButton _dlOpenFolderBtn = NewButton("📂  MỞ THƯ MỤC", false);

    private readonly List<DownloadQueueRow> _dlQueue = [];

    private Panel CreateDownloadMp3Screen()
    {
        var screen = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Background,
            Padding = new Padding(18, 14, 18, 18)
        };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            BackColor = Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 272));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // ================= CARD 01: DÁN NHIỀU LINK ĐA NGUỒN & THIẾT LẬP CHẾ ĐỘ TẢI =================
        var topCard = NewCard();
        topCard.BorderColor = Color.FromArgb(45, 85, 155);
        var topTable = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1 };
        topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 108));
        topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
        topTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));

        var headerRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        headerRow.Controls.Add(NewLabel("01  IMPORT NHIỀU LINK BẤT KỲ NGUỒN NÀO (TẢI MP3 CHUẨN TỐI ĐA & VIDEO MP4 TỐI ĐA)", 11f, Color.FromArgb(96, 165, 250), true), 0, 0);
        _dlEngineStatusLabel.TextAlign = ContentAlignment.MiddleRight;
        headerRow.Controls.Add(_dlEngineStatusLabel, 1, 0);
        topTable.Controls.Add(headerRow, 0, 0);

        // Khu vực dán nhiều link cùng lúc + các nút thao tác nhanh
        var urlArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        urlArea.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        urlArea.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 195));

        _dlUrlsBox.Dock = DockStyle.Fill;
        _dlUrlsBox.Multiline = true;
        _dlUrlsBox.ScrollBars = ScrollBars.Vertical;
        _dlUrlsBox.Font = new Font("Consolas", 9.75F, FontStyle.Regular);
        _dlUrlsBox.PlaceholderText =
            "Dán 1 hoặc nhiều link (mỗi dòng 1 link hoặc cách nhau bởi khoảng trắng) từ BẤT KỲ nguồn nào:\r\n" +
            "• YouTube, YouTube Music, TikTok, Douyin, Bilibili, SoundCloud, Facebook, Instagram, X/Twitter, Vimeo, ZingMP3, link trực tiếp...\r\n" +
            "• Chọn định dạng bên dưới (MP3 320kbps chuẩn tối đa hoặc Video MP4 chất lượng tối đa) rồi bấm THÊM VÀO HÀNG ĐỢI hoặc BẮT ĐẦU TẢI NGAY.";
        urlArea.Controls.Add(_dlUrlsBox, 0, 0);

        var sideUrlBtns = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(10, 0, 0, 0) };
        sideUrlBtns.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3f));
        sideUrlBtns.RowStyles.Add(new RowStyle(SizeType.Percent, 33.3f));
        sideUrlBtns.RowStyles.Add(new RowStyle(SizeType.Percent, 33.4f));

        var pasteBtn = NewButton("📋 DÁN CLIPBOARD", false);
        pasteBtn.Dock = DockStyle.Fill;
        pasteBtn.Margin = new Padding(0, 1, 0, 3);
        pasteBtn.Click += (_, _) => PasteClipboardToDownloadUrls();

        var importTxtBtn = NewButton("📂 IMPORT FILE .TXT", false);
        importTxtBtn.Dock = DockStyle.Fill;
        importTxtBtn.Margin = new Padding(0, 1, 0, 3);
        importTxtBtn.Click += (_, _) => ImportUrlsFromTextFile();

        var enqueueBtn = NewButton("➕ THÊM HÀNG ĐỢI", true);
        enqueueBtn.Dock = DockStyle.Fill;
        enqueueBtn.Margin = new Padding(0, 1, 0, 2);
        enqueueBtn.Click += (_, _) => EnqueueUrlsFromInputBox(showEmptyWarning: true);

        sideUrlBtns.Controls.Add(pasteBtn, 0, 0);
        sideUrlBtns.Controls.Add(importTxtBtn, 0, 1);
        sideUrlBtns.Controls.Add(enqueueBtn, 0, 2);
        urlArea.Controls.Add(sideUrlBtns, 1, 0);
        topTable.Controls.Add(urlArea, 0, 1);

        // Hàng cấu hình Loại Tải (MP3 / MP4) & Chế độ Luồng (Tối đa 2 luồng / Tuần tự 1 luồng)
        var optionsRow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = new Padding(0, 7, 0, 0) };
        optionsRow.Controls.Add(NewInlineLabel("Loại tệp cần tải:", leftMargin: 0));
        _dlFormatCombo.Items.AddRange([
            "🎵 MP3 Chuẩn Tối Đa (320kbps / Best Audio)",
            "🎬 Video MP4 Chất Lượng Tối Đa (4K/2K/1080p)",
            "🎵+🎬 Tải cả 2 bản (MP3 Tối Đa + Video MP4)",
            "🧠 Tự nhận diện từ Link (Audio ➔ MP3, Video ➔ MP4)"
        ]);
        _dlFormatCombo.SelectedIndex = 0;
        _dlFormatCombo.Width = 315;
        optionsRow.Controls.Add(_dlFormatCombo);

        optionsRow.Controls.Add(NewInlineLabel("Chế độ luồng tải:", leftMargin: 18));
        _dlConcurrencyCombo.Items.AddRange([
            "⚡ Đa luồng tối đa (2 luồng song song)",
            "⏩ Tuần tự từng link (1 luồng lần lượt)"
        ]);
        _dlConcurrencyCombo.SelectedIndex = 0;
        _dlConcurrencyCombo.Width = 245;
        optionsRow.Controls.Add(_dlConcurrencyCombo);

        _dlAllowPlaylistChk.Text = "Cho phép tải cả Playlist";
        _dlAllowPlaylistChk.AutoSize = true;
        _dlAllowPlaylistChk.ForeColor = Foreground;
        _dlAllowPlaylistChk.Margin = new Padding(18, 7, 0, 0);
        optionsRow.Controls.Add(_dlAllowPlaylistChk);
        topTable.Controls.Add(optionsRow, 0, 2);

        // Hàng chọn thư mục lưu tệp tải về
        var folderRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 145));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185));
        folderRow.Controls.Add(NewLabel("Thư mục lưu tải về:", 10f, Muted), 0, 0);
        _dlOutputFolderBox.Dock = DockStyle.Fill;
        folderRow.Controls.Add(_dlOutputFolderBox, 1, 0);

        var browseOutBtn = NewButton("ĐỔI THƯ MỤC LƯU...", false);
        browseOutBtn.Dock = DockStyle.Fill;
        browseOutBtn.Margin = new Padding(10, 0, 0, 4);
        browseOutBtn.Click += (_, _) => ChooseDownloadOutputFolder();
        folderRow.Controls.Add(browseOutBtn, 2, 0);
        topTable.Controls.Add(folderRow, 0, 3);

        topCard.Controls.Add(topTable);
        layout.Controls.Add(topCard, 0, 0);

        // ================= CARD 02: BẢNG HÀNG ĐỢI & TRẠNG THÁI NHẬN DIỆN MP3 / MP4 =================
        var bottomCard = NewCard();
        var bottomTable = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        bottomTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        bottomTable.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        bottomTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

        var qHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        qHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 44));
        qHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 56));
        qHeader.Controls.Add(NewLabel("02  HÀNG ĐỢI TẢI & TRẠNG THÁI (NHẤP CỘT 'LOẠI TẢI' ĐỂ ĐỔI NHANH MP3 ⇄ MP4 KHI ĐANG CHỜ)", 10.5f, Foreground, true), 0, 0);
        _dlSummaryLabel.TextAlign = ContentAlignment.MiddleRight;
        qHeader.Controls.Add(_dlSummaryLabel, 1, 0);
        bottomTable.Controls.Add(qHeader, 0, 0);

        ConfigureDownloadGrid();
        bottomTable.Controls.Add(_dlGrid, 0, 1);

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), WrapContents = false };
        _dlStartBtn.Width = 205;
        _dlStartBtn.Height = 40;
        _dlRetryFailedBtn.Width = 140;
        _dlRetryFailedBtn.Height = 40;
        _dlRemoveRowsBtn.Width = 145;
        _dlRemoveRowsBtn.Height = 40;
        _dlClearDoneBtn.Width = 145;
        _dlClearDoneBtn.Height = 40;
        _dlPushToCreateSrtBtn.Width = 165;
        _dlPushToCreateSrtBtn.Height = 40;
        _dlPushToEditMp3Btn.Width = 175;
        _dlPushToEditMp3Btn.Height = 40;
        _dlPushToRenderBtn.Width = 175;
        _dlPushToRenderBtn.Height = 40;
        _dlOpenFolderBtn.Width = 135;
        _dlOpenFolderBtn.Height = 40;

        _dlStartBtn.Click += async (_, _) => await StartDownloadQueueAsync();
        _dlRetryFailedBtn.Click += async (_, _) => await RetryFailedDownloadsAsync();
        _dlRemoveRowsBtn.Click += (_, _) => RemoveSelectedDownloadRows();
        _dlClearDoneBtn.Click += (_, _) => ClearCompletedDownloadRows();
        _dlPushToCreateSrtBtn.Click += (_, _) => PushDownloadedMp3ToCreateSrt();
        _dlPushToEditMp3Btn.Click += (_, _) => PushDownloadedMp3ToEditScreen();
        _dlPushToRenderBtn.Click += (_, _) => PushDownloadedMediaToRenderScreen();
        _dlOpenFolderBtn.Click += (_, _) => OpenDownloadFolder();

        actionRow.Controls.AddRange([
            _dlStartBtn, _dlRetryFailedBtn, _dlRemoveRowsBtn, _dlClearDoneBtn,
            _dlPushToCreateSrtBtn, _dlPushToEditMp3Btn, _dlPushToRenderBtn, _dlOpenFolderBtn
        ]);
        bottomTable.Controls.Add(actionRow, 0, 2);

        bottomCard.Controls.Add(bottomTable);
        layout.Controls.Add(bottomCard, 0, 1);

        screen.Controls.Add(layout);
        EnableDownloadScreenDragDrop(screen);

        _editableControls.AddRange([
            _dlUrlsBox, pasteBtn, importTxtBtn, enqueueBtn, _dlFormatCombo, _dlConcurrencyCombo,
            _dlAllowPlaylistChk, _dlOutputFolderBox, browseOutBtn,
            _dlStartBtn, _dlRetryFailedBtn, _dlRemoveRowsBtn, _dlClearDoneBtn,
            _dlPushToCreateSrtBtn, _dlPushToEditMp3Btn, _dlPushToRenderBtn
        ]);

        return screen;
    }

    private async void InitializeDownloadScreenDefaults()
    {
        var baseOut = string.IsNullOrWhiteSpace(_folderPath.Text)
            ? PickBestDefaultOutputFolder()
            : _folderPath.Text.Trim();
        _dlOutputFolderBox.Text = Path.Combine(baseOut, "Downloads");

        var ytDlp = FfmpegLocator.TryFindYtDlp();
        if (ytDlp is null)
        {
            _dlEngineStatusLabel.Text = "⚠ Chưa tìm thấy yt-dlp.exe trong thư mục Runtime";
            _dlEngineStatusLabel.ForeColor = AccentWarning;
            return;
        }

        try
        {
            var tools = FfmpegLocator.Find();
            var ver = await new MediaDownloader(tools, ytDlp).GetVersionAsync();
            _dlEngineStatusLabel.Text = $"● yt-dlp v{ver} sẵn sàng  •  Hỗ trợ 1.800+ nguồn Web";
            _dlEngineStatusLabel.ForeColor = AccentSuccess;
        }
        catch
        {
            _dlEngineStatusLabel.Text = "● yt-dlp.exe sẵn sàng trong Runtime";
            _dlEngineStatusLabel.ForeColor = AccentSuccess;
        }
    }

    private void ConfigureDownloadGrid()
    {
        typeof(DataGridView).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(_dlGrid, true, null);

        _dlGrid.Dock = DockStyle.Fill;
        _dlGrid.VirtualMode = true;
        _dlGrid.AllowUserToAddRows = false;
        _dlGrid.AllowUserToDeleteRows = false;
        _dlGrid.AllowUserToResizeRows = false;
        _dlGrid.RowHeadersVisible = false;
        _dlGrid.MultiSelect = true;
        _dlGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _dlGrid.BackgroundColor = InputColor;
        _dlGrid.GridColor = Color.FromArgb(33, 45, 63);
        _dlGrid.BorderStyle = BorderStyle.FixedSingle;
        _dlGrid.EnableHeadersVisualStyles = false;
        _dlGrid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        _dlGrid.ColumnHeadersHeight = 36;
        _dlGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _dlGrid.RowTemplate.Height = 34;

        _dlGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(26, 36, 52),
            ForeColor = Color.FromArgb(226, 232, 240),
            SelectionBackColor = Color.FromArgb(26, 36, 52),
            SelectionForeColor = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(6, 0, 6, 0)
        };

        _dlGrid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = InputColor,
            ForeColor = Foreground,
            SelectionBackColor = Color.FromArgb(30, 64, 125),
            SelectionForeColor = Color.White,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Regular),
            Padding = new Padding(6, 0, 6, 0)
        };

        var colIdx = new DataGridViewTextBoxColumn
        {
            Name = "Index",
            HeaderText = "STT",
            Width = 58,
            ReadOnly = true
        };
        colIdx.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        colIdx.DefaultCellStyle = new DataGridViewCellStyle(_dlGrid.DefaultCellStyle)
        {
            Alignment = DataGridViewContentAlignment.MiddleCenter,
            ForeColor = Muted
        };

        var colKind = new DataGridViewTextBoxColumn
        {
            Name = "Kind",
            HeaderText = "Loại tải (MP3/MP4)",
            Width = 152,
            ReadOnly = true
        };
        colKind.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        colKind.DefaultCellStyle = new DataGridViewCellStyle(_dlGrid.DefaultCellStyle)
        {
            Alignment = DataGridViewContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9.25F, FontStyle.Bold)
        };

        var colPlatform = new DataGridViewTextBoxColumn
        {
            Name = "Platform",
            HeaderText = "Nguồn",
            Width = 112,
            ReadOnly = true
        };
        colPlatform.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        colPlatform.DefaultCellStyle = new DataGridViewCellStyle(_dlGrid.DefaultCellStyle)
        {
            Alignment = DataGridViewContentAlignment.MiddleCenter
        };

        var colTitle = new DataGridViewTextBoxColumn
        {
            Name = "Title",
            HeaderText = "Tiêu đề / Đường dẫn Link",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            ReadOnly = true
        };

        var colProgress = new DataGridViewTextBoxColumn
        {
            Name = "Progress",
            HeaderText = "Tiến độ & Tốc độ",
            Width = 185,
            ReadOnly = true,
            DefaultCellStyle = new DataGridViewCellStyle(_dlGrid.DefaultCellStyle)
            {
                Font = new Font("Consolas", 9.25F, FontStyle.Regular),
                Alignment = DataGridViewContentAlignment.MiddleCenter
            }
        };
        colProgress.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

        var colStatus = new DataGridViewTextBoxColumn
        {
            Name = "Status",
            HeaderText = "Trạng thái",
            Width = 245,
            ReadOnly = true
        };

        _dlGrid.Columns.AddRange(colIdx, colKind, colPlatform, colTitle, colProgress, colStatus);

        _dlGrid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _dlQueue.Count) return;
            var row = _dlQueue[e.RowIndex];

            e.Value = e.ColumnIndex switch
            {
                0 => $"#{e.RowIndex + 1}",
                1 => row.Kind == DownloadMediaKind.Mp3MaxQuality ? "🎵 MP3 (320kbps)" : "🎬 MP4 (Video Max)",
                2 => row.SourcePlatform,
                3 => BuildDownloadRowTitleDisplay(row),
                4 => BuildDownloadRowProgressDisplay(row),
                5 => row.StatusText,
                _ => null
            };
        };

        _dlGrid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _dlQueue.Count || e.CellStyle is null) return;
            var row = _dlQueue[e.RowIndex];

            if (e.ColumnIndex == 1)
            {
                // Hiển thị nhận diện trực quan rõ ràng giữa tải MP3 và tải MP4
                if (row.Kind == DownloadMediaKind.Mp3MaxQuality)
                {
                    e.CellStyle.ForeColor = Color.FromArgb(52, 211, 153);
                    e.CellStyle.BackColor = Color.FromArgb(16, 42, 37);
                }
                else
                {
                    e.CellStyle.ForeColor = Color.FromArgb(96, 165, 250);
                    e.CellStyle.BackColor = Color.FromArgb(18, 36, 62);
                }
            }
            else if (e.ColumnIndex == 5)
            {
                e.CellStyle.ForeColor = row.State switch
                {
                    DownloadItemState.Completed => AccentSuccess,
                    DownloadItemState.Failed => Color.FromArgb(248, 113, 113),
                    DownloadItemState.Downloading or DownloadItemState.PostProcessing or DownloadItemState.Probing => Color.FromArgb(96, 165, 250),
                    DownloadItemState.Canceled => AccentWarning,
                    _ => Muted
                };
            }
        };

        // Nhấp vào cột "Loại tải (MP3/MP4)" khi dòng đang chờ => chuyển đổi nhanh giữa MP3 và MP4
        _dlGrid.CellClick += (_, e) =>
        {
            if (_rendering || e.RowIndex < 0 || e.RowIndex >= _dlQueue.Count || e.ColumnIndex != 1) return;
            var row = _dlQueue[e.RowIndex];
            if (row.State is DownloadItemState.Queued or DownloadItemState.Failed or DownloadItemState.Canceled)
            {
                row.Kind = row.Kind == DownloadMediaKind.Mp3MaxQuality
                    ? DownloadMediaKind.Mp4MaxQuality
                    : DownloadMediaKind.Mp3MaxQuality;
                _dlGrid.InvalidateRow(e.RowIndex);
                UpdateDownloadSummary();
            }
        };

        // Nhấp đúp vào dòng đã tải xong => mở trỏ thẳng tới file trong Windows Explorer
        _dlGrid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _dlQueue.Count) return;
            var row = _dlQueue[e.RowIndex];
            var firstFile = row.SavedFiles.FirstOrDefault(File.Exists);
            if (firstFile is not null)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{firstFile}\"",
                    UseShellExecute = true
                });
            }
        };

        _dlGrid.KeyDown += (_, e) =>
        {
            if (!_rendering && e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                RemoveSelectedDownloadRows();
            }
        };
    }

    private static string BuildDownloadRowTitleDisplay(DownloadQueueRow row)
    {
        if (string.IsNullOrWhiteSpace(row.DisplayTitle))
            return row.Url;
        return !string.IsNullOrWhiteSpace(row.DurationText)
            ? $"{row.DisplayTitle}  [{row.DurationText}]"
            : row.DisplayTitle;
    }

    private static string BuildDownloadRowProgressDisplay(DownloadQueueRow row)
    {
        return row.State switch
        {
            DownloadItemState.Queued => "0%",
            DownloadItemState.Completed => string.IsNullOrWhiteSpace(row.SpeedAndEta) ? "100%" : $"100% • {row.SpeedAndEta}",
            DownloadItemState.Failed => "—",
            DownloadItemState.Canceled => "Đã dừng",
            _ => string.IsNullOrWhiteSpace(row.SpeedAndEta)
                ? $"{row.Percent:0.0}%"
                : $"{row.Percent:0.0}% • {row.SpeedAndEta}"
        };
    }

    private void EnableDownloadScreenDragDrop(Control root)
    {
        root.AllowDrop = true;
        root.DragEnter += (_, e) =>
        {
            if (_rendering)
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true ||
                e.Data?.GetDataPresent(DataFormats.UnicodeText) == true ||
                e.Data?.GetDataPresent(DataFormats.Text) == true)
            {
                e.Effect = DragDropEffects.Copy;
            }
            else
            {
                e.Effect = DragDropEffects.None;
            }
        };
        root.DragDrop += (_, e) =>
        {
            if (_rendering) return;
            if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
            {
                foreach (var f in files.Where(f => File.Exists(f) && Path.GetExtension(f).Equals(".txt", StringComparison.OrdinalIgnoreCase)))
                {
                    try
                    {
                        var txt = File.ReadAllText(f, Encoding.UTF8);
                        AppendUrlsToDownloadBox(txt);
                    }
                    catch { }
                }
                EnqueueUrlsFromInputBox(showEmptyWarning: false);
            }
            else if (e.Data?.GetData(DataFormats.UnicodeText) is string droppedText && !string.IsNullOrWhiteSpace(droppedText))
            {
                AppendUrlsToDownloadBox(droppedText);
                EnqueueUrlsFromInputBox(showEmptyWarning: false);
            }
        };

        foreach (Control child in root.Controls)
        {
            if (child != _dlGrid && child != _dlUrlsBox)
                EnableDownloadScreenDragDrop(child);
        }
    }

    private void PasteClipboardToDownloadUrls()
    {
        try
        {
            if (Clipboard.ContainsText())
            {
                var clip = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(clip))
                {
                    AppendUrlsToDownloadBox(clip);
                    EnqueueUrlsFromInputBox(showEmptyWarning: false);
                }
            }
        }
        catch { }
    }

    private void ImportUrlsFromTextFile()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Chọn file .TXT chứa danh sách các link cần tải",
            Multiselect = false,
            Filter = "Tệp văn bản (*.txt)|*.txt|Tất cả tệp|*.*"
        };
        if (picker.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var content = File.ReadAllText(picker.FileName, Encoding.UTF8);
            AppendUrlsToDownloadBox(content);
            EnqueueUrlsFromInputBox(showEmptyWarning: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không đọc được file .TXT", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void AppendUrlsToDownloadBox(string newContent)
    {
        if (string.IsNullOrWhiteSpace(_dlUrlsBox.Text))
            _dlUrlsBox.Text = newContent.Trim();
        else
            _dlUrlsBox.AppendText(Environment.NewLine + newContent.Trim());
    }

    private int EnqueueUrlsFromInputBox(bool showEmptyWarning)
    {
        var urls = MediaDownloader.ExtractUrlsFromText(_dlUrlsBox.Text);
        if (urls.Count == 0)
        {
            if (showEmptyWarning)
            {
                MessageBox.Show(
                    this,
                    "Chưa tìm thấy đường dẫn hợp lệ (bắt đầu bằng http:// hoặc https://).\nHãy dán 1 hoặc nhiều link vào ô phía trên.",
                    "Chưa có link hợp lệ",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return 0;
        }

        var modeIdx = _dlFormatCombo.SelectedIndex;
        var added = 0;

        foreach (var url in urls)
        {
            var platform = MediaDownloader.DetectPlatformFromUrl(url);

            if (modeIdx == 2)
            {
                // Tải đồng thời cả MP3 tối đa + Video MP4 tối đa cho cùng 1 link
                AddSingleRowIfNotQueued(url, DownloadMediaKind.Mp3MaxQuality, platform, ref added);
                AddSingleRowIfNotQueued(url, DownloadMediaKind.Mp4MaxQuality, platform, ref added);
            }
            else if (modeIdx == 3)
            {
                // Tự động nhận diện từ Link
                var detectedKind = MediaDownloader.DetectPreferredKindFromUrl(url, DownloadMediaKind.Mp3MaxQuality);
                AddSingleRowIfNotQueued(url, detectedKind, platform, ref added);
            }
            else
            {
                var explicitKind = modeIdx == 1
                    ? DownloadMediaKind.Mp4MaxQuality
                    : DownloadMediaKind.Mp3MaxQuality;
                AddSingleRowIfNotQueued(url, explicitKind, platform, ref added);
            }
        }

        _dlUrlsBox.Clear();
        _dlGrid.RowCount = _dlQueue.Count;
        _dlGrid.Invalidate();
        UpdateDownloadSummary();
        _status.Text = $"Đã thêm {added} tác vụ vào hàng đợi tải về (Tổng hàng đợi: {_dlQueue.Count}).";
        return added;
    }

    private void AddSingleRowIfNotQueued(string url, DownloadMediaKind kind, string platform, ref int addedCount)
    {
        // Chặn trùng lặp nếu cùng URL + cùng Loại tải đang ở trạng thái Chờ tải
        var duplicateWaiting = _dlQueue.Any(r =>
            r.Kind == kind &&
            r.State == DownloadItemState.Queued &&
            string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase));
        if (duplicateWaiting) return;

        _dlQueue.Add(new DownloadQueueRow
        {
            Url = url,
            Kind = kind,
            SourcePlatform = platform,
            StatusText = kind == DownloadMediaKind.Mp3MaxQuality
                ? "⏳ Chờ tải MP3 chuẩn tối đa"
                : "⏳ Chờ tải Video MP4 tối đa"
        });
        addedCount++;
    }

    private void ChooseDownloadOutputFolder()
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "Chọn thư mục lưu các tệp MP3 / MP4 tải về",
            UseDescriptionForTitle = true,
            SelectedPath = Directory.Exists(_dlOutputFolderBox.Text)
                ? _dlOutputFolderBox.Text
                : _folderPath.Text
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _dlOutputFolderBox.Text = dialog.SelectedPath;
    }

    private async Task StartDownloadQueueAsync()
    {
        if (_rendering) return;

        // Nếu người dùng vừa dán link vào ô nhập và bấm thẳng "BẮT ĐẦU TẢI NGAY", tự động nạp vào hàng đợi luôn
        if (!string.IsNullOrWhiteSpace(_dlUrlsBox.Text))
            EnqueueUrlsFromInputBox(showEmptyWarning: false);

        var pendingIndices = new List<int>();
        for (var i = 0; i < _dlQueue.Count; i++)
        {
            if (_dlQueue[i].State == DownloadItemState.Queued)
                pendingIndices.Add(i);
        }

        if (pendingIndices.Count == 0)
        {
            MessageBox.Show(
                this,
                "Không có link nào đang ở trạng thái 'Chờ tải'.\nHãy dán link mới vào ô phía trên hoặc bấm '🔄 THỬ LẠI LỖI' nếu muốn tải lại các link bị lỗi.",
                "Hàng đợi trống",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        await ExecuteDownloadIndicesAsync(pendingIndices);
    }

    private async Task RetryFailedDownloadsAsync()
    {
        if (_rendering) return;

        var retryIndices = new List<int>();
        for (var i = 0; i < _dlQueue.Count; i++)
        {
            if (_dlQueue[i].State is DownloadItemState.Failed or DownloadItemState.Canceled)
            {
                _dlQueue[i].State = DownloadItemState.Queued;
                _dlQueue[i].Percent = 0;
                _dlQueue[i].SpeedAndEta = "";
                _dlQueue[i].StatusText = "⏳ Chờ tải lại";
                retryIndices.Add(i);
            }
        }

        _dlGrid.Invalidate();
        UpdateDownloadSummary();

        if (retryIndices.Count == 0)
        {
            MessageBox.Show(this, "Không có mục lỗi hoặc đã hủy nào cần tải lại.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        await ExecuteDownloadIndicesAsync(retryIndices);
    }

    private async Task ExecuteDownloadIndicesAsync(IReadOnlyList<int> queueIndices)
    {
        var outDir = _dlOutputFolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outDir))
        {
            outDir = Path.Combine(PickBestDefaultOutputFolder(), "Downloads");
            _dlOutputFolderBox.Text = outDir;
        }

        try
        {
            var ffmpegTools = FfmpegLocator.Find();
            var ytDlpPath = FfmpegLocator.FindYtDlp();
            var downloader = new MediaDownloader(ffmpegTools, ytDlpPath);

            var concurrency = _dlConcurrencyCombo.SelectedIndex == 1
                ? DownloadConcurrencyMode.SequentialSingleThread
                : DownloadConcurrencyMode.ParallelTwoThreads;
            var allowPlaylist = _dlAllowPlaylistChk.Checked;

            var requests = queueIndices
                .Select(qIdx => new DownloadRequestItem(qIdx, _dlQueue[qIdx].Url, _dlQueue[qIdx].Kind))
                .ToList();

            _cts = new CancellationTokenSource();
            SetBusy(true);
            _progress.Value = 0;
            _latestProgressValue = 0;
            _previousStage = "";

            var modeDesc = concurrency == DownloadConcurrencyMode.ParallelTwoThreads
                ? "Tối đa 2 luồng song song"
                : "Tuần tự 1 luồng";

            if (_autoHideToTray.Checked)
                HideToTray(showBalloon: true, $"Đang tải {requests.Count} link ({modeDesc}) ngầm dưới khay hệ thống...");

            void OnItemUpdate(DownloadItemUpdate upd)
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(() => ApplyDownloadUpdateOnUiThread(upd, queueIndices, modeDesc)); } catch { }
                }
                else
                {
                    ApplyDownloadUpdateOnUiThread(upd, queueIndices, modeDesc);
                }
            }

            await downloader.RunBatchAsync(requests, outDir, concurrency, allowPlaylist, OnItemUpdate, _cts.Token);

            if (!IsDisposed)
            {
                var okCount = queueIndices.Count(idx => _dlQueue[idx].State == DownloadItemState.Completed);
                var failCount = queueIndices.Count(idx => _dlQueue[idx].State == DownloadItemState.Failed);

                if (_isHiddenInTray)
                {
                    ShowTrayBalloon("Hoàn tất tải hàng đợi!", $"Thành công {okCount}/{queueIndices.Count} mục.", failCount > 0 ? ToolTipIcon.Warning : ToolTipIcon.Info);
                    RestoreFromTray();
                }

                UpdateDiskFreeBadge();
                UpdateDownloadSummary();
                _status.Text = $"Hoàn tất tải hàng đợi ({modeDesc}): Thành công {okCount}/{queueIndices.Count} mục" +
                               (failCount > 0 ? $", lỗi {failCount} mục." : ".");
                _latestStageText = _status.Text;
                _latestProgressValue = _progress.Maximum;
                _progress.Value = _progress.Maximum;
                UpdateTrayStatus(force: true);

                MessageBox.Show(
                    this,
                    $"Đã xử lý xong hàng đợi tải ({modeDesc}):\n\n" +
                    $"• Thành công: {okCount} / {queueIndices.Count} mục\n" +
                    (failCount > 0 ? $"• Thất bại: {failCount} mục (có thể bấm '🔄 THỬ LẠI LỖI')\n" : "") +
                    $"• Thư mục lưu:\n{outDir}\n\n" +
                    "Bạn có thể bấm các nút bên dưới để chuyển ngay tệp MP3/MP4 sang Create .SRT, Edit MP3+.SRT hoặc Render Video!",
                    "Tải về hoàn tất",
                    MessageBoxButtons.OK,
                    failCount > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
            }
        }
        catch (OperationCanceledException)
        {
            foreach (var idx in queueIndices)
            {
                if (_dlQueue[idx].State is DownloadItemState.Probing or DownloadItemState.Downloading or DownloadItemState.PostProcessing)
                {
                    _dlQueue[idx].State = DownloadItemState.Canceled;
                    _dlQueue[idx].StatusText = "⏹ Đã hủy bởi người dùng";
                }
            }
            _dlGrid.Invalidate();
            UpdateDownloadSummary();

            if (_isHiddenInTray && !_closeAfterCancel)
                RestoreFromTray();
            _status.Text = "Đã hủy hàng đợi tải về.";
            _latestStageText = _status.Text;
            UpdateTrayStatus(force: true);
        }
        catch (Exception ex)
        {
            if (_isHiddenInTray)
            {
                ShowTrayBalloon("Lỗi khởi chạy bộ tải", ex.Message, ToolTipIcon.Error);
                RestoreFromTray();
            }
            MessageBox.Show(this, ex.Message, "Không thể thực hiện tải về", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false);
            if (_closeAfterCancel && !IsDisposed)
            {
                _closeAfterCancel = false;
                Close();
            }
        }
    }

    private void ApplyDownloadUpdateOnUiThread(DownloadItemUpdate upd, IReadOnlyList<int> batchIndices, string modeDesc)
    {
        if (IsDisposed || upd.QueueIndex < 0 || upd.QueueIndex >= _dlQueue.Count) return;

        var row = _dlQueue[upd.QueueIndex];
        row.State = upd.State;
        row.Percent = upd.Percent;
        row.StatusText = upd.StatusText;
        if (!string.IsNullOrWhiteSpace(upd.SourcePlatform))
            row.SourcePlatform = upd.SourcePlatform;
        if (!string.IsNullOrWhiteSpace(upd.ResolvedTitle))
            row.DisplayTitle = upd.ResolvedTitle;
        if (!string.IsNullOrWhiteSpace(upd.DurationText))
            row.DurationText = upd.DurationText;
        if (upd.SpeedAndEta is not null)
            row.SpeedAndEta = upd.SpeedAndEta;
        if (upd.SavedFiles is { Count: > 0 })
            row.SavedFiles = upd.SavedFiles.ToList();
        if (upd.ErrorMessage is not null)
            row.ErrorDetail = upd.ErrorMessage;

        if (!_isHiddenInTray && upd.QueueIndex < _dlGrid.RowCount)
            _dlGrid.InvalidateRow(upd.QueueIndex);

        UpdateDownloadSummary();

        // Tính tổng % của cả đợt tải để cập nhật thanh ProgressBar & System Tray
        var sumPct = 0.0;
        var doneCount = 0;
        foreach (var idx in batchIndices)
        {
            var r = _dlQueue[idx];
            if (r.State is DownloadItemState.Completed or DownloadItemState.Failed or DownloadItemState.Canceled)
            {
                sumPct += 100.0;
                doneCount++;
            }
            else
            {
                sumPct += Math.Clamp(r.Percent, 0, 99.0);
            }
        }

        var overallPct = batchIndices.Count > 0 ? sumPct / batchIndices.Count : 0;
        var shortTitle = !string.IsNullOrWhiteSpace(row.DisplayTitle) ? row.DisplayTitle : row.SourcePlatform;
        HandleProgressUpdate(new RenderProgress(
            $"Tải ({modeDesc}) [{doneCount}/{batchIndices.Count}]: {shortTitle} — {row.StatusText}",
            overallPct));
    }

    private void UpdateDownloadSummary()
    {
        if (_dlQueue.Count == 0)
        {
            _dlSummaryLabel.Text = "Chưa có link nào trong hàng đợi.";
            _dlSummaryLabel.ForeColor = Muted;
            return;
        }

        var mp3Count = _dlQueue.Count(x => x.Kind == DownloadMediaKind.Mp3MaxQuality);
        var mp4Count = _dlQueue.Count(x => x.Kind == DownloadMediaKind.Mp4MaxQuality);
        var runningCount = _dlQueue.Count(x => x.State is DownloadItemState.Probing or DownloadItemState.Downloading or DownloadItemState.PostProcessing);
        var doneCount = _dlQueue.Count(x => x.State == DownloadItemState.Completed);
        var waitCount = _dlQueue.Count(x => x.State == DownloadItemState.Queued);
        var errCount = _dlQueue.Count(x => x.State == DownloadItemState.Failed);

        _dlSummaryLabel.Text =
            $"Tổng: {_dlQueue.Count} (🎵 {mp3Count} MP3 • 🎬 {mp4Count} MP4)   •   " +
            $"Đang chạy: {runningCount}   •   Xong: {doneCount}   •   Chờ: {waitCount}" +
            (errCount > 0 ? $"   •   Lỗi: {errCount}" : "");

        _dlSummaryLabel.ForeColor = errCount > 0
            ? AccentWarning
            : (doneCount == _dlQueue.Count ? AccentSuccess : Foreground);
    }

    private void RemoveSelectedDownloadRows()
    {
        if (_rendering || _dlGrid.SelectedRows.Count == 0) return;
        var indices = _dlGrid.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Index)
            .Where(i => i >= 0 && i < _dlQueue.Count)
            .OrderByDescending(i => i)
            .ToArray();

        foreach (var idx in indices)
            _dlQueue.RemoveAt(idx);

        _dlGrid.RowCount = _dlQueue.Count;
        _dlGrid.Invalidate();
        UpdateDownloadSummary();
    }

    private void ClearCompletedDownloadRows()
    {
        if (_rendering) return;
        _dlQueue.RemoveAll(r => r.State == DownloadItemState.Completed);
        _dlGrid.RowCount = _dlQueue.Count;
        _dlGrid.Invalidate();
        UpdateDownloadSummary();
    }

    private List<DownloadQueueRow> GetTargetCompletedDownloadRows()
    {
        var selected = _dlGrid.SelectedRows.Cast<DataGridViewRow>()
            .Select(r => r.Index)
            .Where(i => i >= 0 && i < _dlQueue.Count && _dlQueue[i].State == DownloadItemState.Completed)
            .OrderBy(i => i)
            .Select(i => _dlQueue[i])
            .ToList();

        return selected.Count > 0
            ? selected
            : _dlQueue.Where(r => r.State == DownloadItemState.Completed).ToList();
    }

    private void PushDownloadedMp3ToCreateSrt()
    {
        var files = GetTargetCompletedDownloadRows()
            .SelectMany(r => r.SavedFiles)
            .Where(File.Exists)
            .ToList();

        var best = files.FirstOrDefault(f => !SrtGenerator.IsVideoFile(f)) ?? files.FirstOrDefault();
        if (best is null)
        {
            MessageBox.Show(this, "Chưa có tệp MP3/Video nào tải hoàn tất để chuyển sang Create .SRT.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetStandaloneSrtInputFile(best);
        SwitchWorkspace(ActiveWorkspace.CreateSrt);
        _status.Text = $"Đã nạp {Path.GetFileName(best)} sang màn hình Create .SRT.";
    }

    private void PushDownloadedMp3ToEditScreen()
    {
        var mp3 = GetTargetCompletedDownloadRows()
            .SelectMany(r => r.SavedFiles)
            .FirstOrDefault(f => File.Exists(f) && !SrtGenerator.IsVideoFile(f));

        if (mp3 is null)
        {
            MessageBox.Show(this, "Chưa có tệp MP3 nào tải hoàn tất để chuyển sang Edit MP3 + .SRT.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SetEditMp3InputFile(mp3, autoLoadCompanionSrt: true);
        SwitchWorkspace(ActiveWorkspace.EditMp3Srt);
        _status.Text = $"Đã nạp {Path.GetFileName(mp3)} sang màn hình Edit MP3 + .SRT.";
    }

    private void PushDownloadedMediaToRenderScreen()
    {
        var files = GetTargetCompletedDownloadRows()
            .SelectMany(r => r.SavedFiles)
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            MessageBox.Show(this, "Chưa có tệp MP3 hoặc MP4 nào tải hoàn tất để đưa sang Render Video.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var videos = files.Where(SrtGenerator.IsVideoFile).ToList();
        var audios = files.Where(f => !SrtGenerator.IsVideoFile(f)).ToList();

        if (videos.Count > 0) AddFiles(videos, isVideo: true);
        if (audios.Count > 0) AddFiles(audios, isVideo: false);

        SwitchWorkspace(ActiveWorkspace.RenderVideo);
        _status.Text = $"Đã đưa {audios.Count} MP3 & {videos.Count} Video đã tải sang màn hình Render Video.";
    }

    private void OpenDownloadFolder()
    {
        var dir = _dlOutputFolderBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = dir,
            UseShellExecute = true
        });
    }
}
