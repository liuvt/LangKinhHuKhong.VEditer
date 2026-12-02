using System.Drawing;
using System.Globalization;
using System.Media;
using System.Reflection;
using System.Text;
using LangKinhHuKhong.Editer.Core;

namespace LangKinhHuKhong.Editer.UI;

public sealed partial class MainForm
{
    private readonly TextBox _editMp3InputPath = NewTextBox();
    private readonly TextBox _editSrtInputPath = NewTextBox();
    private readonly TextBox _editMp3OutputPath = NewTextBox();
    private readonly TextBox _editIdInputBox = NewTextBox();
    private readonly TextBox _editSearchBox = NewTextBox();
    private readonly CheckBox _editShowDeletedOnlyChk = new();
    private readonly Label _editSummaryLabel = NewLabel("Chưa nạp tệp MP3 + .SRT gốc.", 9.5f, Muted, true);
    private readonly DataGridView _editGrid = new();

    private readonly StudioButton _editRunCutMergeBtn = NewButton("✂️  XÓA ID ĐÃ CHỌN & XUẤT 1 FILE DUY NHẤT", true);
    private readonly StudioButton _editPreviewAudioBtn = NewButton("🔊  NGHE THỬ CÂU CHỌN", false);
    private readonly StudioButton _editStopAudioBtn = NewButton("⏹  DỪNG NGHE", false);
    private readonly StudioButton _editLoadResultBtn = NewButton("🔄  KIỂM TRA FILE VỪA XUẤT", false);
    private readonly StudioButton _editPushToRenderBtn = NewButton("➕  ĐƯA SANG RENDER VIDEO", false);
    private readonly StudioButton _editOpenOutputBtn = NewButton("📂  MỞ VỊ TRÍ FILE", false);

    private IReadOnlyList<SubtitleCue> _editSourceCues = [];
    private List<int> _editFilteredRowToCueIndex = [];
    private readonly HashSet<int> _editDeletedCueIndices = [];
    private double _editLoadedMp3DurationSec;
    private string? _lastEditedMp3Path;
    private string? _lastEditedSrtPath;
    private SoundPlayer? _editSoundPlayer;
    private string? _editTempPreviewWavPath;

