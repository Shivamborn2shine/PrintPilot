using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using PrintAway.Engine;
using PrintAway.SaaS;
using PrintAway.Storage;
using PrintAway.Tunnel;
using PrintAway.Updater;
using PrintAway.Web;
using PrintAway.Worker;

namespace PrintAway.Gui
{
    public sealed class StationGuiForm : Form
    {
        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern int RegisterWindowMessage(string lpString);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
        private const int SW_RESTORE = 9;

        public static readonly int WM_SHOWME = RegisterWindowMessage("PRINTAWAY_SHOWME_RESTORE_MSG");

        private readonly PrintAwayRepository _repo;
        private readonly LocalPrintWorker _worker;
        private readonly PrintAwayHttpServer _server;
        private TunnelManager _tunnel;
        private readonly string _repoRoot;
        private readonly int _port;
        private readonly SupabaseSyncClient _supabaseSync;

        // UI Controls
        private Label _lblStatusBadge;
        private Label _lblShopTitle;
        private Label _lblCustomerLink;
        private Label _lblTunnelUrl;
        private Label _lblQuotaBadge;
        private Button _btnUpgradePro;
        private ComboBox _cmbPrinters;
        private RadioButton _rbPhysical;
        private RadioButton _rbSimulation;
        private Button _btnPauseResume;
        private Label _lblMetricOrders;
        private Label _lblMetricSides;
        private Label _lblMetricRevenue;
        private CheckBox _chkAutoStart;
        private CheckBox _chkMinimizeToTray;
        private TextBox _activityLog;
        private string _activityStatus = "";
        private DateTime _activityStatusAt;
        private NotifyIcon _trayIcon;
        private ContextMenuStrip _trayMenu;
        private System.Windows.Forms.Timer _metricsTimer;
        private bool _reallyExit;
        private bool _isInitializing = true;

        public StationGuiForm(PrintAwayRepository repo, LocalPrintWorker worker, PrintAwayHttpServer server, TunnelManager tunnel, string repoRoot, int port)
            : this(repo, worker, server, tunnel, repoRoot, port, null)
        {
        }

        public StationGuiForm(PrintAwayRepository repo, LocalPrintWorker worker, PrintAwayHttpServer server, TunnelManager tunnel, string repoRoot, int port, SupabaseSyncClient supabaseSync)
        {
            _repo = repo;
            _worker = worker;
            _server = server;
            _tunnel = tunnel;
            _repoRoot = repoRoot;
            _port = port;
            _supabaseSync = supabaseSync;

            InitializeGui();
            LoadInitialData();

            if (_server != null)
            {
                _server.OnTunnelUrlRegistered += url =>
                {
                    if (this.IsDisposed || !this.IsHandleCreated) return;
                    try
                    {
                        this.BeginInvoke((MethodInvoker)(() =>
                        {
                            if (_lblTunnelUrl != null && TunnelManager.IsValidPublicTunnelUrl(url))
                            {
                                string provider = (_tunnel != null && !string.IsNullOrEmpty(_tunnel.ActiveProviderName)) ? _tunnel.ActiveProviderName : "Tunnel";
                                _lblTunnelUrl.Text = "🟢 Live (" + provider + "): " + url;
                                _lblTunnelUrl.ForeColor = Color.FromArgb(21, 128, 61);
                            }
                        }));
                    }
                    catch { }
                };
            }

            if (_tunnel != null)
            {
                _tunnel.OnTunnelUrlCaptured += OnTunnelCaptured;
                _tunnel.OnStatusMessage += OnTunnelStatusMessage;
                _tunnel.OnStateChanged += OnTunnelStateChanged;
            }

            if (_supabaseSync != null)
            {
                _supabaseSync.OnQuotaStatusChanged += OnQuotaChanged;
            }

            this.Shown += (s, e) =>
            {
                CheckForUpdatesAsync(silentWhenUpToDate: true);
            };
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_SHOWME)
            {
                RestoreWindow();
            }
            base.WndProc(ref m);
        }

        private void InitializeGui()
        {
            this.Text = "PrintAway Station v" + AutoUpdater.CurrentVersion;
            int availableHeight = Screen.FromPoint(Cursor.Position).WorkingArea.Height - 48;
            this.ClientSize = new Size(670, Math.Min(790, availableHeight));
            this.StartPosition = FormStartPosition.CenterScreen;
            this.FormBorderStyle = FormBorderStyle.FixedSingle;
            this.MaximizeBox = false;
            Icon appIcon = null;
            try
            {
                string iconPath = Path.Combine(_repoRoot, "app.ico");
                if (File.Exists(iconPath))
                {
                    appIcon = new Icon(iconPath);
                }
                else
                {
                    appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                }
            }
            catch { }
            this.Icon = appIcon ?? SystemIcons.Application;
            this.BackColor = Color.FromArgb(248, 250, 252);
            this.Font = new Font("Segoe UI", 9f, FontStyle.Regular);

            // 1. Top Header Bar (Fixed Top)
            var pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 65,
                BackColor = Color.FromArgb(15, 23, 42)
            };

            string logoPath = Path.Combine(_repoRoot, "web", "assets", "logo.png");
            if (!File.Exists(logoPath)) logoPath = Path.Combine(_repoRoot, "web", "assets", "logo.jpg");

            int textOffsetX = 18;
            if (File.Exists(logoPath))
            {
                try
                {
                    var picLogo = new PictureBox
                    {
                        Image = Image.FromFile(logoPath),
                        SizeMode = PictureBoxSizeMode.Zoom,
                        Size = new Size(42, 42),
                        Location = new Point(16, 11)
                    };
                    pnlHeader.Controls.Add(picLogo);
                    textOffsetX = 66;
                }
                catch { }
            }

