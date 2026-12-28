using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

internal sealed class UpdateDialog : Form
{
    readonly Label headline;
    readonly Label metaLabel;
    readonly TextBox notesBox;
    readonly ProgressBar progressBar;
    readonly Label statusLabel;
    readonly Button installButton;
    readonly Button githubButton;
    readonly Button closeButton;
    CancellationTokenSource cts;
    ReleaseInfo latest;
    bool downloading;

    internal UpdateDialog(ReleaseInfo preloaded = null)
    {
        latest = preloaded;
        UiTheme.Window(this);
        Text = "Обновление ClipToolset";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        MinimumSize = new Size(480, 380);
        ClientSize = new Size(540, 430);
        MinimizeBox = false;
        MaximizeBox = false;
        Padding = new Padding(16, 14, 16, 14);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        headline = new Label {
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 11f),
            ForeColor = UiTheme.Ink,
            Text = "Проверка обновлений на GitHub…",
            Margin = new Padding(0, 0, 0, 4)
        };

        string modeLabel = AppUpdater.IsInstalledDeployment() ? "Установленная версия" : "Портативная версия";
        metaLabel = new Label {
            AutoSize = true,
            Font = UiTheme.Small,
            ForeColor = UiTheme.Muted,
            Text = "Текущая версия: v" + AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion()) + " · " + modeLabel,
            Margin = new Padding(0, 0, 0, 10)
        };

        notesBox = new TextBox {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = UiTheme.Canvas,
            ForeColor = UiTheme.Ink,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 0, 0, 10),
            Text = "Запрос информации о последнем релизе…"
        };

        var progressPanel = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = new Padding(0, 0, 0, 10)
        };
        progressPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        statusLabel = new Label {
            AutoSize = true, ForeColor = UiTheme.Muted, Font = UiTheme.Small,
            Text = "", Margin = new Padding(0, 0, 0, 4)
        };
        progressBar = new ProgressBar {
            Dock = DockStyle.Top, Height = 16, Style = ProgressBarStyle.Marquee, Visible = false
        };
        progressPanel.Controls.Add(statusLabel, 0, 0);
        progressPanel.Controls.Add(progressBar, 0, 1);

        var buttons = new FlowLayoutPanel {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true, WrapContents = false, Margin = Padding.Empty
        };
        closeButton = new Button { Text = "Закрыть", Width = 108 };
        installButton = new Button { Text = "Установить обновление", Width = 186, Enabled = false, Margin = new Padding(0, 0, 8, 0) };
        githubButton = new Button { Text = "Открыть GitHub", Width = 136, Margin = new Padding(0, 0, 8, 0) };
        UiTheme.ActionButton(installButton);
        UiTheme.SecondaryButton(githubButton);
        UiTheme.SecondaryButton(closeButton);

        closeButton.Click += delegate {
            if (cts != null) cts.Cancel();
            Close();
        };
        githubButton.Click += delegate {
            string url = (latest != null && !string.IsNullOrEmpty(latest.HtmlUrl)) ? latest.HtmlUrl : AppUpdater.ReleasesPageUrl;
            try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
        };
        installButton.Click += delegate { StartInstall(); };

        buttons.Controls.Add(closeButton);
        buttons.Controls.Add(installButton);
        buttons.Controls.Add(githubButton);

        layout.Controls.Add(headline, 0, 0);
        layout.Controls.Add(metaLabel, 0, 1);
        layout.Controls.Add(notesBox, 0, 2);
        layout.Controls.Add(progressPanel, 0, 3);
        layout.Controls.Add(buttons, 0, 4);
        Controls.Add(layout);
        CancelButton = closeButton;

        Shown += delegate {
            if (latest != null) DisplayRelease(latest);
            else FetchLatest();
        };
    }

    async void FetchLatest()
    {
        cts = new CancellationTokenSource();
        progressBar.Style = ProgressBarStyle.Marquee;
        progressBar.Visible = true;
        statusLabel.Text = "Подключение к GitHub Releases…";
        try
        {
            latest = await AppUpdater.CheckLatestAsync(cts.Token);
            if (IsDisposed) return;
            progressBar.Visible = false;
            DisplayRelease(latest);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (IsDisposed) return;
            progressBar.Visible = false;
            headline.Text = "Не удалось проверить обновления";
            notesBox.Text = "Проверьте подключение к интернету или откройте страницу релизов вручную.\r\n\r\nПодробности: " + ex.Message;
            statusLabel.Text = "";
        }
    }

    void DisplayRelease(ReleaseInfo info)
    {
        string cur = AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion());
        string modeLabel = AppUpdater.IsInstalledDeployment() ? "Установленная версия" : "Портативная версия";
        metaLabel.Text = "Текущая: v" + cur + "  ·  На GitHub: v" + info.DisplayVersion + "  ·  " + modeLabel;

        bool newer = AppUpdater.IsNewer(info);
        if (newer)
        {
            headline.ForeColor = UiTheme.Accent;
            headline.Text = "Доступна новая версия ClipToolset v" + info.DisplayVersion;
            installButton.Enabled = true;
            statusLabel.Text = AppUpdater.IsAllUsersDeployment()
                ? "Для обновления потребуется подтверждение администратора. Данные сохранятся."
                : "Нажмите «Установить обновление» — история и избранные шаблоны сохранятся.";
            AcceptButton = installButton;
        }
        else
        {
            headline.ForeColor = UiTheme.Ink;
            headline.Text = "У вас установлена актуальная версия (v" + cur + ")";
            installButton.Enabled = false;
            statusLabel.Text = "Обновление не требуется.";
        }

        string rawNotes = string.IsNullOrWhiteSpace(info.ReleaseNotes)
            ? "Описание изменений не указано."
            : FormatReleaseNotes(info.ReleaseNotes);
        notesBox.Text = "Что нового в v" + info.DisplayVersion + ":\r\n\r\n" + rawNotes;
        notesBox.Select(0, 0);
    }

    internal static string FormatReleaseNotes(string notes)
    {
        string[] lines = (notes ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            line = System.Text.RegularExpressions.Regex.Replace(line, @"^\s*#{1,6}\s+", "");
            line = System.Text.RegularExpressions.Regex.Replace(line, @"^(\s*)[-*]\s+", "$1• ");
            line = System.Text.RegularExpressions.Regex.Replace(line, @"\[([^\]]+)\]\((https?://[^)]+)\)", "$1 ($2)");
            lines[i] = line.Replace("**", "").Replace("`", "");
        }
        return string.Join("\r\n", lines);
    }

    async void StartInstall()
    {
        if (downloading || latest == null) return;
        downloading = true;
        installButton.Enabled = false;
        closeButton.Text = "Отмена";
        progressBar.Style = ProgressBarStyle.Continuous;
        progressBar.Value = 0;
        progressBar.Visible = true;
        cts = new CancellationTokenSource();

        try
        {
            await AppUpdater.DownloadAndStageUpdateAsync(latest, delegate(string msg, int pct) {
                if (IsDisposed) return;
                BeginInvoke((MethodInvoker)delegate {
                    if (IsDisposed) return;
                    statusLabel.Text = msg;
                    progressBar.Value = Math.Max(0, Math.Min(100, pct));
                });
            }, cts.Token);

            if (IsDisposed) return;
            statusLabel.Text = "Обновление готово. Перезапуск ClipToolset…";
            progressBar.Value = 100;
            DialogResult = DialogResult.OK;
            Application.ExitThread();
        }
        catch (OperationCanceledException)
        {
            if (!IsDisposed)
            {
                statusLabel.Text = "Загрузка отменена.";
                progressBar.Visible = false;
                installButton.Enabled = true;
                closeButton.Text = "Закрыть";
            }
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                progressBar.Visible = false;
                statusLabel.ForeColor = Color.IndianRed;
                statusLabel.Text = "Ошибка обновления: " + ex.Message;
                installButton.Enabled = true;
                closeButton.Text = "Закрыть";
            }
        }
        finally { downloading = false; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (cts != null) cts.Cancel();
        base.OnFormClosing(e);
    }
}
