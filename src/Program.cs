using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace StreamForge
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            AppLanguage.Initialize();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                MessageBox.Show(AppLanguage.ErrorMessage(e.Exception), "StreamForge", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Application.Run(new MainForm());
        }
    }

    public sealed class QueueJob
    {
        public string Id, Url, Title, Folder, Status, FilePath, Error;
        public FormatOption Format;
        public double Percent;
        public DateTime Added;
        public bool CancelRequested;
    }

    public sealed class SavedState
    {
        public string DownloadDirectory;
        public List<QueueJob> Jobs;
    }

    internal sealed class MainForm : Form
    {
        private static readonly Color Canvas = Color.FromArgb(13, 21, 35);
        private static readonly Color Card = Color.FromArgb(23, 35, 53);
        private static readonly Color Field = Color.FromArgb(32, 46, 65);
        private static readonly Color Ink = Color.FromArgb(235, 243, 249);
        private static readonly Color Muted = Color.FromArgb(154, 174, 195);
        private static readonly Color Teal = Color.FromArgb(63, 219, 188);
        private readonly TextBox urlBox = new TextBox();
        private readonly TextBox folderBox = new TextBox();
        private readonly ComboBox formatBox = new ComboBox();
        private readonly Button analyzeButton = new Button();
        private readonly Button addButton = new Button();
        private readonly Button runButton = new Button();
        private readonly Button cancelButton = new Button();
        private readonly Button retryButton = new Button();
        private readonly Button fileButton = new Button();
        private readonly Button folderButton = new Button();
        private readonly Button clearButton = new Button();
        private readonly Label mediaTitle = new Label();
        private readonly Label mediaDetail = new Label();
        private readonly Label statusLabel = new Label();
        private readonly Label queueLabel = new Label();
        private readonly DataGridView grid = new DataGridView();
        private readonly TextBox activityBox = new TextBox();
        private readonly ActivityFrame activityFrame = new ActivityFrame();
        private readonly TableLayoutPanel activitySurface = new TableLayoutPanel();
        private readonly Label activityHeading = new Label();
        private readonly List<QueueJob> jobs = new List<QueueJob>();
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private CancellationTokenSource inspectCancellation;
        private CancellationTokenSource downloadCancellation;
        private Downloader downloader;
        private MediaInfo inspectedMedia;
        private string inspectedUrl;
        private QueueJob activeJob;
        private bool ready, inspecting, pumping, queuePaused = true, closing;
        private bool activityPinned, refreshingJobs;
        private int inspectGeneration;

        private enum ActivityKind { Info, Progress, Success, Warning, Error }

        public MainForm()
        {
            Text = "StreamForge — YouTube Downloader";
            Name = "StreamForgeMainWindow";
            AccessibleName = "StreamForge YouTube Downloader";
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1160, 860);
            MinimumSize = new Size(980, 760);
            BackColor = Canvas;
            ForeColor = Ink;
            Font = new Font("Segoe UI", 10F);
            AutoScaleMode = AutoScaleMode.Dpi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { Icon = SystemIcons.Application; }
            BuildInterface();
            LoadState();
            RefreshJobs(null);
            UpdateActions();
            Shown += async delegate { await InitializeAsync(); };
            FormClosing += ClosingForm;
        }

        private void BuildInterface()
        {
            TableLayoutPanel root = Table(1, 6);
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(24, 12, 24, 16);
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 76));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 220));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
            Controls.Add(root);

            TableLayoutPanel header = Table(3, 1);
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 75));
            header.Controls.Add(new BrandPanel { Dock = DockStyle.Fill }, 0, 0);
            StyleLabel(statusLabel, "Preparing download tools…", Muted, 9F, false);
            statusLabel.TextAlign = ContentAlignment.MiddleRight;
            header.Controls.Add(statusLabel, 1, 0);
            Button help = Button("Help", false);
            help.AccessibleName = "Help and about StreamForge";
            help.Margin = new Padding(12, 18, 0, 18);
            help.Click += delegate { ShowHelp(); };
            header.Controls.Add(help, 2, 0);
            root.Controls.Add(header, 0, 0);

            TableLayoutPanel source = Table(1, 5);
            source.BackColor = Card;
            source.Padding = new Padding(16, 10, 16, 12);
            source.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            source.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
            source.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            source.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            source.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Label sourceHeading = Label("01   ADD A YOUTUBE LINK", Teal, 9F, true);
            sourceHeading.TextAlign = ContentAlignment.MiddleLeft;
            source.Controls.Add(sourceHeading, 0, 0);
            TableLayoutPanel linkRow = Table(3, 1);
            linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
            linkRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 132));
            StyleTextBox(urlBox, "YouTube video URL");
            urlBox.TextChanged += UrlChanged;
            urlBox.KeyDown += async delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; if (analyzeButton.Enabled) await AnalyzeAsync(); }
            };
            linkRow.Controls.Add(urlBox, 0, 0);
            Button paste = Button("Paste", false);
            paste.AccessibleName = "Paste video link from clipboard";
            paste.Click += delegate
            {
                DismissPinnedActivity();
                try { if (Clipboard.ContainsText()) { urlBox.Text = Clipboard.GetText().Trim(); urlBox.Focus(); urlBox.SelectionStart = urlBox.TextLength; } }
                catch (Exception ex) { ShowError("The clipboard is unavailable. Paste the link manually.", ex); }
            };
            linkRow.Controls.Add(paste, 1, 0);
            StyleButton(analyzeButton, "Analyze link", true);
            analyzeButton.AccessibleName = "Analyze video link";
            analyzeButton.Click += async delegate { await AnalyzeAsync(); };
            linkRow.Controls.Add(analyzeButton, 2, 0);
            source.Controls.Add(linkRow, 0, 1);

            TableLayoutPanel preview = Table(1, 2);
            preview.Padding = new Padding(0, 7, 0, 0);
            preview.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
            preview.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            StyleLabel(mediaTitle, "Your next download starts here", Ink, 11F, true);
            mediaTitle.AutoEllipsis = true;
            StyleLabel(mediaDetail, "Paste a YouTube video link, then choose Analyze link.", Muted, 9F, false);
            mediaDetail.AutoEllipsis = true;
            preview.Controls.Add(mediaTitle, 0, 0);
            preview.Controls.Add(mediaDetail, 0, 1);
            source.Controls.Add(preview, 0, 2);

            TableLayoutPanel outputLabels = Table(3, 1);
            outputLabels.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            outputLabels.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            outputLabels.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146));
            outputLabels.Controls.Add(Label("FORMAT & QUALITY", Muted, 8F, true), 0, 0);
            outputLabels.Controls.Add(Label("SAVE TO", Muted, 8F, true), 1, 0);
            source.Controls.Add(outputLabels, 0, 3);

            TableLayoutPanel output = Table(3, 1);
            output.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
            output.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
            output.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 146));
            formatBox.Dock = DockStyle.Fill;
            formatBox.Margin = new Padding(0, 2, 12, 0);
            formatBox.DropDownStyle = ComboBoxStyle.DropDownList;
            formatBox.FlatStyle = FlatStyle.Flat;
            formatBox.BackColor = Field;
            formatBox.ForeColor = Ink;
            formatBox.AccessibleName = "Download format and quality";
            formatBox.SelectedIndexChanged += delegate { UpdateActions(); };
            output.Controls.Add(formatBox, 0, 0);
            TableLayoutPanel folderRow = Table(2, 1);
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 42));
            StyleTextBox(folderBox, "Download destination folder");
            folderBox.ReadOnly = true;
            folderBox.TabStop = true;
            folderRow.Controls.Add(folderBox, 0, 0);
            Button browse = Button("…", false);
            browse.AccessibleName = "Choose download folder";
            browse.Margin = new Padding(4, 0, 10, 0);
            browse.Click += delegate { ChooseFolder(); };
            folderRow.Controls.Add(browse, 1, 0);
            output.Controls.Add(folderRow, 1, 0);
            StyleButton(addButton, "Add & download", true);
            addButton.AccessibleName = "Add analyzed video to download queue";
            addButton.Click += delegate { AddDownload(); };
            output.Controls.Add(addButton, 2, 0);
            source.Controls.Add(output, 0, 4);
            root.Controls.Add(source, 0, 1);

            TableLayoutPanel queueHeading = Table(2, 1);
            queueHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            queueHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 320));
            queueHeading.Controls.Add(Label("02   YOUR DOWNLOADS", Teal, 9F, true), 0, 0);
            StyleLabel(queueLabel, "No downloads yet", Muted, 9F, false);
            queueLabel.TextAlign = ContentAlignment.MiddleRight;
            queueHeading.Controls.Add(queueLabel, 1, 0);
            root.Controls.Add(queueHeading, 0, 2);

            BuildGrid();
            root.Controls.Add(grid, 0, 3);
            FlowLayoutPanel actions = new FlowLayoutPanel();
            actions.Dock = DockStyle.Fill;
            actions.Margin = new Padding(0);
            actions.Padding = new Padding(0, 8, 0, 0);
            actions.WrapContents = false;
            ConfigureAction(runButton, "Start queue", 132, true);
            ConfigureAction(cancelButton, "Cancel", 90, false);
            ConfigureAction(retryButton, "Retry", 90, false);
            ConfigureAction(fileButton, "Open file", 102, false);
            ConfigureAction(folderButton, "Open folder", 112, false);
            ConfigureAction(clearButton, "Clear finished", 126, false);
            runButton.Click += delegate { ToggleQueue(); };
            cancelButton.Click += delegate { CancelSelected(); };
            retryButton.Click += delegate { RetrySelected(); };
            fileButton.Click += delegate { OpenSelectedFile(); };
            folderButton.Click += delegate { OpenSelectedFolder(); };
            clearButton.Click += delegate
            {
                DismissPinnedActivity();
                jobs.RemoveAll(j => j != activeJob && (j.Status == "Completed" || j.Status == "Cancelled" || j.Status == "Failed"));
                SaveState(); RefreshJobs(null);
                if (SelectedJob() == null && activeJob == null)
                    ShowActivity(ActivityKind.Info, "History entries cleared. Downloaded files were kept.", true);
            };
            actions.Controls.AddRange(new Control[] { runButton, cancelButton, retryButton, fileButton, folderButton, clearButton });
            root.Controls.Add(actions, 0, 4);

            activityFrame.Dock = DockStyle.Fill;
            activityFrame.Margin = new Padding(0);
            activityFrame.Padding = new Padding(5, 1, 1, 1);
            activitySurface.ColumnCount = 1;
            activitySurface.RowCount = 2;
            activitySurface.Dock = DockStyle.Fill;
            activitySurface.Margin = new Padding(0);
            activitySurface.Padding = new Padding(10, 6, 10, 6);
            activitySurface.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            activitySurface.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
            activitySurface.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            StyleLabel(activityHeading, "INFO", Muted, 9F, true);
            activitySurface.Controls.Add(activityHeading, 0, 0);
            activityBox.Dock = DockStyle.Fill;
            activityBox.Margin = new Padding(0);
            activityBox.BorderStyle = BorderStyle.None;
            activityBox.Multiline = true;
            activityBox.ReadOnly = true;
            activityBox.ScrollBars = ScrollBars.Vertical;
            activityBox.Font = new Font("Segoe UI", 9F);
            activityBox.AccessibleName = "Download activity and error details";
            EnglishTextMenu.Attach(activityBox);
            activitySurface.Controls.Add(activityBox, 0, 1);
            activityFrame.Controls.Add(activitySurface);
            root.Controls.Add(activityFrame, 0, 5);
            ShowActivity(ActivityKind.Info, "Preparing StreamForge…");
        }

        private void BuildGrid()
        {
            grid.Dock = DockStyle.Fill;
            grid.Margin = new Padding(0);
            grid.BackgroundColor = Card;
            grid.BorderStyle = BorderStyle.None;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true;
            grid.MultiSelect = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.ColumnHeadersHeight = 38;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.EnableHeadersVisualStyles = false;
            grid.GridColor = Color.FromArgb(40, 54, 72);
            grid.DefaultCellStyle.BackColor = Card;
            grid.DefaultCellStyle.ForeColor = Ink;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(41, 72, 83);
            grid.DefaultCellStyle.SelectionForeColor = Color.White;
            grid.DefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            grid.DefaultCellStyle.Font = new Font("Segoe UI", 9F);
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(20, 32, 48);
            grid.ColumnHeadersDefaultCellStyle.BackColor = Field;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI", 8F, FontStyle.Bold);
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(8, 0, 8, 0);
            grid.RowTemplate.Height = 43;
            grid.AccessibleName = "Download queue and history";
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Title", HeaderText = "VIDEO / AUDIO", FillWeight = 48 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Format", HeaderText = "FORMAT", FillWeight = 25 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Progress", HeaderText = "PROGRESS", FillWeight = 12 });
            grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "Status", HeaderText = "STATUS", FillWeight = 15 });
            foreach (DataGridViewColumn column in grid.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.SelectionChanged += delegate
            {
                if (refreshingJobs) return;
                DismissPinnedActivity();
                UpdateActions();
                ShowSelectedDetails(false);
            };
            grid.CellClick += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (!refreshingJobs && e.RowIndex >= 0)
                {
                    DismissPinnedActivity();
                    ShowSelectedDetails(false);
                }
            };
            grid.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs e) { if (e.RowIndex >= 0) OpenSelectedFile(); };
        }

        private async Task InitializeAsync()
        {
            try
            {
                string tools = await Bundle.EnsureToolsAsync(new Progress<string>(delegate(string message)
                {
                    if (!closing) { statusLabel.Text = message; ShowActivity(ActivityKind.Progress, message, true); }
                }), lifetime.Token);
                if (closing) return;
                downloader = new Downloader(tools, Path.Combine(Bundle.DataDirectory, "logs"));
                ready = true;
                statusLabel.Text = "●  Ready to download";
                statusLabel.ForeColor = Teal;
                ShowActivity(ActivityKind.Info, jobs.Count == 0 ? "Tools are ready. Paste a YouTube video link to begin." : "Saved downloads restored. Use Start queue or Retry to continue; no downloads started automatically.", true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!closing)
                {
                    statusLabel.Text = "Download tools unavailable";
                    statusLabel.ForeColor = Color.Salmon;
                    ShowError("Could not prepare the download tools. Check your Internet connection, free disk space and access to your local app data folder, then restart StreamForge.", ex);
                }
            }
            UpdateActions();
        }

        private void UrlChanged(object sender, EventArgs e)
        {
            DismissPinnedActivity();
            inspectGeneration++;
            if (inspectCancellation != null) inspectCancellation.Cancel();
            inspectedMedia = null;
            inspectedUrl = null;
            formatBox.Items.Clear();
            mediaTitle.Text = "Your next download starts here";
            mediaDetail.Text = "Analyze this link to see available video and audio formats.";
            ShowActivity(ActivityKind.Info, "Link changed. Select Analyze link to see available video and audio formats.");
            UpdateActions();
        }

        private async Task AnalyzeAsync()
        {
            if (!ready || inspecting || closing) return;
            DismissPinnedActivity();
            string url;
            try { url = Downloader.ValidateUrl(urlBox.Text); }
            catch (Exception ex) { ShowError(AppLanguage.ErrorMessage(ex), null); urlBox.Focus(); return; }
            // TextChanged invalidates old metadata, so normalize before taking
            // this inspection's generation snapshot.
            if (urlBox.Text != url) urlBox.Text = url;
            int generation = ++inspectGeneration;
            inspecting = true;
            inspectedMedia = null;
            inspectedUrl = null;
            formatBox.Items.Clear();
            inspectCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            CancellationTokenSource localCancellation = inspectCancellation;
            mediaTitle.Text = "Reading video information…";
            mediaDetail.Text = "This can take a moment depending on the website.";
            ShowActivity(ActivityKind.Progress, "Reading video information…");
            UpdateActions();
            try
            {
                MediaInfo info = await downloader.InspectAsync(url, new Progress<string>(delegate(string message)
                {
                    if (!closing && generation == inspectGeneration) ShowActivity(ActivityKind.Progress, message, true);
                }), localCancellation.Token);
                if (closing || generation != inspectGeneration || url != urlBox.Text.Trim()) return;
                inspectedMedia = info;
                inspectedUrl = url;
                mediaTitle.Text = info.Title;
                mediaDetail.Text = (String.IsNullOrWhiteSpace(info.Uploader) ? "Video" : info.Uploader) + "  •  " + info.DurationText;
                foreach (FormatOption option in info.Formats) formatBox.Items.Add(option);
                if (formatBox.Items.Count > 0) formatBox.SelectedIndex = 0;
                ShowActivity(ActivityKind.Info, "Video information loaded. Choose a format and save folder, then select Add & download.", true);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                if (!closing && generation == inspectGeneration)
                {
                    mediaTitle.Text = "Could not analyze this link";
                    mediaDetail.Text = "Check the link and read the activity details below.";
                    ShowError("Analysis failed. Try opening the link in your browser and check that the video is publicly available.", ex);
                }
            }
            finally
            {
                if (inspectCancellation == localCancellation) inspectCancellation = null;
                localCancellation.Dispose();
                inspecting = false;
                UpdateActions();
            }
        }

        private void AddDownload()
        {
            DismissPinnedActivity();
            if (!ready || inspectedMedia == null || inspectedUrl != urlBox.Text.Trim() || formatBox.SelectedItem == null) return;
            ShowActivity(ActivityKind.Info, "Adding this video to the download queue…");
            string folder;
            try
            {
                folder = Path.GetFullPath(folderBox.Text);
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex) { ShowError("Choose a writable download folder.", ex); return; }
            QueueJob job = new QueueJob
            {
                Id = Guid.NewGuid().ToString("N"), Url = inspectedUrl, Title = inspectedMedia.Title,
                Folder = folder, Format = (FormatOption)formatBox.SelectedItem, Status = "Queued", Added = DateTime.Now
            };
            jobs.Add(job);
            SaveState();
            queuePaused = false;
            RefreshJobs(job.Id);
            PumpQueue();
        }

        private async void PumpQueue()
        {
            if (pumping || queuePaused || !ready || closing) return;
            pumping = true;
            try
            {
                while (!queuePaused && !closing)
                {
                    QueueJob job = jobs.FirstOrDefault(j => j.Status == "Queued");
                    if (job == null) break;
                    activeJob = job;
                    job.Status = "Downloading";
                    job.CancelRequested = false;
                    job.Error = null;
                    downloadCancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                    CancellationTokenSource localCancellation = downloadCancellation;
                    RefreshJobs(job.Id);
                    statusLabel.Text = "●  Downloading";
                    try
                    {
                        DownloadResult result = await downloader.DownloadAsync(job.Url, job.Format, job.Folder,
                            new Progress<EngineProgress>(delegate(EngineProgress progress)
                            {
                                if (closing || activeJob != job) return;
                                if (progress.Percent >= 0) job.Percent = Math.Min(100, Math.Max(0, progress.Percent));
                                if (!String.IsNullOrEmpty(progress.FilePath)) job.FilePath = progress.FilePath;
                                if (job.Status == "Downloading" || job.Status == "Processing")
                                {
                                    string message = progress.Message ?? "";
                                    bool finishing = message.StartsWith("Finishing", StringComparison.OrdinalIgnoreCase)
                                        || message.IndexOf("Finalizing", StringComparison.OrdinalIgnoreCase) >= 0;
                                    job.Status = finishing ? "Processing" : "Downloading";
                                    statusLabel.Text = finishing ? "●  Combining / converting" : "●  Downloading";
                                }
                                UpdateJobRow(job);
                                if (!inspecting && (SelectedJob() == job || SelectedJob() == null))
                                    ShowActivity(ActivityKind.Progress, progress.Message ?? "Downloading…", true);
                            }), localCancellation.Token);
                        job.FilePath = result.FilePath;
                        if (!String.IsNullOrWhiteSpace(result.Title)) job.Title = result.Title;
                        job.Percent = 100;
                        job.Status = "Completed";
                        job.Error = null;
                    }
                    catch (OperationCanceledException)
                    {
                        job.Status = job.CancelRequested ? "Cancelled" : "Paused";
                        job.Error = job.CancelRequested ? "Cancelled. Partial download files may remain in the destination folder." : "Paused. Start queue to resume. Partial data will be reused when the source supports it.";
                    }
                    catch (Exception ex)
                    {
                        job.Status = "Failed";
                        job.Error = AppLanguage.ErrorMessage(ex);
                    }
                    finally
                    {
                        if (downloadCancellation == localCancellation) downloadCancellation = null;
                        localCancellation.Dispose();
                        activeJob = null;
                        SaveState();
                        RefreshJobs(job.Id);
                    }
                }
            }
            finally
            {
                pumping = false;
                if (!closing)
                {
                    statusLabel.Text = queuePaused ? "●  Queue paused" : "●  Ready to download";
                    UpdateActions();
                }
            }
        }

        private void ToggleQueue()
        {
            DismissPinnedActivity();
            if (!ready) return;
            ShowActivity(ActivityKind.Info, pumping ? "Pausing the download queue…" : "Starting the download queue…");
            if (pumping)
            {
                queuePaused = true;
                if (activeJob != null) { activeJob.Status = "Pausing…"; UpdateJobRow(activeJob); }
                if (downloadCancellation != null) downloadCancellation.Cancel();
            }
            else
            {
                foreach (QueueJob job in jobs.Where(j => j.Status == "Paused")) job.Status = "Queued";
                queuePaused = false;
                SaveState();
                RefreshJobs(null);
                PumpQueue();
            }
            UpdateActions();
        }

        private void CancelSelected()
        {
            DismissPinnedActivity();
            QueueJob job = SelectedJob();
            if (job == null) return;
            ShowActivity(ActivityKind.Info, "Cancelling the selected download…");
            if (job == activeJob)
            {
                job.CancelRequested = true;
                job.Status = "Cancelling…";
                if (downloadCancellation != null) downloadCancellation.Cancel();
            }
            else if (job.Status == "Queued" || job.Status == "Paused")
            {
                job.Status = "Cancelled";
                job.Error = "Cancelled. Partial download files may remain in the destination folder.";
                SaveState();
            }
            RefreshJobs(job.Id);
        }

        private void RetrySelected()
        {
            DismissPinnedActivity();
            QueueJob job = SelectedJob();
            if (job == null || job == activeJob || job.Status == "Completed") return;
            ShowActivity(ActivityKind.Info, "Retrying the selected download…");
            job.Status = "Queued";
            job.Error = null;
            job.CancelRequested = false;
            job.Percent = 0;
            queuePaused = false;
            SaveState();
            RefreshJobs(job.Id);
            PumpQueue();
        }

        private void ChooseFolder()
        {
            DismissPinnedActivity();
            ShowActivity(ActivityKind.Info, "Choose a save folder for future downloads.");
            using (EnglishFolderDialog picker = new EnglishFolderDialog(folderBox.Text))
            {
                if (picker.ShowDialog(this) == DialogResult.OK)
                {
                    folderBox.Text = picker.SelectedPath;
                    ShowActivity(ActivityKind.Info, "Download folder updated: " + picker.SelectedPath);
                    SaveState();
                }
            }
        }

        private void OpenSelectedFile()
        {
            DismissPinnedActivity();
            QueueJob job = SelectedJob();
            if (job == null || job.Status != "Completed") return;
            ShowActivity(ActivityKind.Info, "Opening the downloaded file in your default media player…");
            if (String.IsNullOrEmpty(job.FilePath) || !File.Exists(job.FilePath)) { ShowError("The downloaded file could not be found. Open its folder to check whether it was moved.", null); return; }
            try { Process.Start(new ProcessStartInfo(job.FilePath) { UseShellExecute = true }); }
            catch (Exception ex) { ShowError("Windows could not open this file. Choose a media player for this file type.", ex); }
        }

        private void OpenSelectedFolder()
        {
            DismissPinnedActivity();
            QueueJob job = SelectedJob();
            string folder = job == null ? folderBox.Text : job.Folder;
            ShowActivity(ActivityKind.Info, "Opening the download folder…");
            if (!Directory.Exists(folder)) { ShowError("This download folder no longer exists. Choose a new folder for future downloads.", null); return; }
            try { Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true }); }
            catch (Exception ex) { ShowError("Windows could not open this folder.", ex); }
        }

        private QueueJob SelectedJob()
        {
            return grid.SelectedRows.Count > 0 ? grid.SelectedRows[0].Tag as QueueJob : null;
        }

        private void RefreshJobs(string selectedId)
        {
            if (closing) return;
            QueueJob previous = SelectedJob();
            if (selectedId == null && previous != null) selectedId = previous.Id;
            refreshingJobs = true;
            try
            {
                grid.Rows.Clear();
                foreach (QueueJob job in jobs)
                {
                    int index = grid.Rows.Add(job.Title, job.Format == null ? "Unknown" : job.Format.Label, ProgressText(job), job.Status);
                    DataGridViewRow row = grid.Rows[index];
                    row.Tag = job;
                    row.Cells[0].ToolTipText = job.Title + "\n" + job.Url;
                    StyleJobStatus(row, job);
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows)
                {
                    QueueJob job = row.Tag as QueueJob;
                    if (job != null && job.Id == selectedId) { row.Selected = true; grid.CurrentCell = row.Cells[0]; break; }
                }
            }
            finally { refreshingJobs = false; }
            int completed = jobs.Count(j => j.Status == "Completed");
            int pending = jobs.Count(j => j.Status == "Queued" || j.Status == "Paused" || j == activeJob);
            queueLabel.Text = jobs.Count == 0 ? "No downloads yet" : completed.ToString(CultureInfo.InvariantCulture) + " completed  •  " + pending.ToString(CultureInfo.InvariantCulture) + " pending";
            UpdateActions();
            ShowSelectedDetails(true);
        }

        private void UpdateJobRow(QueueJob job)
        {
            foreach (DataGridViewRow row in grid.Rows)
            {
                if (row.Tag == job)
                {
                    row.Cells[2].Value = ProgressText(job);
                    row.Cells[3].Value = job.Status;
                    StyleJobStatus(row, job);
                    return;
                }
            }
        }

        private static string ProgressText(QueueJob job)
        {
            if (job.Status == "Completed") return "100%";
            return job.Percent > 0 ? Math.Min(99.9, job.Percent).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "—";
        }

        private static void StyleJobStatus(DataGridViewRow row, QueueJob job)
        {
            Color color = Ink;
            if (job.Status == "Failed") color = Color.FromArgb(255, 154, 163);
            else if (job.Status == "Paused" || job.Status == "Cancelled") color = Color.FromArgb(250, 200, 101);
            else if (job.Status == "Completed") color = Teal;
            row.Cells[3].Style.ForeColor = color;
            row.Cells[3].Style.SelectionForeColor = color;
        }

        private void UpdateActions()
        {
            if (closing) return;
            analyzeButton.Enabled = ready && !inspecting && !String.IsNullOrWhiteSpace(urlBox.Text);
            analyzeButton.Text = inspecting ? "Analyzing…" : "Analyze link";
            addButton.Enabled = ready && !inspecting && inspectedMedia != null && inspectedUrl == urlBox.Text.Trim() && formatBox.SelectedItem != null;
            formatBox.Enabled = ready && inspectedMedia != null && !inspecting;
            runButton.Text = pumping ? (queuePaused ? "Pausing…" : "Pause queue") : "Start queue";
            runButton.Enabled = ready && (!pumping || !queuePaused) && (pumping || jobs.Any(j => j.Status == "Queued" || j.Status == "Paused"));
            QueueJob selected = SelectedJob();
            cancelButton.Enabled = selected != null && (selected == activeJob || selected.Status == "Queued" || selected.Status == "Paused");
            retryButton.Enabled = ready && selected != null && selected != activeJob && (selected.Status == "Failed" || selected.Status == "Cancelled" || selected.Status == "Paused");
            fileButton.Enabled = selected != null && selected.Status == "Completed";
            folderButton.Enabled = !String.IsNullOrEmpty(selected == null ? folderBox.Text : selected.Folder);
            clearButton.Enabled = jobs.Any(j => j != activeJob && (j.Status == "Completed" || j.Status == "Cancelled" || j.Status == "Failed"));
        }

        private void ShowSelectedDetails(bool background = true)
        {
            QueueJob job = SelectedJob();
            if (job == null) return;
            if (job == activeJob)
            {
                if (!background) ShowActivity(ActivityKind.Progress, job.Status + "  •  " + job.Title);
                return;
            }
            string detail = job.Status + "  •  " + job.Title + Environment.NewLine;
            if (!String.IsNullOrEmpty(job.Error)) detail += AppLanguage.NormalizeDiagnostic(job.Error);
            else if (job.Status == "Completed") detail += job.FilePath ?? job.Folder;
            else detail += job.Url + Environment.NewLine + "Save to: " + job.Folder;
            ActivityKind kind = ActivityKind.Info;
            if (job.Status == "Failed") kind = ActivityKind.Error;
            else if (job.Status == "Completed") kind = ActivityKind.Success;
            else if (job.Status == "Paused" || job.Status == "Cancelled") kind = ActivityKind.Warning;
            ShowActivity(kind, detail, background, kind == ActivityKind.Error);
        }

        private void LoadState()
        {
            string defaultFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "StreamForge");
            folderBox.Text = defaultFolder;
            try
            {
                string path = Path.Combine(Bundle.DataDirectory, "settings.json");
                if (!File.Exists(path)) return;
                JavaScriptSerializer json = new JavaScriptSerializer();
                json.MaxJsonLength = 8 * 1024 * 1024;
                SavedState state = json.Deserialize<SavedState>(File.ReadAllText(path));
                if (state == null) return;
                if (!String.IsNullOrWhiteSpace(state.DownloadDirectory)) folderBox.Text = state.DownloadDirectory;
                if (state.Jobs != null)
                {
                    foreach (QueueJob job in state.Jobs)
                    {
                        if (job == null || job.Format == null || String.IsNullOrEmpty(job.Url)) continue;
                        if (job.Status != "Completed" && job.Status != "Cancelled" && job.Status != "Failed") job.Status = "Paused";
                        job.CancelRequested = false;
                        jobs.Add(job);
                    }
                }
            }
            catch (Exception ex)
            {
                ShowActivity(ActivityKind.Warning, "Saved settings could not be read. Fresh settings will be used. " + AppLanguage.ErrorMessage(ex), true, true);
            }
        }

        private void SaveState()
        {
            try
            {
                Directory.CreateDirectory(Bundle.DataDirectory);
                JavaScriptSerializer json = new JavaScriptSerializer();
                json.MaxJsonLength = 8 * 1024 * 1024;
                string path = Path.Combine(Bundle.DataDirectory, "settings.json");
                string temp = path + ".tmp";
                List<QueueJob> retained = jobs.Where(j => j.Status != "Completed" && j.Status != "Cancelled")
                    .Concat(jobs.Where(j => j.Status == "Completed" || j.Status == "Cancelled").ToList().TakeLastCompat(200))
                    .OrderBy(j => j.Added).ToList();
                File.WriteAllText(temp, json.Serialize(new SavedState { DownloadDirectory = folderBox.Text, Jobs = retained }));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception ex)
            {
                ShowActivity(ActivityKind.Warning, "Settings could not be saved: " + AppLanguage.ErrorMessage(ex), true, true);
            }
        }

        private void ClosingForm(object sender, FormClosingEventArgs e)
        {
            closing = true;
            queuePaused = true;
            if (activeJob != null) activeJob.Status = "Paused";
            lifetime.Cancel();
            if (inspectCancellation != null) inspectCancellation.Cancel();
            if (downloadCancellation != null) downloadCancellation.Cancel();
            SaveState();
        }

        private void ShowError(string context, Exception ex)
        {
            ShowActivity(ActivityKind.Error, context + (ex == null ? "" : Environment.NewLine + AppLanguage.ErrorMessage(ex)), false, true);
        }

        private void DismissPinnedActivity()
        {
            activityPinned = false;
        }

        private void ShowActivity(ActivityKind kind, string message, bool background = false, bool pin = false)
        {
            if (closing || (background && activityPinned)) return;
            activityPinned = pin;
            Color backgroundColor = Card;
            Color textColor = Ink;
            Color accentColor = Color.FromArgb(154, 174, 195);
            Color borderColor = Color.FromArgb(49, 69, 91);
            string heading = "ℹ INFO";
            if (kind == ActivityKind.Progress) heading = "● PROGRESS";
            else if (kind == ActivityKind.Error)
            {
                heading = "✖ ERROR";
                backgroundColor = Color.FromArgb(51, 27, 38);
                textColor = Color.FromArgb(255, 232, 235);
                accentColor = Color.FromArgb(255, 154, 163);
                borderColor = Color.FromArgb(125, 62, 76);
            }
            else if (kind == ActivityKind.Warning)
            {
                heading = "⚠ WARNING";
                backgroundColor = Color.FromArgb(49, 39, 23);
                textColor = Color.FromArgb(255, 241, 211);
                accentColor = Color.FromArgb(250, 200, 101);
                borderColor = Color.FromArgb(124, 99, 48);
            }
            else if (kind == ActivityKind.Success)
            {
                heading = "✓ SUCCESS";
                backgroundColor = Color.FromArgb(20, 46, 46);
                textColor = Color.FromArgb(220, 255, 247);
                accentColor = Teal;
                borderColor = Color.FromArgb(47, 105, 98);
            }
            activityFrame.BackColor = backgroundColor;
            activityFrame.SetColors(accentColor, borderColor);
            activitySurface.BackColor = backgroundColor;
            activityHeading.BackColor = backgroundColor;
            activityHeading.ForeColor = accentColor;
            activityHeading.Text = heading;
            activityHeading.AccessibleName = kind.ToString() + " activity status";
            activityBox.BackColor = backgroundColor;
            activityBox.ForeColor = textColor;
            activityBox.AccessibleName = kind.ToString() + " details";
            activityBox.AccessibleDescription = message ?? "";
            activityBox.Text = message ?? "";
            activityBox.SelectionStart = 0;
            activityBox.SelectionLength = 0;
            activityBox.ScrollToCaret();
        }

        private void ShowHelp()
        {
            MessageBox.Show(this,
                "StreamForge 1.1.0-beta.2\nYouTube Downloader for Windows.\n\n" +
                "1. Paste a YouTube video link and select Analyze link.\n" +
                "2. Choose video quality or audio format and a save folder.\n" +
                "3. Select Add & download. Use Pause queue to stop and resume later.\n\n" +
                "Pause/resume reuses partial files when supported by the source. Closing the app pauses the queue. Restored jobs start only when you choose Start queue.\n\n" +
                "This release downloads one video per link. Playlists, embedded browsing and casting are not included. Site support depends on yt-dlp; protected or unavailable content may fail.\n\n" +
                "Download only media you have permission to save.\n\n" +
                "Independent project; not affiliated with YouTube or Google.\n" +
                "First launch downloads verified tools from their official sources.\n\n" +
                "Download engine: yt-dlp — https://github.com/yt-dlp/yt-dlp\n" +
                "Media processing: FFmpeg — https://ffmpeg.org\n\n" +
                "JavaScript runtime: Deno — https://deno.com\n\n" +
                "Settings and extracted tools: " + Bundle.DataDirectory,
                "About StreamForge", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private static TableLayoutPanel Table(int columns, int rows)
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.ColumnCount = columns;
            table.RowCount = rows;
            table.Dock = DockStyle.Fill;
            table.Margin = new Padding(0);
            table.Padding = new Padding(0);
            if (columns == 1) table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            if (rows == 1) table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            return table;
        }

        private static Label Label(string text, Color color, float size, bool bold)
        {
            Label label = new Label(); StyleLabel(label, text, color, size, bold); return label;
        }

        private static void StyleLabel(Label label, string text, Color color, float size, bool bold)
        {
            label.Text = text; label.ForeColor = color;
            label.Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular);
            label.Dock = DockStyle.Fill; label.Margin = new Padding(0);
            label.TextAlign = ContentAlignment.MiddleLeft;
        }

        private static void StyleTextBox(TextBox box, string accessibleName)
        {
            box.Dock = DockStyle.Fill; box.Margin = new Padding(0, 4, 0, 3);
            box.BorderStyle = BorderStyle.FixedSingle;
            box.BackColor = Field; box.ForeColor = Ink;
            box.Font = new Font("Segoe UI", 10F);
            box.AccessibleName = accessibleName;
            EnglishTextMenu.Attach(box);
        }

        private static Button Button(string text, bool primary)
        {
            Button button = new Button(); StyleButton(button, text, primary); return button;
        }

        private static void StyleButton(Button button, string text, bool primary)
        {
            button.Text = text; button.Dock = DockStyle.Fill;
            button.Margin = new Padding(8, 0, 0, 0);
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.BorderColor = Color.FromArgb(64, 86, 107);
            button.BackColor = primary ? Teal : Field;
            button.ForeColor = primary ? Canvas : Ink;
            button.Font = new Font("Segoe UI", 9F, primary ? FontStyle.Bold : FontStyle.Regular);
            button.Cursor = Cursors.Hand;
            button.UseVisualStyleBackColor = false;
            button.AccessibleName = text;
        }

        private static void ConfigureAction(Button button, string text, int width, bool primary)
        {
            StyleButton(button, text, primary); button.Dock = DockStyle.None;
            button.Size = new Size(width, 34); button.Margin = new Padding(0, 0, 8, 0);
        }

        private sealed class ActivityFrame : Panel
        {
            private Color accentColor = Muted;
            private Color borderColor = Field;

            public ActivityFrame()
            {
                DoubleBuffered = true;
                AccessibleRole = AccessibleRole.Grouping;
                AccessibleName = "Activity and selected download status";
            }

            public void SetColors(Color accent, Color border)
            {
                accentColor = accent;
                borderColor = border;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
                using (Pen border = new Pen(borderColor))
                    e.Graphics.DrawRectangle(border, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
                using (SolidBrush accent = new SolidBrush(accentColor))
                    e.Graphics.FillRectangle(accent, 0, 0, 4, ClientSize.Height);
            }
        }

        private sealed class BrandPanel : Panel
        {
            public BrandPanel()
            {
                DoubleBuffered = true;
                ResizeRedraw = true;
                AccessibleName = "StreamForge";
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float markY = (ClientSize.Height - 42F) / 2F;
                using (SolidBrush mark = new SolidBrush(Teal)) e.Graphics.FillEllipse(mark, 0, markY, 42, 42);
                using (Pen arrow = new Pen(Canvas, 3.5F))
                {
                    arrow.StartCap = LineCap.Round;
                    arrow.EndCap = LineCap.Round;
                    arrow.LineJoin = LineJoin.Round;
                    e.Graphics.DrawLine(arrow, 21F, markY + 10F, 21F, markY + 27F);
                    e.Graphics.DrawLines(arrow, new[] {
                        new PointF(13.5F, markY + 20.5F), new PointF(21F, markY + 28F),
                        new PointF(28.5F, markY + 20.5F)
                    });
                    e.Graphics.DrawLine(arrow, 13F, markY + 34F, 29F, markY + 34F);
                }
                using (Font title = new Font("Segoe UI", 22F, FontStyle.Bold))
                using (SolidBrush white = new SolidBrush(Ink))
                {
                    float titleY = (ClientSize.Height - e.Graphics.MeasureString("StreamForge", title).Height) / 2F;
                    e.Graphics.DrawString("StreamForge", title, white, 54F, titleY);
                }
            }
        }
    }

    internal static class EnumerableCompat
    {
        public static List<T> TakeLastCompat<T>(this IList<T> list, int count)
        {
            return list.Skip(Math.Max(0, list.Count - count)).ToList();
        }
    }
}