            var lblHeaderTitle = new Label
            {
                Text = "PrintAway Station",
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 13f, FontStyle.Bold),
                Location = new Point(textOffsetX, 11),
                AutoSize = true
            };

            var lblHeaderSub = new Label
            {
                Text = "Automated Hardware Printing & Secure Tunnel Hub",
                ForeColor = Color.FromArgb(148, 163, 184),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                Location = new Point(textOffsetX + 2, 36),
                AutoSize = true
            };

            _lblStatusBadge = new Label
            {
                Text = "● ONLINE",
                BackColor = Color.FromArgb(21, 128, 61),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(95, 26),
                Location = new Point(550, 18)
            };

            pnlHeader.Controls.Add(lblHeaderTitle);
            pnlHeader.Controls.Add(lblHeaderSub);
            pnlHeader.Controls.Add(_lblStatusBadge);

            // 2. Body Scrollable Container (Starts directly below 65px header bar)
            var pnlBody = new Panel
            {
                Location = new Point(0, 65),
                Size = new Size(this.ClientSize.Width, this.ClientSize.Height - 65),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                BackColor = Color.FromArgb(248, 250, 252),
                AutoScroll = true
            };
            this.Controls.Add(pnlBody);
            this.Controls.Add(pnlHeader);

            int y = 14;

            // 3. Card: Shop Identity & Live Customer QR Link
            var grpShop = CreateCardPanel("🏪 Shop Identity & Live Customer QR", 18, y, 620, 150);
            y += 162;

            _lblShopTitle = new Label
            {
                Text = "Shop: Loading...",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                ForeColor = Color.FromArgb(30, 41, 59),
                Location = new Point(14, 28),
                Size = new Size(325, 22)
            };

            var btnEditShop = new Button
            {
                Text = "✏️ Shop & Password",
                Size = new Size(138, 26),
                Location = new Point(345, 10),
                BackColor = Color.FromArgb(238, 242, 255),
                ForeColor = Color.FromArgb(67, 56, 202),
                Font = new Font("Segoe UI", 8.2f, FontStyle.Bold),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnEditShop.Click += (s, e) => ShowEditShopAndAdminPasswordDialog(false);

            var btnSetShop = new Button
            {
                Text = "⚙️ Import JSON",
                Size = new Size(115, 26),
                Location = new Point(490, 10),
                BackColor = Color.White,
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnSetShop.Click += (s, e) => OnSetShopClicked();

            _lblCustomerLink = new Label
            {
                Text = "Customer QR: " + PrintAway.Config.StationConfig.ActiveStorefrontUrl + "/?shop=",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(29, 78, 216),
                Location = new Point(14, 54),
                Size = new Size(470, 20)
            };

            var btnCopyLink = new Button
            {
                Text = "📋 Copy Link",
                Size = new Size(115, 26),
                Location = new Point(490, 48),
                BackColor = Color.White,
                FlatStyle = FlatStyle.System
            };
            btnCopyLink.Click += (s, e) =>
            {
                try
                {
                    Clipboard.SetText(_lblCustomerLink.Text.Replace("Customer QR: ", "").Trim());
                    MessageBox.Show("Customer QR link copied to clipboard!", "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch { }
            };

            _lblTunnelUrl = new Label
            {
                Text = "Tunnel: Initializing secure tunnel engine...",
                Font = new Font("Segoe UI", 8f, FontStyle.Regular),
                ForeColor = Color.FromArgb(71, 85, 105),
                Location = new Point(14, 82),
                Size = new Size(410, 26)
            };

            var btnCopyTunnel = new Button
            {
                Text = "📋 Copy",
                Size = new Size(56, 23),
                Location = new Point(430, 79),
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Regular),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnCopyTunnel.Click += (s, e) =>
            {
                try
                {
                    string liveTunnel = (_tunnel != null && !string.IsNullOrEmpty(_tunnel.LiveTunnelUrl))
                        ? _tunnel.LiveTunnelUrl
                        : _repo.GetLiveTunnelUrl();

                    if (!string.IsNullOrEmpty(liveTunnel))
                    {
                        Clipboard.SetText(liveTunnel);
                        MessageBox.Show("Active tunnel URL copied to clipboard:\n" + liveTunnel, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show("Tunnel is managed externally or not connected yet.", "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
                catch { }
            };

            var btnRestartTunnel = new Button
            {
                Text = "🔄 Reset",
                Size = new Size(56, 23),
                Location = new Point(490, 79),
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Regular),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnRestartTunnel.Click += (s, e) =>
            {
                _lblTunnelUrl.Text = "Tunnel: Restarting connection...";
                _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
                if (_tunnel != null)
                {
                    ThreadPool.QueueUserWorkItem(state => _tunnel.Restart());
                }
                else
                {
                    ThreadPool.QueueUserWorkItem(state =>
                    {
                        try
                        {
                            string sId = GetCurrentShopId();
                            var status = _repo.GetShopAndAvailabilityStatus();
                            string sName = status.ContainsKey("shopName") && status["shopName"] != null ? Convert.ToString(status["shopName"]) : sId;
                            _tunnel = new TunnelManager(_repoRoot, _port, sId, sName);
                            _tunnel.OnTunnelUrlCaptured += _repo.SetLiveTunnelUrl;
                            _tunnel.OnTunnelUrlCaptured += OnTunnelCaptured;
                            _tunnel.OnStatusMessage += OnTunnelStatusMessage;
                            _tunnel.OnStateChanged += OnTunnelStateChanged;
                            _tunnel.Start();
                        }
                        catch { }
                    });
                }
            };

            var btnTunnelConfig = new Button
            {
                Text = "⚙️ Config",
                Size = new Size(56, 23),
                Location = new Point(550, 79),
                BackColor = Color.FromArgb(241, 245, 249),
                ForeColor = Color.FromArgb(15, 23, 42),
                Font = new Font("Segoe UI", 7.5f, FontStyle.Regular),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            btnTunnelConfig.Click += (s, e) => ShowTunnelConfigDialog();

            _lblQuotaBadge = new Label
            {
                Text = "📊 Daily Quota: 0 / 10 Free Pages • Pro: ₹149/mo (Unlimited)",
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                ForeColor = Color.FromArgb(79, 70, 229),
                Location = new Point(14, 118),
                Size = new Size(470, 24),
                Cursor = Cursors.Hand
            };
            _lblQuotaBadge.Click += (s, e) => LaunchBrowser("http://127.0.0.1:" + _port + "/admin#pro-upgrade");

            _btnUpgradePro = new Button
            {
                Text = "⚡ Pro Upgrade",
                Size = new Size(115, 26),
                Location = new Point(490, 114),
                BackColor = Color.FromArgb(238, 242, 255),
                ForeColor = Color.FromArgb(67, 56, 202),
                Font = new Font("Segoe UI", 8f, FontStyle.Bold),
                FlatStyle = FlatStyle.System,
                Cursor = Cursors.Hand
            };
            _btnUpgradePro.Click += (s, e) => LaunchBrowser("http://127.0.0.1:" + _port + "/admin#pro-upgrade");

            grpShop.Controls.Add(_lblShopTitle);
            grpShop.Controls.Add(btnEditShop);
            grpShop.Controls.Add(btnSetShop);
            grpShop.Controls.Add(_lblCustomerLink);
            grpShop.Controls.Add(btnCopyLink);
            grpShop.Controls.Add(_lblTunnelUrl);
            grpShop.Controls.Add(btnCopyTunnel);
            grpShop.Controls.Add(btnRestartTunnel);
            grpShop.Controls.Add(btnTunnelConfig);
            grpShop.Controls.Add(_lblQuotaBadge);
            grpShop.Controls.Add(_btnUpgradePro);
            pnlBody.Controls.Add(grpShop);

            // 4. Card: Printer Fleet & Dispatch Control
            var grpPrinter = CreateCardPanel("🖨️ Hardware Printer & Dispatch Mode", 18, y, 620, 128);
            y += 140;

            var lblSelP = new Label
            {
                Text = "Active Physical Printer:",
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                Location = new Point(14, 25),
                AutoSize = true
            };

            _cmbPrinters = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList,
                Location = new Point(160, 22),
                Size = new Size(330, 26)
            };
            _cmbPrinters.SelectedIndexChanged += OnPrinterSelectionChanged;

            _btnPauseResume = new Button
            {
                Text = "⏸ Pause Intake",
                Size = new Size(110, 28),
                Location = new Point(498, 21),
                BackColor = Color.FromArgb(241, 245, 249),
                FlatStyle = FlatStyle.System
            };
            _btnPauseResume.Click += OnPauseResumeClicked;

            _rbPhysical = new RadioButton
            {
                Text = "● Live Physical Printing",
                Checked = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(21, 128, 61),
                Location = new Point(16, 60),
                AutoSize = true
            };
            _rbPhysical.CheckedChanged += OnDispatchModeChanged;

            _rbSimulation = new RadioButton
            {
                Text = "○ Safe Spooler Simulation (Dry-Run)",
                Checked = false,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular),
                ForeColor = Color.FromArgb(180, 83, 9),
                Location = new Point(220, 60),
                AutoSize = true
            };

            var lblPaperNote = new Label
            {
                Text = "Prints via standard Windows GDI+ / PCL6 rasterizer. Auto-routes B&W vs Color queues.",
                Font = new Font("Segoe UI", 8f, FontStyle.Regular),
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(16, 92),
                AutoSize = true
            };

            grpPrinter.Controls.Add(lblSelP);
            grpPrinter.Controls.Add(_cmbPrinters);
            grpPrinter.Controls.Add(_btnPauseResume);
            grpPrinter.Controls.Add(_rbPhysical);
            grpPrinter.Controls.Add(_rbSimulation);
            grpPrinter.Controls.Add(lblPaperNote);
            pnlBody.Controls.Add(grpPrinter);

            // 5. Card: Real-Time Counter Metrics
            var grpMetrics = CreateCardPanel("📊 Today's Counter Performance (Real-Time)", 18, y, 620, 90);
            y += 102;

            _lblMetricOrders = CreateMetricBox("ORDERS TODAY", "0", 14, 22, 185, grpMetrics);
            _lblMetricSides = CreateMetricBox("PAGES PRINTED", "0", 214, 22, 185, grpMetrics);
            _lblMetricRevenue = CreateMetricBox("TOTAL REVENUE", "₹0.00", 414, 22, 190, grpMetrics);
            pnlBody.Controls.Add(grpMetrics);

            // 6. Quick Action Launchers
            var btnOpenAdmin = new Button
            {
                Text = "⚙️ Open Counter Cockpit & Spooler (/admin)",
                BackColor = Color.FromArgb(37, 99, 235),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(305, 42),
                Location = new Point(18, y),
                Cursor = Cursors.Hand
            };
            btnOpenAdmin.FlatAppearance.BorderSize = 0;
            btnOpenAdmin.Click += (s, e) =>
            {
                LaunchBrowser("http://127.0.0.1:" + _port + "/admin#/orders");
            };

            var btnOpenQr = new Button
            {
                Text = "🌐 Open Customer Print ATM Kiosk",
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(305, 42),
                Location = new Point(333, y),
                Cursor = Cursors.Hand
            };
            btnOpenQr.FlatAppearance.BorderSize = 0;
            btnOpenQr.Click += (s, e) =>
            {
                string shopId = GetCurrentShopId();
                string slug = !string.IsNullOrWhiteSpace(shopId) ? Uri.EscapeDataString(shopId) : "local-station";
                LaunchBrowser("http://127.0.0.1:" + _port + "/" + slug);
            };

            pnlBody.Controls.Add(btnOpenAdmin);
            pnlBody.Controls.Add(btnOpenQr);
            y += 54;

            // 7. Preferences & Boot Settings
            _chkAutoStart = new CheckBox
            {
                Text = "Start station automatically when Windows boots",
                Location = new Point(22, y),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };
            _chkAutoStart.CheckedChanged += OnAutoStartToggled;

            _chkMinimizeToTray = new CheckBox
            {
                Text = "Minimize to System Tray (near clock) when closed",
                Checked = false, // Default false so closing actually exits unless user wants tray mode!
                Location = new Point(335, y),
                AutoSize = true,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
            };

            y += 28;
            var btnCheckUpdates = new Button
            {
                Text = "🔄 Check for Updates",
                Size = new Size(150, 28),
                Location = new Point(488, y),
                BackColor = Color.White,
                FlatStyle = FlatStyle.System
            };
            btnCheckUpdates.Click += OnCheckUpdatesClicked;

            pnlBody.Controls.Add(_chkAutoStart);
            pnlBody.Controls.Add(_chkMinimizeToTray);
            pnlBody.Controls.Add(btnCheckUpdates);

            var logLabel = new Label
            {
                Text = "Station activity",
                Location = new Point(18, y + 38),
                AutoSize = true,
                Font = new Font("Segoe UI", 9f, FontStyle.Bold)
            };
            _activityLog = new TextBox
            {
                AccessibleName = "Station activity log",
                Location = new Point(18, y + 60),
                Size = new Size(620, 145),
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                BackColor = Color.FromArgb(15, 23, 42),
                ForeColor = Color.FromArgb(226, 232, 240),
                Font = new Font("Consolas", 9f),
                Text = "Reading station activity..."
            };
            pnlBody.Controls.Add(logLabel);
            pnlBody.Controls.Add(_activityLog);

            // 8. System Tray Icon Setup
            SetupSystemTray();

            // 9. Form Close Handler
            this.FormClosing += (s, e) =>
            {
                if (!_reallyExit && _chkMinimizeToTray.Checked)
                {
                    e.Cancel = true;
                    this.Hide();
                    if (_trayIcon != null)
                    {
                        _trayIcon.ShowBalloonTip(1500, "PrintAway Station",
                            "Station is running quietly in the system tray. Double-click to open.", ToolTipIcon.Info);
                    }
                }
                else
                {
                    ShutdownStation();
                }
            };

            // 10. Metrics Auto-Refresh Timer (every 1 second for instant sync with launcher)
            _metricsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _metricsTimer.Tick += (s, e) => RefreshDashboardMetrics();
            _metricsTimer.Start();
        }

        private Panel CreateCardPanel(string title, int x, int y, int w, int h)
        {
            var pnl = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(w, h),
                BackColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            var lblTitle = new Label
            {
                Text = title,
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(71, 85, 105),
                Location = new Point(10, 5),
                AutoSize = true
            };
            pnl.Controls.Add(lblTitle);
            return pnl;
        }

        private Label CreateMetricBox(string label, string initValue, int x, int y, int w, Panel parent)
        {
            var pnl = new Panel
            {
                Location = new Point(x, y),
                Size = new Size(w, 55),
                BackColor = Color.FromArgb(248, 250, 252),
                BorderStyle = BorderStyle.FixedSingle
            };

            var lblT = new Label
            {
                Text = label,
                Font = new Font("Segoe UI", 7.5f, FontStyle.Bold),
                ForeColor = Color.FromArgb(100, 116, 139),
                Location = new Point(6, 4),
                AutoSize = true
            };

            var lblV = new Label
            {
                Text = initValue,
                Font = new Font("Segoe UI", 12f, FontStyle.Bold),
                ForeColor = Color.FromArgb(15, 23, 42),
                Location = new Point(6, 22),
                AutoSize = true
            };

            pnl.Controls.Add(lblT);
            pnl.Controls.Add(lblV);
            parent.Controls.Add(pnl);
            return lblV;
        }

        private void SetupSystemTray()
        {
            _trayMenu = new ContextMenuStrip();
            _trayMenu.Items.Add("Open Counter Admin Dashboard", null, (s, e) => LaunchBrowser("http://127.0.0.1:" + _port + "/admin"));
            _trayMenu.Items.Add("Open Customer Storefront", null, (s, e) => LaunchBrowser(PrintAway.Config.StationConfig.CustomerLink(GetCurrentShopId())));
            _trayMenu.Items.Add("Pause / Resume Order Intake", null, OnPauseResumeClicked);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Show Station Window", null, (s, e) => RestoreWindow());
            _trayMenu.Items.Add("Check for Updates...", null, OnCheckUpdatesClicked);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add("Exit PrintAway", null, (s, e) =>
            {
                _reallyExit = true;
                this.Close();
            });

            _trayIcon = new NotifyIcon
            {
                Text = "PrintAway Station - Online",
                Icon = this.Icon ?? SystemIcons.Application,
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.DoubleClick += (s, e) => RestoreWindow();
        }

        public void RestoreWindow()
        {
            if (this.IsDisposed) return;
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(RestoreWindow));
                return;
            }
            if (!this.Visible)
            {
                this.Show();
            }
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = FormWindowState.Normal;
            }
            this.ShowInTaskbar = true;
            ShowWindow(this.Handle, SW_RESTORE);
            SetForegroundWindow(this.Handle);
            this.BringToFront();
            this.Activate();
        }

        private void LoadInitialData()
        {
            _isInitializing = true;
            try
            {
                var status = _repo.GetShopAndAvailabilityStatus();
                string shopId = status.ContainsKey("shopId") && status["shopId"] != null ? Convert.ToString(status["shopId"]) : "";
                string shopName = status.ContainsKey("shopName") && status["shopName"] != null ? Convert.ToString(status["shopName"]) : shopId;
                string activeQueue = Convert.ToString(status["activeQueueName"]);
                bool accepting = (bool)status["acceptingOrders"];

                _lblShopTitle.Text = string.Format(CultureInfo.InvariantCulture, "{0} (ID: {1})", shopName, shopId);
                _lblCustomerLink.Text = "Customer QR: " + PrintAway.Config.StationConfig.CustomerLink(shopId);

                if (_tunnel != null)
                {
                    ApplyTunnelSnapshotToLabel(_tunnel.GetStatusSnapshot());
                }
                else
                {
                    string initialTunnel = _repo.GetLiveTunnelUrl();
                    if (TunnelManager.IsValidPublicTunnelUrl(initialTunnel) && _lblTunnelUrl != null)
                    {
                        _lblTunnelUrl.Text = "🟢 Live (Cloudflare Tunnel): " + initialTunnel;
                        _lblTunnelUrl.ForeColor = Color.FromArgb(21, 128, 61);
                    }
                    else if (_lblTunnelUrl != null)
                    {
                        _lblTunnelUrl.Text = "Tunnel: Initializing Cloudflare supervisor...";
                        _lblTunnelUrl.ForeColor = Color.FromArgb(100, 116, 139);
                    }
                }

                UpdateIntakeButtonState(accepting);

                // Populate printer queues
                var queues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                _cmbPrinters.Items.Clear();
                int selectIdx = 0;
                for (int i = 0; i < queues.Count; i++)
                {
                    var q = queues[i];
                    string prefix = q.IsVirtualExcluded ? "[VIRTUAL] " : "[PHYSICAL] ";
                    _cmbPrinters.Items.Add(prefix + q.QueueName);
                    if (string.Equals(q.QueueName, activeQueue, StringComparison.OrdinalIgnoreCase))
                    {
                        selectIdx = i;
                    }
                }
                if (_cmbPrinters.Items.Count > 0)
                {
                    _cmbPrinters.SelectedIndex = selectIdx;
                }

                // Auto-start check
                string startupShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "PrintAwayStation.lnk");
                _chkAutoStart.Checked = File.Exists(startupShortcut);

                string dispatchMode = _repo.GetDispatchMode();
                bool isPhysical = !string.Equals(dispatchMode, "simulation", StringComparison.OrdinalIgnoreCase);
                _rbPhysical.Checked = isPhysical;
                _rbSimulation.Checked = !isPhysical;

                RefreshDashboardMetrics();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Error loading station state: " + ex.Message, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private void RefreshDashboardMetrics()
        {
            try
            {
                var status = _repo.GetShopAndAvailabilityStatus();
                bool isAccepting = (bool)status["acceptingOrders"];
                UpdateIntakeButtonState(isAccepting);
                if (Visible || string.IsNullOrEmpty(_activityStatus))
                    RefreshActivityLog(Convert.ToString(status["statusReason"]));

                string currentShop = GetCurrentShopId();
                var dash = _repo.GetAdminDashboardSummary("all", "", "today", currentShop);
                if (dash != null && dash.ContainsKey("metrics") && dash["metrics"] is Dictionary<string, object>)
                {
                    var dbMetrics = (Dictionary<string, object>)dash["metrics"];
                    long pending = dbMetrics.ContainsKey("todayPending") ? Convert.ToInt64(dbMetrics["todayPending"]) : 0;
                    long done = dbMetrics.ContainsKey("todayCompleted") ? Convert.ToInt64(dbMetrics["todayCompleted"]) : 0;
                    long sides = dbMetrics.ContainsKey("todayPrintedSides") ? Convert.ToInt64(dbMetrics["todayPrintedSides"]) : 0;
                    double rev = dbMetrics.ContainsKey("todayRevenueInr") ? Convert.ToDouble(dbMetrics["todayRevenueInr"]) : 0.0;

                    _lblMetricOrders.Text = pending + " pending / " + done + " done";
                    _lblMetricSides.Text = sides + " sides";
                    _lblMetricRevenue.Text = string.Format(CultureInfo.InvariantCulture, "₹{0:0.00}", rev);
                }

                // Keep tunnel status synced with TunnelManager snapshot or external tunnel URL
                if (_tunnel != null)
                {
                    ApplyTunnelSnapshotToLabel(_tunnel.GetStatusSnapshot());
                }
                else
                {
                    string liveTunnel = _repo.GetLiveTunnelUrl();
                    if (TunnelManager.IsValidPublicTunnelUrl(liveTunnel) && _lblTunnelUrl != null)
                    {
                        _lblTunnelUrl.Text = "🟢 Live (Cloudflare Tunnel): " + liveTunnel;
                        _lblTunnelUrl.ForeColor = Color.FromArgb(21, 128, 61);
                    }
                }

                if (_supabaseSync != null && _supabaseSync.CurrentQuota != null)
                {
                    OnQuotaChanged(_supabaseSync.CurrentQuota);
                }
            }
            catch { }
        }

        private void RefreshActivityLog(string intakeStatus)
        {
            string status = "Local station on port " + _port + " | " + intakeStatus;
            if (_activityStatus != status)
            {
                _activityStatus = status;
                _activityStatusAt = DateTime.UtcNow;
            }
            var entries = new List<KeyValuePair<DateTime, string>>
            {
                new KeyValuePair<DateTime, string>(_activityStatusAt, "[Station] " + status)
            };
            string tunnelLog = Path.Combine(_repoRoot, "data", "tunnel.log");
            try
            {
                using (var stream = new FileStream(tunnelLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var reader = new StreamReader(stream))
                {
                    if (stream.Length > 32768)
                    {
                        stream.Seek(-32768, SeekOrigin.End);
                        reader.ReadLine();
                    }
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        int separator = line.IndexOf(' ');
                        DateTime time;
                        if (separator < 0 || !DateTime.TryParse(line.Substring(0, separator), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out time))
                            continue;
                        string message = line.Substring(separator + 1);
                        if (message.StartsWith("[Manager] ") || message.StartsWith("[Registry] ") || message.StartsWith("[Supabase] "))
                            entries.Add(new KeyValuePair<DateTime, string>(time, "[Tunnel] " + message));
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }

            var audit = _repo.Db.Query(@"SELECT order_id, event_type, created_at_utc,
                                           CASE WHEN event_type IN ('DOCUMENT_CONVERSION_FAILED', 'DOCUMENT_CONVERTED_TO_PDF')
                                                THEN details ELSE '' END AS summary FROM audit_events
                                        ORDER BY id DESC LIMIT 100;");
            foreach (var row in audit)
            {
                DateTime time;
                if (!DateTime.TryParse(Convert.ToString(row["created_at_utc"]), CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time))
                    continue;
                string order = row["order_id"] == null ? "" : "Order #" + Convert.ToString(row["order_id"]) + " | ";
                string activity = Convert.ToString(row["event_type"]).Replace('_', ' ').ToLowerInvariant();
                string summary = Convert.ToString(row["summary"]);
                entries.Add(new KeyValuePair<DateTime, string>(time, "[Activity] " + order + activity +
                    (string.IsNullOrEmpty(summary) ? "" : " | " + summary)));
            }
            entries.Sort((first, second) => first.Key.CompareTo(second.Key));
            var lines = new List<string>();
            for (int i = Math.Max(0, entries.Count - 120); i < entries.Count; i++)
                lines.Add("[" + entries[i].Key.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "] " + entries[i].Value);
            string text = string.Join(Environment.NewLine, lines);
            if (_activityLog.Text == text) return;
            _activityLog.Text = text;
            _activityLog.SelectionStart = _activityLog.TextLength;
            _activityLog.ScrollToCaret();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_supabaseSync != null && _supabaseSync.CurrentQuota != null)
            {
                OnQuotaChanged(_supabaseSync.CurrentQuota);
            }
        }

        private void OnQuotaChanged(QuotaStatus quota)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<QuotaStatus>(OnQuotaChanged), quota);
                    return;
                }

                if (_lblQuotaBadge == null || quota == null) return;

                bool isPro = !string.IsNullOrEmpty(quota.Tier) && quota.Tier.StartsWith("pro", StringComparison.OrdinalIgnoreCase);
                if (_btnUpgradePro != null)
                {
                    if (isPro)
                    {
                        _btnUpgradePro.Text = "✨ Pro Active";
                        _btnUpgradePro.BackColor = Color.FromArgb(220, 252, 231);
                        _btnUpgradePro.ForeColor = Color.FromArgb(21, 128, 61);
                        _btnUpgradePro.Enabled = false;
                    }
                    else
                    {
                        _btnUpgradePro.Text = "⚡ Pro Upgrade";
                        _btnUpgradePro.BackColor = Color.FromArgb(238, 242, 255);
                        _btnUpgradePro.ForeColor = Color.FromArgb(67, 56, 202);
                        _btnUpgradePro.Enabled = true;
                    }
                }

                if (isPro)
                {
                    _lblQuotaBadge.Text = string.Format(CultureInfo.InvariantCulture, "✨ Pro Tier Active ({0}) • Unlimited Daily Printing", quota.Tier == "pro_annual" ? "₹149/mo Annual" : "₹249/mo Monthly");
                    _lblQuotaBadge.ForeColor = Color.FromArgb(21, 128, 61);
                }
                else
                {
                    if (quota.IsHardBlocked)
                    {
                        _lblQuotaBadge.Text = string.Format(CultureInfo.InvariantCulture, "🚫 Daily Quota Exceeded ({0}/10)! Printing Blocked • Upgrade to Pro", quota.PagesPrintedToday);
                        _lblQuotaBadge.ForeColor = Color.FromArgb(220, 38, 38);
                    }
                    else if (quota.IsQuotaExceeded)
                    {
                        _lblQuotaBadge.Text = string.Format(CultureInfo.InvariantCulture, "⚠️ Daily Quota Reached ({0}/10)! Grace Buffer Active • Upgrade Pro", quota.PagesPrintedToday);
                        _lblQuotaBadge.ForeColor = Color.FromArgb(180, 83, 9);
                    }
                    else
                    {
                        _lblQuotaBadge.Text = string.Format(CultureInfo.InvariantCulture, "📊 Daily Quota: {0} / 10 Free Pages Used • Pro: ₹149/mo (Unlimited)", quota.PagesPrintedToday);
                        _lblQuotaBadge.ForeColor = Color.FromArgb(79, 70, 229);
                    }
                }
            }
            catch { }
        }

        private void OnTunnelStatusMessage(string msg)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<string>(OnTunnelStatusMessage), msg);
                    return;
                }
                if (_lblTunnelUrl != null && (_tunnel == null || string.IsNullOrEmpty(_tunnel.LiveTunnelUrl)))
                {
                    _lblTunnelUrl.Text = "⏳ Tunnel: " + msg;
                    _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
                }
            }
            catch { }
        }

        private void OnTunnelCaptured(string url)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<string>(OnTunnelCaptured), url);
                    return;
                }
                if (string.IsNullOrWhiteSpace(url))
                {
                    if (_lblTunnelUrl != null)
                    {
                        _lblTunnelUrl.Text = "⏳ Tunnel reconnecting automatically...";
                        _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
                    }
                    return;
                }
                if (!TunnelManager.IsValidPublicTunnelUrl(url))
                {
                    return;
                }
                if (_lblTunnelUrl != null)
                {
                    string provider = (_tunnel != null && !string.IsNullOrEmpty(_tunnel.ActiveProviderName)) ? _tunnel.ActiveProviderName : "Active";
                    _lblTunnelUrl.Text = "🟢 Live (" + provider + "): " + url;
                    _lblTunnelUrl.ForeColor = Color.FromArgb(21, 128, 61);
                }
            }
            catch { }
        }

        private void OnTunnelStateChanged(TunnelStatusSnapshot snap)
        {
            if (snap == null || this.IsDisposed || !this.IsHandleCreated) return;
            try
            {
                if (this.InvokeRequired)
                {
                    this.BeginInvoke(new Action<TunnelStatusSnapshot>(OnTunnelStateChanged), snap);
                    return;
                }
                ApplyTunnelSnapshotToLabel(snap);
            }
            catch { }
        }

        private void ApplyTunnelSnapshotToLabel(TunnelStatusSnapshot snap)
        {
            if (snap == null || _lblTunnelUrl == null) return;
            if (snap.IsOnline && TunnelManager.IsValidPublicTunnelUrl(snap.PublicUrl))
            {
                string prefix = snap.State == TunnelState.DEGRADED ? "🟡 Degraded" : "🟢 Live";
                _lblTunnelUrl.Text = prefix + " (" + (snap.ModeLabel ?? "Cloudflare") + "): " + snap.PublicUrl;
                _lblTunnelUrl.ForeColor = snap.State == TunnelState.DEGRADED
                    ? Color.FromArgb(180, 83, 9)
                    : Color.FromArgb(21, 128, 61);
                return;
            }
            if (snap.State == TunnelState.COOLDOWN && snap.NextRetryUtc.HasValue)
            {
                _lblTunnelUrl.Text = "⏳ Cloudflare Rate-Limited — Cooldown (retry @ " + snap.NextRetryUtc.Value.ToLocalTime().ToString("HH:mm:ss") + ")";
                _lblTunnelUrl.ForeColor = Color.FromArgb(220, 38, 38);
                return;
            }
            if (snap.State == TunnelState.RECONNECTING && snap.ViaRelay && !snap.NextRetryUtc.HasValue)
            {
                _lblTunnelUrl.Text = "⏳ Connecting Cloudflare (via Relay)...";
                _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
                return;
            }
            if (snap.State == TunnelState.OFFLINE || snap.State == TunnelState.RECONNECTING)
            {
                string viaTag = snap.ViaRelay ? " via Relay" : "";
                string retryHint = snap.NextRetryUtc.HasValue
                    ? (" (retry #" + snap.RetryCount + viaTag + " @ " + snap.NextRetryUtc.Value.ToLocalTime().ToString("HH:mm:ss") + ")")
                    : "";
                _lblTunnelUrl.Text = "⏳ " + snap.DisplayStatus + retryHint;
                _lblTunnelUrl.ForeColor = snap.State == TunnelState.OFFLINE
                    ? Color.FromArgb(220, 38, 38)
                    : Color.FromArgb(180, 83, 9);
                return;
            }
            _lblTunnelUrl.Text = "⏳ " + (snap.DisplayStatus ?? "Connecting Cloudflare...") + (snap.ViaRelay ? " (via Relay)" : "");
            _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
        }

        private void ShowTunnelConfigDialog()
        {
            using (var dlg = new Form())
            {
                dlg.Text = "PrintAway Cloudflare-Only Tunnel Supervisor";
                dlg.ClientSize = new Size(540, 355);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = Color.FromArgb(248, 250, 252);
                dlg.Font = new Font("Segoe UI", 9f);

                var lblTitle = new Label
                {
                    Text = "Cloudflare-Only Resilient Tunnel Configuration",
                    Font = new Font("Segoe UI", 11f, FontStyle.Bold),
                    ForeColor = Color.FromArgb(15, 23, 42),
                    Location = new Point(18, 14),
                    AutoSize = true
                };

                var lblDesc = new Label
                {
                    Text = "Cloudflare-only connectivity. Auto mode prefers a Production Named Tunnel (permanent URL, zero 429 limits), otherwise uses Cloudflare Quick Tunnel with automatic PrintAway Relay fallback.",
                    Font = new Font("Segoe UI", 8.25f),
                    ForeColor = Color.FromArgb(100, 116, 139),
                    Location = new Point(20, 42),
                    Size = new Size(500, 36)
                };

                var lblMode = new Label { Text = "Cloudflare Tunnel Mode:", Location = new Point(20, 85), AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
                var cmbMode = new ComboBox { Location = new Point(20, 105), Width = 495, DropDownStyle = ComboBoxStyle.DropDownList };
                cmbMode.Items.Add("Automatic: Cloudflare (Named Tunnel if configured, else Quick + Relay)");
                cmbMode.Items.Add("Cloudflare Named Tunnel (Production — Token + Permanent Hostname)");
                cmbMode.Items.Add("Cloudflare Quick Tunnel (Development — Direct + Relay Fallback)");
                cmbMode.Items.Add("Custom Static Domain / Reverse Proxy");

                var lblToken = new Label { Text = "Cloudflare Named Tunnel Token (Zero Trust -> Tunnels -> http://127.0.0.1:8080):", Location = new Point(20, 140), AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
                var txtToken = new TextBox { Location = new Point(20, 160), Width = 495, UseSystemPasswordChar = true };

                var lblCustom = new Label { Text = "Public Hostname for Named Tunnel / Custom Proxy (e.g. https://station1.yourdomain.com):", Location = new Point(20, 195), AutoSize = true, Font = new Font("Segoe UI", 8.5f, FontStyle.Bold) };
                var txtCustom = new TextBox { Location = new Point(20, 215), Width = 495 };

                // Pre-populate from station.json / TunnelManager config
                string curToken = "";
                string curCustom = "";
                string curMode = "auto";
                if (_tunnel != null)
                {
                    _tunnel.ReadConfig(out curToken, out curCustom, out curMode);
                }
                else
                {
                    try
                    {
                        string cfgPath = Path.Combine(_repoRoot, "config", "station.json");
                        if (!File.Exists(cfgPath)) cfgPath = Path.Combine(_repoRoot, "station.json");
                        if (File.Exists(cfgPath))
                        {
                            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                            var d = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath));
                            if (d != null)
                            {
                                if (d.ContainsKey("cloudflareTunnelToken") && d["cloudflareTunnelToken"] != null) curToken = Convert.ToString(d["cloudflareTunnelToken"]);
                                if (d.ContainsKey("customTunnelUrl") && d["customTunnelUrl"] != null) curCustom = Convert.ToString(d["customTunnelUrl"]);
                                if (d.ContainsKey("tunnelProvider") && d["tunnelProvider"] != null) curMode = TunnelManager.NormalizeCloudflareMode(Convert.ToString(d["tunnelProvider"]));
                            }
                        }
                    }
                    catch { }
                }

                txtToken.Text = curToken ?? "";
                txtCustom.Text = curCustom ?? "";
                string normMode = TunnelManager.NormalizeCloudflareMode(curMode);
                if (normMode == "named") cmbMode.SelectedIndex = 1;
                else if (normMode == "quick") cmbMode.SelectedIndex = 2;
                else if (normMode == "custom") cmbMode.SelectedIndex = 3;
                else cmbMode.SelectedIndex = 0;

                var btnTest = new Button
                {
                    Text = "🧪 Test Active Link",
                    Location = new Point(20, 300),
                    Size = new Size(140, 32),
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };
                btnTest.Click += (s, e) =>
                {
                    if (_tunnel == null)
                    {
                        MessageBox.Show("Tunnel manager is not initialized.", "Tunnel Probe", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    string detail;
                    bool ok = _tunnel.RunManualProbe(out detail);
                    MessageBox.Show(detail, ok ? "Tunnel Healthy" : "Tunnel Check Failed", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                };

                var btnSave = new Button
                {
                    Text = "💾 Save & Reconnect",
                    Location = new Point(355, 300),
                    Size = new Size(160, 32),
                    BackColor = Color.FromArgb(79, 70, 229),
                    ForeColor = Color.White,
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };

                var btnCancel = new Button
                {
                    Text = "Cancel",
                    Location = new Point(255, 300),
                    Size = new Size(90, 32),
                    FlatStyle = FlatStyle.System
                };
                btnCancel.Click += (s, e) => dlg.Close();

                btnSave.Click += (s, e) =>
                {
                    string selectedMode = "auto";
                    if (cmbMode.SelectedIndex == 1) selectedMode = "named";
                    else if (cmbMode.SelectedIndex == 2) selectedMode = "quick";
                    else if (cmbMode.SelectedIndex == 3) selectedMode = "custom";

                    int? svcPid;
                    bool hasService = TunnelManager.TryDetectRunningCloudflaredService(out svcPid);
                    if (selectedMode == "named" && string.IsNullOrWhiteSpace(txtToken.Text) && !hasService)
                    {
                        MessageBox.Show("Enter a Cloudflare Named Tunnel token (or run the cloudflared Windows service).", "Tunnel Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    if (selectedMode == "custom" && !TunnelManager.IsValidPublicTunnelUrl(txtCustom.Text))
                    {
                        MessageBox.Show("Enter a valid public HTTPS hostname for the custom tunnel.", "Tunnel Configuration", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }

                    UpdateStationJson("tunnelProvider", selectedMode);
                    UpdateStationJson("cloudflareTunnelToken", txtToken.Text.Trim());
                    UpdateStationJson("customTunnelUrl", txtCustom.Text.Trim());

                    dlg.Close();
                    _lblTunnelUrl.Text = "⏳ Tunnel: Reconnecting Cloudflare supervisor...";
                    _lblTunnelUrl.ForeColor = Color.FromArgb(180, 83, 9);
                    if (_tunnel != null)
                    {
                        ThreadPool.QueueUserWorkItem(state => _tunnel.Restart());
                    }
                };

                dlg.Controls.Add(lblTitle);
                dlg.Controls.Add(lblDesc);
                dlg.Controls.Add(lblMode);
                dlg.Controls.Add(cmbMode);
                dlg.Controls.Add(lblToken);
                dlg.Controls.Add(txtToken);
                dlg.Controls.Add(lblCustom);
                dlg.Controls.Add(txtCustom);
                dlg.Controls.Add(btnTest);
                dlg.Controls.Add(btnSave);
                dlg.Controls.Add(btnCancel);

                dlg.ShowDialog(this);
            }
        }

        private void OnPrinterSelectionChanged(object sender, EventArgs e)
        {
            if (_isInitializing || _cmbPrinters.SelectedItem == null) return;
            string selectedText = _cmbPrinters.SelectedItem.ToString();
            string cleanQueue = selectedText.Replace("[PHYSICAL] ", "").Replace("[VIRTUAL] ", "").Trim();

            try
            {
                _repo.UpdateShopAndPrinterControls(null, null, null, null, "gui-selector", null, null, null, null, cleanQueue);
                UpdateStationJson("activePrinterQueue", cleanQueue);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not switch printer: " + ex.Message, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnDispatchModeChanged(object sender, EventArgs e)
        {
            if (_isInitializing) return;
            bool isPhysical = _rbPhysical.Checked;
            try
            {
                _repo.SetDispatchMode(isPhysical ? "physical" : "simulation", "gui-toggle");
            }
            catch { }
        }

        private void OnPauseResumeClicked(object sender, EventArgs e)
        {
            try
            {
                var status = _repo.GetShopAndAvailabilityStatus();
                bool currentlyAccepting = (bool)status["acceptingOrders"];
                bool newAccepting = !currentlyAccepting;
                _repo.UpdateShopAndPrinterControls(newAccepting, newAccepting ? "" : "Paused by Counter Staff", null, null, "gui-pause-btn");
                UpdateIntakeButtonState(newAccepting);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not toggle intake: " + ex.Message, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void UpdateIntakeButtonState(bool accepting)
        {
            if (accepting)
            {
                _lblStatusBadge.Text = "● ONLINE";
                _lblStatusBadge.BackColor = Color.FromArgb(21, 128, 61);
                _btnPauseResume.Text = "⏸ Pause Intake";
                if (_trayIcon != null) _trayIcon.Text = "PrintAway Station - Online";
            }
            else
            {
                _lblStatusBadge.Text = "⏸ PAUSED";
                _lblStatusBadge.BackColor = Color.FromArgb(180, 83, 9);
                _btnPauseResume.Text = "▶ Resume Intake";
                if (_trayIcon != null) _trayIcon.Text = "PrintAway Station - Paused";
            }
        }

        private void OnAutoStartToggled(object sender, EventArgs e)
        {
            if (_isInitializing) return;
            string startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
            string shortcutPath = Path.Combine(startupDir, "PrintAwayStation.lnk");
            string currentExe = Process.GetCurrentProcess().MainModule.FileName;

            try
            {
                if (_chkAutoStart.Checked)
                {
                    CreateWindowsShortcut(shortcutPath, currentExe);
                }
                else
                {
                    if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show("Could not update Windows startup shortcut: " + ex.Message, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void CreateWindowsShortcut(string shortcutPath, string targetExe)
        {
            WindowsStartup.CreateShortcut(shortcutPath, targetExe);
        }

        private void CheckForUpdatesAsync(bool silentWhenUpToDate)
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    if (silentWhenUpToDate) System.Threading.Thread.Sleep(3500);
                    string latestVer, dlUrl, notes, checkErr;
                    bool updateAvailable = AutoUpdater.CheckForUpdate(out latestVer, out dlUrl, out notes, out checkErr);
                    if (this.IsDisposed || !this.IsHandleCreated) return;
                    this.BeginInvoke((MethodInvoker)(() => PromptUpdateResult(updateAvailable, latestVer, dlUrl, notes, checkErr, silentWhenUpToDate)));
                }
                catch { }
            });
        }

        private void PromptUpdateResult(bool updateAvailable, string latestVer, string dlUrl, string notes, string checkErr, bool silentWhenUpToDate)
        {
            if (updateAvailable)
            {
                var dr = MessageBox.Show(
                    string.Format(CultureInfo.InvariantCulture,
                        "A new version of PrintAway Station is available!\n\nCurrent Version: v{0}\nLatest Version: v{1}\n\nNotes: {2}\n\nDo you want to update automatically now?",
                        AutoUpdater.CurrentVersion, latestVer, notes ?? "Performance and stability updates."),
                    "PrintAway Update Available",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);

                if (dr == DialogResult.Yes)
                {
                    string err;
                    bool ok = AutoUpdater.ApplyUpdate(dlUrl, out err);
                    if (!ok)
                    {
                        MessageBox.Show("Update failed: " + err, "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
            else if (!silentWhenUpToDate)
            {
                if (!string.IsNullOrEmpty(checkErr))
                {
                    MessageBox.Show(
                        "Could not reach the PrintAway update server (" + checkErr + ").\nCurrent Version: v" + AutoUpdater.CurrentVersion,
                        "PrintAway Update Check",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
                else
                {
                    MessageBox.Show("Your PrintAway Station is up to date! (v" + AutoUpdater.CurrentVersion + ")", "PrintAway", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
        }

        private void OnCheckUpdatesClicked(object sender, EventArgs e)
        {
            string latestVer, dlUrl, notes, checkErr;
            bool updateAvailable = AutoUpdater.CheckForUpdate(out latestVer, out dlUrl, out notes, out checkErr);
            PromptUpdateResult(updateAvailable, latestVer, dlUrl, notes, checkErr, silentWhenUpToDate: false);
        }

        private void LaunchBrowser(string url)
        {
            try
            {
                Process.Start(url);
            }
            catch
            {
                Process.Start("cmd.exe", "/c start " + url);
            }
        }

        private string GetCurrentShopId()
        {
            try
            {
                var status = _repo.GetShopAndAvailabilityStatus();
                if (status != null && status.ContainsKey("shopId") && status["shopId"] != null)
                {
                    return Convert.ToString(status["shopId"]);
                }
            }
            catch { }
            return "";
        }

        private void ShowEditShopAndAdminPasswordDialog(bool isFirstRun = false)
        {
            var status = _repo.GetShopAndAvailabilityStatus();
            string curShopName = status != null && status.ContainsKey("shopName") && status["shopName"] != null
                ? Convert.ToString(status["shopName"]) : "";
            string curShopId = GetCurrentShopId();
            string curActiveQueue = status != null && status.ContainsKey("activeQueueName") && status["activeQueueName"] != null
                ? Convert.ToString(status["activeQueueName"]) : "";
            string curBwQueue = status != null && status.ContainsKey("bwQueueName") && status["bwQueueName"] != null
                ? Convert.ToString(status["bwQueueName"]) : "";
            string curColorQueue = status != null && status.ContainsKey("colorQueueName") && status["colorQueueName"] != null
                ? Convert.ToString(status["colorQueueName"]) : "";

            using (var dlg = new Form())
            {
                dlg.Text = isFirstRun ? "Welcome to PrintAway! - First-Time Shop Setup Wizard" : "Shop Identity, Passwords & Printer Setup";
                dlg.ClientSize = new Size(540, isFirstRun ? 672 : 652);
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.BackColor = Color.FromArgb(248, 250, 252);
                dlg.Font = new Font("Segoe UI", 9f, FontStyle.Regular);

                // Top Header Panel
                var pnlHdr = new Panel
                {
                    Dock = DockStyle.Top,
                    Height = 65,
                    BackColor = Color.FromArgb(30, 41, 59)
                };
                var lblHdr = new Label
                {
                    Text = isFirstRun ? "🎉 Welcome to PrintAway! 60-Second Setup" : "🏪 Stationery Shop & Hardware Routing",
                    Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                    ForeColor = Color.White,
                    Location = new Point(16, 10),
                    Size = new Size(500, 24)
                };
                var lblSub = new Label
                {
                    Text = isFirstRun
                        ? "Configure your store name, admin password, and printer queues to launch your counter kiosk."
                        : "Configure shop branding, unique customer QR ID, hardware queues, and admin sign-in password.",
                    Font = new Font("Segoe UI", 8.2f, FontStyle.Regular),
                    ForeColor = Color.FromArgb(203, 213, 225),
                    Location = new Point(16, 36),
                    Size = new Size(500, 20)
                };
                pnlHdr.Controls.Add(lblHdr);
                pnlHdr.Controls.Add(lblSub);
                dlg.Controls.Add(pnlHdr);

                int dy = 78;

                // 1. Shop Display Name
                var lblName = new Label
                {
                    Text = "Stationery Store Display Name (e.g. Victoria Communications):",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(20, dy),
                    Size = new Size(495, 18)
                };
                var txtName = new TextBox
                {
                    Text = curShopName,
                    Location = new Point(20, dy + 20),
                    Size = new Size(495, 24),
                    Font = new Font("Segoe UI", 9.5f)
                };
                dlg.Controls.Add(lblName);
                dlg.Controls.Add(txtName);
                dy += 52;

                // 1b. Custom Shop Profile Logo
                var lblLogo = new Label
                {
                    Text = "Custom Shop Profile Logo (shown in Customer Kiosk & Receipts):",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(20, dy),
                    Size = new Size(495, 18)
                };
                var picLogoPreview = new PictureBox
                {
                    Location = new Point(20, dy + 20),
                    Size = new Size(40, 40),
                    SizeMode = PictureBoxSizeMode.Zoom,
                    BorderStyle = BorderStyle.FixedSingle,
                    BackColor = Color.White
                };
                Action refreshLogoPreview = () =>
                {
                    try
                    {
                        string lmime, lver;
                        byte[] lbytes = _repo.GetShopProfileImageBytes(out lmime, out lver);
                        if (lbytes == null || lbytes.Length == 0)
                        {
                            string defLogo = Path.Combine(_repoRoot, "web", "assets", "logo.png");
                            if (File.Exists(defLogo)) lbytes = File.ReadAllBytes(defLogo);
                        }
                        if (lbytes != null && lbytes.Length > 0)
                        {
                            using (var ms = new MemoryStream(lbytes))
                            using (var tmpImg = Image.FromStream(ms))
                            {
                                var oldImg = picLogoPreview.Image;
                                picLogoPreview.Image = new Bitmap(tmpImg);
                                if (oldImg != null) oldImg.Dispose();
                            }
                        }
                    }
                    catch { }
                };
                refreshLogoPreview();

                var lblLogoStatus = new Label
                {
                    Text = string.IsNullOrEmpty(_repo.GetShopProfileImageVersion())
                        ? "Using default PrintAway logo"
                        : "Custom shop logo active",
                    Font = new Font("Segoe UI", 8.2f, FontStyle.Regular),
                    ForeColor = Color.FromArgb(71, 85, 105),
                    Location = new Point(70, dy + 31),
                    Size = new Size(215, 20)
                };
                var btnUploadLogo = new Button
                {
                    Text = "Upload Logo...",
                    Location = new Point(295, dy + 26),
                    Size = new Size(120, 28),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };
                btnUploadLogo.Click += (s, e) =>
                {
                    using (var ofd = new OpenFileDialog())
                    {
                        ofd.Title = "Select Custom Shop Profile Logo";
                        ofd.Filter = "Image Files (*.png;*.jpg;*.jpeg;*.webp)|*.png;*.jpg;*.jpeg;*.webp";
                        if (ofd.ShowDialog(dlg) == DialogResult.OK)
                        {
                            try
                            {
                                byte[] imgData = File.ReadAllBytes(ofd.FileName);
                                string upErr;
                                if (_repo.SaveShopProfileImage(Path.GetFileName(ofd.FileName), imgData, out upErr) == null)
                                {
                                    MessageBox.Show(upErr ?? "Invalid image file.", "Logo Upload", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                    return;
                                }
                                refreshLogoPreview();
                                lblLogoStatus.Text = "Custom logo saved!";
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show("Could not read image: " + ex.Message, "Logo Upload", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            }
                        }
                    }
                };
                var btnResetLogo = new Button
                {
                    Text = "Reset",
                    Location = new Point(425, dy + 26),
                    Size = new Size(90, 28),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };
                btnResetLogo.Click += (s, e) =>
                {
                    _repo.ClearShopProfileImage();
                    refreshLogoPreview();
                    lblLogoStatus.Text = "Reset to PrintAway logo";
                };
                dlg.Controls.Add(lblLogo);
                dlg.Controls.Add(picLogoPreview);
                dlg.Controls.Add(lblLogoStatus);
                dlg.Controls.Add(btnUploadLogo);
                dlg.Controls.Add(btnResetLogo);
                dy += 68;

                // 2. Shop Slug
                var lblSlug = new Label
                {
                    Text = "Shop Identifier / Slug (Appears in customer QR link: " + PrintAway.Config.StationConfig.ActiveStorefrontUrl.Replace("https://", "") + "/?shop=...):",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(20, dy),
                    Size = new Size(495, 18)
                };
                var txtSlug = new TextBox
                {
                    Text = curShopId,
                    Location = new Point(20, dy + 20),
                    Size = new Size(495, 24),
                    Font = new Font("Segoe UI", 9.5f)
                };
                dlg.Controls.Add(lblSlug);
                dlg.Controls.Add(txtSlug);
                dy += 52;

                // Auto-slugify as shopkeeper types store name
                bool userEditedSlug = false;
                txtSlug.TextChanged += (s, e) =>
                {
                    if (txtSlug.Focused) userEditedSlug = true;
                };
                txtName.TextChanged += (s, e) =>
                {
                    if (!userEditedSlug && (isFirstRun || !PrintAway.Config.StationConfig.IsUsableSlug(curShopId)))
                    {
                        txtSlug.Text = PrintAway.Config.StationConfig.Slugify(txtName.Text);
                    }
                };

                // 3. Admin Passwords
                var lblPass = new Label
                {
                    Text = isFirstRun ? "Set Counter Admin Password * (Required):" : "Set Counter Admin Password (leave blank to keep current):",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(20, dy),
                    Size = new Size(240, 18)
                };
                var txtPass = new TextBox
                {
                    Text = "",
                    Location = new Point(20, dy + 20),
                    Size = new Size(240, 24),
                    Font = new Font("Segoe UI", 9.5f),
                    UseSystemPasswordChar = true
                };

                var lblConfirm = new Label
                {
                    Text = "Confirm Admin Password:",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(275, dy),
                    Size = new Size(240, 18)
                };
                var txtConfirm = new TextBox
                {
                    Text = "",
                    Location = new Point(275, dy + 20),
                    Size = new Size(240, 24),
                    Font = new Font("Segoe UI", 9.5f),
                    UseSystemPasswordChar = true
                };

                dlg.Controls.Add(lblPass);
                dlg.Controls.Add(txtPass);
                dlg.Controls.Add(lblConfirm);
                dlg.Controls.Add(txtConfirm);
                dy += 48;

                var chkShow = new CheckBox
                {
                    Text = "Show Passwords",
                    Location = new Point(22, dy),
                    Size = new Size(130, 20),
                    Font = new Font("Segoe UI", 8f)
                };
                chkShow.CheckedChanged += (s, e) =>
                {
                    txtPass.UseSystemPasswordChar = !chkShow.Checked;
                    txtConfirm.UseSystemPasswordChar = !chkShow.Checked;
                };
                dlg.Controls.Add(chkShow);
                dy += 26;

                // 4. Discover & Select Windows Printer Queues
                var grpPrinters = new GroupBox
                {
                    Text = "🖨️ Windows Printer Queues Selection",
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                    Location = new Point(20, dy),
                    Size = new Size(495, 128),
                    BackColor = Color.White
                };

                var lblPri = new Label { Text = "Primary Printer:", Location = new Point(14, 25), Size = new Size(130, 20), Font = new Font("Segoe UI", 8.5f, FontStyle.Regular) };
                var cmbPri = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(150, 22), Size = new Size(330, 24), Font = new Font("Segoe UI", 8.5f) };

                var lblBw = new Label { Text = "Dedicated B&W Printer:", Location = new Point(14, 58), Size = new Size(130, 20), Font = new Font("Segoe UI", 8.5f, FontStyle.Regular) };
                var cmbBw = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(150, 55), Size = new Size(330, 24), Font = new Font("Segoe UI", 8.5f) };

                var lblColor = new Label { Text = "Dedicated Color Printer:", Location = new Point(14, 91), Size = new Size(130, 20), Font = new Font("Segoe UI", 8.5f, FontStyle.Regular) };
                var cmbColor = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(150, 88), Size = new Size(330, 24), Font = new Font("Segoe UI", 8.5f) };

                // Populate with system queues
                var queues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                cmbBw.Items.Add("(Same as Primary Printer)");
                cmbColor.Items.Add("(Same as Primary Printer)");

                int selPriIdx = 0, selBwIdx = 0, selColorIdx = 0;
                for (int i = 0; i < queues.Count; i++)
                {
                    var q = queues[i];
                    string itemLabel = (q.IsVirtualExcluded ? "[VIRTUAL] " : "[PHYSICAL] ") + q.QueueName;
                    cmbPri.Items.Add(itemLabel);
                    cmbBw.Items.Add(itemLabel);
                    cmbColor.Items.Add(itemLabel);

                    if (string.Equals(q.QueueName, curActiveQueue, StringComparison.OrdinalIgnoreCase))
                    {
                        selPriIdx = i;
                    }
                    if (!string.IsNullOrEmpty(curBwQueue) && string.Equals(q.QueueName, curBwQueue, StringComparison.OrdinalIgnoreCase))
                    {
                        selBwIdx = i + 1;
                    }
                    if (!string.IsNullOrEmpty(curColorQueue) && string.Equals(q.QueueName, curColorQueue, StringComparison.OrdinalIgnoreCase))
                    {
                        selColorIdx = i + 1;
                    }
                }
                if (cmbPri.Items.Count > 0) cmbPri.SelectedIndex = selPriIdx;
                cmbBw.SelectedIndex = selBwIdx;
                cmbColor.SelectedIndex = selColorIdx;

                grpPrinters.Controls.Add(lblPri);
                grpPrinters.Controls.Add(cmbPri);
                grpPrinters.Controls.Add(lblBw);
                grpPrinters.Controls.Add(cmbBw);
                grpPrinters.Controls.Add(lblColor);
                grpPrinters.Controls.Add(cmbColor);
                dlg.Controls.Add(grpPrinters);
                dy += 136;

                // 5. Auto-start on boot checkbox
                var chkAuto = new CheckBox
                {
                    Text = "Start station automatically when Windows boots (Recommended for shop counter PC)",
                    Location = new Point(22, dy),
                    Size = new Size(490, 22),
                    Checked = true,
                    Font = new Font("Segoe UI", 8.5f, FontStyle.Regular)
                };
                dlg.Controls.Add(chkAuto);
                dy += 34;

                // 6. Action buttons
                var btnSave = new Button
                {
                    Text = isFirstRun ? "🚀 Finish Setup & Launch Station" : "💾 Save & Sync Station",
                    Location = new Point(140, dy),
                    Size = new Size(230, 36),
                    BackColor = Color.FromArgb(37, 99, 235),
                    ForeColor = Color.White,
                    Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };

                var btnCancel = new Button
                {
                    Text = isFirstRun ? "Set Up Later" : "Cancel",
                    Location = new Point(380, dy),
                    Size = new Size(135, 36),
                    BackColor = Color.White,
                    FlatStyle = FlatStyle.System,
                    Cursor = Cursors.Hand
                };
                btnCancel.Click += (s, e) => dlg.Close();

                btnSave.Click += (s, e) =>
                {
                    string newName = txtName.Text.Trim();
                    string rawSlug = txtSlug.Text.Trim().ToLowerInvariant();
                    string newSlug = Regex.Replace(rawSlug, @"[^a-z0-9_-]", "");
                    string newPassword = txtPass.Text.Trim();
                    string confirmPassword = txtConfirm.Text.Trim();

                    if (string.IsNullOrEmpty(newName))
                    {
                        MessageBox.Show("Please enter a valid store name.", "Store Name Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtName.Focus();
                        return;
                    }
                    string slugError = PrintAway.Config.StationConfig.ValidateSlug(newSlug);
                    if (slugError != null)
                    {
                        MessageBox.Show(slugError, "Invalid Shop ID", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtSlug.Focus();
                        return;
                    }
                    if (!string.Equals(newSlug, curShopId, StringComparison.Ordinal))
                    {
                        Cursor.Current = Cursors.WaitCursor;
                        var slugCheck = PrintAway.SaaS.ShopRegistryClient.CheckSlug(newSlug);
                        Cursor.Current = Cursors.Default;
                        if (slugCheck.Availability == PrintAway.SaaS.SlugAvailability.Taken)
                        {
                            var claim = MessageBox.Show(
                                "Shop ID '" + newSlug + "' is already registered" +
                                (string.IsNullOrEmpty(slugCheck.ExistingShopName) ? "" : " to \"" + slugCheck.ExistingShopName + "\"") + ".\n\n" +
                                "Using another shop's ID sends their customers' orders to this computer.\n\n" +
                                "Only continue if this is YOUR shop. Continue?",
                                "Shop ID already in use", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                            if (claim != DialogResult.Yes)
                            {
                                txtSlug.Focus();
                                return;
                            }
                        }
                    }

                    if (isFirstRun && string.IsNullOrEmpty(newPassword))
                    {
                        MessageBox.Show("Please set a secure Admin Password for your shop counter panel.", "Password Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        txtPass.Focus();
                        return;
                    }

                    bool passwordChanged = false;
                    if (!string.IsNullOrEmpty(newPassword))
                    {
                        string passwordError = PrintAway.Config.StationConfig.ValidateAdminPassword(newPassword);
                        if (passwordError != null)
                        {
                            MessageBox.Show(passwordError, "Weak Password", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            txtPass.Focus();
                            return;
                        }
                        if (newPassword != confirmPassword)
                        {
                            MessageBox.Show("Passwords do not match. Please re-enter to confirm.", "Password Mismatch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            txtConfirm.Focus();
                            return;
                        }

                        string pErr;
                        if (!_repo.SetAdminPasswordDirect("admin", newPassword, out pErr))
                        {
                            MessageBox.Show("Failed to save password: " + pErr, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return;
                        }
                        if (newSlug != "admin" && newSlug != "pilot")
                        {
                            _repo.SetAdminPasswordDirect(newSlug, newPassword, out pErr);
                        }
                        passwordChanged = true;
                    }

                    // Extract selected queues
                    string selPrimary = cmbPri.SelectedItem != null
                        ? cmbPri.SelectedItem.ToString().Replace("[PHYSICAL] ", "").Replace("[VIRTUAL] ", "").Trim() : "";
                    string selBw = (cmbBw.SelectedIndex > 0 && cmbBw.SelectedItem != null)
                        ? cmbBw.SelectedItem.ToString().Replace("[PHYSICAL] ", "").Replace("[VIRTUAL] ", "").Trim() : selPrimary;
                    string selColor = (cmbColor.SelectedIndex > 0 && cmbColor.SelectedItem != null)
                        ? cmbColor.SelectedItem.ToString().Replace("[PHYSICAL] ", "").Replace("[VIRTUAL] ", "").Trim() : selPrimary;

                    // 1. Update config/station.json (identity is also persisted via ShopIdentityChanged)
                    UpdateStationJson("shopName", newName);
                    UpdateStationJson("shopId", newSlug);
                    if (!string.IsNullOrEmpty(selPrimary)) UpdateStationJson("activePrinterQueue", selPrimary);
                    if (!string.IsNullOrEmpty(selBw)) UpdateStationJson("bwPrinterQueue", selBw);
                    if (!string.IsNullOrEmpty(selColor)) UpdateStationJson("colorPrinterQueue", selColor);

                    // 2. Update local SQLite database
                    _repo.UpdateShopAndPrinterControls(
                        intakePaused: null,
                        pauseReason: null,
                        supportsDuplex: null,
                        printerReadyOverride: null,
                        adminUsername: "gui-onboard",
                        supportsColor: null,
                        supportsPageRange: null,
                        allowedPaperSizes: null,
                        maxCopies: null,
                        activeQueueName: !string.IsNullOrEmpty(selPrimary) ? selPrimary : null,
                        bwQueueName: selBw,
                        colorQueueName: selColor,
                        shopSlug: newSlug,
                        shopName: newName
                    );

                    // 3. Update Windows Startup autostart shortcut
                    try
                    {
                        string startupDir = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
                        string shortcutPath = Path.Combine(startupDir, "PrintAwayStation.lnk");
                        string currentExe = Process.GetCurrentProcess().MainModule.FileName;
                        if (chkAuto.Checked)
                        {
                            CreateWindowsShortcut(shortcutPath, currentExe);
                            if (_chkAutoStart != null) _chkAutoStart.Checked = true;
                        }
                        else
                        {
                            if (File.Exists(shortcutPath)) File.Delete(shortcutPath);
                            if (_chkAutoStart != null) _chkAutoStart.Checked = false;
                        }
                    }
                    catch { }

                    // 4. Write data/onboarded.flag
                    try
                    {
                        string dataDir = Path.Combine(_repoRoot, "data");
                        Directory.CreateDirectory(dataDir);
                        File.WriteAllText(Path.Combine(dataDir, "onboarded.flag"), "Onboarded: " + DateTime.UtcNow.ToString("o") + "\nShop: " + newSlug + "\nName: " + newName);
                    }
                    catch { }

                    // 5. Reload GUI fields & metrics
                    LoadInitialData();

                    // 6. Tunnel registry re-broadcast happens via PrintAwayRepository.ShopIdentityChanged
                    if (_supabaseSync != null)
                    {
                        _supabaseSync.ShopId = newSlug;
                        _supabaseSync.TriggerSyncNow();
                    }

                    string celebrationMsg = string.Format(CultureInfo.InvariantCulture,
                        "🎉 Stationery Shop Successfully Configured!\n\n" +
                        "Store Name: {0}\n" +
                        "Shop ID: {1}\n" +
                        "Primary Printer: {2}\n" +
                        "Admin Password: {3}\n\n" +
                        "Customer QR URL:\n" + PrintAway.Config.StationConfig.ActiveStorefrontUrl + "/?shop={1}\n\n" +
                        "Local Counter Admin Panel:\nhttp://127.0.0.1:{4}/admin\n\n" +
                        "Shopkeepers can keep this Station window minimized while the shop is open.",
                        newName, newSlug, selPrimary, passwordChanged ? "Configured & Active" : "Unchanged", _port);

                    MessageBox.Show(celebrationMsg, "PrintAway Station Ready", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    dlg.Close();
                };

                dlg.Controls.Add(btnSave);
                dlg.Controls.Add(btnCancel);
                dlg.ShowDialog(this);
            }
        }

        private void OnSetShopClicked()
        {
            using (var ofd = new OpenFileDialog())
            {
                ofd.Title = "Select Franchise Station Configuration (e.g. station-*.json)";
                ofd.Filter = "Station Config (*.json)|*.json|All Files (*.*)|*.*";
                string cfgDir = Path.Combine(_repoRoot, "config");
                ofd.InitialDirectory = Directory.Exists(cfgDir) ? cfgDir : _repoRoot;

                if (ofd.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        string text = File.ReadAllText(ofd.FileName);
                        var json = new JavaScriptSerializer();
                        var cfg = json.Deserialize<Dictionary<string, object>>(text);
                        if (cfg != null && cfg.ContainsKey("shopId"))
                        {
                            string newShopId = PrintAway.Config.StationConfig.NormalizeSlug(Convert.ToString(cfg["shopId"]));
                            string newShopName = cfg.ContainsKey("shopName") && cfg["shopName"] != null
                                ? Convert.ToString(cfg["shopName"]).Trim()
                                : newShopId;

                            string slugError = PrintAway.Config.StationConfig.ValidateSlug(newShopId);
                            if (slugError != null)
                            {
                                MessageBox.Show(slugError, "Invalid Config", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                                return;
                            }
                            if (!string.Equals(newShopId, GetCurrentShopId(), StringComparison.Ordinal))
                            {
                                var confirm = MessageBox.Show(
                                    "This will switch this station to shop '" + newShopName + "' (" + newShopId + ").\n\n" +
                                    "Customers of that shop will be routed to THIS computer. Only do this for your own shop.\n\nContinue?",
                                    "Switch shop identity?", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                                if (confirm != DialogResult.Yes) return;
                            }

                            // 1. Merge into config/station.json (preserves keys not present in the imported file)
                            var stationCfg = PrintAway.Config.StationConfig.Load(_repoRoot);
                            foreach (var kv in cfg) stationCfg.Set(kv.Key, kv.Value);
                            stationCfg.ShopId = newShopId;
                            stationCfg.Save();

                            // 2. Update local SQLite DB (raises ShopIdentityChanged -> tunnel registry update)
                            _repo.UpdateShopAndPrinterControls(null, null, null, null, "gui-set-shop", null, null, null, null, null, null, null, newShopId, newShopName);

                            // 3. Update UI Labels immediately
                            _lblShopTitle.Text = string.Format(CultureInfo.InvariantCulture, "{0} (ID: {1})", newShopName, newShopId);
                            _lblCustomerLink.Text = "Customer QR: " + PrintAway.Config.StationConfig.CustomerLink(newShopId);

                            // 4. Trigger cloud telemetry sync with new shop identity
                            if (_supabaseSync != null)
                            {
                                _supabaseSync.ShopId = newShopId;
                                _supabaseSync.TriggerSyncNow();
                            }

                            MessageBox.Show(
                                string.Format(CultureInfo.InvariantCulture,
                                    "Station successfully updated!\n\nShop: {0}\nShop ID: {1}\n\nCustomer QR Link:\n" + PrintAway.Config.StationConfig.ActiveStorefrontUrl + "/?shop={1}",
                                    newShopName, newShopId),
                                "PrintAway Station Configured",
                                MessageBoxButtons.OK,
                                MessageBoxIcon.Information);
                            return;
                        }
                        else
                        {
                            MessageBox.Show("Selected JSON file does not contain a valid 'shopId' field.", "Invalid Config", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show("Could not load configuration file: " + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                }
            }
        }

        private void UpdateStationJson(string key, object val)
        {
            try
            {
                var cfg = PrintAway.Config.StationConfig.Load(_repoRoot);
                cfg.Set(key, val);
                cfg.Save();
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Config] Could not update station.json: " + ex.Message);
            }
        }

        private void ShutdownStation()
        {
            if (_metricsTimer != null) { _metricsTimer.Stop(); _metricsTimer.Dispose(); }
            if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); }
            if (_tunnel != null) { _tunnel.Dispose(); }
            if (_worker != null) { _worker.Stop(); }
            if (_server != null) { _server.Dispose(); }
        }
    }
}
