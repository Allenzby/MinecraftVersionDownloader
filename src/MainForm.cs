using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace McDownloader
{
    public class MainForm : Form
    {
        private const int DesignWidth = 660;
        private const int DesignHeight = 652;

        private HeaderPanel header;
        private ComboBox filterBox;
        private ComboBox versionBox;
        private ComboBox loaderBox;
        private ComboBox loaderVerBox;
        private Label attachLabel;
        private ComboBox attachBox;
        private Label attachHint;
        private PathBox dirBox;
        private FlatButton browseBtn;
        private ComboBox sourceBox;
        private FlatCheckBox isolationBox;
        private ToolTip isolationTip;
        private FlatButton installBtn;
        private FlatButton cancelBtn;
        private FlatButton openBtn;
        private RoundProgress progressBar;
        private Label percentLabel;
        private Label statusLabel;
        private Label javaLabel;
        private Dot javaDot;
        private LogPanel logPanel;
        private RichTextBox logBox;
        private ToolTip javaTip;
        private ToolTip attachTip;
        private Image appIcon;

        private VersionManifest manifest;
        private CancellationTokenSource cts;
        private bool busy;
        private bool populating;

        private readonly Downloader api = new Downloader(null);
        private List<LoaderVersionInfo> loaderVersions = new List<LoaderVersionInfo>();
        private List<OptiFineInfo> optiFineVersions = new List<OptiFineInfo>();
        private List<string> fabricApiVersions = new List<string>();
        private readonly Dictionary<string, List<LoaderVersionInfo>> loaderCache =
            new Dictionary<string, List<LoaderVersionInfo>>();
        private readonly Dictionary<string, List<OptiFineInfo>> optifineCache =
            new Dictionary<string, List<OptiFineInfo>>();
        private readonly Dictionary<string, List<string>> fabricApiCache =
            new Dictionary<string, List<string>>();
        private int loaderToken;
        private int attachToken;

        public MainForm()
        {
            Ui.Init();

            Text = "Minecraft 版本下载器";

            // 排版由 Ui 按屏幕 DPI 手动缩放，关闭 WinForms 自带的自动缩放以免放大两次
            AutoScaleMode = AutoScaleMode.None;

            ClientSize = new Size(Ui.D(DesignWidth), Ui.D(DesignHeight));
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            Font = Ui.Font("Microsoft YaHei UI", 9F);
            BackColor = Theme.Bg;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw, true);

            try
            {
                this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (this.Icon != null) appIcon = this.Icon.ToBitmap();
            }
            catch { }

            BuildUi();

            Load += MainForm_Load;
            FormClosing += MainForm_FormClosing;
        }

        // ------------------------------------------------------------------
        // 界面
        // ------------------------------------------------------------------

        private void BuildUi()
        {
            header = new HeaderPanel();
            header.Title = "Minecraft 版本下载器";
            header.Subtitle = "原版 / Fabric / Forge / NeoForge · 下载校验后由 PCL 启动";
            header.AppIcon = appIcon;
            header.SetBounds(0, 0, Ui.D(DesignWidth), Ui.D(84));

            // 第一行：版本类型 + 游戏版本
            Label lblFilter = MakeLabel("版本类型", 40, 112, 64, 26, 9F, Theme.Muted);

            filterBox = MakeCombo(104, 112, 120);
            filterBox.Items.AddRange(new object[] { "正式版", "快照", "全部" });
            filterBox.SelectedIndex = 0;
            filterBox.SelectedIndexChanged += FilterBox_SelectedIndexChanged;

            Label lblVersion = MakeLabel("游戏版本", 244, 112, 64, 26, 9F, Theme.Muted);

            versionBox = MakeCombo(308, 112, 312);
            versionBox.SelectedIndexChanged += VersionBox_SelectedIndexChanged;

            // 第二行：加载器 + 加载器版本
            Label lblLoader = MakeLabel("加载器", 40, 150, 64, 26, 9F, Theme.Muted);

            loaderBox = MakeCombo(104, 150, 150);
            loaderBox.Items.AddRange(new object[] { "原版", "Fabric", "Forge", "NeoForge" });
            loaderBox.SelectedIndex = 0;
            loaderBox.SelectedIndexChanged += LoaderBox_SelectedIndexChanged;

            Label lblLoaderVer = MakeLabel("加载器版本", 266, 150, 76, 26, 9F, Theme.Muted);

            loaderVerBox = MakeCombo(344, 150, 276);
            loaderVerBox.Items.Add("—");
            loaderVerBox.SelectedIndex = 0;
            loaderVerBox.Enabled = false;

            // 第三行：附加组件（OptiFine / Fabric API）
            attachLabel = MakeLabel("OptiFine", 40, 188, 76, 26, 9F, Theme.Muted);

            attachBox = MakeCombo(120, 188, 380);
            attachBox.Items.Add("不安装");
            attachBox.SelectedIndex = 0;
            attachBox.Enabled = false;

            attachHint = MakeLabel("可选", 508, 188, 112, 26, 8F, Theme.MutedLight);

            attachTip = new ToolTip();
            attachTip.SetToolTip(attachBox, "OptiFine 需要运行官方安装器，最后点一次 Install");

            // 第四行：安装目录
            Label lblDir = MakeLabel("安装目录", 40, 226, 64, 32, 9F, Theme.Muted);

            dirBox = new PathBox();
            dirBox.SetBounds(Ui.D(104), Ui.D(226), Ui.D(396), Ui.D(32));
            dirBox.ValueLeave += DirBox_Leave;

            browseBtn = MakeButton("浏览…", ButtonVariant.Secondary, 508, 226, 112, 32);
            browseBtn.Click += BrowseBtn_Click;

            // Java 状态
            javaDot = new Dot();
            javaDot.SetBounds(Ui.D(40), Ui.D(275), Ui.D(8), Ui.D(8));

            javaLabel = new Label();
            javaLabel.SetBounds(Ui.D(54), Ui.D(269), Ui.D(566), Ui.D(18));
            javaLabel.BackColor = Theme.Card;
            javaLabel.ForeColor = Theme.Muted;
            javaLabel.Font = Ui.Font("Microsoft YaHei UI", 8.5F);
            javaLabel.TextAlign = ContentAlignment.MiddleLeft;
            javaLabel.AutoEllipsis = true;
            javaLabel.Text = "正在检测 Java…";

            javaTip = new ToolTip();

            // 下载源
            Label lblSource = MakeLabel("下载源", 40, 296, 60, 26, 9F, Theme.Muted);

            sourceBox = MakeCombo(104, 296, 280);
            sourceBox.Items.AddRange(new object[]
            {
                "自动（官方优先，失败切镜像）",
                "仅官方源",
                "仅 BMCLAPI 镜像"
            });
            sourceBox.SelectedIndex = 0;

            isolationBox = new FlatCheckBox();
            isolationBox.Text = "版本隔离（模组放版本文件夹）";
            isolationBox.Font = Ui.Font("Microsoft YaHei UI", 8.5F);
            isolationBox.SetBounds(Ui.D(396), Ui.D(295), Ui.D(228), Ui.D(28));
            isolationBox.Checked = true;

            isolationTip = new ToolTip();
            isolationTip.SetToolTip(isolationBox,
                "和 PCL 的「版本隔离」一致：Fabric API 和 mods 放进 versions\\<版本>\\mods。\n"
                + "关闭则放进 .minecraft\\mods（多版本共用一个模组列表）。");

            // 按钮
            installBtn = MakeButton("开始安装", ButtonVariant.Primary, 40, 332, 140, 38);
            installBtn.Click += InstallBtn_Click;

            cancelBtn = MakeButton("取消", ButtonVariant.Secondary, 192, 332, 80, 38);
            cancelBtn.Enabled = false;
            cancelBtn.Click += CancelBtn_Click;

            openBtn = MakeButton("打开目录", ButtonVariant.Ghost, 284, 332, 104, 38);
            openBtn.Click += OpenBtn_Click;

            // 进度
            progressBar = new RoundProgress();
            progressBar.SetBounds(Ui.D(40), Ui.D(390), Ui.D(470), Ui.D(12));

            percentLabel = new Label();
            percentLabel.SetBounds(Ui.D(520), Ui.D(383), Ui.D(100), Ui.D(22));
            percentLabel.BackColor = Theme.Card;
            percentLabel.ForeColor = Theme.AccentDark;
            percentLabel.Font = Ui.Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold);
            percentLabel.TextAlign = ContentAlignment.MiddleRight;
            percentLabel.Text = "";

            statusLabel = MakeLabel("就绪", 40, 408, 580, 20, 8.5F, Theme.Muted);

            logPanel = new LogPanel();
            logPanel.SetBounds(Ui.D(40), Ui.D(432), Ui.D(580), Ui.D(188));
            logBox = logPanel.Box;

            Controls.Add(header);
            Controls.Add(lblFilter);
            Controls.Add(filterBox);
            Controls.Add(lblVersion);
            Controls.Add(versionBox);
            Controls.Add(lblLoader);
            Controls.Add(loaderBox);
            Controls.Add(lblLoaderVer);
            Controls.Add(loaderVerBox);
            Controls.Add(attachLabel);
            Controls.Add(attachBox);
            Controls.Add(attachHint);
            Controls.Add(lblDir);
            Controls.Add(dirBox);
            Controls.Add(browseBtn);
            Controls.Add(javaDot);
            Controls.Add(javaLabel);
            Controls.Add(lblSource);
            Controls.Add(sourceBox);
            Controls.Add(isolationBox);
            Controls.Add(installBtn);
            Controls.Add(cancelBtn);
            Controls.Add(openBtn);
            Controls.Add(progressBar);
            Controls.Add(percentLabel);
            Controls.Add(statusLabel);
            Controls.Add(logPanel);

            // Tab 顺序
            filterBox.TabIndex = 0;
            versionBox.TabIndex = 1;
            loaderBox.TabIndex = 2;
            loaderVerBox.TabIndex = 3;
            attachBox.TabIndex = 4;
            dirBox.TabIndex = 5;
            browseBtn.TabIndex = 6;
            sourceBox.TabIndex = 7;
            isolationBox.TabIndex = 8;
            installBtn.TabIndex = 9;
            cancelBtn.TabIndex = 10;
            openBtn.TabIndex = 11;
        }

        private static Label MakeLabel(string text, int x, int y, int w, int h, float size, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.SetBounds(Ui.D(x), Ui.D(y), Ui.D(w), Ui.D(h));
            l.BackColor = Theme.Card;
            l.ForeColor = color;
            l.Font = Ui.Font("Microsoft YaHei UI", size);
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.AutoSize = false;
            return l;
        }

        private ComboBox MakeCombo(int x, int y, int w)
        {
            ScaledCombo cb = new ScaledCombo();
            cb.BackColor = Color.White;
            cb.ForeColor = Theme.Text;
            cb.Font = Ui.Font("Microsoft YaHei UI", 9F);
            cb.SetBounds(Ui.D(x), Ui.D(y), Ui.D(w), Ui.D(26));
            return cb;
        }

        private FlatButton MakeButton(string text, ButtonVariant variant, int x, int y, int w, int h)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.Variant = variant;
            b.SetBounds(Ui.D(x), Ui.D(y), Ui.D(w), Ui.D(h));
            return b;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Bg);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);

            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            float s = ClientSize.Width / (float)DesignWidth;
            if (s <= 0) s = 1F;

            Rectangle card = new Rectangle(
                (int)Math.Round(16 * s),
                (int)Math.Round(96 * s),
                (int)Math.Round(628 * s),
                (int)Math.Round(540 * s));

            int radius = Math.Max(6, (int)Math.Round(14 * s));
            int shadowOffset = Math.Max(1, (int)Math.Round(2 * s));

            // 柔和投影：多层低透明度圆角矩形
            for (int i = 6; i >= 1; i--)
            {
                Rectangle sr = card;
                sr.Offset(0, shadowOffset);
                sr.Inflate((int)Math.Round(i * s), (int)Math.Round(i * s));

                using (GraphicsPath sp = Draw.Rounded(sr, radius + i))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(5, 22, 34, 46)))
                {
                    g.FillPath(sb, sp);
                }
            }

            using (GraphicsPath cp = Draw.Rounded(card, radius))
            using (SolidBrush cb = new SolidBrush(Theme.Card))
            using (Pen pen = new Pen(Theme.Border))
            {
                g.FillPath(cb, cp);
                g.DrawPath(pen, cp);
            }
        }

        // ------------------------------------------------------------------
        // 启动 / 设置
        // ------------------------------------------------------------------

        private async void MainForm_Load(object sender, EventArgs e)
        {
            LoadSettings();
            UpdateJavaLabel();

            SetBusy(true);
            SetStatus("正在获取版本清单…");

            try
            {
                Downloader d = new Downloader(AppendLog);
                manifest = await d.GetManifestAsync(SourceMode.Auto, CancellationToken.None);
                AppendLog("版本清单就绪，共 " + manifest.versions.Count + " 个版本");
                PopulateVersions();
                SetStatus("就绪");
            }
            catch (Exception ex)
            {
                AppendLog("获取版本清单失败: " + ex.Message);
                SetStatus("无法获取版本清单");
                MessageBox.Show(this,
                    "无法获取版本清单：\n" + ex.Message + "\n\n请检查网络后重开程序。",
                    "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
            }

            if (versionBox.Items.Count > 0) VersionBox_SelectedIndexChanged(null, EventArgs.Empty);
        }

        private void PopulateVersions()
        {
            if (manifest == null || manifest.versions == null) return;

            populating = true;
            try
            {
                int filter = filterBox.SelectedIndex;
                string latest = manifest.latest != null ? manifest.latest.release : null;

                versionBox.BeginUpdate();
                versionBox.Items.Clear();

                foreach (VersionEntry v in manifest.versions)
                {
                    if (filter == 0 && v.type != "release") continue;
                    if (filter == 1 && v.type != "snapshot") continue;
                    versionBox.Items.Add(v.id);
                }

                versionBox.EndUpdate();

                if (versionBox.Items.Count > 0)
                {
                    int idx = latest != null ? versionBox.Items.IndexOf(latest) : -1;
                    versionBox.SelectedIndex = idx >= 0 ? idx : 0;
                }
            }
            finally
            {
                populating = false;
            }
        }

        private void FilterBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!populating) PopulateVersions();
            if (!populating) VersionBox_SelectedIndexChanged(null, EventArgs.Empty);
        }

        private void VersionBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (populating || busy) return;

            loaderToken++;
            attachToken++;

            loaderVersions = new List<LoaderVersionInfo>();
            loaderVerBox.Items.Clear();
            loaderVerBox.Items.Add("—");
            loaderVerBox.SelectedIndex = 0;
            loaderVerBox.Enabled = false;

            populating = true;
            try { loaderBox.SelectedIndex = 0; }
            finally { populating = false; }

            ResetAttach(LoaderKind.Vanilla);
        }

        private void LoaderBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (populating || busy) return;

            int index = Math.Max(0, Math.Min(3, loaderBox.SelectedIndex));
            LoaderKind kind = (LoaderKind)index;

            loaderToken++;
            attachToken++;

            loaderVersions = new List<LoaderVersionInfo>();
            loaderVerBox.Items.Clear();
            loaderVerBox.Items.Add("—");
            loaderVerBox.SelectedIndex = 0;
            loaderVerBox.Enabled = false;

            ResetAttach(kind);

            if (kind == LoaderKind.Vanilla) return;

            string game = versionBox.SelectedItem as string;
            if (string.IsNullOrEmpty(game)) return;

            LoadLoaderVersionsAsync(kind, game);
        }

        private async void LoadLoaderVersionsAsync(LoaderKind kind, string game)
        {
            int token = ++loaderToken;
            BeginComboLoading(loaderVerBox, "加载中…");
            SetStatus("正在获取 " + LoaderName(kind) + " 版本…");

            try
            {
                string key = (int)kind + "|" + game;
                List<LoaderVersionInfo> list;

                if (!loaderCache.TryGetValue(key, out list))
                {
                    list = await api.GetLoaderVersionsAsync(kind, game, CancellationToken.None);
                    loaderCache[key] = list;
                }

                if (token != loaderToken) return;

                loaderVersions = list;
                loaderVerBox.Items.Clear();
                loaderVerBox.Items.Add("自动（最新）");
                foreach (LoaderVersionInfo v in list) loaderVerBox.Items.Add(v);
                loaderVerBox.SelectedIndex = 0;
                loaderVerBox.Enabled = list.Count > 0;

                if (list.Count == 0)
                {
                    AppendLog(LoaderName(kind) + " 没有适用于 " + game + " 的版本");
                    SetStatus("该游戏版本没有 " + LoaderName(kind));
                }
                else
                {
                    AppendLog(LoaderName(kind) + " 可用版本 " + list.Count + " 个");
                    SetStatus("就绪");
                }

                LoadAttachAsync(kind, game);
            }
            catch (Exception ex)
            {
                if (token != loaderToken) return;

                AppendLog(LoaderName(kind) + " 版本列表获取失败: " + ex.Message);
                loaderVerBox.Items.Clear();
                loaderVerBox.Items.Add("获取失败");
                loaderVerBox.SelectedIndex = 0;
                loaderVerBox.Enabled = false;
                SetStatus("版本列表获取失败");
            }
        }

        private void ResetAttach(LoaderKind kind)
        {
            attachToken++;
            optiFineVersions = new List<OptiFineInfo>();
            fabricApiVersions = new List<string>();

            attachBox.Items.Clear();
            attachBox.Enabled = false;
            attachHint.Text = "";

            if (kind == LoaderKind.NeoForge)
            {
                attachLabel.Text = "附加组件";
                attachBox.Items.Add("无");
                attachBox.SelectedIndex = 0;
            }
            else if (kind == LoaderKind.Fabric)
            {
                attachLabel.Text = "Fabric API";
                attachBox.Items.Add("不安装");
                attachBox.SelectedIndex = 0;
            }
            else
            {
                attachLabel.Text = "OptiFine";
                attachBox.Items.Add("不安装");
                attachBox.SelectedIndex = 0;
            }
        }

        private async void LoadAttachAsync(LoaderKind kind, string game)
        {
            if (kind == LoaderKind.NeoForge)
            {
                attachHint.Text = "";
                return;
            }

            int token = ++attachToken;
            BeginComboLoading(attachBox, "加载中…");

            try
            {
                if (kind == LoaderKind.Fabric)
                {
                    List<string> list;
                    if (!fabricApiCache.TryGetValue(game, out list))
                    {
                        list = await api.GetFabricApiVersionsAsync(game, CancellationToken.None);
                        fabricApiCache[game] = list;
                    }

                    if (token != attachToken) return;

                    fabricApiVersions = list;
                    attachBox.Items.Clear();
                    attachBox.Items.Add("不安装");
                    foreach (string v in list) attachBox.Items.Add(v);
                    attachBox.SelectedIndex = 0;
                    attachBox.Enabled = list.Count > 0;
                    attachHint.Text = list.Count > 0 ? "放进 mods" : "无匹配版本";
                }
                else
                {
                    List<OptiFineInfo> list;
                    if (!optifineCache.TryGetValue(game, out list))
                    {
                        list = await api.GetOptiFineVersionsAsync(game, CancellationToken.None);
                        optifineCache[game] = list;
                    }

                    if (token != attachToken) return;

                    optiFineVersions = list;
                    attachBox.Items.Clear();
                    attachBox.Items.Add("不安装");
                    foreach (OptiFineInfo o in list) attachBox.Items.Add(o);
                    attachBox.SelectedIndex = 0;
                    attachBox.Enabled = list.Count > 0;
                    attachHint.Text = list.Count > 0 ? "可选" : "该版本无 OptiFine";
                }
            }
            catch (Exception ex)
            {
                if (token != attachToken) return;

                AppendLog("附加组件列表获取失败: " + ex.Message);
                attachBox.Items.Clear();
                attachBox.Items.Add("不安装");
                attachBox.SelectedIndex = 0;
                attachBox.Enabled = false;
                attachHint.Text = "";
            }
        }

        private static void BeginComboLoading(ComboBox box, string text)
        {
            box.Items.Clear();
            box.Items.Add(text);
            box.SelectedIndex = 0;
            box.Enabled = false;
        }

        private static string LoaderName(LoaderKind kind)
        {
            if (kind == LoaderKind.Fabric) return "Fabric";
            if (kind == LoaderKind.Forge) return "Forge";
            if (kind == LoaderKind.NeoForge) return "NeoForge";
            return "原版";
        }

        private void DirBox_Leave(object sender, EventArgs e)
        {
            UpdateJavaLabel();
        }

        private void UpdateJavaLabel()
        {
            try
            {
                IList<string> javas = Downloader.ListJavas(dirBox.Text.Trim());

                if (javas.Count == 0)
                {
                    javaDot.DotColor = Theme.Warn;
                    javaLabel.ForeColor = Theme.Warn;
                    javaLabel.Text = "未检测到 Java（Forge/NeoForge 安装需要 Java，启动器通常也会自动处理）";
                    javaTip.SetToolTip(javaLabel, "");
                    return;
                }

                // 不要把整条路径塞进标签：Label 会按空格换行，长路径会跑到第二行被裁掉。
                // 标签只列大版本号，完整路径放 ToolTip。
                List<int> majors = new List<int>();
                string tip = "";
                string fallback = null;

                foreach (string exe in javas)
                {
                    int major = Downloader.ReadJavaMajor(exe);
                    if (major > 0 && !majors.Contains(major)) majors.Add(major);
                    if (fallback == null) fallback = exe;

                    string line = Downloader.DescribeJava(exe);
                    if (line == null) line = "Java";
                    tip += (tip.Length > 0 ? "\r\n" : "") + line + "  →  " + exe;
                }

                majors.Sort();
                majors.Reverse();

                string text = "已检测到 ";
                if (majors.Count > 0)
                {
                    for (int i = 0; i < majors.Count; i++)
                    {
                        if (i > 0) text += "、";
                        text += "Java " + majors[i];
                    }
                }
                else
                {
                    text = "已检测到 Java: " + ShortPath(fallback);
                }

                javaDot.DotColor = Theme.Accent;
                javaLabel.ForeColor = Theme.AccentDark;
                javaLabel.Text = text;
                javaTip.SetToolTip(javaLabel, tip);
            }
            catch
            {
                javaLabel.Text = "";
            }
        }

        private static string ShortPath(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || path.Length <= 55) return path;

                string[] parts = path.Split(Path.DirectorySeparatorChar);
                int take = Math.Min(3, parts.Length);
                string tail = string.Join("\\", parts, parts.Length - take, take);
                if (tail.Length > 52) tail = tail.Substring(tail.Length - 52);
                return "…\\" + tail;
            }
            catch { return path; }
        }

        // ------------------------------------------------------------------
        // 安装
        // ------------------------------------------------------------------

        private async void InstallBtn_Click(object sender, EventArgs e)
        {
            if (busy) return;

            string version = versionBox.SelectedItem as string;
            if (string.IsNullOrEmpty(version))
            {
                MessageBox.Show(this, "请先选择一个版本。", "提示");
                return;
            }

            LoaderKind kind = (LoaderKind)Math.Max(0, Math.Min(3, loaderBox.SelectedIndex));
            string loaderVersion = null;

            if (kind != LoaderKind.Vanilla)
            {
                if (loaderVersions.Count == 0)
                {
                    MessageBox.Show(this, "没有可用的 " + LoaderName(kind) + " 版本，请换一个游戏版本。", "提示");
                    return;
                }

                LoaderVersionInfo info = loaderVerBox.SelectedItem as LoaderVersionInfo;
                if (info != null) loaderVersion = info.Id;
            }

            string fabricApiVersion = null;
            OptiFineInfo optifine = null;

            if (kind == LoaderKind.Fabric)
            {
                if (attachBox.SelectedIndex > 0) fabricApiVersion = attachBox.SelectedItem as string;
            }
            else if (kind == LoaderKind.Vanilla || kind == LoaderKind.Forge)
            {
                if (attachBox.SelectedIndex > 0) optifine = attachBox.SelectedItem as OptiFineInfo;
            }

            string dir;
            try
            {
                dir = Path.GetFullPath(dirBox.Text.Trim());
            }
            catch
            {
                MessageBox.Show(this, "安装目录无效。", "提示");
                return;
            }

            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法创建安装目录：\n" + ex.Message, "提示");
                return;
            }

            cts = new CancellationTokenSource();
            SetBusy(true);
            logBox.Clear();
            progressBar.Value = 0;
            percentLabel.Text = "0%";

            InstallOptions options = new InstallOptions();
            options.VersionId = version;
            options.TargetDir = dir;
            options.Source = (SourceMode)Math.Max(0, Math.Min(2, sourceBox.SelectedIndex));
            options.Loader = kind;
            options.LoaderVersion = loaderVersion;
            options.FabricApiVersion = fabricApiVersion;
            options.VersionIsolation = isolationBox.Checked;
            options.OptiFine = optifine;
            options.OpenOptiFineInstaller = true;
            options.Token = cts.Token;
            options.Log = AppendLog;
            options.Status = SetStatus;
            options.Progress = new Progress<ProgressInfo>(OnProgress);

            string loaderText = kind == LoaderKind.Vanilla
                ? "原版"
                : LoaderName(kind) + " " + (loaderVersion != null ? loaderVersion : "自动");

            AppendLog("开始安装 " + version + "（" + loaderText + "）  ->  " + dir);
            AppendLog("只写入 versions / libraries / assets，遇到同名文件先校验再决定是否替换");
            if (isolationBox.Checked)
                AppendLog("版本隔离：模组目录为 versions\\<版本>\\mods，和 PCL 的版本隔离一致");

            Downloader d = new Downloader(AppendLog);

            try
            {
                await d.InstallAsync(options);
                SetStatus("安装完成");
                progressBar.Value = 100;
                percentLabel.Text = "100%";
                SaveSettings();

                string extra = optifine != null
                    ? "\n\nOptiFine 安装器已经打开，请在窗口里点 Install 完成最后一步。"
                    : "";

                if (MessageBox.Show(this, "安装完成！" + extra + "\n\n是否打开安装目录？", "完成",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    OpenDir(dir);
                }
            }
            catch (OperationCanceledException)
            {
                AppendLog("已取消。");
                SetStatus("已取消");
            }
            catch (Exception ex)
            {
                AppendLog("安装失败: " + ex.Message);
                SetStatus("安装失败");
                MessageBox.Show(this,
                    "安装失败：\n" + ex.Message + "\n\n详细信息见日志。",
                    "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetBusy(false);
                if (cts != null)
                {
                    cts.Dispose();
                    cts = null;
                }
                UpdateJavaLabel();
            }
        }

        private void CancelBtn_Click(object sender, EventArgs e)
        {
            if (cts != null) cts.Cancel();
        }

        private void OpenBtn_Click(object sender, EventArgs e)
        {
            OpenDir(dirBox.Text.Trim());
        }

        private void OpenDir(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开目录：\n" + ex.Message, "提示");
            }
        }

        private void BrowseBtn_Click(object sender, EventArgs e)
        {
            // 用资源管理器风格的文件夹选择窗口，而不是老的 FolderBrowserDialog。
            string picked = FolderPicker.Show(this, "选择 Minecraft 安装目录", dirBox.Text.Trim());

            if (picked == null) return;   // 用户取消

            dirBox.Text = picked;
            UpdateJavaLabel();
        }

        // ------------------------------------------------------------------
        // 进度 / 日志
        // ------------------------------------------------------------------

        private void OnProgress(ProgressInfo p)
        {
            try
            {
                if (p.Total > 0)
                {
                    int pct = (int)(p.Done * 100L / p.Total);
                    if (pct < 0) pct = 0;
                    if (pct > 100) pct = 100;

                    progressBar.Value = pct;
                    percentLabel.Text = pct + "%";
                    statusLabel.Text = p.Phase + "  " + p.Done + "/" + p.Total;
                }
                else
                {
                    progressBar.Value = 0;
                    percentLabel.Text = "";
                    statusLabel.Text = p.Phase;
                }
            }
            catch { }
        }

        private void SetStatus(string text)
        {
            if (statusLabel.InvokeRequired)
            {
                try { statusLabel.BeginInvoke(new Action<string>(SetStatus), text); } catch { }
                return;
            }
            statusLabel.Text = text;
        }

        private void AppendLog(string msg)
        {
            if (logBox.InvokeRequired)
            {
                try { logBox.BeginInvoke(new Action<string>(AppendLog), msg); } catch { }
                return;
            }

            string stamp = "[" + DateTime.Now.ToString("HH:mm:ss") + "] ";

            try
            {
                logBox.SelectionStart = logBox.TextLength;
                logBox.SelectionLength = 0;
                logBox.SelectionColor = Color.FromArgb(122, 134, 148);
                logBox.AppendText(stamp);
                logBox.SelectionColor = Theme.LogText;
                logBox.AppendText(msg + Environment.NewLine);
                logBox.SelectionStart = logBox.TextLength;
                logBox.ScrollToCaret();
            }
            catch
            {
                logBox.AppendText(stamp + msg + Environment.NewLine);
            }
        }

        private void SetBusy(bool value)
        {
            busy = value;
            filterBox.Enabled = !value;
            versionBox.Enabled = !value;
            loaderBox.Enabled = !value;
            dirBox.Enabled = !value;
            browseBtn.Enabled = !value;
            sourceBox.Enabled = !value;
            installBtn.Enabled = !value;
            cancelBtn.Enabled = value && cts != null;

            loaderVerBox.Enabled = !value && loaderVersions.Count > 0;
            attachBox.Enabled = !value && attachBox.Items.Count > 1;
            isolationBox.Enabled = !value;
        }

        // ------------------------------------------------------------------
        // 设置持久化
        // ------------------------------------------------------------------

        private static string SettingsPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "MinecraftDownloader", "settings.ini");
            }
        }

        private void LoadSettings()
        {
            string defaultDir = @"D:\mc\.minecraft";
            if (!Directory.Exists("D:\\"))
            {
                defaultDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
            }

            string dir = defaultDir;
            int source = 0;
            int filter = 0;
            bool isolation = true;

            try
            {
                if (File.Exists(SettingsPath))
                {
                    foreach (string line in File.ReadAllLines(SettingsPath))
                    {
                        int eq = line.IndexOf('=');
                        if (eq <= 0) continue;

                        string key = line.Substring(0, eq).Trim();
                        string val = line.Substring(eq + 1).Trim();

                        if (key == "dir" && val.Length > 0) dir = val;
                        else if (key == "source") int.TryParse(val, out source);
                        else if (key == "filter") int.TryParse(val, out filter);
                        else if (key == "isolation") isolation = val != "0";
                    }
                }
            }
            catch { }

            filterBox.SelectedIndex = Math.Max(0, Math.Min(2, filter));
            sourceBox.SelectedIndex = Math.Max(0, Math.Min(2, source));
            isolationBox.Checked = isolation;
            dirBox.Text = dir;
        }

        private void SaveSettings()
        {
            try
            {
                string dir = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                File.WriteAllLines(SettingsPath, new string[]
                {
                    "dir=" + dirBox.Text.Trim(),
                    "source=" + sourceBox.SelectedIndex,
                    "filter=" + filterBox.SelectedIndex,
                    "isolation=" + (isolationBox.Checked ? "1" : "0")
                });
            }
            catch { }
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            if (busy)
            {
                DialogResult r = MessageBox.Show(this,
                    "正在安装，确定要退出吗？", "确认",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);

                if (r != DialogResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                if (cts != null) cts.Cancel();
            }

            SaveSettings();
        }
    }
}
