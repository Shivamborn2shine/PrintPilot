using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace PrintAway.Tunnel
{
    public enum TunnelState
    {
        STOPPED,
        CONNECTING,
        CONNECTED,
        DEGRADED,
        COOLDOWN,
        RECONNECTING,
        OFFLINE
    }

    public sealed class TunnelStatusSnapshot
    {
        public TunnelState State;
        public string StateName;
        public string DisplayStatus;
        public string Mode;
        public string ModeLabel;
        public int? ProcessId;
        public string PublicUrl;
        public bool IsOnline;
        public DateTime? LastSuccessfulHealthCheckUtc;
        public string LastFailureReason;
        public int RetryCount;
        public DateTime? NextRetryUtc;
        public int Generation;
        public bool ViaRelay;
        public int EdgeConnections;
    }

    /// <summary>
    /// Single Cloudflare-only tunnel supervisor for PrintAway (ported from ScanDrop's architecture).
    /// Exclusively manages Cloudflare Named Tunnels (Production, including Windows Service mode),
    /// Custom Static Domains, and Cloudflare Quick Tunnels (with PrintAway Vercel relay and QUIC/HTTP2
    /// internal fallbacks). Never launches OpenSSH, localhost.run, ngrok, Serveo, or Pinggy.
    /// </summary>
    public sealed class TunnelManager : IDisposable
    {
        private static readonly Regex CloudflareUrlRegex = new Regex(
            @"https://(?!api\.|pkg\.|update\.|staging\.|www\.)([a-zA-Z0-9-]{5,}\.trycloudflare\.com)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex RetryAfterSecondsRegex = new Regex(
            @"retry[-\s]?after[\s:=]+(\d{1,5})",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex ServicePidRegex = new Regex(
            @"PID\s*:\s*(\d+)",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly Regex ReadyConnectionsRegex = new Regex(
            @"""readyConnections""\s*:\s*(\d+)",
            RegexOptions.Compiled);

        private readonly string _rootDir;
        private readonly int _localPort;
        private string _shopId;
        private string _shopName;
        private string _registryTopic;
        private readonly object _lock = new object();
        private readonly object _publishLock = new object();
        private readonly Random _rng = new Random();

        private string _ownerName;
        private string _ownerPhone;
        private string _upiVpa;

        // Supervisor state (strictly guarded by _lock)
        private TunnelState _state = TunnelState.STOPPED;
        private string _currentMode = "development_quick";
        private string _modeLabel = "Cloudflare Quick Tunnel (Development)";
        private Process _tunnelProcess;
        private int? _processId;
        private bool _usingWindowsService;
        private string _publicUrl;
        private string _pendingCandidateUrl;
        private int _edgeRegisteredGen;
        private int _verificationStartedGen;
        private int _metricsPort;
        private bool _quickViaRelay;
        private bool _quickRouteTriedAlternate;
        private bool _quickUseQuic;
        private bool _publicProbeEverOk;
        private int _lastEdgeConnections;
        private DateTime? _lastSuccessfulHealthCheckUtc;
        private string _lastFailureReason;
        private string _lastStderrError;
        private int _lastStderrErrorGen;
        private int _retryCount;
        private int _rateLimitHits;
        private int _consecutiveHealthFailures;
        private DateTime? _nextRetryUtc;
        private DateTime _cooldownUntilUtc = DateTime.MinValue;
        private int _generation;
        private bool _disposed;
        private bool _probeInFlight;
        private bool _eventsHooked;

        private DateTime _lastNtfyPublishUtc = DateTime.MinValue;
        private string _lastNtfyPublishedUrl;

        private Timer _broadcastTimer;
        private Timer _watchdogTimer;
        private Timer _retryTimer;
        private Timer _startupGuardTimer;

        public event Action<string> OnTunnelUrlCaptured;
        public event Action<string> OnStatusMessage;
        public event Action<TunnelStatusSnapshot> OnStateChanged;

        // Backward-compatible accessors backed by thread-safe snapshot
        public string LiveTunnelUrl { get { return GetStatusSnapshot().PublicUrl; } }
        public string ActiveProviderName { get { return GetStatusSnapshot().ModeLabel; } }
        public string CurrentHealthStatus { get { return GetStatusSnapshot().DisplayStatus; } }
        public DateTime? LastHealthOkUtc { get { return GetStatusSnapshot().LastSuccessfulHealthCheckUtc; } }
        public TunnelState State { get { return GetStatusSnapshot().State; } }

        private static string QuickTunnelRelayUrl
        {
            get { return PrintAway.Config.StationConfig.ActiveStorefrontUrl.TrimEnd('/') + "/api/cf-quick"; }
        }

        public static string GetRegistryTopicForShop(string shopId)
        {
            string clean = Regex.Replace(shopId ?? "pilot", @"[^a-zA-Z0-9_-]", "").ToLowerInvariant();
            if (string.IsNullOrEmpty(clean) || clean == "pilot")
            {
                return "printaway_station_registry_pilot_9f8a7b6c5d4e";
            }
            return "printaway_station_registry_" + clean + "_9f8a7b";
        }

        public static bool IsValidPublicTunnelUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            string clean = url.Trim().TrimEnd('/');
            if (!clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            if (clean.Length < 12) return false;

            string lower = clean.ToLowerInvariant();
            // Reject Cloudflare utility/API hostnames and ALL third-party tunnel providers
            string[] forbidden = new[]
            {
                "api.trycloudflare.com",
                "pkg.trycloudflare.com",
                "update.trycloudflare.com",
                "staging.trycloudflare.com",
                "www.trycloudflare.com",
                "localhost.run",
                ".lhr.life",
                ".lhr.rocks",
                ".lhr.pro",
                "pinggy.link",
                "pinggy.io",
                "serveo.net",
                "ngrok.io",
                "ngrok-free.app",
                "ngrok-free.dev",
                "loca.lt"
            };
            for (int i = 0; i < forbidden.Length; i++)
            {
                if (lower.IndexOf(forbidden[i], StringComparison.Ordinal) >= 0) return false;
            }

            Uri parsed;
            if (!Uri.TryCreate(clean, UriKind.Absolute, out parsed)) return false;
            return !string.IsNullOrEmpty(parsed.Host) && parsed.Host.IndexOf('.') >= 0;
        }

        public static string NormalizeCloudflareMode(string raw)
        {
            string m = (raw ?? "auto").Trim().ToLowerInvariant();
            if (m == "named" || m == "production" || m == "production_named" || m == "service" || m == "cloudflare")
                return "named";
            if (m == "quick" || m == "development" || m == "development_quick")
                return "quick";
            if (m == "custom")
                return "custom";
            // Legacy openssh / pinggy values normalize strictly to Cloudflare auto (prefers Named when configured)
            return "auto";
        }

        public static bool IsCloudflareRateLimit(string line, out int retryAfterSeconds)
        {
            retryAfterSeconds = 0;
            if (string.IsNullOrWhiteSpace(line)) return false;

            bool hasExplicitRateLimit =
                line.IndexOf("status 429", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("429 too many requests", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("too many requests", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("ratelimit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("tunnelstore request failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("\"code\":10000", StringComparison.OrdinalIgnoreCase) >= 0;

            bool isNetworkOrTimeoutError =
                line.IndexOf("context deadline exceeded", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("i/o timeout", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("dial tcp", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("connection refused", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("connection reset", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("no such host", StringComparison.OrdinalIgnoreCase) >= 0 ||
                line.IndexOf("tls handshake timeout", StringComparison.OrdinalIgnoreCase) >= 0;

            if (isNetworkOrTimeoutError && !hasExplicitRateLimit) return false;
            if (!hasExplicitRateLimit) return false;

            var m = RetryAfterSecondsRegex.Match(line);
            if (m.Success)
            {
                int parsed;
                if (int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                {
                    retryAfterSeconds = Math.Max(60, Math.Min(1800, parsed));
                }
            }
            return true;
        }

        private static string ExtractStderrSummary(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return null;
            if (line.IndexOf("ERR", StringComparison.OrdinalIgnoreCase) < 0 &&
                line.IndexOf("failed to", StringComparison.OrdinalIgnoreCase) < 0 &&
                line.IndexOf("context deadline", StringComparison.OrdinalIgnoreCase) < 0 &&
                line.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) < 0 &&
                line.IndexOf("error", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return null;
            }
            string clean = line.Trim();
            int errIdx = clean.IndexOf("failed to ", StringComparison.OrdinalIgnoreCase);
            if (errIdx > 0 && errIdx < 40) clean = clean.Substring(errIdx);
            if (clean.Length > 160) clean = clean.Substring(0, 157) + "...";
            return clean;
        }

        public static string FormatDisplayStatus(TunnelState state)
        {
            switch (state)
            {
                case TunnelState.CONNECTED:
                    return "Cloudflare Connected";
                case TunnelState.DEGRADED:
                    return "Cloudflare Degraded — Verifying";
                case TunnelState.CONNECTING:
                    return "Connecting Cloudflare...";
                case TunnelState.COOLDOWN:
                case TunnelState.RECONNECTING:
                case TunnelState.OFFLINE:
                    return "Cloudflare Offline — Reconnecting";
                default:
                    return "Stopped";
            }
        }

        public TunnelManager(string rootDir, int localPort, string shopId, string shopName)
        {
            _rootDir = rootDir;
            _localPort = localPort;
            _shopId = !string.IsNullOrWhiteSpace(shopId) ? shopId.Trim() : PrintAway.Config.StationConfig.UnconfiguredSlug;
            _shopName = !string.IsNullOrWhiteSpace(shopName) ? shopName.Trim() : _shopId;
            _registryTopic = GetRegistryTopicForShop(_shopId);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
            ServicePointManager.DefaultConnectionLimit = 64;
            HookSystemRecoveryEvents();
        }

        public TunnelStatusSnapshot GetStatusSnapshot()
        {
            lock (_lock)
            {
                bool online = (_state == TunnelState.CONNECTED || _state == TunnelState.DEGRADED) &&
                              IsValidPublicTunnelUrl(_publicUrl);
                return new TunnelStatusSnapshot
                {
                    State = _state,
                    StateName = _state.ToString(),
                    DisplayStatus = FormatDisplayStatus(_state),
                    Mode = _currentMode,
                    ModeLabel = _modeLabel,
                    ProcessId = _processId,
                    PublicUrl = _publicUrl,
                    IsOnline = online,
                    LastSuccessfulHealthCheckUtc = _lastSuccessfulHealthCheckUtc,
                    LastFailureReason = _lastFailureReason,
                    RetryCount = _retryCount,
                    NextRetryUtc = _nextRetryUtc,
                    Generation = _generation,
                    ViaRelay = _quickViaRelay,
                    EdgeConnections = _lastEdgeConnections
                };
            }
        }

        /// <summary>Real owner details used if the shop row has to be created in the registry.</summary>
        public void SetShopProfile(string ownerName, string ownerPhone, string upiVpa)
        {
            _ownerName = ownerName;
            _ownerPhone = ownerPhone;
            _upiVpa = upiVpa;
        }

        private bool HasPublishableIdentity
        {
            get { return PrintAway.Config.StationConfig.IsUsableSlug(_shopId); }
        }

        public void UpdateShopIdentity(string newShopId, string newShopName)
        {
            string urlToPublish = null;
            lock (_lock)
            {
                if (!string.IsNullOrWhiteSpace(newShopName)) _shopName = newShopName.Trim();
                if (string.IsNullOrWhiteSpace(newShopId) || string.Equals(newShopId.Trim(), _shopId, StringComparison.OrdinalIgnoreCase))
                    return;
                _shopId = newShopId.Trim();
                _registryTopic = GetRegistryTopicForShop(_shopId);
                if ((_state == TunnelState.CONNECTED || _state == TunnelState.DEGRADED) && IsValidPublicTunnelUrl(_publicUrl))
                {
                    urlToPublish = _publicUrl;
                }
            }
            if (!string.IsNullOrEmpty(urlToPublish))
            {
                ThreadPool.QueueUserWorkItem(_ => PublishToRegistry(urlToPublish, true));
            }
        }

        public int ComputeBackoffWithJitterMs(int retryCount, int baseDelayMs = 3000, int maxDelayMs = 120000)
        {
            int attempt = Math.Max(1, retryCount);
            int shift = Math.Min(attempt - 1, 6);
            long raw = (long)baseDelayMs << shift;
            int capped = (int)Math.Min(maxDelayMs, raw);
            double jitterFactor;
            lock (_lock)
            {
                // Uniform jitter in [0.80, 1.25]
                jitterFactor = 0.80 + (_rng.NextDouble() * 0.45);
            }
            return Math.Max(1000, (int)Math.Round(capped * jitterFactor));
        }

        private void HookSystemRecoveryEvents()
        {
            if (_eventsHooked) return;
            _eventsHooked = true;
            try
            {
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
            }
            catch { }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (_disposed) return;
            if (e.Mode == PowerModes.Resume)
            {
                Log("Windows resumed from sleep. Verifying Cloudflare Tunnel...");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Thread.Sleep(2500);
                    if (_disposed) return;
                    TunnelState st;
                    bool inCooldown;
                    lock (_lock)
                    {
                        st = _state;
                        inCooldown = _state == TunnelState.COOLDOWN && DateTime.UtcNow < _cooldownUntilUtc;
                    }
                    if (inCooldown) return;
                    if (st == TunnelState.CONNECTED || st == TunnelState.DEGRADED) RunWatchdogCheck();
                    else Start();
                });
            }
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (_disposed) return;
            if (!e.IsAvailable)
            {
                lock (_lock)
                {
                    if (_state == TunnelState.CONNECTED)
                    {
                        _lastFailureReason = "Network interface disconnected";
                        TransitionStateLocked(TunnelState.DEGRADED);
                        Log("Network connection lost. Marking Cloudflare Tunnel DEGRADED until confirmed...");
                    }
                }
                return;
            }

            Log("Network connection restored. Verifying Cloudflare Tunnel...");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Thread.Sleep(2000);
                if (_disposed) return;
                lock (_lock)
                {
                    if (_state == TunnelState.COOLDOWN && DateTime.UtcNow < _cooldownUntilUtc)
                    {
                        Log("Cloudflare rate-limit cooldown still active until " + _cooldownUntilUtc.ToLocalTime().ToString("HH:mm:ss") + ". Respecting retry interval.");
                        return;
                    }
                    if (_state == TunnelState.OFFLINE || _state == TunnelState.RECONNECTING || _state == TunnelState.STOPPED)
                    {
                        _retryCount = 0;
                        _nextRetryUtc = null;
                        _quickRouteTriedAlternate = false;
                        CancelRetryTimerLocked();
                        BeginConnectLocked(TunnelState.RECONNECTING);
                        return;
                    }
                }
                RunWatchdogCheck();
            });
        }

        private string ResolveConfigPath()
        {
            string cfgPath = Path.Combine(_rootDir, "config", "station.json");
            if (File.Exists(cfgPath)) return cfgPath;
            string rootCfg = Path.Combine(_rootDir, "station.json");
            if (File.Exists(rootCfg)) return rootCfg;
            return cfgPath;
        }

        public void ReadConfig(out string token, out string customUrl, out string providerMode)
        {
            token = null;
            customUrl = null;
            providerMode = "auto";

            try
            {
                string cfgPath = ResolveConfigPath();
                if (File.Exists(cfgPath))
                {
                    var serializer = new JavaScriptSerializer();
                    var dict = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath, Encoding.UTF8));
                    if (dict != null)
                    {
                        if (dict.ContainsKey("cloudflareTunnelToken") && dict["cloudflareTunnelToken"] != null)
                            token = Convert.ToString(dict["cloudflareTunnelToken"]).Trim();
                        if (dict.ContainsKey("customTunnelUrl") && dict["customTunnelUrl"] != null)
                            customUrl = Convert.ToString(dict["customTunnelUrl"]).Trim().TrimEnd('/');
                        if (dict.ContainsKey("tunnelProvider") && dict["tunnelProvider"] != null)
                            providerMode = NormalizeCloudflareMode(Convert.ToString(dict["tunnelProvider"]));
                    }
                }
            }
            catch { }

            if (string.IsNullOrWhiteSpace(token))
                token = Environment.GetEnvironmentVariable("CLOUDFLARE_TUNNEL_TOKEN");
            if (string.IsNullOrWhiteSpace(customUrl))
                customUrl = Environment.GetEnvironmentVariable("CUSTOM_TUNNEL_URL");

            providerMode = NormalizeCloudflareMode(providerMode);
        }

        public void SaveConfig(string token, string customUrl, string providerMode)
        {
            string cleanToken = (token ?? "").Trim();
            string cleanUrl = (customUrl ?? "").Trim().TrimEnd('/');
            string cleanMode = NormalizeCloudflareMode(providerMode);

            try
            {
                string cfgPath = ResolveConfigPath();
                string dir = Path.GetDirectoryName(cfgPath);
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var ser = new JavaScriptSerializer();
                Dictionary<string, object> dict = null;
                if (File.Exists(cfgPath))
                {
                    dict = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath, Encoding.UTF8));
                }
                if (dict == null) dict = new Dictionary<string, object>();
                dict["tunnelProvider"] = cleanMode;
                dict["cloudflareTunnelToken"] = cleanToken;
                dict["customTunnelUrl"] = cleanUrl;
                File.WriteAllText(cfgPath, ser.Serialize(dict), Encoding.UTF8);
            }
            catch { }

            Restart();
        }

        /// <summary>
        /// Idempotent single-flight Start(). Multiple simultaneous calls will NEVER launch
        /// duplicate cloudflared processes or interrupt an active connection/cooldown.
        /// </summary>
        public void Start()
        {
            lock (_lock)
            {
                if (_disposed) return;

                if (_state == TunnelState.CONNECTING || _state == TunnelState.CONNECTED || _state == TunnelState.DEGRADED)
                {
                    return;
                }

                if (_state == TunnelState.COOLDOWN && DateTime.UtcNow < _cooldownUntilUtc)
                {
                    Log("Start() ignored during Cloudflare rate-limit cooldown until " + _cooldownUntilUtc.ToLocalTime().ToString("HH:mm:ss"));
                    return;
                }

                StartBroadcastTimerLocked();
                StartWatchdogTimerLocked();
                BeginConnectLocked(TunnelState.CONNECTING);
            }
        }

        /// <summary>
        /// Explicit manual restart requested by user or config change.
        /// Cancels pending retry/cooldown timers, stops the current owned cloudflared process,
        /// and initiates one fresh Cloudflare connection attempt.
        /// </summary>
        public void Restart()
        {
            lock (_lock)
            {
                if (_disposed) return;
                Log("Restarting Cloudflare Tunnel connection...");
                if (_currentMode == "development_quick" && (_state == TunnelState.COOLDOWN || _rateLimitHits > 0))
                {
                    _quickViaRelay = !_quickViaRelay;
                }
                _retryCount = 0;
                _rateLimitHits = 0;
                _consecutiveHealthFailures = 0;
                _cooldownUntilUtc = DateTime.MinValue;
                _nextRetryUtc = null;
                _lastFailureReason = null;
                _quickRouteTriedAlternate = false;
                CancelRetryTimerLocked();
                StartBroadcastTimerLocked();
                StartWatchdogTimerLocked();
                BeginConnectLocked(TunnelState.CONNECTING);
            }
        }

        public void Stop()
        {
            bool hadUrl;
            lock (_lock)
            {
                hadUrl = !string.IsNullOrEmpty(_publicUrl);
                Interlocked.Increment(ref _generation);
                CancelRetryTimerLocked();
                CancelStartupGuardLocked();
                if (_watchdogTimer != null)
                {
                    try { _watchdogTimer.Dispose(); } catch { }
                    _watchdogTimer = null;
                }
                if (_broadcastTimer != null)
                {
                    try { _broadcastTimer.Dispose(); } catch { }
                    _broadcastTimer = null;
                }
                StopOwnedProcessOnlyLocked();
                KillOrphanCloudflaredProcesses();
                _publicUrl = null;
                _pendingCandidateUrl = null;
                _processId = null;
                _usingWindowsService = false;
                _metricsPort = 0;
                _nextRetryUtc = null;
                TransitionStateLocked(TunnelState.STOPPED);
            }
            if (hadUrl) FireCaptured("");
        }

        private void BeginConnectLocked(TunnelState initialState)
        {
            int gen = Interlocked.Increment(ref _generation);
            CancelRetryTimerLocked();
            CancelStartupGuardLocked();
            StopOwnedProcessOnlyLocked();

            bool hadUrl = !string.IsNullOrEmpty(_publicUrl);
            _publicUrl = null;
            _pendingCandidateUrl = null;
            _edgeRegisteredGen = 0;
            _verificationStartedGen = 0;
            _metricsPort = 0;
            _publicProbeEverOk = false;
            _lastEdgeConnections = 0;
            _lastStderrError = null;
            _lastStderrErrorGen = 0;
            _processId = null;
            _usingWindowsService = false;
            _consecutiveHealthFailures = 0;
            _nextRetryUtc = null;
            TransitionStateLocked(initialState);
            if (hadUrl)
            {
                ThreadPool.QueueUserWorkItem(_ => FireCaptured(""));
            }

            string token, customUrl, mode;
            ReadConfig(out token, out customUrl, out mode);

            bool hasToken = !string.IsNullOrWhiteSpace(token);
            bool hasHostname = IsValidPublicTunnelUrl(customUrl);
            int? servicePid;
            bool serviceRunning = TryDetectRunningCloudflaredService(out servicePid);

            // Custom Static Domain / Reverse Proxy (when explicitly custom, or auto with static URL only)
            if (mode == "custom" || (mode == "auto" && hasHostname && !hasToken && !serviceRunning))
            {
                _currentMode = "custom_static";
                _modeLabel = "Custom Static Domain";
                if (!hasHostname)
                {
                    ScheduleCloudflareRetryLocked(gen, "Enter a valid HTTPS URL for the custom tunnel.", false, 0);
                    return;
                }
                Log("Verifying Custom Static Domain -> " + customUrl + "...");
                _pendingCandidateUrl = customUrl;
                _verificationStartedGen = gen;
                StartEndpointVerificationAsync(customUrl, gen, 200, false);
                return;
            }

            // Tier 1: Existing Cloudflare Windows Service + Permanent Hostname
            if (mode != "quick" && hasHostname && serviceRunning)
            {
                _currentMode = "production_named";
                _modeLabel = "Cloudflare Named Tunnel (Windows Service)";
                _usingWindowsService = true;
                _processId = servicePid;
                Log("Detected running Cloudflare Windows Service (PID " + (servicePid.HasValue ? servicePid.Value.ToString(CultureInfo.InvariantCulture) : "service") + ") -> verifying " + customUrl + "...");
                _pendingCandidateUrl = customUrl;
                _verificationStartedGen = gen;
                StartEndpointVerificationAsync(customUrl, gen, 500, false);
                return;
            }

            // Tier 2: Cloudflare Named Tunnel process (using TUNNEL_TOKEN env var)
            if (mode != "quick" && hasToken)
            {
                _currentMode = "production_named";
                _modeLabel = "Cloudflare Named Tunnel (Production)";
                StartCloudflareNamedTunnelLocked(token, customUrl, gen);
                return;
            }

            if (mode == "named" && !hasToken && !serviceRunning)
            {
                ScheduleCloudflareRetryLocked(gen, "Production Named Tunnel selected, but no Cloudflare Tunnel Token or running cloudflared Windows Service is configured.", false, 0);
                return;
            }

            // Tier 3: Cloudflare Quick Tunnel (with Direct <-> PrintAway Relay fallback + QUIC/HTTP2 alternation)
            _currentMode = "development_quick";
            _modeLabel = _quickViaRelay ? "Cloudflare Quick Tunnel (Relay Sign-Up)" : "Cloudflare Quick Tunnel (Development)";
            StartCloudflareQuickTunnelLocked(gen);
        }

        private void StartCloudflareNamedTunnelLocked(string token, string staticUrl, int gen)
        {
            if (_disposed || _generation != gen) return;

            KillOrphanCloudflaredProcesses();

            string exePath = EnsureCloudflared();
            if (string.IsNullOrEmpty(exePath))
            {
                ScheduleCloudflareRetryLocked(gen, "cloudflared.exe unavailable (download failed or offline).", false, 0);
                return;
            }

            try
            {
                int metricsPort = FindFreeLocalPort();
                _metricsPort = metricsPort;
                Log("Starting Cloudflare Named Tunnel (Production) -> 127.0.0.1:" + _localPort + "...");

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = string.Format(
                        CultureInfo.InvariantCulture,
                        "tunnel --no-autoupdate --protocol http2 --edge-ip-version 4 --retries 8 --grace-period 10s --metrics 127.0.0.1:{0} run",
                        metricsPort),
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath)
                };
                // Pass credentials via environment variable rather than process CLI arguments
                psi.EnvironmentVariables["TUNNEL_TOKEN"] = token;

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                proc.OutputDataReceived += (s, e) => HandleNamedTunnelOutput(e.Data, staticUrl, gen);
                proc.ErrorDataReceived += (s, e) => HandleNamedTunnelOutput(e.Data, staticUrl, gen);
                proc.Exited += (s, e) => HandleProcessExited(gen, "Cloudflare Named Tunnel process exited");

                proc.Start();
                _tunnelProcess = proc;
                RecordOwnedProcess(proc);
                try { _processId = proc.Id; } catch { _processId = null; }
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                StartStartupGuardLocked(gen, 45000, "Cloudflare Named Tunnel timed out waiting for edge registration");
                FireStateChangedLocked();
            }
            catch (Exception ex)
            {
                ScheduleCloudflareRetryLocked(gen, "Failed to start Cloudflare Named Tunnel: " + ex.Message, false, 0);
            }
        }

        private void HandleNamedTunnelOutput(string line, string staticUrl, int gen)
        {
            if (string.IsNullOrEmpty(line)) return;
            AppendTunnelLog("[CF-Named] " + line);

            bool shouldVerify = false;
            bool connectedWithoutStaticUrl = false;
            lock (_lock)
            {
                if (_disposed || _generation != gen) return;

                if (line.IndexOf("Provided Tunnel token is not valid", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    line.IndexOf("Unauthorized", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ScheduleCloudflareRetryLocked(gen, "Cloudflare Named Tunnel token is invalid or unauthorized.", false, 0);
                    return;
                }

                int retryAfterSec;
                if (IsCloudflareRateLimit(line, out retryAfterSec))
                {
                    ScheduleCloudflareRetryLocked(gen, "Cloudflare rate limit (HTTP 429)", true, retryAfterSec);
                    return;
                }

                string errSummary = ExtractStderrSummary(line);
                if (!string.IsNullOrEmpty(errSummary))
                {
                    _lastStderrError = errSummary;
                    _lastStderrErrorGen = gen;
                }

                if (line.IndexOf("Registered tunnel connection", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (IsValidPublicTunnelUrl(staticUrl))
                    {
                        if (_state != TunnelState.CONNECTED &&
                            !string.Equals(_pendingCandidateUrl, staticUrl, StringComparison.OrdinalIgnoreCase))
                        {
                            _pendingCandidateUrl = staticUrl;
                            _verificationStartedGen = gen;
                            shouldVerify = true;
                        }
                    }
                    else if (_state != TunnelState.CONNECTED)
                    {
                        CancelStartupGuardLocked();
                        _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                        _lastFailureReason = null;
                        _retryCount = 0;
                        _rateLimitHits = 0;
                        _consecutiveHealthFailures = 0;
                        _nextRetryUtc = null;
                        TransitionStateLocked(TunnelState.CONNECTED);
                        connectedWithoutStaticUrl = true;
                    }
                }
            }

            if (connectedWithoutStaticUrl)
            {
                Log("Cloudflare Named Tunnel edge registered (set Custom Hostname in Tunnel Config for public HTTP probing).");
            }
            if (shouldVerify)
            {
                StartEndpointVerificationAsync(staticUrl, gen, 2000, false);
            }
        }

        private void StartCloudflareQuickTunnelLocked(int gen)
        {
            if (_disposed || _generation != gen) return;

            KillOrphanCloudflaredProcesses();

            string exePath = EnsureCloudflared();
            if (string.IsNullOrEmpty(exePath))
            {
                ScheduleCloudflareRetryLocked(gen, "cloudflared.exe unavailable (download failed or offline).", false, 0);
                return;
            }

            try
            {
                bool viaRelay = _quickViaRelay;
                string proto = _quickUseQuic ? "quic" : "http2";
                int metricsPort = FindFreeLocalPort();
                _metricsPort = metricsPort;
                _modeLabel = viaRelay
                    ? "Cloudflare Quick Tunnel (Relay Sign-Up)"
                    : "Cloudflare Quick Tunnel (Development)";

                Log(viaRelay
                    ? "Starting Cloudflare Quick Tunnel via PrintAway relay (" + proto + ") -> http://127.0.0.1:" + _localPort + "..."
                    : "Starting Cloudflare Quick Tunnel (" + proto + ") -> http://127.0.0.1:" + _localPort + "...");

                string args = string.Format(
                    CultureInfo.InvariantCulture,
                    "tunnel --no-autoupdate --protocol {0} --edge-ip-version 4 --retries 8 --grace-period 10s --metrics 127.0.0.1:{1} --url http://127.0.0.1:{2}",
                    proto, metricsPort, _localPort);
                if (viaRelay)
                {
                    args += " --quick-service " + QuickTunnelRelayUrl;
                }

                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(exePath)
                };

                var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
                proc.OutputDataReceived += (s, e) => HandleQuickTunnelOutput(e.Data, gen);
                proc.ErrorDataReceived += (s, e) => HandleQuickTunnelOutput(e.Data, gen);
                proc.Exited += (s, e) => HandleProcessExited(gen, "Cloudflare Quick Tunnel process exited");

                proc.Start();
                _tunnelProcess = proc;
                RecordOwnedProcess(proc);
                try { _processId = proc.Id; } catch { _processId = null; }
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                StartStartupGuardLocked(gen, 45000, "Cloudflare Quick Tunnel timed out waiting for URL & edge readiness");
                FireStateChangedLocked();
            }
            catch (Exception ex)
            {
                ScheduleCloudflareRetryLocked(gen, "Failed to launch cloudflared.exe: " + ex.Message, false, 0);
            }
        }

        private void HandleQuickTunnelOutput(string line, int gen)
        {
            if (string.IsNullOrEmpty(line)) return;
            AppendTunnelLog("[CF-Quick] " + line);

            string candidateToVerify = null;
            string capturedLogUrl = null;
            lock (_lock)
            {
                if (_disposed || _generation != gen) return;

                int retryAfterSec;
                if (IsCloudflareRateLimit(line, out retryAfterSec))
                {
                    ScheduleCloudflareRetryLocked(gen, "Cloudflare Quick Tunnel rate-limited (HTTP 429)", true, retryAfterSec);
                    return;
                }

                string errSummary = ExtractStderrSummary(line);
                if (!string.IsNullOrEmpty(errSummary))
                {
                    _lastStderrError = errSummary;
                    _lastStderrErrorGen = gen;
                }

                var match = CloudflareUrlRegex.Match(line);
                if (match.Success)
                {
                    string captured = match.Value.Trim().TrimEnd('/');
                    if (!IsValidPublicTunnelUrl(captured)) return;

                    if (!string.Equals(_publicUrl, captured, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(_pendingCandidateUrl, captured, StringComparison.OrdinalIgnoreCase))
                    {
                        _pendingCandidateUrl = captured;
                        capturedLogUrl = captured;
                        if (_edgeRegisteredGen == gen && _verificationStartedGen != gen)
                        {
                            _verificationStartedGen = gen;
                            candidateToVerify = captured;
                        }
                    }
                }

                if (line.IndexOf("Registered tunnel connection", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _edgeRegisteredGen = gen;
                    if (!string.IsNullOrEmpty(_pendingCandidateUrl) && _verificationStartedGen != gen)
                    {
                        _verificationStartedGen = gen;
                        candidateToVerify = _pendingCandidateUrl;
                    }
                }
            }

            if (!string.IsNullOrEmpty(capturedLogUrl))
            {
                Log("Cloudflare issued URL " + capturedLogUrl + " — waiting for edge registration before endpoint verification...");
            }
            if (!string.IsNullOrEmpty(candidateToVerify))
            {
                Log("Cloudflare edge registered — verifying availability (" + candidateToVerify + ")...");
                // Initial delay avoids querying Windows DNS before Cloudflare propagates trycloudflare.com
                StartEndpointVerificationAsync(candidateToVerify, gen, 3500, true);
            }
        }

        private void StartEndpointVerificationAsync(string url, int gen, int initialDelayMs, bool allowLocalEdgeFallback)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (initialDelayMs > 0) Thread.Sleep(initialDelayMs);

                // Query Cloudflare DoH first so Windows DNS doesn't negatively cache NXDOMAIN
                WaitForCloudflareDnsReady(url, gen, 12000);

                string lastErr = "Endpoint verification failed";
                bool verified = false;
                bool publicReached = false;
                int readyConnections = 0;

                for (int attempt = 1; attempt <= 5; attempt++)
                {
                    int metricsPort;
                    lock (_lock)
                    {
                        if (_disposed || _generation != gen) return;
                        metricsPort = _metricsPort;
                    }

                    if (ProbePublicTunnel(url, out lastErr, 8000))
                    {
                        verified = true;
                        publicReached = true;
                        break;
                    }

                    if (metricsPort > 0 && ProbeCloudflaredReady(metricsPort, out readyConnections) && readyConnections > 0)
                    {
                        if (allowLocalEdgeFallback && attempt >= 3)
                        {
                            // Some shop networks block *.trycloudflare.com DNS/HTTP for the station PC
                            // while cloudflared's edge connection is healthy and customers on mobile data work fine.
                            verified = true;
                            break;
                        }
                    }

                    if (attempt < 5) Thread.Sleep(3000);
                }

                if (!verified && allowLocalEdgeFallback)
                {
                    int metricsPort;
                    lock (_lock)
                    {
                        if (_disposed || _generation != gen) return;
                        metricsPort = _metricsPort;
                    }
                    if (metricsPort > 0 && ProbeCloudflaredReady(metricsPort, out readyConnections) && readyConnections > 0)
                    {
                        verified = true;
                    }
                }

                bool notifyCaptured = false;
                bool viaRelaySnap = false;
                int? pidSnap = null;
                lock (_lock)
                {
                    if (_disposed || _generation != gen) return;

                    if (verified)
                    {
                        CancelStartupGuardLocked();
                        _publicUrl = url;
                        _pendingCandidateUrl = null;
                        _publicProbeEverOk = publicReached;
                        _lastEdgeConnections = readyConnections;
                        _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                        _lastFailureReason = null;
                        _retryCount = 0;
                        _rateLimitHits = 0;
                        _consecutiveHealthFailures = 0;
                        _nextRetryUtc = null;
                        _quickRouteTriedAlternate = false;
                        TransitionStateLocked(TunnelState.CONNECTED);
                        viaRelaySnap = _quickViaRelay;
                        pidSnap = _processId;
                        notifyCaptured = true;
                    }
                    else
                    {
                        _pendingCandidateUrl = null;
                        ScheduleCloudflareRetryLocked(gen, "Cloudflare URL unreachable during verification: " + lastErr, false, 0);
                    }
                }

                if (notifyCaptured)
                {
                    Log("⚡ Cloudflare Tunnel verified & CONNECTED: " + url +
                        (publicReached ? "" : " (via edge /ready; shop PC blocks direct lookup)") +
                        (viaRelaySnap ? " [Relay Sign-Up]" : "") +
                        " (PID " + (pidSnap.HasValue ? pidSnap.Value.ToString(CultureInfo.InvariantCulture) : "n/a") + ")");
                    PublishToRegistry(url, true);
                    FireCaptured(url);
                }
            });
        }

        private void HandleProcessExited(int gen, string reason)
        {
            bool shouldNotifyClear = false;
            lock (_lock)
            {
                if (_disposed || _generation != gen) return;
                int? oldPid = _processId;
                _tunnelProcess = null;
                _processId = null;
                bool hadUrl = !string.IsNullOrEmpty(_publicUrl);
                _publicUrl = null;
                _pendingCandidateUrl = null;
                shouldNotifyClear = hadUrl;
                string detail = (_lastStderrErrorGen == gen && !string.IsNullOrWhiteSpace(_lastStderrError))
                    ? (_lastStderrError + (oldPid.HasValue ? " (PID " + oldPid.Value + ")" : ""))
                    : (reason + (oldPid.HasValue ? " (PID " + oldPid.Value + ")" : ""));
                ScheduleCloudflareRetryLocked(gen, detail, false, 0);
            }

            if (shouldNotifyClear)
            {
                FireCaptured("");
            }
        }

        private void StartStartupGuardLocked(int gen, int timeoutMs, string timeoutReason)
        {
            CancelStartupGuardLocked();
            _startupGuardTimer = new Timer(_ =>
            {
                lock (_lock)
                {
                    if (_disposed || _generation != gen) return;
                    if (_state == TunnelState.CONNECTING || _state == TunnelState.RECONNECTING)
                    {
                        if (string.IsNullOrEmpty(_publicUrl))
                        {
                            ScheduleCloudflareRetryLocked(gen, timeoutReason, false, 0);
                        }
                    }
                }
            }, null, timeoutMs, Timeout.Infinite);
        }

        private void CancelStartupGuardLocked()
        {
            if (_startupGuardTimer != null)
            {
                try { _startupGuardTimer.Dispose(); } catch { }
                _startupGuardTimer = null;
            }
        }

        private void CancelRetryTimerLocked()
        {
            if (_retryTimer != null)
            {
                try { _retryTimer.Dispose(); } catch { }
                _retryTimer = null;
            }
        }

        private void ScheduleCloudflareRetryLocked(int expectedGen, string failureReason, bool isRateLimit, int retryAfterSeconds)
        {
            if (_disposed || _generation != expectedGen) return;

            bool hadUrl = !string.IsNullOrEmpty(_publicUrl);
            int scheduledGen = Interlocked.Increment(ref _generation);
            CancelStartupGuardLocked();
            CancelRetryTimerLocked();
            StopOwnedProcessOnlyLocked();

            _publicUrl = null;
            _pendingCandidateUrl = null;
            _edgeRegisteredGen = 0;
            _verificationStartedGen = 0;
            _metricsPort = 0;
            _lastStderrError = null;
            _lastStderrErrorGen = 0;
            _processId = null;
            _usingWindowsService = false;
            _lastFailureReason = failureReason;
            _retryCount++;

            int delayMs;
            TunnelState nextState;
            string routeNote = "Cloudflare-only, no third-party fallback";

            if (isRateLimit && _currentMode == "development_quick" && !_quickRouteTriedAlternate)
            {
                // Immediate Cloudflare-internal fallback: flip direct api.trycloudflare.com <-> PrintAway Vercel relay
                _quickRouteTriedAlternate = true;
                _quickViaRelay = !_quickViaRelay;
                delayMs = 1500;
                nextState = TunnelState.RECONNECTING;
                routeNote = _quickViaRelay
                    ? "429 on direct API — switching Cloudflare sign-up to PrintAway relay"
                    : "429 on relay — switching Cloudflare sign-up to direct trycloudflare.com";
            }
            else if (isRateLimit)
            {
                _rateLimitHits++;
                if (_currentMode == "development_quick")
                {
                    _quickRouteTriedAlternate = false;
                    _quickViaRelay = !_quickViaRelay;
                }
                if (retryAfterSeconds > 0)
                {
                    delayMs = retryAfterSeconds * 1000;
                }
                else
                {
                    int[] quickCooldownSecs = new[] { 35, 75, 150, 300 };
                    int baseSec = quickCooldownSecs[Math.Min(_rateLimitHits - 1, quickCooldownSecs.Length - 1)];
                    double jitter = 0.85 + (_rng.NextDouble() * 0.30);
                    delayMs = (int)Math.Round(baseSec * 1000.0 * jitter);
                }
                _cooldownUntilUtc = DateTime.UtcNow.AddMilliseconds(delayMs);
                nextState = TunnelState.COOLDOWN;
            }
            else if (_currentMode == "development_quick" && !_quickRouteTriedAlternate)
            {
                // Immediate Cloudflare-internal fallback: flip direct api.trycloudflare.com <-> PrintAway Vercel relay
                _quickRouteTriedAlternate = true;
                _quickViaRelay = !_quickViaRelay;
                delayMs = 1500;
                nextState = TunnelState.RECONNECTING;
                routeNote = _quickViaRelay
                    ? "switching Cloudflare sign-up to PrintAway relay"
                    : "switching Cloudflare sign-up to direct trycloudflare.com";
            }
            else
            {
                if (_currentMode == "development_quick")
                {
                    // Alternate transport protocol (http2 <-> quic) across exponential backoff attempts
                    _quickRouteTriedAlternate = false;
                    _quickViaRelay = !_quickViaRelay;
                    _quickUseQuic = !_quickUseQuic;
                    routeNote = "Cloudflare backoff (" + (_quickUseQuic ? "quic" : "http2") +
                        (_quickViaRelay ? ", relay" : ", direct") + ")";
                }

                delayMs = ComputeBackoffWithJitterMs(_retryCount, 3000, 120000);
                bool netUp = true;
                try { netUp = NetworkInterface.GetIsNetworkAvailable(); } catch { }
                nextState = (!netUp || _retryCount >= 3) ? TunnelState.OFFLINE : TunnelState.RECONNECTING;
            }

            _nextRetryUtc = DateTime.UtcNow.AddMilliseconds(delayMs);
            TransitionStateLocked(nextState);

            string logMsg = string.Format(
                CultureInfo.InvariantCulture,
                "{0} | Reason: {1} | Retry #{2} scheduled in {3:F1}s ({4}).",
                FormatDisplayStatus(nextState),
                failureReason,
                _retryCount,
                delayMs / 1000.0,
                routeNote);
            bool tipRateLimit = isRateLimit && _currentMode == "development_quick" && _rateLimitHits <= 2;

            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (hadUrl) FireCaptured("");
                Log(logMsg);
                if (tipRateLimit)
                {
                    Log("Tip: Add a free Cloudflare Named Tunnel token in Tunnel Config for permanent zero-429 uptime.");
                }
            });

            _retryTimer = new Timer(_ =>
            {
                lock (_lock)
                {
                    if (_disposed || _generation != scheduledGen) return;
                    if (_state == TunnelState.COOLDOWN && DateTime.UtcNow < _cooldownUntilUtc)
                    {
                        int remMs = (int)Math.Max(1000, (_cooldownUntilUtc - DateTime.UtcNow).TotalMilliseconds);
                        _retryTimer.Change(remMs, Timeout.Infinite);
                        return;
                    }
                    BeginConnectLocked(TunnelState.RECONNECTING);
                }
            }, null, delayMs, Timeout.Infinite);
        }

        private void StartBroadcastTimerLocked()
        {
            if (_broadcastTimer != null) return;
            // Fast 2-minute Supabase heartbeat keeps station green; ntfy repinged on URL change or every 12 mins
            _broadcastTimer = new Timer(_ =>
            {
                string url = null;
                lock (_lock)
                {
                    if (!_disposed && (_state == TunnelState.CONNECTED || _state == TunnelState.DEGRADED))
                    {
                        url = _publicUrl;
                    }
                }
                if (IsValidPublicTunnelUrl(url))
                {
                    bool sendNtfy = !string.Equals(_lastNtfyPublishedUrl, url, StringComparison.OrdinalIgnoreCase) ||
                                    (DateTime.UtcNow - _lastNtfyPublishUtc).TotalMinutes >= 12.0;
                    PublishToRegistry(url, sendNtfy);
                }
            }, null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2));
        }

        private void StartWatchdogTimerLocked()
        {
            if (_watchdogTimer != null) return;
            _watchdogTimer = new Timer(_ => RunWatchdogCheck(), null, TimeSpan.FromSeconds(25), TimeSpan.FromSeconds(25));
        }

        public void RunWatchdogCheck()
        {
            int probeGen;
            string probeUrl;
            bool usingService;
            int metricsPort;
            bool publicProbeEverOk;
            Process procRef;

            lock (_lock)
            {
                if (_disposed || _probeInFlight) return;
                if (_state != TunnelState.CONNECTED && _state != TunnelState.DEGRADED) return;
                if (!IsValidPublicTunnelUrl(_publicUrl)) return;

                _probeInFlight = true;
                probeGen = _generation;
                probeUrl = _publicUrl;
                usingService = _usingWindowsService;
                metricsPort = _metricsPort;
                publicProbeEverOk = _publicProbeEverOk;
                procRef = _tunnelProcess;
            }

            try
            {
                if (!ProbeLocalServer()) return;

                if (!usingService && procRef != null)
                {
                    bool exited = false;
                    try { exited = procRef.HasExited; } catch { exited = true; }
                    if (exited)
                    {
                        HandleProcessExited(probeGen, "Watchdog detected terminated cloudflared.exe process");
                        return;
                    }
                }

                string err = null;
                int edgeConnections = 0;
                bool edgeReady = metricsPort > 0 && ProbeCloudflaredReady(metricsPort, out edgeConnections);
                bool publicOk = ProbePublicTunnel(probeUrl, out err, 12000);

                if (publicOk || (!publicProbeEverOk && edgeReady && edgeConnections > 0))
                {
                    UpdateHealthSignals(probeGen, probeUrl, publicOk, edgeConnections);
                    ApplyHealthCheckResult(probeGen, probeUrl, true, null);
                    return;
                }

                // Mark DEGRADED first — do NOT tear down a working tunnel on a single transient blip
                UpdateHealthSignals(probeGen, probeUrl, publicOk, edgeConnections);
                ApplyHealthCheckResult(probeGen, probeUrl, false, err);

                // Short debounce re-check so temporary jitter recovers cleanly
                Thread.Sleep(4000);
                lock (_lock)
                {
                    if (_disposed || _generation != probeGen || !string.Equals(_publicUrl, probeUrl, StringComparison.OrdinalIgnoreCase))
                        return;
                }

                edgeReady = metricsPort > 0 && ProbeCloudflaredReady(metricsPort, out edgeConnections);
                publicOk = ProbePublicTunnel(probeUrl, out err, 12000);
                UpdateHealthSignals(probeGen, probeUrl, publicOk, edgeConnections);

                if (publicOk || (!publicProbeEverOk && edgeReady && edgeConnections > 0))
                {
                    ApplyHealthCheckResult(probeGen, probeUrl, true, null);
                    return;
                }

                string reason = !edgeReady && metricsPort > 0
                    ? "cloudflared edge /ready=503 & public probe failed (" + err + ")"
                    : err;
                ApplyHealthCheckResult(probeGen, probeUrl, false, reason);
            }
            catch { }
            finally
            {
                lock (_lock) { _probeInFlight = false; }
            }
        }

        private void UpdateHealthSignals(int probeGen, string probeUrl, bool publicOk, int edgeConnections)
        {
            lock (_lock)
            {
                if (_disposed || _generation != probeGen) return;
                if (!string.Equals(probeUrl ?? "", _publicUrl ?? "", StringComparison.OrdinalIgnoreCase)) return;
                if (publicOk) _publicProbeEverOk = true;
                _lastEdgeConnections = edgeConnections;
            }
        }

        /// <summary>
        /// Applies a health-check result strictly guarded by (probeGen, probeUrl).
        /// Any stale event from an older generation or previous URL is completely discarded.
        /// Tolerates transient blips (marking DEGRADED) and gives extra tolerance when cloudflared
        /// still holds live edge connections.
        /// </summary>
        public bool ApplyHealthCheckResult(int probeGen, string probeUrl, bool healthy, string failureReason)
        {
            bool shouldClear = false;
            string logMessage = null;

            lock (_lock)
            {
                if (_disposed) return false;
                if (probeGen != _generation) return false;
                if (!string.Equals(probeUrl ?? "", _publicUrl ?? "", StringComparison.OrdinalIgnoreCase)) return false;
                if (_state != TunnelState.CONNECTED && _state != TunnelState.DEGRADED) return false;

                if (healthy)
                {
                    bool wasDegraded = _state == TunnelState.DEGRADED;
                    _consecutiveHealthFailures = 0;
                    _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                    _lastFailureReason = null;
                    if (wasDegraded)
                    {
                        TransitionStateLocked(TunnelState.CONNECTED);
                        logMessage = "Cloudflare Tunnel recovered cleanly without restart (" + probeUrl + ").";
                    }
                    else
                    {
                        FireStateChangedLocked();
                    }
                }
                else
                {
                    _consecutiveHealthFailures++;
                    _lastFailureReason = string.IsNullOrWhiteSpace(failureReason) ? "Health check failed" : failureReason;
                    int failureThreshold = _lastEdgeConnections > 0 ? 4 : 3;

                    if (_consecutiveHealthFailures < failureThreshold)
                    {
                        TransitionStateLocked(TunnelState.DEGRADED);
                        logMessage = string.Format(
                            CultureInfo.InvariantCulture,
                            "Cloudflare health probe warning ({0}/{1}, edgeConns={2}): {3}. Keeping tunnel alive while verifying...",
                            _consecutiveHealthFailures, failureThreshold, _lastEdgeConnections, _lastFailureReason);
                    }
                    else
                    {
                        logMessage = "Cloudflare endpoint confirmed unreachable (" + _lastFailureReason + "). Reconnecting via Cloudflare...";
                        shouldClear = true;
                        ScheduleCloudflareRetryLocked(probeGen, "Health check failed: " + _lastFailureReason, false, 0);
                    }
                }
            }

            if (!string.IsNullOrEmpty(logMessage)) Log(logMessage);
            if (shouldClear) FireCaptured("");
            return true;
        }

        /// <summary>
        /// Deterministic test hooks used by --self-test to verify rate-limit COOLDOWN,
        /// stale health-check rejection, and temporary degradation recovery without mutating production config.
        /// </summary>
        public void InjectStateForSelfTest(TunnelState state, string publicUrl, int? fakePid)
        {
            lock (_lock)
            {
                CancelRetryTimerLocked();
                CancelStartupGuardLocked();
                Interlocked.Increment(ref _generation);
                _publicUrl = publicUrl;
                _processId = fakePid;
                _consecutiveHealthFailures = 0;
                _lastEdgeConnections = 0;
                _lastFailureReason = null;
                _lastStderrError = null;
                _lastStderrErrorGen = 0;
                _retryCount = 0;
                _rateLimitHits = 0;
                _quickViaRelay = false;
                _quickRouteTriedAlternate = false;
                _nextRetryUtc = null;
                _cooldownUntilUtc = DateTime.MinValue;
                if (state == TunnelState.CONNECTED) _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                TransitionStateLocked(state);
            }
        }

        public void SimulateRateLimitForSelfTest(string cloudflareLogLine)
        {
            int gen;
            lock (_lock) { gen = _generation; }
            HandleQuickTunnelOutput(cloudflareLogLine, gen);
        }

        public bool RunManualProbe(out string detail)
        {
            detail = "";
            if (!ProbeLocalServer())
            {
                detail = "Local PrintAway HTTP server (127.0.0.1:" + _localPort + ") is not responding.";
                return false;
            }
            TunnelStatusSnapshot snap = GetStatusSnapshot();
            string url = snap.PublicUrl;
            if (!IsValidPublicTunnelUrl(url))
            {
                detail = "No active public Cloudflare tunnel URL yet. State: " + snap.DisplayStatus + " (" + snap.ModeLabel + ")";
                return false;
            }
            string err;
            if (ProbePublicTunnel(url, out err, 8000))
            {
                lock (_lock)
                {
                    if (string.Equals(_publicUrl, url, StringComparison.OrdinalIgnoreCase))
                    {
                        _publicProbeEverOk = true;
                        _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                        _consecutiveHealthFailures = 0;
                        _lastFailureReason = null;
                        if (_state == TunnelState.DEGRADED) TransitionStateLocked(TunnelState.CONNECTED);
                    }
                }
                detail = "Tunnel Healthy (" + snap.ModeLabel + ") -> " + url;
                return true;
            }
            int edgeConnections;
            int metricsPort;
            lock (_lock) { metricsPort = _metricsPort; }
            if (metricsPort > 0 && ProbeCloudflaredReady(metricsPort, out edgeConnections) && edgeConnections > 0)
            {
                lock (_lock)
                {
                    if (string.Equals(_publicUrl, url, StringComparison.OrdinalIgnoreCase))
                    {
                        _lastEdgeConnections = edgeConnections;
                        _lastSuccessfulHealthCheckUtc = DateTime.UtcNow;
                        if (_state == TunnelState.DEGRADED) TransitionStateLocked(TunnelState.CONNECTED);
                    }
                }
                detail = "Cloudflare tunnel connected (" + edgeConnections.ToString(CultureInfo.InvariantCulture) +
                         " edge connections) -> " + url + "\n\nThis PC could not open the link directly (" + err +
                         "). Some shop networks block *.trycloudflare.com locally; test the customer QR from a phone on mobile data.";
                return true;
            }
            detail = "Public probe failed for " + url + ": " + err;
            return false;
        }

        private static int FindFreeLocalPort()
        {
            var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try { return ((IPEndPoint)listener.LocalEndpoint).Port; }
            finally { listener.Stop(); }
        }

        public static bool TryDetectRunningCloudflaredService(out int? servicePid)
        {
            servicePid = null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "sc.exe",
                    Arguments = "queryex cloudflared",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.WaitForExit(3000);
                    if (p.ExitCode == 0 && output.IndexOf("RUNNING", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var m = ServicePidRegex.Match(output);
                        int pidVal;
                        if (m.Success && int.TryParse(m.Groups[1].Value, out pidVal) && pidVal > 0)
                        {
                            servicePid = pidVal;
                        }
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        public bool InstallCloudflareWindowsService(string token, out string message)
        {
            message = null;
            string cleanToken = (token ?? "").Trim();
            if (string.IsNullOrWhiteSpace(cleanToken))
            {
                message = "A Cloudflare Named Tunnel token is required to install the Windows service.";
                return false;
            }
            string exePath = EnsureCloudflared();
            if (string.IsNullOrEmpty(exePath))
            {
                message = "cloudflared.exe is not available.";
                return false;
            }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = "service install " + cleanToken,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    p.WaitForExit(15000);
                    if (p.ExitCode == 0)
                    {
                        message = "Cloudflare Windows Service installed successfully.";
                        return true;
                    }
                    message = string.IsNullOrWhiteSpace(stderr) ? stdout : stderr;
                    return false;
                }
            }
            catch (Exception ex)
            {
                message = "Service install requires Administrator privileges: " + ex.Message;
                return false;
            }
        }

        private string EnsureCloudflared()
        {
            string binDir = Path.Combine(_rootDir, "bin");
            if (!Directory.Exists(binDir)) Directory.CreateDirectory(binDir);

            string exePath = Path.Combine(binDir, "cloudflared.exe");
            if (File.Exists(exePath)) return exePath;

            string altExe = Path.Combine(_rootDir, "cloudflared.exe");
            if (File.Exists(altExe)) return altExe;

            Log("Cloudflared binary missing. Downloading official Cloudflare Tunnel engine...");
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "PrintAway-CloudflareSupervisor");
                    client.DownloadFile("https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe", exePath);
                }
                Log("Downloaded cloudflared.exe successfully.");
                return File.Exists(exePath) ? exePath : null;
            }
            catch (Exception ex)
            {
                Log("Warning: Could not download cloudflared.exe: " + ex.Message);
                return null;
            }
        }

        private static bool ProbeCloudflaredReady(int metricsPort, out int readyConnections)
        {
            readyConnections = 0;
            if (metricsPort <= 0) return false;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + metricsPort.ToString(CultureInfo.InvariantCulture) + "/ready");
                req.Timeout = 3000;
                req.ReadWriteTimeout = 3000;
                req.Proxy = null;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    Match m = ReadyConnectionsRegex.Match(sr.ReadToEnd());
                    if (m.Success) int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out readyConnections);
                    return (int)resp.StatusCode == 200 && readyConnections > 0;
                }
            }
            catch
            {
                return false;
            }
        }

        private bool ProbeLocalServer()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/api/health", _localPort));
                req.Method = "GET";
                req.Timeout = 3000;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    return (int)resp.StatusCode == 200;
                }
            }
            catch
            {
                return false;
            }
        }

        private void WaitForCloudflareDnsReady(string baseUrl, int gen, int maxWaitMs)
        {
            Uri uri;
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out uri) || string.IsNullOrEmpty(uri.Host)) return;
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(maxWaitMs);
            while (DateTime.UtcNow < deadline)
            {
                lock (_lock)
                {
                    if (_disposed || _generation != gen) return;
                }
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://cloudflare-dns.com/dns-query?name=" + Uri.EscapeDataString(uri.Host) + "&type=A");
                    req.Method = "GET";
                    req.Accept = "application/dns-json";
                    req.Timeout = 3500;
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        string json = sr.ReadToEnd();
                        if (json.IndexOf("\"Status\":0", StringComparison.OrdinalIgnoreCase) >= 0 &&
                            json.IndexOf("\"Answer\"", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            Thread.Sleep(1500);
                            return;
                        }
                    }
                }
                catch { return; }
                Thread.Sleep(1500);
            }
        }

        private bool ProbePublicTunnel(string baseUrl, out string error, int timeoutMs)
        {
            error = null;
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                string endpoint = HasPublishableIdentity ? "/api/shop/status" : "/api/health";
                var req = (HttpWebRequest)WebRequest.Create(baseUrl.TrimEnd('/') + endpoint);
                req.Method = "GET";
                req.AllowAutoRedirect = false;
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "PrintAway-CloudflareWatchdog/2.0";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    if (resp.StatusCode != HttpStatusCode.OK ||
                        string.IsNullOrEmpty(resp.ContentType) ||
                        !resp.ContentType.StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
                    {
                        error = "HTTP " + (int)resp.StatusCode + " did not return JSON";
                        return false;
                    }
                    var body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    if (HasPublishableIdentity)
                    {
                        object actualShopId;
                        if (body != null && body.TryGetValue("shopId", out actualShopId) &&
                            string.Equals(Convert.ToString(actualShopId), _shopId, StringComparison.OrdinalIgnoreCase))
                            return true;
                        error = "public route returned a different shop ID";
                        return false;
                    }
                    object okVal;
                    if (body != null && body.TryGetValue("ok", out okVal) && okVal is bool && (bool)okVal)
                        return true;
                    error = "public /api/health returned unexpected response";
                    return false;
                }
            }
            catch (WebException wex)
            {
                if (wex.Response is HttpWebResponse)
                {
                    error = "HTTP " + (int)((HttpWebResponse)wex.Response).StatusCode;
                }
                else
                {
                    error = wex.Message;
                }
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private void TransitionStateLocked(TunnelState newState)
        {
            _state = newState;
            FireStateChangedLocked();
        }

        private void FireStateChangedLocked()
        {
            var h = OnStateChanged;
            if (h == null) return;
            var snap = new TunnelStatusSnapshot
            {
                State = _state,
                StateName = _state.ToString(),
                DisplayStatus = FormatDisplayStatus(_state),
                Mode = _currentMode,
                ModeLabel = _modeLabel,
                ProcessId = _processId,
                PublicUrl = _publicUrl,
                IsOnline = (_state == TunnelState.CONNECTED || _state == TunnelState.DEGRADED) && IsValidPublicTunnelUrl(_publicUrl),
                LastSuccessfulHealthCheckUtc = _lastSuccessfulHealthCheckUtc,
                LastFailureReason = _lastFailureReason,
                RetryCount = _retryCount,
                NextRetryUtc = _nextRetryUtc,
                Generation = _generation,
                ViaRelay = _quickViaRelay,
                EdgeConnections = _lastEdgeConnections
            };
            ThreadPool.QueueUserWorkItem(_ => { try { h(snap); } catch { } });
        }

        private void FireCaptured(string url)
        {
            Action<string> handler = OnTunnelUrlCaptured;
            if (handler != null)
            {
                try { handler(url); } catch { }
            }
        }

        private void Log(string message)
        {
            AppendTunnelLog("[CF-Supervisor] " + message);
            Action<string> handler = OnStatusMessage;
            if (handler != null)
            {
                try { handler(message); } catch { }
            }
        }

        private void AppendTunnelLog(string line)
        {
            try
            {
                string dataDir = Path.Combine(_rootDir, "data");
                if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);
                string logFile = Path.Combine(dataDir, "tunnel.log");
                if (File.Exists(logFile) && new FileInfo(logFile).Length > 2 * 1024 * 1024)
                {
                    File.WriteAllText(logFile, "");
                }
                File.AppendAllText(logFile, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + " " + line + Environment.NewLine, Encoding.UTF8);
            }
            catch { }
        }

        private void PublishToRegistry(string url, bool sendNtfy)
        {
            lock (_publishLock)
            {
                string shopId, topic, shopName;
                lock (_lock)
                {
                    if (url != _publicUrl || !HasPublishableIdentity) return;
                    shopId = _shopId;
                    shopName = _shopName;
                    topic = _registryTopic;
                }
                PublishVerifiedUrl(url, sendNtfy, shopId, shopName, topic);
            }
        }

        private void PublishVerifiedUrl(string cleanUrl, bool sendNtfy, string shopId, string shopName, string topic)
        {
            if (sendNtfy)
            {
                try
                {
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
                    string target = "https://ntfy.sh/" + topic;
                    var req = (HttpWebRequest)WebRequest.Create(target);
                    req.Method = "POST";
                    req.ContentType = "text/plain";
                    req.Timeout = 8000;
                    byte[] bytes = Encoding.UTF8.GetBytes(cleanUrl);
                    req.ContentLength = bytes.Length;
                    using (var s = req.GetRequestStream())
                    {
                        s.Write(bytes, 0, bytes.Length);
                    }
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        _lastNtfyPublishedUrl = cleanUrl;
                        _lastNtfyPublishUtc = DateTime.UtcNow;
                        AppendTunnelLog(string.Format(CultureInfo.InvariantCulture, "[Registry] ntfy.sh ({0}) -> HTTP {1}", topic, (int)resp.StatusCode));
                    }
                }
                catch (Exception ex)
                {
                    AppendTunnelLog("[Registry] ntfy.sh warning: " + ex.Message);
                }
            }

            try
            {
                string sbUrl = PrintAway.SaaS.ControlPlane.Url;
                string sbKey = PrintAway.SaaS.ControlPlane.Key;
                string now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

                string patchTarget = string.Format(CultureInfo.InvariantCulture, "{0}/rest/v1/shops?shop_id=eq.{1}", sbUrl, Uri.EscapeDataString(shopId));
                var req = (HttpWebRequest)WebRequest.Create(patchTarget);
                req.Method = "PATCH";
                req.Headers.Add("apikey", sbKey);
                req.Headers.Add("Authorization", "Bearer " + sbKey);
                req.Headers.Add("Prefer", "return=representation");
                req.ContentType = "application/json";
                req.Timeout = 6000;

                string patchJson = new JavaScriptSerializer().Serialize(new Dictionary<string, object>
                {
                    { "live_tunnel_url", cleanUrl },
                    { "last_heartbeat_utc", now }
                });
                byte[] patchBytes = Encoding.UTF8.GetBytes(patchJson);
                req.ContentLength = patchBytes.Length;
                using (var s = req.GetRequestStream()) { s.Write(patchBytes, 0, patchBytes.Length); }

                string patchRespBody = "";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    patchRespBody = sr.ReadToEnd();
                }

                bool canRegister = !string.IsNullOrWhiteSpace(_ownerName) && !string.IsNullOrWhiteSpace(_ownerPhone) &&
                                   PrintAway.Config.StationConfig.IsValidUpiVpa(_upiVpa);
                if ((string.IsNullOrWhiteSpace(patchRespBody) || patchRespBody.Trim() == "[]") && !canRegister)
                {
                    AppendTunnelLog("[Supabase] Shop row missing and owner profile incomplete; open 'Shop & Password' to complete registration.");
                }
                else if (string.IsNullOrWhiteSpace(patchRespBody) || patchRespBody.Trim() == "[]")
                {
                    string postTarget = sbUrl + "/rest/v1/shops";
                    var postReq = (HttpWebRequest)WebRequest.Create(postTarget);
                    postReq.Method = "POST";
                    postReq.Headers.Add("apikey", sbKey);
                    postReq.Headers.Add("Authorization", "Bearer " + sbKey);
                    postReq.Headers.Add("Prefer", "return=minimal");
                    postReq.ContentType = "application/json";
                    postReq.Timeout = 6000;

                    var postDict = new Dictionary<string, object>
                    {
                        { "shop_id", shopId },
                        { "shop_name", shopName ?? shopId },
                        { "owner_name", _ownerName },
                        { "owner_phone", _ownerPhone },
                        { "upi_vpa", _upiVpa },
                        { "live_tunnel_url", cleanUrl },
                        { "last_heartbeat_utc", now }
                    };
                    byte[] postBytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(postDict));
                    postReq.ContentLength = postBytes.Length;
                    using (var s = postReq.GetRequestStream()) { s.Write(postBytes, 0, postBytes.Length); }
                    using (var postResp = (HttpWebResponse)postReq.GetResponse()) { }
                }
            }
            catch (Exception ex)
            {
                AppendTunnelLog("[Supabase] Heartbeat warning: " + ex.Message);
            }
        }

        private void RecordOwnedProcess(Process process)
        {
            try
            {
                string dataDir = Path.Combine(_rootDir, "data");
                if (!Directory.Exists(dataDir)) Directory.CreateDirectory(dataDir);
                string pidFile = Path.Combine(dataDir, "tunnel.pids");
                string entry = string.Format(CultureInfo.InvariantCulture, "{0} {1}{2}", process.Id, process.StartTime.ToUniversalTime().Ticks, Environment.NewLine);
                File.AppendAllText(pidFile, entry, Encoding.UTF8);
            }
            catch { }
        }

        private void StopOwnedProcessOnlyLocked()
        {
            if (_usingWindowsService)
            {
                _tunnelProcess = null;
                return;
            }
            var proc = _tunnelProcess;
            _tunnelProcess = null;
            if (proc != null)
            {
                try { proc.EnableRaisingEvents = false; } catch { }
                try
                {
                    if (!proc.HasExited)
                    {
                        proc.Kill();
                        proc.WaitForExit(1500);
                    }
                }
                catch { }
                finally
                {
                    try { proc.Dispose(); } catch { }
                }
            }
        }

        private void KillOrphanCloudflaredProcesses()
        {
            int? svcPid;
            TryDetectRunningCloudflaredService(out svcPid);

            try
            {
                string pidFile = Path.Combine(_rootDir, "data", "tunnel.pids");
                if (File.Exists(pidFile))
                {
                    string[] lines = File.ReadAllLines(pidFile);
                    File.Delete(pidFile);
                    foreach (string line in lines)
                    {
                        string[] entry = line.Split(' ');
                        int pid;
                        long ticks;
                        if (entry.Length == 2 && int.TryParse(entry[0], out pid) && long.TryParse(entry[1], out ticks))
                        {
                            if (svcPid.HasValue && pid == svcPid.Value) continue;
                            try
                            {
                                using (var proc = Process.GetProcessById(pid))
                                {
                                    string pname = proc.ProcessName.ToLowerInvariant();
                                    if (pname == "cloudflared" && proc.StartTime.ToUniversalTime().Ticks == ticks)
                                        proc.Kill();
                                }
                            }
                            catch { }
                        }
                    }
                }
            }
            catch { }

            try
            {
                foreach (var p in Process.GetProcessesByName("cloudflared"))
                {
                    try
                    {
                        if (svcPid.HasValue && p.Id == svcPid.Value) continue;
                        p.Kill();
                    }
                    catch { }
                    finally
                    {
                        try { p.Dispose(); } catch { }
                    }
                }
            }
            catch { }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
            }
            Stop();
            try
            {
                if (_eventsHooked)
                {
                    SystemEvents.PowerModeChanged -= OnPowerModeChanged;
                    NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
                }
            }
            catch { }
        }
    }
}