    private Panel CreateEditMp3SrtScreen()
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
            RowCount = 3,
            BackColor = Background,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 182));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 142));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // ================= CARD 01: IMPORT MP3 & .SRT GỐC + NƠI LƯU =================
        var card1 = NewCard();
        card1.BorderColor = Color.FromArgb(45, 85, 155);
        var t1 = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 4, ColumnCount = 1 };
        t1.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        t1.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        t1.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        t1.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));

        var h1 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        h1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        h1.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        h1.Controls.Add(NewLabel("01  IMPORT FILE MP3 + .SRT GỐC (GIỮ NGUYÊN 100% CHẤT LƯỢNG MP3 GỐC)", 11f, Color.FromArgb(96, 165, 250), true), 0, 0);
        var h1Hint = NewLabel("Kéo thả cặp file .mp3 & .srt vào màn hình hoặc bấm nút chọn bên phải", 9f, Muted);
        h1Hint.TextAlign = ContentAlignment.MiddleRight;
        h1.Controls.Add(h1Hint, 1, 0);
        t1.Controls.Add(h1, 0, 0);

        // Row MP3 gốc
        var mp3Row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        mp3Row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        mp3Row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        mp3Row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        mp3Row.Controls.Add(NewLabel("Tệp MP3 gốc:", 10f, Muted), 0, 0);
        _editMp3InputPath.Dock = DockStyle.Fill;
        _editMp3InputPath.PlaceholderText = "Chọn hoặc kéo thả tệp .mp3 (hoặc .wav/.m4a/.flac) gốc cần cắt bỏ đoạn thừa...";
        _editMp3InputPath.Leave += (_, _) =>
        {
            var p = _editMp3InputPath.Text.Trim().Trim('"');
            if (File.Exists(p)) SetEditMp3InputFile(p, autoLoadCompanionSrt: string.IsNullOrWhiteSpace(_editSrtInputPath.Text));
        };
        mp3Row.Controls.Add(_editMp3InputPath, 1, 0);
        var pickMp3Btn = NewButton("CHỌN FILE MP3", true);
        pickMp3Btn.Dock = DockStyle.Fill;
        pickMp3Btn.Margin = new Padding(10, 0, 0, 4);
        pickMp3Btn.Click += (_, _) => ChooseEditMp3Input();
        mp3Row.Controls.Add(pickMp3Btn, 2, 0);
        t1.Controls.Add(mp3Row, 0, 1);

        // Row SRT gốc
        var srtRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        srtRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        srtRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        srtRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        srtRow.Controls.Add(NewLabel("Tệp .SRT gốc:", 10f, Muted), 0, 0);
        _editSrtInputPath.Dock = DockStyle.Fill;
        _editSrtInputPath.PlaceholderText = "Tự động nhận diện file .srt cùng tên hoặc bấm CHỌN FILE .SRT bên phải...";
        _editSrtInputPath.Leave += (_, _) =>
        {
            var p = _editSrtInputPath.Text.Trim().Trim('"');
            if (File.Exists(p)) SetEditSrtInputFile(p, autoLoadCompanionMp3: string.IsNullOrWhiteSpace(_editMp3InputPath.Text));
        };
        srtRow.Controls.Add(_editSrtInputPath, 1, 0);
        var pickSrtBtn = NewButton("CHỌN FILE .SRT", false);
        pickSrtBtn.Dock = DockStyle.Fill;
        pickSrtBtn.Margin = new Padding(10, 0, 0, 4);
        pickSrtBtn.Click += (_, _) => ChooseEditSrtInput();
        srtRow.Controls.Add(pickSrtBtn, 2, 0);
        t1.Controls.Add(srtRow, 0, 2);

        // Row Output
        var outRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175));
        outRow.Controls.Add(NewLabel("Tệp MP3+.SRT xuất ra:", 10f, Muted), 0, 0);
        _editMp3OutputPath.Dock = DockStyle.Fill;
        _editMp3OutputPath.PlaceholderText = "Tự động lưu thành <TênGốc>_edited.mp3 kèm <TênGốc>_edited.srt (không ghi đè file gốc)";
        outRow.Controls.Add(_editMp3OutputPath, 1, 0);
        var pickOutBtn = NewButton("ĐỔI NƠI LƯU...", false);
        pickOutBtn.Dock = DockStyle.Fill;
        pickOutBtn.Margin = new Padding(10, 0, 0, 4);
        pickOutBtn.Click += (_, _) => ChooseEditMp3Output();
        outRow.Controls.Add(pickOutBtn, 2, 0);
        t1.Controls.Add(outRow, 0, 3);

        card1.Controls.Add(t1);
        layout.Controls.Add(card1, 0, 0);

        // ================= CARD 02: IMPORT / NHẬP SỐ THỨ TỰ (ID) .SRT & TÌM KIẾM =================
        var card2 = NewCard();
        var t2 = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        t2.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        t2.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        t2.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));

        t2.Controls.Add(NewLabel("02  NHẬP / IMPORT SỐ THỨ TỰ (ID) .SRT HOẶC TÌM TỪ KHÓA ĐỂ ĐÁNH DẤU XÓA", 11f, Foreground, true), 0, 0);

        // Row nhập nhiều ID .SRT
        var idRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 160));
        idRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 215));
        idRow.Controls.Add(NewLabel("Nhập nhiều ID .SRT:", 10f, Color.FromArgb(248, 113, 113), true), 0, 0);
        _editIdInputBox.Dock = DockStyle.Fill;
        _editIdInputBox.PlaceholderText = "Nhập 1 hoặc nhiều số thứ tự .SRT cần xóa, ví dụ: 1, 4, 10-15, 28 (cách nhau bởi dấu phẩy, khoảng trắng)...";
        _editIdInputBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                ApplyIdSelectionToDelete(appendExisting: true, showPopupIfMissing: true);
            }
        };
        idRow.Controls.Add(_editIdInputBox, 1, 0);

        var importIdTxtBtn = NewButton("📂 IMPORT .TXT ID", false);
        importIdTxtBtn.Dock = DockStyle.Fill;
        importIdTxtBtn.Margin = new Padding(8, 0, 0, 4);
        importIdTxtBtn.Click += (_, _) => ImportIdsFromTextFile();
        idRow.Controls.Add(importIdTxtBtn, 2, 0);

        var markIdsBtn = NewButton("🎯 TÌM & ĐÁNH DẤU XÓA ID", true);
        markIdsBtn.Dock = DockStyle.Fill;
        markIdsBtn.Margin = new Padding(8, 0, 0, 4);
        markIdsBtn.Click += (_, _) => ApplyIdSelectionToDelete(appendExisting: true, showPopupIfMissing: true);
        idRow.Controls.Add(markIdsBtn, 3, 0);
        t2.Controls.Add(idRow, 0, 1);

        // Row tìm kiếm nội dung / mốc giờ
        var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1, Margin = Padding.Empty };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 196));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 205));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        searchRow.Controls.Add(NewLabel("Tìm vị trí cần xóa:", 10f, Muted), 0, 0);
        _editSearchBox.Dock = DockStyle.Fill;
        _editSearchBox.PlaceholderText = "Tìm theo câu chữ (có dấu/không dấu, ví dụ: quảng cáo, hẹn gặp lại) hoặc mốc giờ (00:05:)...";
        _editSearchBox.TextChanged += (_, _) => RefreshEditGridFilter();
        searchRow.Controls.Add(_editSearchBox, 1, 0);

        var clearSearchBtn = NewButton("✕ XÓA LỌC", false);
        clearSearchBtn.Dock = DockStyle.Fill;
        clearSearchBtn.Margin = new Padding(8, 0, 0, 4);
        clearSearchBtn.Click += (_, _) =>
        {
            _editSearchBox.Text = "";
            _editShowDeletedOnlyChk.Checked = false;
            RefreshEditGridFilter();
        };
        searchRow.Controls.Add(clearSearchBtn, 2, 0);

        var markFoundBtn = NewButton("☑ XÓA KẾT QUẢ ĐANG LỌC", false);
        markFoundBtn.Dock = DockStyle.Fill;
        markFoundBtn.Margin = new Padding(8, 0, 0, 4);
        markFoundBtn.Click += (_, _) => MarkAllFilteredRowsForDeletion();
        searchRow.Controls.Add(markFoundBtn, 3, 0);

        _editShowDeletedOnlyChk.Text = "Chỉ hiện ID chờ xóa";
        _editShowDeletedOnlyChk.ForeColor = Color.FromArgb(252, 165, 165);
        _editShowDeletedOnlyChk.AutoSize = false;
        _editShowDeletedOnlyChk.Dock = DockStyle.Fill;
        _editShowDeletedOnlyChk.Margin = new Padding(12, 0, 0, 4);
        _editShowDeletedOnlyChk.CheckedChanged += (_, _) => RefreshEditGridFilter();
        searchRow.Controls.Add(_editShowDeletedOnlyChk, 4, 0);

        var resetMarksBtn = NewButton("↺ BỎ CHỌN HẾT", false);
        resetMarksBtn.Dock = DockStyle.Fill;
        resetMarksBtn.Margin = new Padding(6, 0, 0, 4);
        resetMarksBtn.Click += (_, _) =>
        {
            _editDeletedCueIndices.Clear();
            if (_editShowDeletedOnlyChk.Checked) _editShowDeletedOnlyChk.Checked = false;
            else _editGrid.Invalidate();
            UpdateEditSummary();
        };
        searchRow.Controls.Add(resetMarksBtn, 5, 0);
        t2.Controls.Add(searchRow, 0, 2);

        card2.Controls.Add(t2);
        layout.Controls.Add(card2, 0, 1);

        // ================= CARD 03: BẢNG DỮ LIỆU VIRTUAL-MODE SIÊU MƯỢT + NÚT RENDER =================
        var card3 = NewCard();
        var t3 = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
        t3.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        t3.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        t3.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));

        var h3 = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        h3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        h3.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        h3.Controls.Add(NewLabel("03  DANH SÁCH VỊ TRÍ .SRT & MP3 TƯƠNG ỨNG (TÍCH Ô 'XÓA' HOẶC NHẤP ĐÚP ĐỂ NGHE THỬ)", 10.5f, Foreground, true), 0, 0);
        _editSummaryLabel.TextAlign = ContentAlignment.MiddleRight;
        h3.Controls.Add(_editSummaryLabel, 1, 0);
        t3.Controls.Add(h3, 0, 0);

        ConfigureEditDataGrid();
        t3.Controls.Add(_editGrid, 0, 1);

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(0, 8, 0, 0), WrapContents = false };
        _editRunCutMergeBtn.Width = 310;
        _editRunCutMergeBtn.Height = 40;
        _editPreviewAudioBtn.Width = 185;
        _editPreviewAudioBtn.Height = 40;
        _editStopAudioBtn.Width = 120;
        _editStopAudioBtn.Height = 40;
        _editLoadResultBtn.Width = 205;
        _editLoadResultBtn.Height = 40;
        _editLoadResultBtn.Enabled = false;
        _editPushToRenderBtn.Width = 205;
        _editPushToRenderBtn.Height = 40;
        _editPushToRenderBtn.Enabled = false;
        _editOpenOutputBtn.Width = 155;
        _editOpenOutputBtn.Height = 40;
        _editOpenOutputBtn.Enabled = false;

        _editRunCutMergeBtn.Click += async (_, _) => await RunEditMp3SrtCutAndMergeAsync();
        _editPreviewAudioBtn.Click += async (_, _) => await PreviewSelectedEditCueAudioAsync();
        _editStopAudioBtn.Click += (_, _) => StopEditAudioPreview();
        _editLoadResultBtn.Click += (_, _) => LoadLastEditedResultIntoTable();
        _editPushToRenderBtn.Click += (_, _) => PushEditedMp3SrtToRenderScreen();
        _editOpenOutputBtn.Click += (_, _) => OpenLastEditedOutputInExplorer();

        actionRow.Controls.AddRange([
            _editRunCutMergeBtn, _editPreviewAudioBtn, _editStopAudioBtn,
            _editLoadResultBtn, _editPushToRenderBtn, _editOpenOutputBtn
        ]);
        t3.Controls.Add(actionRow, 0, 2);

        card3.Controls.Add(t3);
        layout.Controls.Add(card3, 0, 2);

        screen.Controls.Add(layout);
        EnableEditMp3SrtDragDrop(screen);

        _editableControls.AddRange([
            pickMp3Btn, pickSrtBtn, pickOutBtn, _editMp3InputPath, _editSrtInputPath, _editMp3OutputPath,
            _editIdInputBox, importIdTxtBtn, markIdsBtn, _editSearchBox, clearSearchBtn, markFoundBtn,
            _editShowDeletedOnlyChk, resetMarksBtn, _editGrid, _editRunCutMergeBtn, _editPreviewAudioBtn
        ]);

        return screen;
    }

    private void ConfigureEditDataGrid()
    {
        // Bật DoubleBuffered cho DataGridView để cuộn hàng chục nghìn dòng mượt 120fps không nhấp nháy
        typeof(DataGridView).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(_editGrid, true, null);

        _editGrid.Dock = DockStyle.Fill;
        _editGrid.VirtualMode = true;
        _editGrid.AllowUserToAddRows = false;
        _editGrid.AllowUserToDeleteRows = false;
        _editGrid.AllowUserToResizeRows = false;
        _editGrid.RowHeadersVisible = false;
        _editGrid.MultiSelect = true;
        _editGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _editGrid.BackgroundColor = InputColor;
        _editGrid.GridColor = Color.FromArgb(33, 45, 63);
        _editGrid.BorderStyle = BorderStyle.FixedSingle;
        _editGrid.EnableHeadersVisualStyles = false;
        _editGrid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        _editGrid.ColumnHeadersHeight = 36;
        _editGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _editGrid.RowTemplate.Height = 32;

        _editGrid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(26, 36, 52),
            ForeColor = Color.FromArgb(226, 232, 240),
            SelectionBackColor = Color.FromArgb(26, 36, 52),
            SelectionForeColor = Color.FromArgb(226, 232, 240),
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Alignment = DataGridViewContentAlignment.MiddleLeft,
            Padding = new Padding(6, 0, 6, 0)
        };

        _editGrid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = InputColor,
            ForeColor = Foreground,
            SelectionBackColor = Color.FromArgb(30, 64, 125),
            SelectionForeColor = Color.White,
            Font = new Font("Segoe UI", 9.75F, FontStyle.Regular),
            Padding = new Padding(6, 0, 6, 0)
        };

        var colDelete = new DataGridViewCheckBoxColumn
        {
            Name = "Delete",
            HeaderText = "Xóa",
            Width = 58,
            MinimumWidth = 54,
            Resizable = DataGridViewTriState.False
        };
        colDelete.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        colDelete.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;

        var colId = new DataGridViewTextBoxColumn
        {
            Name = "Id",
            HeaderText = "ID .SRT",
            Width = 82,
            ReadOnly = true
        };
        colId.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
        colId.DefaultCellStyle = new DataGridViewCellStyle(_editGrid.DefaultCellStyle)
        {
            Alignment = DataGridViewContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 9.75F, FontStyle.Bold),
            ForeColor = Color.FromArgb(147, 197, 253)
        };

        var monoStyle = new DataGridViewCellStyle(_editGrid.DefaultCellStyle)
        {
            Font = new Font("Consolas", 9.75F, FontStyle.Regular),
            Alignment = DataGridViewContentAlignment.MiddleCenter
        };

        var colStart = new DataGridViewTextBoxColumn
        {
            Name = "Start",
            HeaderText = "Bắt đầu (MP3)",
            Width = 126,
            ReadOnly = true,
            DefaultCellStyle = monoStyle
        };
        colStart.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

        var colEnd = new DataGridViewTextBoxColumn
        {
            Name = "End",
            HeaderText = "Kết thúc (MP3)",
            Width = 126,
            ReadOnly = true,
            DefaultCellStyle = monoStyle
        };
        colEnd.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

        var colDur = new DataGridViewTextBoxColumn
        {
            Name = "Duration",
            HeaderText = "Thời lượng",
            Width = 92,
            ReadOnly = true,
            DefaultCellStyle = monoStyle
        };
        colDur.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;

        var colText = new DataGridViewTextBoxColumn
        {
            Name = "Text",
            HeaderText = "Nội dung câu phụ đề tại vị trí MP3 tương ứng",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            ReadOnly = true
        };

        _editGrid.Columns.AddRange(colDelete, colId, colStart, colEnd, colDur, colText);

        _editGrid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _editFilteredRowToCueIndex.Count) return;
            var cueIdx = _editFilteredRowToCueIndex[e.RowIndex];
            if (cueIdx < 0 || cueIdx >= _editSourceCues.Count) return;
            var cue = _editSourceCues[cueIdx];
            var displayId = cue.OriginalId > 0 ? cue.OriginalId : cueIdx + 1;

            e.Value = e.ColumnIndex switch
            {
                0 => _editDeletedCueIndices.Contains(cueIdx),
                1 => $"#{displayId}",
                2 => SubtitleComposer.FormatSrtClock(cue.Start),
                3 => SubtitleComposer.FormatSrtClock(cue.End),
                4 => $"{(cue.End - cue.Start).TotalSeconds:0.00}s",
                5 => cue.Text.Replace("\r\n", " ⏎ ").Replace('\n', ' '),
                _ => null
            };
        };

        _editGrid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _editFilteredRowToCueIndex.Count || e.CellStyle is null) return;
            var cueIdx = _editFilteredRowToCueIndex[e.RowIndex];
            if (_editDeletedCueIndices.Contains(cueIdx))
            {
                e.CellStyle.BackColor = Color.FromArgb(68, 24, 34);
                e.CellStyle.SelectionBackColor = Color.FromArgb(115, 34, 50);
                e.CellStyle.ForeColor = Color.FromArgb(254, 202, 202);
                if (e.ColumnIndex == 5)
                    e.CellStyle.Font = new Font("Segoe UI", 9.75F, FontStyle.Strikeout);
            }
        };

        // Click vào cột Checkbox (cột 0) bật/tắt xóa ngay tức thì mà không cần click 2 lần
        _editGrid.CellContentClick += (_, e) =>
        {
            if (_rendering || e.RowIndex < 0 || e.ColumnIndex != 0 || e.RowIndex >= _editFilteredRowToCueIndex.Count)
                return;
            ToggleEditRowDeletion(e.RowIndex);
        };

        // Nhấp đúp vào dòng nội dung => Nghe thử ngay đoạn âm thanh MP3 của ID đó
        _editGrid.CellDoubleClick += async (_, e) =>
        {
            if (_rendering || e.RowIndex < 0 || e.ColumnIndex == 0) return;
            await PreviewSelectedEditCueAudioAsync();
        };

        // Phím tắt Space hoặc Delete để đánh dấu / bỏ đánh dấu nhiều dòng đang bôi đen cùng lúc
        _editGrid.KeyDown += (_, e) =>
        {
            if (_rendering) return;
            if (e.KeyCode is Keys.Space or Keys.Delete && _editGrid.SelectedRows.Count > 0)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                var selectedRows = _editGrid.SelectedRows.Cast<DataGridViewRow>()
                    .Select(r => r.Index)
                    .Where(idx => idx >= 0 && idx < _editFilteredRowToCueIndex.Count)
                    .ToArray();
                if (selectedRows.Length == 0) return;

                var shouldMark = e.KeyCode == Keys.Delete ||
                    selectedRows.Any(r => !_editDeletedCueIndices.Contains(_editFilteredRowToCueIndex[r]));

                foreach (var r in selectedRows)
                {
                    var cueIdx = _editFilteredRowToCueIndex[r];
                    if (shouldMark) _editDeletedCueIndices.Add(cueIdx);
                    else _editDeletedCueIndices.Remove(cueIdx);
                }

                if (_editShowDeletedOnlyChk.Checked && !shouldMark)
                    RefreshEditGridFilter();
                else
                    _editGrid.Invalidate();
                UpdateEditSummary();
            }
        };
    }

    private void ToggleEditRowDeletion(int gridRowIndex)
    {
        if (gridRowIndex < 0 || gridRowIndex >= _editFilteredRowToCueIndex.Count) return;
        var cueIdx = _editFilteredRowToCueIndex[gridRowIndex];
        if (!_editDeletedCueIndices.Add(cueIdx))
            _editDeletedCueIndices.Remove(cueIdx);

        if (_editShowDeletedOnlyChk.Checked)
            RefreshEditGridFilter();
        else
            _editGrid.InvalidateRow(gridRowIndex);

        UpdateEditSummary();
    }

    private void EnableEditMp3SrtDragDrop(Control root)
    {
        root.AllowDrop = true;
        root.DragEnter += (_, e) =>
        {
            if (_rendering || e.Data?.GetData(DataFormats.FileDrop) is not string[] paths)
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var ok = paths.Any(p => File.Exists(p) &&
                (Path.GetExtension(p).Equals(".srt", StringComparison.OrdinalIgnoreCase) ||
                 Path.GetExtension(p).Equals(".txt", StringComparison.OrdinalIgnoreCase) ||
                 SrtGenerator.IsSupportedInput(p)));
            e.Effect = ok ? DragDropEffects.Copy : DragDropEffects.None;
        };
        root.DragDrop += (_, e) =>
        {
            if (_rendering || e.Data?.GetData(DataFormats.FileDrop) is not string[] paths) return;
            var audioFile = paths.FirstOrDefault(p => File.Exists(p) && SrtGenerator.IsSupportedInput(p) && !SrtGenerator.IsVideoFile(p));
            var srtFile = paths.FirstOrDefault(p => File.Exists(p) && Path.GetExtension(p).Equals(".srt", StringComparison.OrdinalIgnoreCase));
            var txtIdFile = paths.FirstOrDefault(p => File.Exists(p) && Path.GetExtension(p).Equals(".txt", StringComparison.OrdinalIgnoreCase));

            if (audioFile is not null)
                SetEditMp3InputFile(audioFile, autoLoadCompanionSrt: srtFile is null);
            if (srtFile is not null)
                SetEditSrtInputFile(srtFile, autoLoadCompanionMp3: audioFile is null);
            if (txtIdFile is not null)
                LoadIdsFromPath(txtIdFile);
        };
        foreach (Control child in root.Controls)
        {
            if (child != _editGrid)
                EnableEditMp3SrtDragDrop(child);
        }
    }

    private void TryAutoPopulateEditMp3SrtInputs()
    {
        if (!string.IsNullOrWhiteSpace(_editMp3InputPath.Text) || !string.IsNullOrWhiteSpace(_editSrtInputPath.Text))
            return;

        // Ưu tiên nạp cặp vừa xuất từ màn hình Create .SRT (nếu có)
        if (!string.IsNullOrWhiteSpace(_lastGeneratedSrtPath) && File.Exists(_lastGeneratedSrtPath))
        {
            var mp3Candidate = !string.IsNullOrWhiteSpace(_lastExtractedMp3Path) && File.Exists(_lastExtractedMp3Path)
                ? _lastExtractedMp3Path
                : (!SrtGenerator.IsVideoFile(_genSrtInputPath.Text) && File.Exists(_genSrtInputPath.Text) ? _genSrtInputPath.Text : null);

            if (!string.IsNullOrWhiteSpace(mp3Candidate))
                SetEditMp3InputFile(mp3Candidate, autoLoadCompanionSrt: false);
            SetEditSrtInputFile(_lastGeneratedSrtPath, autoLoadCompanionMp3: string.IsNullOrWhiteSpace(mp3Candidate));
            return;
        }

        // Hoặc gợi ý từ cặp MP3 + SRT đầu tiên ở màn hình Render Video
        if (_mp3s.Items.Count > 0 && _mp3s.Items[0] is MediaFile firstMp3 && File.Exists(firstMp3.FullPath))
        {
            SetEditMp3InputFile(firstMp3.FullPath, autoLoadCompanionSrt: _srts.Items.Count == 0);
            if (_srts.Items.Count > 0 && _srts.Items[0] is SubtitleFile firstSrt && File.Exists(firstSrt.FullPath))
                SetEditSrtInputFile(firstSrt.FullPath, autoLoadCompanionMp3: false);
        }
    }

    private void PushGeneratedSrtToEditMp3Screen()
    {
        if (string.IsNullOrWhiteSpace(_lastGeneratedSrtPath) || !File.Exists(_lastGeneratedSrtPath)) return;
        var mp3Candidate = !string.IsNullOrWhiteSpace(_lastExtractedMp3Path) && File.Exists(_lastExtractedMp3Path)
            ? _lastExtractedMp3Path
            : (!SrtGenerator.IsVideoFile(_genSrtInputPath.Text) && File.Exists(_genSrtInputPath.Text) ? _genSrtInputPath.Text : null);

        if (!string.IsNullOrWhiteSpace(mp3Candidate))
            SetEditMp3InputFile(mp3Candidate, autoLoadCompanionSrt: false);
        SetEditSrtInputFile(_lastGeneratedSrtPath, autoLoadCompanionMp3: string.IsNullOrWhiteSpace(mp3Candidate));
        SwitchWorkspace(ActiveWorkspace.EditMp3Srt);
        _status.Text = $"Đã chuyển {Path.GetFileName(_lastGeneratedSrtPath)} sang màn hình Edit MP3 + .SRT.";
    }

    private void ChooseEditMp3Input()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Chọn tệp MP3 / Audio gốc cần cắt xóa",
            Multiselect = false,
            Filter = "Âm thanh MP3/Audio|*.mp3;*.wav;*.m4a;*.flac;*.aac;*.ogg|Tệp MP3|*.mp3|Tất cả tệp|*.*"
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            SetEditMp3InputFile(picker.FileName, autoLoadCompanionSrt: true);
    }

    private void ChooseEditSrtInput()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Chọn tệp phụ đề .SRT gốc tương ứng với MP3",
            Multiselect = false,
            Filter = "Phụ đề SRT|*.srt|Tất cả tệp|*.*"
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            SetEditSrtInputFile(picker.FileName, autoLoadCompanionMp3: string.IsNullOrWhiteSpace(_editMp3InputPath.Text));
    }

    private void ChooseEditMp3Output()
    {
        var ext = Path.GetExtension(_editMp3InputPath.Text);
        if (string.IsNullOrWhiteSpace(ext)) ext = ".mp3";
        using var dialog = new SaveFileDialog
        {
            Title = "Chọn nơi lưu tệp MP3 duy nhất sau khi xóa các vị trí đã chọn (tệp .SRT mới sẽ lưu cùng tên)",
            Filter = $"Tệp âm thanh (*{ext})|*{ext}|Tệp MP3 (*.mp3)|*.mp3",
            FileName = string.IsNullOrWhiteSpace(_editMp3OutputPath.Text)
                ? "audio_edited" + ext
                : Path.GetFileName(_editMp3OutputPath.Text)
        };
        if (dialog.ShowDialog(this) == DialogResult.OK)
            _editMp3OutputPath.Text = dialog.FileName;
    }

    private async void SetEditMp3InputFile(string filePath, bool autoLoadCompanionSrt)
    {
        var full = Path.GetFullPath(filePath);
        _editMp3InputPath.Text = full;

        var dir = Path.GetDirectoryName(full) ?? "";
        var baseName = Path.GetFileNameWithoutExtension(full);
        var ext = Path.GetExtension(full);
        _editMp3OutputPath.Text = Path.Combine(dir, $"{baseName}_edited{ext}");

        try
        {
            var tools = FfmpegLocator.Find();
            _editLoadedMp3DurationSec = await new MediaProbe(tools).GetDurationSecondsAsync(full, CancellationToken.None);
        }
        catch
        {
            _editLoadedMp3DurationSec = 0;
        }

        if (autoLoadCompanionSrt)
        {
            var companionSrt = Path.ChangeExtension(full, ".srt");
            if (File.Exists(companionSrt))
                SetEditSrtInputFile(companionSrt, autoLoadCompanionMp3: false);
        }

        UpdateEditSummary();
    }

    private void SetEditSrtInputFile(string srtPath, bool autoLoadCompanionMp3)
    {
        var full = Path.GetFullPath(srtPath);
        _editSrtInputPath.Text = full;

        try
        {
            _editSourceCues = SubtitleComposer.Parse(full, sortByStartTime: false);
            _editDeletedCueIndices.Clear();
            RefreshEditGridFilter();
            _status.Text = $"Đã nạp {_editSourceCues.Count} câu phụ đề từ: {Path.GetFileName(full)}";
        }
        catch (Exception ex)
        {
            _editSourceCues = [];
            _editDeletedCueIndices.Clear();
            RefreshEditGridFilter();
            MessageBox.Show(this, ex.Message, "Không đọc được file .SRT", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        if (autoLoadCompanionMp3)
        {
            foreach (var audioExt in new[] { ".mp3", ".wav", ".m4a", ".flac" })
            {
                var candidate = Path.ChangeExtension(full, audioExt);
                if (File.Exists(candidate))
                {
                    SetEditMp3InputFile(candidate, autoLoadCompanionSrt: false);
                    break;
                }
            }
        }

        UpdateEditSummary();
    }

    private void ImportIdsFromTextFile()
    {
        using var picker = new OpenFileDialog
        {
            Title = "Chọn file .TXT / .CSV chứa danh sách số thứ tự ID .SRT cần xóa",
            Multiselect = false,
            Filter = "Tệp danh sách ID (*.txt;*.csv)|*.txt;*.csv|Tất cả tệp|*.*"
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            LoadIdsFromPath(picker.FileName);
    }

    private void LoadIdsFromPath(string txtPath)
    {
        try
        {
            var content = File.ReadAllText(txtPath, Encoding.UTF8);
            _editIdInputBox.Text = content.Replace("\r\n", ", ").Replace('\n', ' ').Trim();
            ApplyIdSelectionToDelete(appendExisting: true, showPopupIfMissing: true);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không đọc được file danh sách ID", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void ApplyIdSelectionToDelete(bool appendExisting, bool showPopupIfMissing)
    {
        if (_editSourceCues.Count == 0)
        {
            MessageBox.Show(this, "Hãy chọn file .SRT gốc trước khi tìm số thứ tự ID cần xóa.",
                "Chưa nạp file .SRT", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var (requestedIds, invalidTokens) = Mp3SrtEditor.ParseIdSelectionExpression(_editIdInputBox.Text);
        if (requestedIds.Count == 0)
        {
            MessageBox.Show(this,
                "Hãy nhập ít nhất 1 số thứ tự ID .SRT hợp lệ (ví dụ: 2, 5, 10-14 hoặc 28).",
                "Chưa nhập số thứ tự ID",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (!appendExisting)
            _editDeletedCueIndices.Clear();

        var foundIds = new HashSet<int>();
        var firstMatchedCueIdx = -1;

        for (var i = 0; i < _editSourceCues.Count; i++)
        {
            var cueId = _editSourceCues[i].OriginalId > 0 ? _editSourceCues[i].OriginalId : i + 1;
            if (requestedIds.Contains(cueId))
            {
                _editDeletedCueIndices.Add(i);
                foundIds.Add(cueId);
                if (firstMatchedCueIdx < 0)
                    firstMatchedCueIdx = i;
            }
        }

        RefreshEditGridFilter();
        UpdateEditSummary();

        // Cuộn bảng tới ngay vị trí ID đầu tiên vừa tìm thấy
        if (firstMatchedCueIdx >= 0)
        {
            var gridRow = _editFilteredRowToCueIndex.IndexOf(firstMatchedCueIdx);
            if (gridRow >= 0 && gridRow < _editGrid.RowCount)
            {
                _editGrid.ClearSelection();
                _editGrid.Rows[gridRow].Selected = true;
                _editGrid.FirstDisplayedScrollingRowIndex = Math.Max(0, gridRow - 2);
            }
        }

        var missingIds = requestedIds.Where(id => !foundIds.Contains(id)).OrderBy(x => x).ToList();
        _status.Text = $"Đã tìm & đánh dấu xóa {foundIds.Count} ID trên .SRT + MP3 (tổng đang chọn xóa: {_editDeletedCueIndices.Count} vị trí).";

        if (showPopupIfMissing && (missingIds.Count > 0 || invalidTokens.Count > 0))
        {
            var msg = new StringBuilder();
            msg.AppendLine($"Đã tìm thấy và đánh dấu xóa: {foundIds.Count} ID.");
            if (missingIds.Count > 0)
            {
                var previewMissing = string.Join(", ", missingIds.Take(25).Select(x => $"#{x}"));
                if (missingIds.Count > 25) previewMissing += $" ... (+{missingIds.Count - 25} ID khác)";
                msg.AppendLine($"\n• Không tìm thấy trong file .SRT ({missingIds.Count} ID): {previewMissing}");
            }
            if (invalidTokens.Count > 0)
            {
                msg.AppendLine($"\n• Ký tự không hợp lệ đã bỏ qua: {string.Join(", ", invalidTokens.Take(10))}");
            }
            MessageBox.Show(this, msg.ToString(), "Kết quả tìm kiếm ID .SRT", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void MarkAllFilteredRowsForDeletion()
    {
        if (_editFilteredRowToCueIndex.Count == 0) return;
        foreach (var cueIdx in _editFilteredRowToCueIndex)
            _editDeletedCueIndices.Add(cueIdx);
        _editGrid.Invalidate();
        UpdateEditSummary();
        _status.Text = $"Đã đánh dấu xóa toàn bộ {_editFilteredRowToCueIndex.Count} dòng trong danh sách lọc.";
    }

    private void RefreshEditGridFilter()
    {
        var query = _editSearchBox.Text.Trim();
        var onlyDeleted = _editShowDeletedOnlyChk.Checked;

        HashSet<int>? matchedQuerySet = null;
        if (!string.IsNullOrWhiteSpace(query))
            matchedQuerySet = Mp3SrtEditor.SearchCueIndices(_editSourceCues, query).ToHashSet();

        var filtered = new List<int>(_editSourceCues.Count);
        for (var i = 0; i < _editSourceCues.Count; i++)
        {
            if (onlyDeleted && !_editDeletedCueIndices.Contains(i))
                continue;
            if (matchedQuerySet is not null && !matchedQuerySet.Contains(i))
                continue;
            filtered.Add(i);
        }

        _editFilteredRowToCueIndex = filtered;
        _editGrid.RowCount = _editFilteredRowToCueIndex.Count;
        _editGrid.Invalidate();
    }

    private void UpdateEditSummary()
    {
        if (_editSourceCues.Count == 0)
        {
            _editSummaryLabel.Text = _editLoadedMp3DurationSec > 0
                ? $"MP3 gốc: {FormatDurationShort(_editLoadedMp3DurationSec)}  •  Hãy chọn file .SRT gốc để hiển thị danh sách ID."
                : "Chưa nạp tệp MP3 + .SRT gốc.";
            _editSummaryLabel.ForeColor = Muted;
            return;
        }

        var removedSeconds = 0.0;
        foreach (var idx in _editDeletedCueIndices)
        {
            if (idx >= 0 && idx < _editSourceCues.Count)
                removedSeconds += Math.Max(0, (_editSourceCues[idx].End - _editSourceCues[idx].Start).TotalSeconds);
        }

        var baseDur = _editLoadedMp3DurationSec > 0
            ? _editLoadedMp3DurationSec
            : _editSourceCues.Max(c => c.End.TotalSeconds);
        var estRemainDur = Math.Max(0, baseDur - removedSeconds);
        var remainCues = _editSourceCues.Count - _editDeletedCueIndices.Count;

        _editSummaryLabel.Text =
            $"Tổng gốc: {_editSourceCues.Count} ID ({FormatDurationShort(baseDur)})   •   " +
            $"Đánh dấu xóa: {_editDeletedCueIndices.Count} ID (-{FormatDurationShort(removedSeconds)})   •   " +
            $"Còn lại: {remainCues} ID (~{FormatDurationShort(estRemainDur)})";
        _editSummaryLabel.ForeColor = _editDeletedCueIndices.Count > 0
            ? Color.FromArgb(251, 191, 36)
            : AccentSuccess;
    }

    private static string FormatDurationShort(double seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1.0
            ? $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}.{ts.Milliseconds / 100}";
    }

    private async Task PreviewSelectedEditCueAudioAsync()
    {
        var mp3 = _editMp3InputPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(mp3) || !File.Exists(mp3))
        {
            MessageBox.Show(this, "Hãy chọn tệp MP3 gốc trước khi nghe thử.", "Chưa chọn MP3", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_editGrid.CurrentRow is null || _editGrid.CurrentRow.Index < 0 || _editGrid.CurrentRow.Index >= _editFilteredRowToCueIndex.Count)
        {
            MessageBox.Show(this, "Hãy chọn 1 dòng câu phụ đề trong bảng để nghe thử.", "Chưa chọn dòng", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var cueIdx = _editFilteredRowToCueIndex[_editGrid.CurrentRow.Index];
        var cue = _editSourceCues[cueIdx];
        var displayId = cue.OriginalId > 0 ? cue.OriginalId : cueIdx + 1;

        try
        {
            StopEditAudioPreview();
            var tools = FfmpegLocator.Find();
            var editor = new Mp3SrtEditor(tools);
            var previewWav = Path.Combine(Path.GetTempPath(), $"lkhk_preview_{Guid.NewGuid():N}.wav");
            await editor.ExtractPreviewWavAsync(mp3, cue.Start.TotalSeconds, cue.End.TotalSeconds, previewWav, CancellationToken.None);

            _editTempPreviewWavPath = previewWav;
            _editSoundPlayer = new SoundPlayer(previewWav);
            _editSoundPlayer.Play();
            _status.Text = $"🔊 Đang nghe thử ID #{displayId} ({SubtitleComposer.FormatSrtClock(cue.Start)} ➔ {SubtitleComposer.FormatSrtClock(cue.End)}): {cue.Text.Replace('\n', ' ')}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Không thể phát nghe thử", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void StopEditAudioPreview()
    {
        try
        {
            _editSoundPlayer?.Stop();
            _editSoundPlayer?.Dispose();
            _editSoundPlayer = null;
        }
        catch { }

        if (!string.IsNullOrWhiteSpace(_editTempPreviewWavPath) && File.Exists(_editTempPreviewWavPath))
        {
            try { File.Delete(_editTempPreviewWavPath); } catch { }
            _editTempPreviewWavPath = null;
        }
    }

    private async Task RunEditMp3SrtCutAndMergeAsync()
    {
        if (_rendering) return;
        StopEditAudioPreview();

        var inMp3 = _editMp3InputPath.Text.Trim();
        var inSrt = _editSrtInputPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(inMp3) || !File.Exists(inMp3))
        {
            MessageBox.Show(this, "Hãy chọn tệp MP3 gốc trước khi thực hiện cắt ghép.", "Thiếu tệp MP3 gốc", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (_editSourceCues.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(inSrt) && File.Exists(inSrt))
                SetEditSrtInputFile(inSrt, autoLoadCompanionMp3: false);
            if (_editSourceCues.Count == 0)
            {
                MessageBox.Show(this, "Hãy chọn tệp .SRT gốc hợp lệ trước khi thực hiện cắt ghép.", "Thiếu tệp .SRT gốc", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }

        // Nếu người dùng đã gõ danh sách ID vào ô nhập nhưng quên bấm nút "Tìm & Đánh dấu xóa ID", tự động áp dụng giúp luôn!
        if (_editDeletedCueIndices.Count == 0 && !string.IsNullOrWhiteSpace(_editIdInputBox.Text))
        {
            ApplyIdSelectionToDelete(appendExisting: true, showPopupIfMissing: false);
        }

        if (_editDeletedCueIndices.Count == 0)
        {
            MessageBox.Show(this,
                "Bạn chưa đánh dấu xóa vị trí ID .SRT nào.\n\n" +
                "• Hãy nhập số thứ tự ID vào ô 'Nhập nhiều ID .SRT' (ví dụ: 1, 5, 10-14) rồi bấm '🎯 TÌM & ĐÁNH DẤU XÓA ID'\n" +
                "• Hoặc tích trực tiếp vào cột [Xóa] trên bảng bên dưới.",
                "Chưa chọn vị trí cần xóa",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        var outMp3 = _editMp3OutputPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(outMp3))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(inMp3)) ?? AppContext.BaseDirectory;
            var name = Path.GetFileNameWithoutExtension(inMp3);
            var ext = Path.GetExtension(inMp3);
            outMp3 = Path.Combine(dir, $"{name}_edited{ext}");
            _editMp3OutputPath.Text = outMp3;
        }
        var outSrt = Path.ChangeExtension(outMp3, ".srt");

        try
        {
            var tools = FfmpegLocator.Find();
            _cts = new CancellationTokenSource();
            SetBusy(true);
            _progress.Value = 0;
            _latestProgressValue = 0;
            _previousStage = "";

            if (_autoHideToTray.Checked)
                HideToTray(showBalloon: true, "Đang cắt xóa ID & nối file MP3 + .SRT chất lượng gốc...");

            var reporter = new Progress<RenderProgress>(HandleProgressUpdate);
            var editOpts = new Mp3SrtEditOptions(
                inMp3,
                _editSourceCues,
                new HashSet<int>(_editDeletedCueIndices),
                outMp3,
                outSrt);

            var result = await new Mp3SrtEditor(tools).ExecuteCutAndMergeAsync(editOpts, reporter, _cts.Token);
            _lastEditedMp3Path = result.OutputAudioPath;
            _lastEditedSrtPath = result.OutputSrtPath;

            if (!IsDisposed)
            {
                if (_isHiddenInTray)
                {
                    ShowTrayBalloon("Hoàn tất cắt ghép MP3 + .SRT!", $"Đã xóa {result.DeletedCueCount} vị trí, còn {result.RemainingCues.Count} câu.", ToolTipIcon.Info);
                    RestoreFromTray();
                }

                _editLoadResultBtn.Enabled = true;
                _editPushToRenderBtn.Enabled = true;
                _editOpenOutputBtn.Enabled = true;

                _status.Text = $"Đã xuất 1 file MP3 + 1 file .SRT đồng bộ 100% (xóa {result.DeletedCueCount} ID, còn {result.RemainingCues.Count} câu): {Path.GetFileName(result.OutputAudioPath)}";
                _latestStageText = _status.Text;
                _latestProgressValue = _progress.Maximum;
                UpdateTrayStatus(force: true);

                MessageBox.Show(
                    this,
                    $"Đã xóa thành công {result.DeletedCueCount} vị trí và ghép thành 1 file duy nhất (giữ nguyên 100% chất lượng MP3 gốc):\n\n" +
                    $"• Thời lượng gốc: {FormatDurationShort(result.OriginalDurationSeconds)}  ➔  Sau khi cắt: {FormatDurationShort(result.OutputDurationSeconds)}\n" +
                    $"• File MP3 mới:\n{result.OutputAudioPath}\n\n" +
                    $"• File .SRT mới ({result.RemainingCues.Count} câu, đánh lại STT 1..{result.RemainingCues.Count}, khớp 100%):\n{result.OutputSrtPath}\n\n" +
                    "Bạn có thể bấm '🔄 KIỂM TRA FILE VỪA XUẤT' để nghe thử file mới ngay trên bảng, hoặc bấm '➕ ĐƯA SANG RENDER VIDEO'.",
                    "Hoàn tất Edit MP3 + .SRT",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
        }
        catch (OperationCanceledException)
        {
            if (_isHiddenInTray && !_closeAfterCancel)
                RestoreFromTray();
            _status.Text = "Đã hủy tác vụ cắt ghép MP3 + .SRT.";
            _latestStageText = _status.Text;
            UpdateTrayStatus(force: true);
        }
        catch (Exception ex)
        {
            if (_isHiddenInTray)
            {
                ShowTrayBalloon("Lỗi Edit MP3 + .SRT", ex.Message, ToolTipIcon.Error);
                RestoreFromTray();
            }
            _status.Text = "Cắt ghép MP3 + .SRT thất bại.";
            _latestStageText = _status.Text;
            UpdateTrayStatus(force: true);
            MessageBox.Show(this, ex.Message, "Không thể cắt ghép MP3 + .SRT", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            SetBusy(false);
            var ok = !string.IsNullOrWhiteSpace(_lastEditedMp3Path) && File.Exists(_lastEditedMp3Path);
            _editLoadResultBtn.Enabled = ok;
            _editPushToRenderBtn.Enabled = ok;
            _editOpenOutputBtn.Enabled = ok;
            if (_closeAfterCancel && !IsDisposed)
            {
                _closeAfterCancel = false;
                Close();
            }
        }
    }

    private void LoadLastEditedResultIntoTable()
    {
        if (string.IsNullOrWhiteSpace(_lastEditedMp3Path) || !File.Exists(_lastEditedMp3Path) ||
            string.IsNullOrWhiteSpace(_lastEditedSrtPath) || !File.Exists(_lastEditedSrtPath))
            return;

        _editIdInputBox.Text = "";
        _editSearchBox.Text = "";
        _editShowDeletedOnlyChk.Checked = false;
        SetEditMp3InputFile(_lastEditedMp3Path, autoLoadCompanionSrt: false);
        SetEditSrtInputFile(_lastEditedSrtPath, autoLoadCompanionMp3: false);
        _status.Text = $"Đang hiển thị file vừa cắt ({Path.GetFileName(_lastEditedMp3Path)}) — nhấp đúp bất kỳ dòng nào để nghe kiểm tra độ khớp 100%.";
    }

    private void PushEditedMp3SrtToRenderScreen()
    {
        if (string.IsNullOrWhiteSpace(_lastEditedMp3Path) || !File.Exists(_lastEditedMp3Path) ||
            string.IsNullOrWhiteSpace(_lastEditedSrtPath) || !File.Exists(_lastEditedSrtPath))
            return;

        AddFiles([_lastEditedMp3Path], isVideo: false);
        AddSrtFiles([_lastEditedSrtPath]);
        SwitchWorkspace(ActiveWorkspace.RenderVideo);
        _status.Text = $"Đã đưa {Path.GetFileName(_lastEditedMp3Path)} + {Path.GetFileName(_lastEditedSrtPath)} sang màn hình Render Video.";
    }

    private void OpenLastEditedOutputInExplorer()
    {
        if (string.IsNullOrWhiteSpace(_lastEditedMp3Path) || !File.Exists(_lastEditedMp3Path)) return;
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"/select,\"{_lastEditedMp3Path}\"",
            UseShellExecute = true
        });
    }
}
