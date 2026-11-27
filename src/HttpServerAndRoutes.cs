using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using PrintAway.Engine;
using PrintAway.SaaS;
using PrintAway.Storage;
using PrintAway.Worker;

namespace PrintAway.Web
{
    public sealed class PrintAwayHttpServer : IDisposable
    {
        private readonly HttpListener _listener;
        private readonly PrintAwayRepository _repo;
        private readonly LocalPrintWorker _worker;
        private readonly string _webRoot;
        private readonly int _port;
        private readonly SupabaseSyncClient _supabaseSync;
        private readonly bool _allowExternalTunnelRegistration;
        private readonly PrintAway.Tunnel.TunnelManager _tunnel;
        private readonly JavaScriptSerializer _json;
        private readonly ConcurrentDictionary<string, List<long>> _rateLimitBuckets;
        private readonly ConcurrentDictionary<string, object> _kioskOrderLocks = new ConcurrentDictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private volatile bool _running;
        private Thread _acceptThread;
        private DateTime _startedAtUtc = DateTime.UtcNow;

        public PrintAwayHttpServer(int port, PrintAwayRepository repo, LocalPrintWorker worker, string webRoot)
            : this(port, repo, worker, webRoot, null)
        {
        }

        public PrintAwayHttpServer(int port, PrintAwayRepository repo, LocalPrintWorker worker, string webRoot, SupabaseSyncClient supabaseSync, bool allowExternalTunnelRegistration = true, PrintAway.Tunnel.TunnelManager tunnel = null)
        {
            _port = port;
            _repo = repo;
            _worker = worker;
            _webRoot = webRoot;
            _supabaseSync = supabaseSync;
            _allowExternalTunnelRegistration = allowExternalTunnelRegistration;
            _tunnel = tunnel;
            _json = new JavaScriptSerializer { MaxJsonLength = 30 * 1024 * 1024 };
            _rateLimitBuckets = new ConcurrentDictionary<string, List<long>>();

            _listener = new HttpListener();
            // Bound strictly to 127.0.0.1 per PRD §8
            _listener.Prefixes.Add(string.Format(CultureInfo.InvariantCulture, "http://127.0.0.1:{0}/", port));
        }

        public int Port { get { return _port; } }
        public event Action<string> OnTunnelUrlRegistered;

        public void Start()
        {
            if (_running) return;
            try
            {
                ServicePointManager.DefaultConnectionLimit = 64;
                int minWorker, minIo;
                ThreadPool.GetMinThreads(out minWorker, out minIo);
                ThreadPool.SetMinThreads(Math.Max(minWorker, 32), Math.Max(minIo, 32));
            }
            catch { }
            _startedAtUtc = DateTime.UtcNow;
            _listener.Start();
            _running = true;
            _acceptThread = new Thread(AcceptLoop)
            {
                IsBackground = true,
                Name = "PrintAway-HttpServer"
            };
            _acceptThread.Start();
        }

        private void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    HttpListenerContext ctx = _listener.GetContext();
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try
                        {
                            HandleContext(ctx);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine("[HttpServer] Unhandled request exception: " + ex.Message);
                            try { ctx.Response.Abort(); } catch { }
                        }
                    });
                }
                catch (HttpListenerException)
                {
                    if (!_running) break;
                }
                catch
                {
                }
            }
        }

        private bool CheckRateLimit(string bucketKey, int maxRequestsPerMinute)
        {
            long nowTicks = DateTime.UtcNow.Ticks;
            long windowStart = nowTicks - TimeSpan.FromMinutes(1).Ticks;
            var list = _rateLimitBuckets.GetOrAdd(bucketKey, _ => new List<long>());
            lock (list)
            {
                list.RemoveAll(t => t < windowStart);
                if (list.Count >= maxRequestsPerMinute)
                    return false;
                list.Add(nowTicks);
                return true;
            }
        }

        private void HandleContext(HttpListenerContext ctx)
        {
            HttpListenerRequest req = ctx.Request;
            HttpListenerResponse res = ctx.Response;

            // Security & CORS Headers
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.Headers["X-Frame-Options"] = "SAMEORIGIN";
            res.Headers["Referrer-Policy"] = "no-referrer";
            res.KeepAlive = true;
            res.Headers["Access-Control-Allow-Origin"] = "*";
            res.Headers["Access-Control-Allow-Methods"] = "GET, POST, OPTIONS, PUT, PATCH, DELETE";
            string reqCorsHeaders = req.Headers["Access-Control-Request-Headers"];
            res.Headers["Access-Control-Allow-Headers"] = !string.IsNullOrWhiteSpace(reqCorsHeaders)
                ? reqCorsHeaders
                : "Content-Type, X-Admin-Session, X-CSRF-Token, X-Worker-Token, X-File-Name, X-PrintAway-Signature, Authorization, X-Pinggy-No-Screen, X-Upload-Id, X-Chunk-Index, X-Total-Chunks, X-Idempotency-Key";
            if (!string.IsNullOrEmpty(req.Headers["Access-Control-Request-Private-Network"]))
            {
                res.Headers["Access-Control-Allow-Private-Network"] = "true";
            }
            res.Headers["Access-Control-Max-Age"] = "86400";

            string path = (req.Url.AbsolutePath ?? "/").TrimEnd('/');
            if (path.Length == 0) path = "/";
            string method = req.HttpMethod.ToUpperInvariant();

            bool isStaticAsset = (path.StartsWith("/assets/") || path.StartsWith("/models/") || path.StartsWith("/onnx/") || path.StartsWith("/mediapipe/") || path.StartsWith("/sounds/") || path.StartsWith("/icons/") || path.EndsWith(".wasm") || path.EndsWith(".onnx") || path.EndsWith(".tflite") || path.EndsWith(".task") || path.EndsWith(".png") || path.EndsWith(".webp") || path.EndsWith(".jpg") || path.EndsWith(".svg") || path.EndsWith(".js") || path.EndsWith(".css"));
            res.Headers["Cache-Control"] = isStaticAsset ? "public, max-age=86400" : "no-store, no-cache, must-revalidate";

            // Handle CORS preflight requests
            if (method == "OPTIONS")
            {
                res.StatusCode = 204;
                res.ContentLength64 = 0;
                res.OutputStream.Close();
                return;
            }

            try
            {
                // Ultra-fast lock-free health probe for tunnel watchdog & load resilience
                if ((method == "GET" || method == "HEAD") && path == "/api/health")
                {
                    if (method == "HEAD")
                    {
                        res.StatusCode = 200;
                        res.ContentType = "application/json; charset=utf-8";
                        res.ContentLength64 = 0;
                        res.OutputStream.Close();
                        return;
                    }
                    long uptimeSec = (long)Math.Max(0, (DateTime.UtcNow - _startedAtUtc).TotalSeconds);
                    var healthPayload = new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "port", _port },
                        { "uptimeSeconds", uptimeSec },
                        { "liveTunnelUrl", _repo.GetLiveTunnelUrl() ?? "" },
                        { "ts", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) }
                    };
                    AppendTunnelSnapshotFields(healthPayload);
                    WriteJson(res, 200, healthPayload);
                    return;
                }

                // Static UI routes (Kiosk & Desktop Cockpit mounted on PrintAway C# Engine)
                if (method == "GET" && (path == "/" || path == "/index.html" || path == "/kiosk" || path == "/kiosk.html" || path == "/demo-station" || path == "/local-station" || path.StartsWith("/print/") || path.StartsWith("/track/")))
                {
                    ServeStaticHtml(res, File.Exists(Path.Combine(_webRoot, "kiosk.html")) ? "kiosk.html" : "index.html");
                    return;
                }
                if (method == "GET" && (path == "/admin" || path == "/admin.html" || path == "/desktop" || path == "/desktop.html"))
                {
                    ServeStaticHtml(res, File.Exists(Path.Combine(_webRoot, "desktop.html")) ? "desktop.html" : "admin.html");
                    return;
                }
                if (method == "GET" && (path == "/classic" || path == "/classic-index.html"))
                {
                    ServeStaticHtml(res, "classic-index.html");
                    return;
                }
                if (method == "GET" && (path == "/classic-admin" || path == "/classic-admin.html"))
                {
                    ServeStaticHtml(res, "classic-admin.html");
                    return;
                }
                if (method == "GET" && (path == "/superadmin" || path == "/superadmin.html"))
                {
                    ServeStaticHtml(res, "superadmin.html");
                    return;
                }
                if (method == "GET" && (path == "/pricing" || path == "/pricing.html"))
                {
                    ServeStaticHtml(res, "pricing.html");
                    return;
                }
                if (method == "GET" && !path.StartsWith("/api/") && !path.StartsWith("/files/") && !path.StartsWith("/vendor/") && !path.StartsWith("/customer/") && (path.StartsWith("/assets/") || path.StartsWith("/models/") || path.StartsWith("/onnx/") || path.StartsWith("/mediapipe/") || path.StartsWith("/sounds/") || path.StartsWith("/icons/") || path.StartsWith("/downloads/") || path.StartsWith("/qpdf/") || path.StartsWith("/wasm/") || path.StartsWith("/pdfjs/") || path == "/manifest.json" || path == "/sw.js" || path == "/firebase-messaging-sw.js" || path == "/qpdf.wasm" || path == "/pdf.worker.min.mjs" || path.StartsWith("/favicon") || path.EndsWith(".webp") || path.EndsWith(".png") || path.EndsWith(".jpg") || path.EndsWith(".jpeg") || path.EndsWith(".svg") || path.EndsWith(".ico") || path.EndsWith(".mp3") || path.EndsWith(".wav") || path.EndsWith(".onnx") || path.EndsWith(".tflite") || path.EndsWith(".task") || path.EndsWith(".wasm") || path.EndsWith(".mjs")))
                {
                    ServeStaticAsset(res, path);
                    return;
                }

                // Public Custom Shop Profile Image (serves uploaded shop logo, or official PrintAway mascot if unset)
                if ((method == "GET" || method == "HEAD") && (path == "/api/shop/profile-image" || path == "/shop/profile-image"))
                {
                    string imgMime, imgVer;
                    byte[] imgBytes = _repo.GetShopProfileImageBytes(out imgMime, out imgVer);
                    if (imgBytes == null || imgBytes.Length == 0)
                    {
                        string fallbackLogo = Path.Combine(_webRoot, "assets", "logo.png");
                        if (!File.Exists(fallbackLogo))
                        {
                            WriteError(res, 404, "IMAGE_NOT_FOUND", "Shop profile image not found.");
                            return;
                        }
                        imgBytes = File.ReadAllBytes(fallbackLogo);
                        imgMime = "image/png";
                        imgVer = "default";
                    }
                    res.Headers["Cache-Control"] = "public, max-age=300";
                    res.Headers["ETag"] = "\"shop-profile-" + (imgVer ?? "1") + "\"";
                    if (method == "HEAD")
                    {
                        res.StatusCode = 200;
                        res.ContentType = imgMime;
                        res.ContentLength64 = imgBytes.Length;
                        res.OutputStream.Close();
                        return;
                    }
                    WriteBytes(res, 200, imgMime, imgBytes);
                    return;
                }

                if ((method == "POST" || method == "PATCH" || method == "PUT" || method == "DELETE") && path == "/api/admin/shop/profile-image")
                {
                    if (method == "DELETE")
                    {
                        _repo.ClearShopProfileImage();
                    }
                    else
                    {
                        string imgErr;
                        if (!HandleShopProfileImageUploadRequest(req, res, out imgErr))
                        {
                            WriteError(res, 400, "INVALID_PROFILE_IMAGE", imgErr ?? "Could not save profile image.");
                            return;
                        }
                    }
                    WriteJson(res, 200, new Dictionary<string, object>
                    {
                        { "ok", true },
                        { "profile_image", BuildShopProfileImageUrl(req, false) }
                    });
                    return;
                }

                // Kiosk & Desktop Cockpit API Bridge (/vendor/*, /api/vendor/*, /customer/*, /api/customer/*, /masters/*, /api/bridge/*, /users/*, /api/files/*, /files/*, /api/api/*)
                if (path.StartsWith("/vendor/") || path.StartsWith("/api/vendor/") || path.StartsWith("/customer/") || path.StartsWith("/api/customer/") || path.StartsWith("/masters/") || path.StartsWith("/api/masters/") || path.StartsWith("/api/bridge/") || path.StartsWith("/users/") || path.StartsWith("/api/users/") || path == "/api/sample-pdf" || path.StartsWith("/api/files/") || path.StartsWith("/files/") || path.StartsWith("/api/api/"))
                {
                    if (HandleKioskDesktopBridgeRoutes(req, res, method, path))
                    {
                        return;
                    }
                }

                // SaaS Quota Telemetry Status
                if (method == "GET" && path == "/api/saas/quota")
                {
                    string targetShop = req.QueryString["shop"];
                    bool forceRefresh = req.QueryString["refresh"] == "1";

                    if (string.IsNullOrWhiteSpace(targetShop))
                    {
                        try
                        {
                            var shopInfo = _repo.GetShopAndAvailabilityStatus();
                            if (shopInfo.ContainsKey("shopId") && shopInfo["shopId"] != null)
                            {
                                targetShop = Convert.ToString(shopInfo["shopId"]);
                            }
                        }
                        catch { }
                    }
                    if (string.IsNullOrWhiteSpace(targetShop))
                    {
                        WriteError(res, 400, "SHOP_REQUIRED", "A shop query parameter is required.");
                        return;
                    }

                    if (_supabaseSync != null)
                    {
                        var q = forceRefresh ? _supabaseSync.RefreshQuotaForShop(targetShop) : _supabaseSync.GetQuotaForShop(targetShop);
                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "shopId", q.ShopId },
                            { "tier", q.Tier },
                            { "status", q.Status },
                            { "dailyQuota", q.DailyQuota },
                            { "pagesPrintedToday", q.PagesPrintedToday },
                            { "remainingPagesToday", q.RemainingPagesToday },
                            { "isQuotaExceeded", q.IsQuotaExceeded },
                            { "isHardBlocked", q.IsHardBlocked },
                            { "remotePaused", q.RemotePaused },
                            { "lastSyncUtc", q.LastSyncUtc }
                        });
                    }
                    else
                    {
                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "shopId", targetShop },
                            { "tier", "free" },
                            { "status", "active" },
                            { "dailyQuota", 10 },
                            { "pagesPrintedToday", 0 },
                            { "remainingPagesToday", 10 },
                            { "isQuotaExceeded", false },
                            { "isHardBlocked", false }
                        });
                    }
                    return;
                }

                // Super-Admin Fleet Proxy (Bypasses browser CORS & secret key restrictions securely on backend)
                if (method == "GET" && path == "/api/saas/superadmin/fleet")
                {
                    if (_supabaseSync == null || !_supabaseSync.IsConfigured)
                    {
                        WriteError(res, 503, "SUPABASE_NOT_CONFIGURED", "Supabase SaaS control plane is not configured in .env.");
                        return;
                    }

                    try
                    {
                        string todayStr = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                        string shopsJson = _supabaseSync.GetFleetShopsJson();
                        string telemJson = _supabaseSync.GetDailyTelemetryJson(todayStr);

                        var shopsList = _json.Deserialize<List<Dictionary<string, object>>>(shopsJson) ?? new List<Dictionary<string, object>>();
                        var telemList = _json.Deserialize<List<Dictionary<string, object>>>(telemJson) ?? new List<Dictionary<string, object>>();

                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "shops", shopsList },
                            { "telemetry", telemList },
                            { "today", todayStr }
                        });
                    }
                    catch (Exception ex)
                    {
                        WriteError(res, 500, "FLEET_SYNC_ERROR", ex.Message);
                    }
                    return;
                }

                if (method == "PATCH" && path.StartsWith("/api/saas/superadmin/shops"))
                {
                    if (_supabaseSync == null || !_supabaseSync.IsConfigured)
                    {
                        WriteError(res, 503, "SUPABASE_NOT_CONFIGURED", "Supabase SaaS control plane is not configured.");
                        return;
                    }

                    string targetShopId = req.QueryString["shopId"] ?? "";
                    if (string.IsNullOrEmpty(targetShopId))
                    {
                        WriteError(res, 400, "MISSING_SHOP_ID", "shopId query parameter is required.");
                        return;
                    }

                    try
                    {
                        string bodyJson;
                        using (var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8))
                        {
                            bodyJson = reader.ReadToEnd();
                        }
                        string resp = _supabaseSync.UpdateShop(targetShopId, bodyJson);
                        WriteJson(res, 200, new Dictionary<string, object> { { "success", true } });
                    }
                    catch (Exception ex)
                    {
                        WriteError(res, 500, "UPDATE_SHOP_ERROR", ex.Message);
                    }
                    return;
                }

                if (method == "POST" && path == "/api/saas/superadmin/shops")
                {
                    if (_supabaseSync == null || !_supabaseSync.IsConfigured)
                    {
                        WriteError(res, 503, "SUPABASE_NOT_CONFIGURED", "Supabase SaaS control plane is not configured.");
                        return;
                    }

                    try
                    {
                        string bodyJson;
                        using (var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8))
                        {
                            bodyJson = reader.ReadToEnd();
                        }
                        string resp = _supabaseSync.CreateShop(bodyJson);
                        WriteJson(res, 201, new Dictionary<string, object> { { "success", true } });
                    }
                    catch (Exception ex)
                    {
                        WriteError(res, 500, "CREATE_SHOP_ERROR", ex.Message);
                    }
                    return;
                }

                if (method == "DELETE" && path.StartsWith("/api/saas/superadmin/shops"))
                {
                    if (_supabaseSync == null || !_supabaseSync.IsConfigured)
                    {
                        WriteError(res, 503, "SUPABASE_NOT_CONFIGURED", "Supabase SaaS control plane is not configured.");
                        return;
                    }

                    string targetShopId = req.QueryString["shopId"] ?? "";
                    if (string.IsNullOrEmpty(targetShopId))
                    {
                        WriteError(res, 400, "MISSING_SHOP_ID", "shopId query parameter is required.");
                        return;
                    }

                    try
                    {
                        _supabaseSync.DeleteShop(targetShopId);
                        WriteJson(res, 200, new Dictionary<string, object> { { "success", true }, { "deletedShopId", targetShopId } });
                    }
                    catch (Exception ex)
                    {
                        WriteError(res, 500, "DELETE_SHOP_ERROR", ex.Message);
                    }
                    return;
                }

                // SaaS Upgrade: Create Razorpay Order (POST /api/saas/upgrade/create-order)
                if (method == "POST" && path == "/api/saas/upgrade/create-order")
                {
                    var body = ReadJsonBody(req);
                    string tier = GetString(body, "tier", "pro_annual");
                    long amountPaise = (tier == "pro_monthly") ? 24900 : 178800; // ₹249/mo or ₹1,788/yr
                    string rzpErr;
                    string receipt = "saas_" + tier + "_" + DateTime.UtcNow.Ticks;
                    string orderId = _repo.CreateRazorpayOrder(receipt, amountPaise, out rzpErr);
                    if (string.IsNullOrEmpty(orderId))
                    {
                        WriteError(res, 500, "RAZORPAY_ORDER_FAILED", rzpErr ?? "Failed to create Razorpay upgrade order.");
                        return;
                    }

                    var orderResp = new Dictionary<string, object>
                    {
                        { "razorpayOrderId", orderId },
                        { "razorpayKeyId", _repo.RazorpayKeyId },
                        { "amountPaise", amountPaise },
                        { "currency", "INR" },
                        { "tier", tier }
                    };
                    WriteJson(res, 200, orderResp);
                    return;
                }

                // SaaS Upgrade: Verify Razorpay Payment Callback (POST /api/saas/upgrade/verify)
                if (method == "POST" && path == "/api/saas/upgrade/verify")
                {
                    var body = ReadJsonBody(req);
                    string tier = GetString(body, "tier", "pro_annual");
                    string razorpayOrderId = GetString(body, "razorpayOrderId", "");
                    string razorpayPaymentId = GetString(body, "razorpayPaymentId", "");
                    string razorpaySignature = GetString(body, "razorpaySignature", "");

                    if (string.IsNullOrWhiteSpace(razorpayOrderId) ||
                        string.IsNullOrWhiteSpace(razorpayPaymentId) ||
                        string.IsNullOrWhiteSpace(razorpaySignature))
                    {
                        WriteError(res, 400, "MISSING_RAZORPAY_FIELDS", "razorpayOrderId, razorpayPaymentId, and razorpaySignature are required.");
                        return;
                    }

                    bool validSig = _repo.VerifyRazorpayClientSignature(razorpayOrderId, razorpayPaymentId, razorpaySignature);
                    if (!validSig)
                    {
                        WriteError(res, 400, "INVALID_RAZORPAY_SIGNATURE", "Razorpay HMAC-SHA256 signature verification failed.");
                        return;
                    }

                    double amountInr = (tier == "pro_monthly") ? 249.0 : 1788.0;
                    string currentShopId = "pilot";
                    try
                    {
                        var shopInfo = _repo.GetShopAndAvailabilityStatus();
                        if (shopInfo.ContainsKey("shopId") && shopInfo["shopId"] != null)
                        {
                            currentShopId = Convert.ToString(shopInfo["shopId"]);
                        }
                    }
                    catch { }

                    if (_supabaseSync != null && _supabaseSync.IsConfigured)
                    {
                        _supabaseSync.RecordSubscription(currentShopId, tier, amountInr, razorpayPaymentId);
                    }

                    WriteJson(res, 200, new Dictionary<string, object>
                    {
                        { "status", "success" },
                        { "tier", tier },
                        { "paymentId", razorpayPaymentId },
                        { "message", "Shop successfully upgraded to PrintAway Pro Unlimited!" }
                    });
                    return;
                }

                // Public Shop & Availability Status
                if (method == "GET" && path == "/api/shop/status")
                {
                    WriteJson(res, 200, _repo.GetShopAndAvailabilityStatus());
                    return;
                }

                // Station Tunnel Status & Registration (GET & POST /api/station/tunnel)
                if (path == "/api/station/tunnel")
                {
                    if (method == "POST")
                    {
                        if (!_allowExternalTunnelRegistration)
                        {
                            WriteError(res, 403, "TUNNEL_MANAGED_LOCALLY", "PrintAway manages this station's tunnel.");
                            return;
                        }
                        var data = ReadJsonBody(req);
                        string tUrl = data != null && data.ContainsKey("tunnelUrl") ? Convert.ToString(data["tunnelUrl"]) : null;
                        if (!string.IsNullOrWhiteSpace(tUrl))
                        {
                            string cleanUrl = tUrl.Trim().TrimEnd('/');
                            if (PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl(cleanUrl))
                            {
                                _repo.SetLiveTunnelUrl(cleanUrl);
                                var handler = OnTunnelUrlRegistered;
                                if (handler != null)
                                {
                                    try { handler(cleanUrl); } catch { }
                                }
                            }
                        }
                        var postTunnelPayload = new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "liveTunnelUrl", _repo.GetLiveTunnelUrl() }
                        };
                        AppendTunnelSnapshotFields(postTunnelPayload);
                        WriteJson(res, 200, postTunnelPayload);
                        return;
                    }
                    else if (method == "GET")
                    {
                        var getTunnelPayload = new Dictionary<string, object>
                        {
                            { "ok", true },
                            { "liveTunnelUrl", _repo.GetLiveTunnelUrl() }
                        };
                        AppendTunnelSnapshotFields(getTunnelPayload);
                        WriteJson(res, 200, getTunnelPayload);
                        return;
                    }
                }

                // Customer & Counter PDF/Document Upload (POST /api/uploads)
                if (method == "POST" && path == "/api/uploads")
                {
                    if (!CheckRateLimit("upload", 240))
                    {
                        WriteError(res, 429, "RATE_LIMITED", "Too many upload requests. Please wait a moment.");
                        return;
                    }

                    string fileName = req.Headers["X-File-Name"] ?? req.QueryString["filename"] ?? "document.pdf";
                    byte[] rawBytes;
                    string contentType = req.ContentType ?? "";

                    if (contentType.IndexOf("application/json", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var body = ReadJsonBody(req);
                        fileName = GetString(body, "fileName", fileName);
                        string base64 = GetString(body, "pdfBase64", "");
                        rawBytes = string.IsNullOrEmpty(base64) ? new byte[0] : Convert.FromBase64String(base64);
                    }
                    else
                    {
                        using (var ms = new MemoryStream())
                        {
                            req.InputStream.CopyTo(ms);
                            rawBytes = ms.ToArray();
                        }
                        if (contentType.IndexOf("multipart/form-data", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            var mp = ParseMultipartForm(rawBytes, contentType);
                            if (mp != null && mp.FileBytes != null && mp.FileBytes.Length > 0)
                            {
                                rawBytes = mp.FileBytes;
                                string fldName;
                                if (mp.Fields.TryGetValue("fileName", out fldName) && !string.IsNullOrWhiteSpace(fldName))
                                    fileName = fldName.Trim();
                                else if (!string.IsNullOrWhiteSpace(mp.FileName))
                                    fileName = mp.FileName;
                            }
                        }
                    }

                    string errCode, errMsg;
                    var saved = _repo.SaveValidatedPdf(fileName, rawBytes, out errCode, out errMsg);
                    if (saved == null)
                    {
                        int status = errCode == "SHOP_UNAVAILABLE" ? 503 : 400;
                        WriteError(res, status, errCode, errMsg);
                        return;
                    }
                    WriteJson(res, 200, saved);
                    return;
                }

                // ScanDrop-Style Resumable Chunk Status & Binary/FormData Upload (/api/uploads/status, /chunk, /complete)
                if (method == "GET" && path == "/api/uploads/status")
                {
                    string uploadId = req.QueryString["uploadId"] ?? req.Headers["X-Upload-Id"] ?? "";
                    var statusRes = _repo.GetChunkUploadStatus(uploadId);
                    bool ok = statusRes != null && statusRes.ContainsKey("ok") && Convert.ToBoolean(statusRes["ok"], CultureInfo.InvariantCulture);
                    WriteJson(res, ok ? 200 : 400, statusRes);
                    return;
                }

                if (method == "POST" && path == "/api/uploads/chunk")
                {
                    if (!CheckRateLimit("upload_chunk", 1200))
                    {
                        WriteError(res, 429, "RATE_LIMITED", "Too many chunk upload requests.");
                        return;
                    }

                    string uploadId = req.QueryString["uploadId"] ?? req.Headers["X-Upload-Id"] ?? "";
                    string idxStr = req.QueryString["index"] ?? req.Headers["X-Chunk-Index"] ?? "";
                    string totStr = req.QueryString["total"] ?? req.Headers["X-Total-Chunks"] ?? "";

                    byte[] chunkBytes;
                    using (var ms = new MemoryStream())
                    {
                        req.InputStream.CopyTo(ms);
                        chunkBytes = ms.ToArray();
                    }

                    string contentType = req.ContentType ?? "";
                    if (contentType.IndexOf("multipart/form-data", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var mp = ParseMultipartForm(chunkBytes, contentType);
                        if (mp != null)
                        {
                            if (string.IsNullOrWhiteSpace(uploadId))
                            {
                                string fVal;
                                if (mp.Fields.TryGetValue("uploadId", out fVal) || mp.Fields.TryGetValue("fileId", out fVal))
                                    uploadId = fVal;
                            }
                            if (string.IsNullOrWhiteSpace(idxStr))
                            {
                                string fVal;
                                if (mp.Fields.TryGetValue("chunkIndex", out fVal) || mp.Fields.TryGetValue("index", out fVal))
                                    idxStr = fVal;
                            }
                            if (string.IsNullOrWhiteSpace(totStr))
                            {
                                string fVal;
                                if (mp.Fields.TryGetValue("totalChunks", out fVal) || mp.Fields.TryGetValue("total", out fVal))
                                    totStr = fVal;
                            }
                            if (mp.FileBytes != null && mp.FileBytes.Length > 0)
                            {
                                chunkBytes = mp.FileBytes;
                            }
                        }
                    }

                    int chunkIndex = 0;
                    int totalChunks = 1;
                    int.TryParse(string.IsNullOrWhiteSpace(idxStr) ? "0" : idxStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out chunkIndex);
                    int.TryParse(string.IsNullOrWhiteSpace(totStr) ? "1" : totStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out totalChunks);

                    string errCode, errMsg;
                    var chunkRes = _repo.SaveUploadChunk(uploadId, chunkIndex, totalChunks, chunkBytes, out errCode, out errMsg);
                    if (chunkRes == null)
                    {
                        WriteError(res, 400, errCode, errMsg);
                        return;
                    }
                    WriteJson(res, 200, chunkRes);
                    return;
                }

                if (method == "POST" && path == "/api/uploads/complete")
                {
                    var body = ReadJsonBody(req);
                    string uploadId = GetString(body, "uploadId", req.QueryString["uploadId"] ?? "");
                    string fileName = GetString(body, "fileName", req.QueryString["filename"] ?? "document.pdf");
                    int totalChunks = GetInt(body, "totalChunks", 1);

                    string errCode, errMsg;
                    var saved = _repo.CompleteChunkedUpload(uploadId, fileName, totalChunks, out errCode, out errMsg);
                    if (saved == null)
                    {
                        int status = errCode == "SHOP_UNAVAILABLE" ? 503 : 400;
                        WriteError(res, status, errCode, errMsg);
                        return;
                    }
                    WriteJson(res, 200, saved);
                    return;
                }

                // Customer Sample PDF Generator (convenience helper for local demo)
                if (method == "POST" && path == "/api/uploads/sample")
                {
                    var body = ReadJsonBody(req);
                    string preset = GetString(body, "preset", "");
                    if (string.Equals(preset, "first-successful-document", StringComparison.OrdinalIgnoreCase))
                    {
                        string repoRoot = Path.GetFullPath(Path.Combine(_webRoot, ".."));
                        string founderPdfPath = Path.Combine(repoRoot, "FIRST SUCCESSFUL DOCUMENT.pdf");
                        if (!File.Exists(founderPdfPath))
                        {
                            WriteError(res, 404, "FILE_NOT_FOUND", "FIRST SUCCESSFUL DOCUMENT.pdf not found in repository root.");
                            return;
                        }
                        byte[] founderBytes = File.ReadAllBytes(founderPdfPath);
                        string fErrCode, fErrMsg;
                        var fSaved = _repo.SaveValidatedPdf("FIRST SUCCESSFUL DOCUMENT.pdf", founderBytes, out fErrCode, out fErrMsg);
                        if (fSaved == null)
                        {
                            WriteError(res, 400, fErrCode, fErrMsg);
                            return;
                        }
                        WriteJson(res, 200, fSaved);
                        return;
                    }

                    int pages = GetInt(body, "pages", 5);
                    string title = GetString(body, "title", "PrintAway Demo Assignment");
                    byte[] samplePdf = PdfAndPrinterEngine.GenerateSamplePdfBytes(Math.Max(1, Math.Min(50, pages)), title);
                    string errCode, errMsg;
                    var saved = _repo.SaveValidatedPdf(title.Replace(" ", "_") + "_" + pages + "p.pdf", samplePdf, out errCode, out errMsg);
                    if (saved == null)
                    {
                        WriteError(res, 400, errCode, errMsg);
                        return;
                    }
                    WriteJson(res, 200, saved);
                    return;
                }

                // Server-Authoritative Quote (POST /api/orders/quote)
                if (method == "POST" && path == "/api/orders/quote")
                {
                    var body = ReadJsonBody(req);
                    string fileToken = GetString(body, "fileToken", "");
                    int copies = GetInt(body, "copies", 1);
                    string duplexMode = GetString(body, "duplexMode", "OneSided");
                    string pageRange = GetString(body, "pageRange", "all");
                    string colorMode = GetString(body, "colorMode", "bw");
                    string paperSize = GetString(body, "paperSize", "A4");
                    string orientation = GetString(body, "orientation", "auto");
                    int pagesPerSheet = GetInt(body, "pagesPerSheet", 1);
                    bool collate = GetBool(body, "collate", true);

                    string errMsg;
                    var quote = _repo.CreateServerQuote(fileToken, copies, duplexMode, pageRange, out errMsg, colorMode, paperSize, orientation, pagesPerSheet, collate);
                    if (quote == null)
                    {
                        WriteError(res, 400, "INVALID_QUOTE_REQUEST", errMsg);
                        return;
                    }
                    WriteJson(res, 200, quote);
                    return;
                }

                // Create Order + UPI Payment Intent (POST /api/orders or POST /api/payments/create)
                if (method == "POST" && (path == "/api/orders" || path == "/api/payments/create"))
                {
                    if (_supabaseSync != null && _supabaseSync.CurrentQuota != null && _supabaseSync.CurrentQuota.IsHardBlocked)
                    {
                        WriteError(res, 403, "DAILY_QUOTA_EXCEEDED", "This station has reached its Free tier daily limit of 10 pages. Please upgrade to PrintAway Pro for unlimited printing or check back tomorrow.");
                        return;
                    }

                    var body = ReadJsonBody(req);
                    string quoteToken = GetString(body, "quoteToken", "");
                    string customerName = GetString(body, "customerName", "Walk-in Customer");
                    string customerPhone = GetString(body, "customerPhone", "");
                    bool consent = GetBool(body, "consentAccepted", true);
                    string paymentMethod = GetString(body, "paymentMethod", "online");

                    string errMsg;
                    var orderRes = _repo.CreateOrderAndPaymentIntent(quoteToken, customerName, customerPhone, consent, out errMsg, null, paymentMethod);
                    if (orderRes == null)
                    {
                        WriteError(res, 400, "ORDER_CREATION_FAILED", errMsg);
                        return;
                    }
                    WriteJson(res, 201, orderRes);
                    return;
                }

                // Switch Order Payment Method to Cash at Counter (POST /api/payments/select-cash)
                if (method == "POST" && path == "/api/payments/select-cash")
                {
                    var body = ReadJsonBody(req);
                    long orderId = GetLong(body, "orderId", 0);
                    string publicToken = GetString(body, "publicToken", "");

                    string errMsg;
                    var cashRes = _repo.SelectCashAtCounterPayment(orderId, publicToken, out errMsg);
                    if (cashRes == null)
                    {
                        WriteError(res, 400, "CASH_SELECTION_FAILED", errMsg);
                        return;
                    }
                    WriteJson(res, 200, cashRes);
                    return;
                }

                // Verify Razorpay Client Payment Callback (POST /api/payments/verify-razorpay)
                if (method == "POST" && path == "/api/payments/verify-razorpay")
                {
                    var body = ReadJsonBody(req);
                    long orderId = GetLong(body, "orderId", 0);
                    string razorpayOrderId = GetString(body, "razorpayOrderId", "");
                    string razorpayPaymentId = GetString(body, "razorpayPaymentId", "");
                    string razorpaySignature = GetString(body, "razorpaySignature", "");

                    if (string.IsNullOrWhiteSpace(razorpayOrderId) ||
                        string.IsNullOrWhiteSpace(razorpayPaymentId) ||
                        string.IsNullOrWhiteSpace(razorpaySignature))
                    {
                        WriteError(res, 400, "MISSING_RAZORPAY_FIELDS", "razorpayOrderId, razorpayPaymentId, and razorpaySignature are required.");
                        return;
                    }

                    bool validSig = _repo.VerifyRazorpayClientSignature(razorpayOrderId, razorpayPaymentId, razorpaySignature);
                    if (!validSig)
                    {
                        WriteError(res, 400, "INVALID_RAZORPAY_SIGNATURE", "Razorpay HMAC-SHA256 signature verification failed.");
                        return;
                    }

                    var orderRow = _repo.Db.QuerySingle("SELECT * FROM orders WHERE id = @oid LIMIT 1;",
                        new Dictionary<string, object> { { "oid", orderId } });
                    if (orderRow == null && !string.IsNullOrWhiteSpace(razorpayOrderId))
                    {
                        orderRow = _repo.Db.QuerySingle("SELECT * FROM payments WHERE gateway_order_id = @goid LIMIT 1;",
                            new Dictionary<string, object> { { "goid", razorpayOrderId } });
                    }

                    long amountPaise = 0;
                    if (orderRow != null && orderRow.ContainsKey("quote_id"))
                    {
                        var quoteRow = _repo.Db.QuerySingle("SELECT total_amount_paise FROM quotes WHERE id = @qid;",
                            new Dictionary<string, object> { { "qid", orderRow["quote_id"] } });
                        if (quoteRow != null) amountPaise = Convert.ToInt64(quoteRow["total_amount_paise"]);
                    }
                    else if (orderRow != null && orderRow.ContainsKey("amount_paise"))
                    {
                        amountPaise = Convert.ToInt64(orderRow["amount_paise"]);
                    }

                    int whStatus;
                    string whErr;
                    string synthPayload = "razorpay_client_verified_" + razorpayPaymentId;
                    string synthSig = _repo.ComputeWebhookHmac(synthPayload);
                    var whRes = _repo.ProcessVerifiedPaymentWebhook(
                        synthPayload,
                        synthSig,
                        "rzp_client_" + razorpayPaymentId,
                        razorpayOrderId,
                        razorpayPaymentId,
                        amountPaise,
                        "success",
                        out whStatus,
                        out whErr);

                    if (whRes == null)
                    {
                        WriteError(res, whStatus, "VERIFICATION_FAILED", whErr);
                        return;
                    }

                    // Print ATM Mode: Always auto-approve and dispatch paid online orders immediately
                    if (whRes.ContainsKey("orderId") && whRes["orderId"] != null)
                    {
                        AutoApproveAndDispatchPaidOrder(Convert.ToInt64(whRes["orderId"], CultureInfo.InvariantCulture), "Auto-Print ATM: Razorpay verified");
                        whRes["state"] = "queued";
                    }

                    WriteJson(res, 200, new Dictionary<string, object>
                    {
                        { "status", "success" },
                        { "state", whRes["state"] },
                        { "orderCode", whRes["orderCode"] },
                        { "message", "Payment verified successfully via Razorpay — Auto-printing now!" }
                    });
                    return;
                }

                // Verified Payment Webhook (POST /api/payments/webhook)
                if (method == "POST" && path == "/api/payments/webhook")
                {
                    string rawBody = ReadRawBody(req);
                    string rzpSig = req.Headers["X-Razorpay-Signature"];
                    string customSig = req.Headers["X-PrintAway-Signature"] ?? "";

                    // Official Razorpay server-to-server webhook
                    if (!string.IsNullOrWhiteSpace(rzpSig))
                    {
                        bool validRzp = _repo.VerifyRazorpayWebhookSignature(rawBody, rzpSig);
                        if (!validRzp)
                        {
                            WriteError(res, 401, "INVALID_RAZORPAY_SIGNATURE", "X-Razorpay-Signature HMAC verification failed.");
                            return;
                        }

                        var rzpBody = _json.Deserialize<Dictionary<string, object>>(rawBody);
                        string rzpEvent = GetString(rzpBody, "event", "");
                        if (rzpEvent == "order.paid" || rzpEvent == "payment.captured")
                        {
                            string goid = "";
                            string gpid = "";
                            long amtPaise = 0;

                            if (rzpBody.ContainsKey("payload") && rzpBody["payload"] is Dictionary<string, object>)
                            {
                                var payloadMap = (Dictionary<string, object>)rzpBody["payload"];
                                if (payloadMap.ContainsKey("payment") && payloadMap["payment"] is Dictionary<string, object>)
                                {
                                    var paymentMap = (Dictionary<string, object>)payloadMap["payment"];
                                    if (paymentMap.ContainsKey("entity") && paymentMap["entity"] is Dictionary<string, object>)
                                    {
                                        var entityMap = (Dictionary<string, object>)paymentMap["entity"];
                                        gpid = GetString(entityMap, "id", "");
                                        goid = GetString(entityMap, "order_id", "");
                                        amtPaise = GetLong(entityMap, "amount", 0);
                                    }
                                }
                                if (string.IsNullOrWhiteSpace(goid) && payloadMap.ContainsKey("order") && payloadMap["order"] is Dictionary<string, object>)
                                {
                                    var orderMap = (Dictionary<string, object>)payloadMap["order"];
                                    if (orderMap.ContainsKey("entity") && orderMap["entity"] is Dictionary<string, object>)
                                    {
                                        var entityMap = (Dictionary<string, object>)orderMap["entity"];
                                        goid = GetString(entityMap, "id", "");
                                        if (amtPaise == 0) amtPaise = GetLong(entityMap, "amount", 0);
                                    }
                                }
                            }

                            string rzpEventId = "rzp_wh_" + gpid;
                            int rzpStatus;
                            string rzpErrMsg;
                            string synthPayload = "rzp_wh_verified_" + gpid;
                            string synthSig = _repo.ComputeWebhookHmac(synthPayload);
                            var whRes = _repo.ProcessVerifiedPaymentWebhook(synthPayload, synthSig, rzpEventId, goid, gpid, amtPaise, "success", out rzpStatus, out rzpErrMsg);
                            if (whRes == null)
                            {
                                WriteError(res, rzpStatus, "WEBHOOK_REJECTED", rzpErrMsg);
                                return;
                            }
                            if (whRes.ContainsKey("orderId") && whRes["orderId"] != null)
                            {
                                AutoApproveAndDispatchPaidOrder(Convert.ToInt64(whRes["orderId"], CultureInfo.InvariantCulture), "Auto-Print ATM: Razorpay webhook");
                                whRes["state"] = "queued";
                            }
                            WriteJson(res, 200, whRes);
                            return;
                        }

                        WriteJson(res, 200, new Dictionary<string, object> { { "status", "ignored" }, { "event", rzpEvent } });
                        return;
                    }

                    // Standard PrintAway HMAC webhook
                    var body = _json.Deserialize<Dictionary<string, object>>(rawBody);
                    string eventId = GetString(body, "eventId", "");
                    string gatewayOrderId = GetString(body, "gatewayOrderId", "");
                    string gatewayPaymentId = GetString(body, "gatewayPaymentId", "upi_pay_verified");
                    long amountPaise = GetLong(body, "amountPaise", 0);
                    string outcome = GetString(body, "status", "success");

                    int statusWh;
                    string errMsgWh;
                    try
                    {
                        var whRes = _repo.ProcessVerifiedPaymentWebhook(rawBody, customSig, eventId, gatewayOrderId, gatewayPaymentId, amountPaise, outcome, out statusWh, out errMsgWh);
                        if (whRes == null)
                        {
                            WriteError(res, statusWh, "WEBHOOK_REJECTED", errMsgWh);
                            return;
                        }
                        if (whRes.ContainsKey("orderId") && whRes["orderId"] != null)
                        {
                            AutoApproveAndDispatchPaidOrder(Convert.ToInt64(whRes["orderId"], CultureInfo.InvariantCulture), "Auto-Print ATM: Verified webhook");
                            whRes["state"] = "queued";
                        }
                        WriteJson(res, 200, whRes);
                    }
                    catch (Exception ex)
                    {
                        WriteError(res, 400, "WEBHOOK_ERROR", ex.Message);
                    }
                    return;
                }

                // Simulated Signed UPI Webhook for Local MVP Demo (POST /api/payments/simulate-upi)
                if (method == "POST" && path == "/api/payments/simulate-upi")
                {
                    var body = ReadJsonBody(req);
                    string gatewayOrderId = GetString(body, "gatewayOrderId", "");
                    long amountPaise = GetLong(body, "amountPaise", 0);
                    string eventId = GetString(body, "eventId", "evt_" + PrintAwayRepository.GenerateRandomToken(8));

                    var payloadObj = new Dictionary<string, object>
                    {
                        { "eventId", eventId },
                        { "gatewayOrderId", gatewayOrderId },
                        { "gatewayPaymentId", "upi_sim_" + PrintAwayRepository.GenerateRandomToken(6) },
                        { "amountPaise", amountPaise },
                        { "status", "success" }
                    };
                    string rawJson = _json.Serialize(payloadObj);
                    string validSig = _repo.ComputeWebhookHmac(rawJson);

                    int status;
                    string errMsg;
                    var whRes = _repo.ProcessVerifiedPaymentWebhook(
                        rawJson, validSig, eventId, gatewayOrderId,
                        Convert.ToString(payloadObj["gatewayPaymentId"]), amountPaise, "success",
                        out status, out errMsg);

                    if (whRes == null)
                    {
                        WriteError(res, status, "SIMULATED_WEBHOOK_FAILED", errMsg);
                        return;
                    }
                    if (whRes.ContainsKey("orderId") && whRes["orderId"] != null)
                    {
                        AutoApproveAndDispatchPaidOrder(Convert.ToInt64(whRes["orderId"], CultureInfo.InvariantCulture), "Auto-Print ATM: UPI simulated payment");
                        whRes["state"] = "queued";
                    }
                    WriteJson(res, 200, whRes);
                    return;
                }

                // Customer Order Tracking by Non-Guessable Public Token (GET /api/orders/{public_token})
                if (method == "GET" && path.StartsWith("/api/orders/pub_"))
                {
                    string pubToken = path.Substring("/api/orders/".Length);
                    var tracked = _repo.GetOrderByPublicToken(pubToken);
                    if (tracked == null)
                    {
                        WriteError(res, 404, "ORDER_NOT_FOUND", "Order not found or invalid tracking token.");
                        return;
                    }
                    WriteJson(res, 200, tracked);
                    return;
                }

                // Admin Authentication
                if (method == "POST" && path == "/api/admin/login")
                {
                    if (!CheckRateLimit("admin_login", 15))
                    {
                        WriteError(res, 429, "RATE_LIMITED", "Too many login attempts.");
                        return;
                    }
                    var body = ReadJsonBody(req);
                    string username = GetString(body, "username", "");
                    string password = GetString(body, "password", "");
                    string shopId = GetString(body, "shopId", "");
                    string errMsg;
                    var sess = _repo.AuthenticateAdmin(username, password, out errMsg, shopId);
                    if (sess == null)
                    {
                        WriteError(res, 401, "AUTH_FAILED", errMsg);
                        return;
                    }
                    res.Headers["Set-Cookie"] = "pa_admin_session=" + sess["sessionToken"] + "; Path=/; HttpOnly; SameSite=Strict";
                    WriteJson(res, 200, sess);
                    return;
                }

                // Protected Admin Endpoints (/api/admin/*)
                if (path.StartsWith("/api/admin/"))
                {
                    bool isMutating = method != "GET";
                    var adminSess = AuthenticateAdminRequest(req, isMutating);
                    if (adminSess == null)
                    {
                        WriteError(res, 401, "ADMIN_UNAUTHORIZED", "Valid admin authentication and CSRF token required.");
                        return;
                    }

                    if (method == "GET" && (path == "/api/admin/dashboard" || path == "/api/admin/orders"))
                    {
                        string stateFilter = req.QueryString["state"] ?? "all";
                        string search = req.QueryString["q"] ?? "";
                        string dateFilter = req.QueryString["date"] ?? "today";
                        string shopFilter = req.QueryString["shop"] ?? null;
                        WriteJson(res, 200, _repo.GetAdminDashboardSummary(stateFilter, search, dateFilter, shopFilter));
                        return;
                    }

                    // Admin File Preview for Order (GET /api/admin/orders/{id}/file)
                    if (method == "GET" && path.StartsWith("/api/admin/orders/") && path.EndsWith("/file"))
                    {
                        string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                        long orderId;
                        if (segs.Length == 5 && long.TryParse(segs[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out orderId))
                        {
                            string fileName, fErr;
                            byte[] pdfBytes = _repo.GetOrderPdfBytesForAdmin(orderId, out fileName, out fErr);
                            if (pdfBytes == null)
                            {
                                WriteError(res, 404, "FILE_NOT_FOUND", fErr);
                                return;
                            }
                            string safeHeaderName = (fileName ?? "document.pdf").Replace("\"", "");
                            res.Headers["Content-Disposition"] = "inline; filename=\"" + safeHeaderName + "\"";
                            WriteBytes(res, 200, "application/pdf", pdfBytes);
                            return;
                        }
                    }

                    // Admin File Preview for Uploaded Counter File Token (GET /api/admin/files/{fileToken})
                    if (method == "GET" && path.StartsWith("/api/admin/files/"))
                    {
                        string fileToken = path.Substring("/api/admin/files/".Length).Trim('/');
                        string fileName, fErr;
                        byte[] pdfBytes = _repo.GetFilePdfBytesByToken(fileToken, out fileName, out fErr);
                        if (pdfBytes == null)
                        {
                            WriteError(res, 404, "FILE_NOT_FOUND", fErr);
                            return;
                        }
                        string safeHeaderName = (fileName ?? "document.pdf").Replace("\"", "");
                        res.Headers["Content-Disposition"] = "inline; filename=\"" + safeHeaderName + "\"";
                        WriteBytes(res, 200, "application/pdf", pdfBytes);
                        return;
                    }

                    // Admin Walk-In Counter Quick Print Order (POST /api/admin/counter-order)
                    if (method == "POST" && path == "/api/admin/counter-order")
                    {
                        var body = ReadJsonBody(req);
                        string fileToken = GetString(body, "fileToken", "");
                        string customerName = GetString(body, "customerName", "Walk-in Counter");
                        string customerPhone = GetString(body, "customerPhone", "");
                        int copies = GetInt(body, "copies", 1);
                        string duplexMode = GetString(body, "duplexMode", "OneSided");
                        string pageRange = GetString(body, "pageRange", "all");
                        string colorMode = GetString(body, "colorMode", "bw");
                        string paperSize = GetString(body, "paperSize", "A4");
                        string orientation = GetString(body, "orientation", "auto");
                        int pagesPerSheet = GetInt(body, "pagesPerSheet", 1);
                        bool collate = GetBool(body, "collate", true);
                        bool autoApprove = GetBool(body, "autoApprove", true);
                        string targetQueueName = GetString(body, "targetQueueName", null);

                        string qErr;
                        var quote = _repo.CreateServerQuote(fileToken, copies, duplexMode, pageRange, out qErr,
                            colorMode, paperSize, orientation, pagesPerSheet, collate);
                        if (quote == null)
                        {
                            WriteError(res, 400, "QUOTE_FAILED", qErr);
                            return;
                        }

                        string oErr;
                        var order = _repo.CreateOrderAndPaymentIntent(
                            Convert.ToString(quote["quoteToken"]), customerName, customerPhone, true, out oErr, "cash");
                        if (order == null)
                        {
                            WriteError(res, 400, "ORDER_FAILED", oErr);
                            return;
                        }

                        long orderId = Convert.ToInt64(order["orderId"], CultureInfo.InvariantCulture);
                        if (autoApprove)
                        {
                            int st;
                            string appErr;
                            var appRes = _repo.AdminApproveOrder(orderId, adminSess, "Counter multi-file print", out st, out appErr, targetQueueName);
                            if (appRes == null)
                            {
                                WriteError(res, st, "APPROVAL_REJECTED", appErr);
                                return;
                            }
                            order["state"] = appRes["state"];
                            ThreadPool.QueueUserWorkItem(_ => { try { _worker.RunSingleCycle(); } catch { } });
                        }

                        order["totalAmountInr"] = quote["totalAmountInr"];
                        order["printedSides"] = quote["printedSides"];
                        order["physicalSheets"] = quote["physicalSheets"];
                        WriteJson(res, 200, order);
                        return;
                    }

                    if (method == "GET" && path == "/api/admin/printers")
                    {
                        var discovered = PdfAndPrinterEngine.DiscoverWindowsQueues();
                        var dbQueues = _repo.Db.Query("SELECT * FROM printer_queues ORDER BY id ASC;");
                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "activeVerifiedQueue", PrintAwayRepository.VerifiedXeroxQueueName },
                            { "secondaryExcludedQueue", PrintAwayRepository.SecondaryXeroxQueueName },
                            { "configuredQueues", dbQueues },
                            { "liveWindowsQueues", discovered }
                        });
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/printers/controls")
                    {
                        var body = ReadJsonBody(req);
                        bool? intakePaused = body.ContainsKey("intakePaused") ? (bool?)GetBool(body, "intakePaused", false) : null;
                        string pauseReason = GetString(body, "pauseReason", "");
                        bool? supportsDuplex = body.ContainsKey("supportsDuplex") ? (bool?)GetBool(body, "supportsDuplex", false) : null;
                        bool? supportsColor = body.ContainsKey("supportsColor") ? (bool?)GetBool(body, "supportsColor", true) : null;
                        bool? supportsPageRange = body.ContainsKey("supportsPageRange") ? (bool?)GetBool(body, "supportsPageRange", true) : null;
                        string allowedPaperSizes = body.ContainsKey("allowedPaperSizes") ? GetString(body, "allowedPaperSizes", null) : null;
                        int? maxCopies = body.ContainsKey("maxCopies") ? (int?)GetInt(body, "maxCopies", 50) : null;
                        string activeQueueName = body.ContainsKey("activeQueueName") ? GetString(body, "activeQueueName", null) : null;
                        string bwQueueName = body.ContainsKey("bwQueueName") ? GetString(body, "bwQueueName", "") : null;
                        string colorQueueName = body.ContainsKey("colorQueueName") ? GetString(body, "colorQueueName", "") : null;
                        string shopId = body.ContainsKey("shopId") ? GetString(body, "shopId", null) : null;
                        string shopName = body.ContainsKey("shopName") ? GetString(body, "shopName", null) : null;
                        bool? printerReady = body.ContainsKey("printerReady") ? (bool?)GetBool(body, "printerReady", true) : null;

                        if (!string.IsNullOrWhiteSpace(shopId))
                        {
                            string newSlug = PrintAway.Config.StationConfig.NormalizeSlug(shopId);
                            string currentSlug = Convert.ToString(_repo.GetShopAndAvailabilityStatus()["shopId"]);
                            if (!string.Equals(newSlug, currentSlug, StringComparison.Ordinal))
                            {
                                string slugErr = PrintAway.Config.StationConfig.ValidateSlug(newSlug);
                                if (slugErr != null)
                                {
                                    WriteError(res, 400, "INVALID_SHOP_ID", slugErr);
                                    return;
                                }
                                // Changing to an ID that another shop already owns would hijack its customers.
                                var check = PrintAway.SaaS.ShopRegistryClient.CheckSlug(newSlug);
                                if (check.Availability == PrintAway.SaaS.SlugAvailability.Taken)
                                {
                                    WriteError(res, 409, "SHOP_ID_TAKEN", "Shop ID '" + newSlug + "' is already registered to another shop.");
                                    return;
                                }
                            }
                            shopId = newSlug;
                        }

                        var updated = _repo.UpdateShopAndPrinterControls(
                            intakePaused, pauseReason, supportsDuplex, printerReady, Convert.ToString(adminSess["username"]),
                            supportsColor, supportsPageRange, allowedPaperSizes, maxCopies, activeQueueName, bwQueueName, colorQueueName, shopId, shopName);
                        WriteJson(res, 200, updated);
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/printers/dispatch-mode")
                    {
                        var body = ReadJsonBody(req);
                        string mode = GetString(body, "mode", "physical");
                        _repo.SetDispatchMode(mode, Convert.ToString(adminSess["username"]));
                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "dispatchMode", _repo.GetDispatchMode() }
                        });
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/printers/test-blank")
                    {
                        var status = _repo.GetShopAndAvailabilityStatus();
                        string queue = (status != null && status.ContainsKey("activeQueueName") && !string.IsNullOrWhiteSpace(Convert.ToString(status["activeQueueName"])))
                            ? Convert.ToString(status["activeQueueName"])
                            : "Xerox B1025 Multifunction Printer";
                        string dispMode = _repo.GetDispatchMode();
                        bool simulate = string.Equals(dispMode, "simulation", StringComparison.OrdinalIgnoreCase);

                        byte[] blankPdf = PdfAndPrinterEngine.GenerateSamplePdfBytes(1, "PrintAway 1 Blank Page Test");
                        var dispatch = PdfAndPrinterEngine.DispatchPrintJob(
                            queue,
                            "TEST-BLANK",
                            blankPdf,
                            new List<int> { 1 },
                            1,
                            "OneSided",
                            simulate,
                            "bw",
                            "A4",
                            "portrait",
                            1,
                            false
                        );

                        _repo.LogAudit(null, "ADMIN", Convert.ToString(adminSess["username"]), "PRINT_TEST_BLANK_PAGE", null, null,
                            string.Format(CultureInfo.InvariantCulture, "Queue: {0}, JobId: {1}, Simulated: {2}, Error: {3}",
                                queue, dispatch.WindowsSpoolerJobId, dispatch.SimulatedMode, dispatch.ErrorMessage));

                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "success", dispatch.Dispatched },
                            { "targetQueue", queue },
                            { "windowsSpoolerJobId", dispatch.WindowsSpoolerJobId },
                            { "simulatedMode", dispatch.SimulatedMode },
                            { "errorMessage", dispatch.ErrorMessage },
                            { "message", dispatch.Dispatched
                                ? string.Format(CultureInfo.InvariantCulture, "1 blank test page successfully sent to {0} (Spooler Job #{1})", queue, dispatch.WindowsSpoolerJobId)
                                : ("Test print failed: " + dispatch.ErrorMessage) }
                        });
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/pricing")
                    {
                        var body = ReadJsonBody(req);
                        double sRate = GetDouble(body, "simplexPerSideInr", 2.0);
                        double dRate = GetDouble(body, "duplexPerSideInr", 1.5);
                        double csRate = GetDouble(body, "colorSimplexPerSideInr", 10.0);
                        double cdRate = GetDouble(body, "colorDuplexPerSideInr", 8.0);
                        double minCharge = GetDouble(body, "minOrderChargeInr", 2.0);
                        double tax = GetDouble(body, "taxPercent", 0.0);

                        string errMsg;
                        var pr = _repo.UpdatePricingRule(sRate, dRate, minCharge, tax, Convert.ToString(adminSess["username"]), out errMsg, csRate, cdRate);
                        if (pr == null)
                        {
                            WriteError(res, 400, "INVALID_PRICING", errMsg);
                            return;
                        }
                        WriteJson(res, 200, pr);
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/payments/config")
                    {
                        var body = ReadJsonBody(req);
                        string rzpKeyId = body.ContainsKey("razorpayKeyId") ? GetString(body, "razorpayKeyId", "") : null;
                        string rzpKeySecret = body.ContainsKey("razorpayKeySecret") ? GetString(body, "razorpayKeySecret", "") : null;
                        string rzpLinkedAcc = body.ContainsKey("razorpayLinkedAccountId") ? GetString(body, "razorpayLinkedAccountId", "") : null;
                        string upiVpa = body.ContainsKey("upiVpa") ? GetString(body, "upiVpa", "printaway@upi") : null;

                        var updatedStatus = _repo.UpdatePaymentSettlementConfig(
                            rzpKeyId, rzpKeySecret, rzpLinkedAcc, upiVpa, Convert.ToString(adminSess["username"]));
                        WriteJson(res, 200, updatedStatus);
                        return;
                    }

                    if (method == "POST" && path == "/api/admin/worker/step")
                    {
                        var cycleRes = _worker.RunSingleCycle();
                        WriteJson(res, 200, cycleRes);
                        return;
                    }

                    // Order actions: /api/admin/orders/{id}/{action}
                    if (method == "POST" && path.StartsWith("/api/admin/orders/"))
                    {
                        string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                        if (segs.Length == 5)
                        {
                            long orderId;
                            if (!long.TryParse(segs[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out orderId))
                            {
                                WriteError(res, 400, "BAD_ORDER_ID", "Invalid order ID.");
                                return;
                            }
                            string action = segs[4].ToLowerInvariant();
                            var body = ReadJsonBody(req);
                            string reason = GetString(body, "reason", "");

                            if (action == "approve")
                            {
                                int st;
                                string err;
                                string targetQueue = GetString(body, "targetQueueName", null);
                                var appRes = _repo.AdminApproveOrder(orderId, adminSess, reason, out st, out err, targetQueue);
                                if (appRes == null)
                                {
                                    WriteError(res, st, "APPROVAL_REJECTED", err);
                                    return;
                                }
                                // Trigger worker check asynchronously or inline so approved order is picked up immediately (<1s)
                                ThreadPool.QueueUserWorkItem(_ => { try { _worker.RunSingleCycle(); } catch { } });
                                WriteJson(res, 200, appRes);
                                return;
                            }
                            if (action == "hold")
                            {
                                string err;
                                var holdRes = _repo.AdminHoldOrder(orderId, adminSess, reason, out err);
                                if (holdRes == null) { WriteError(res, 400, "HOLD_FAILED", err); return; }
                                WriteJson(res, 200, holdRes);
                                return;
                            }
                            if (action == "reject")
                            {
                                string err;
                                var rejRes = _repo.AdminRejectAndRefundOrder(orderId, adminSess, reason, out err);
                                if (rejRes == null) { WriteError(res, 400, "REJECT_FAILED", err); return; }
                                WriteJson(res, 200, rejRes);
                                return;
                            }
                            if (action == "cancel")
                            {
                                string err;
                                var canRes = _repo.AdminCancelBeforePrint(orderId, adminSess, reason, out err);
                                if (canRes == null) { WriteError(res, 400, "CANCEL_FAILED", err); return; }
                                WriteJson(res, 200, canRes);
                                return;
                            }
                            if (action == "reconcile")
                            {
                                string resAction = GetString(body, "resolutionAction", "confirm_printed");
                                string err;
                                var recRes = _repo.AdminReconcileOrder(orderId, adminSess, resAction, reason, out err);
                                if (recRes == null) { WriteError(res, 400, "RECONCILE_FAILED", err); return; }
                                WriteJson(res, 200, recRes);
                                return;
                            }
                            if (action == "ready")
                            {
                                string err;
                                var rdyRes = _repo.AdminMarkOrderReadyForPickup(orderId, adminSess, out err);
                                if (rdyRes == null) { WriteError(res, 400, "MARK_READY_FAILED", err); return; }
                                WriteJson(res, 200, rdyRes);
                                return;
                            }
                            if (action == "collected")
                            {
                                string pickupCode = GetString(body, "pickupCode", "");
                                string err;
                                var colRes = _repo.AdminMarkOrderCollected(orderId, pickupCode, adminSess, out err);
                                if (colRes == null) { WriteError(res, 400, "COLLECTION_FAILED", err); return; }
                                WriteJson(res, 200, colRes);
                                return;
                            }
                            if (action == "override-settings")
                            {
                                string pageRange = GetString(body, "pageRange", "all");
                                int copies = GetInt(body, "copies", 1);
                                string duplexMode = GetString(body, "duplexMode", "OneSided");
                                string colorMode = GetString(body, "colorMode", "bw");
                                string paperSize = GetString(body, "paperSize", "A4");
                                string orientation = GetString(body, "orientation", "auto");
                                int pagesPerSheet = GetInt(body, "pagesPerSheet", 1);
                                bool collate = GetBool(body, "collate", true);

                                string err;
                                var ovRes = _repo.AdminOverrideOrderPrintSettings(
                                    orderId, pageRange, copies, duplexMode, colorMode, paperSize, orientation, pagesPerSheet, collate,
                                    Convert.ToString(adminSess["username"]), out err, GetString(body, "targetQueueName", null));
                                if (ovRes == null) { WriteError(res, 400, "OVERRIDE_FAILED", err); return; }
                                WriteJson(res, 200, ovRes);
                                return;
                            }
                        }
                    }

                    if (method == "POST" && path == "/api/admin/change-password")
                    {
                        var body = ReadJsonBody(req);
                        string curPass = GetString(body, "currentPassword", "");
                        string newPass = GetString(body, "newPassword", "");
                        string uName = Convert.ToString(adminSess["username"]);
                        string err;
                        if (!_repo.ChangeAdminPassword(uName, curPass, newPass, out err))
                        {
                            WriteError(res, 400, "PASSWORD_CHANGE_FAILED", err);
                            return;
                        }
                        WriteJson(res, 200, new Dictionary<string, object>
                        {
                            { "success", true },
                            { "message", "Store password updated successfully." }
                        });
                        return;
                    }
                }

                // Authenticated Worker API Endpoints (/api/worker/*)
                if (path.StartsWith("/api/worker/"))
                {
                    string workerToken = req.Headers["X-Worker-Token"] ?? "";
                    if (!_repo.ValidateWorkerToken(workerToken))
                    {
                        WriteError(res, 401, "WORKER_UNAUTHORIZED", "Unpaired or unauthorized worker token.");
                        return;
                    }

                    if (method == "POST" && path == "/api/worker/claim")
                    {
                        var claim = _repo.ClaimNextQueuedJob(30);
                        WriteJson(res, 200, claim ?? new Dictionary<string, object> { { "claimed", false } });
                        return;
                    }

                    if (method == "GET" && path.StartsWith("/api/worker/jobs/") && path.EndsWith("/download"))
                    {
                        string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                        long jobId = long.Parse(segs[3], CultureInfo.InvariantCulture);
                        string leaseTok = req.QueryString["leaseToken"] ?? "";
                        string dlErr;
                        byte[] pdfBytes = _repo.GetJobPdfBytesForWorker(jobId, leaseTok, out dlErr);
                        if (pdfBytes == null)
                        {
                            WriteError(res, 403, "DOWNLOAD_DENIED", dlErr);
                            return;
                        }
                        WriteBytes(res, 200, "application/pdf", pdfBytes);
                        return;
                    }

                    if (method == "POST" && path.StartsWith("/api/worker/jobs/") && path.EndsWith("/events"))
                    {
                        string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                        long jobId = long.Parse(segs[3], CultureInfo.InvariantCulture);
                        var body = ReadJsonBody(req);
                        string leaseTok = GetString(body, "leaseToken", "");
                        string newState = GetString(body, "state", "");
                        int? spoolId = body.ContainsKey("windowsSpoolerJobId") && body["windowsSpoolerJobId"] != null
                            ? (int?)GetInt(body, "windowsSpoolerJobId", 1)
                            : null;
                        string details = GetString(body, "details", "");

                        string evErr;
                        var evRes = _repo.RecordWorkerJobEvent(jobId, leaseTok, newState, spoolId, details, out evErr);
                        if (evRes == null)
                        {
                            WriteError(res, 400, "WORKER_EVENT_REJECTED", evErr);
                            return;
                        }
                        WriteJson(res, 200, evRes);
                        return;
                    }
                }

                // SPA Fallback for any store slug route (e.g. GET /midtownstationary or GET /sharma-xerox)
                if (method == "GET" && !path.StartsWith("/api/") && !path.Contains("."))
                {
                    ServeStaticHtml(res, File.Exists(Path.Combine(_webRoot, "kiosk.html")) ? "kiosk.html" : "index.html");
                    return;
                }

                WriteError(res, 404, "NOT_FOUND", "Endpoint not found: " + method + " " + path);
            }
            catch (Exception ex)
            {
                WriteError(res, 500, "INTERNAL_SERVER_ERROR", ex.Message);
            }
        }

        private void AutoApproveAndDispatchPaidOrder(long orderId, string reason, string targetQueue = null)
        {
            try
            {
                var sysAdmin = new Dictionary<string, object>
                {
                    { "user_id", 1L },
                    { "username", "printaway-auto-atm" },
                    { "role", "owner" }
                };
                int st;
                string err;
                var appRes = _repo.AdminApproveOrder(orderId, sysAdmin, reason ?? "Auto-Print ATM immediate release", out st, out err, targetQueue);
                if (appRes != null && _worker != null)
                {
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { _worker.RunSingleCycle(); } catch { }
                    });
                }
                else if (!string.IsNullOrEmpty(err))
                {
                    Console.WriteLine("[AutoApprove] Order #" + orderId + " notice: " + err);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[AutoApprove] Order #" + orderId + " exception: " + ex.Message);
            }
        }

        private bool HandleKioskDesktopBridgeRoutes(HttpListenerRequest req, HttpListenerResponse res, string method, string rawPath)
        {
            string path = rawPath;
            while (path.StartsWith("/api/api/", StringComparison.OrdinalIgnoreCase))
            {
                path = path.Substring(4);
            }
            if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
            {
                path = "/api" + path;
            }

            // 1. Auth Token Refresh
            if (path == "/api/users/token/refresh")
            {
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "access", "printaway-native-station-jwt-token" },
                    { "refresh", "printaway-native-station-refresh-token" }
                });
                return true;
            }

            // The kiosk asks for a PDF preview before it submits the print order.
            if (method == "POST" && path == "/api/customer/kiosk-convert-doc")
            {
                const long MaxConvertBytes = 50L * 1024 * 1024;
                if (req.ContentLength64 > MaxConvertBytes)
                {
                    WriteKioskError(res, 413, "FILE_TOO_LARGE", "The document must be smaller than 50 MB.");
                    return true;
                }
                byte[] body;
                bool exceededLimit;
                body = ReadBoundedRequestBytes(req.InputStream, MaxConvertBytes, out exceededLimit);
                if (exceededLimit)
                {
                    WriteKioskError(res, 413, "FILE_TOO_LARGE", "The document must be smaller than 50 MB.");
                    return true;
                }
                var form = ParseMultipartForm(body, req.ContentType);
                if (form.FileCount != 1 || form.FileBytes == null || form.FileBytes.Length == 0)
                {
                    WriteKioskError(res, 400, "FILE_REQUIRED", "Please select one document to convert.");
                    return true;
                }
                string filename = form.FileName ?? "document";
                byte[] pdf = form.FileBytes;
                string conversionError = null;
                bool alreadyPdf = PdfAndPrinterEngine.IsPdfBytes(pdf);
                if (!alreadyPdf)
                {
                    if (PdfAndPrinterEngine.IsImageBytes(pdf) || PdfAndPrinterEngine.IsImageExtension(filename))
                        pdf = PdfAndPrinterEngine.ConvertImageToA4Pdf(pdf);
                    else if (PdfAndPrinterEngine.IsOfficeDocExtension(filename) || PdfAndPrinterEngine.IsRtfBytes(pdf) || PdfAndPrinterEngine.IsZipArchiveBytes(pdf))
                        pdf = PdfAndPrinterEngine.ConvertDocumentToA4Pdf(filename, pdf, out conversionError);
                    else if (PdfAndPrinterEngine.IsTextExtension(filename))
                        pdf = PdfAndPrinterEngine.ConvertTextToA4Pdf(pdf);
                }
                if ((pdf == null || pdf.Length == 0) && !string.IsNullOrEmpty(conversionError))
                {
                    _repo.LogAudit(null, "station", "kiosk", "DOCUMENT_CONVERSION_FAILED", null, null, conversionError);
                    WriteKioskError(res, 400, "CONVERSION_FAILED", conversionError);
                    return true;
                }
                var validation = PdfAndPrinterEngine.ValidatePdf(pdf);
                if (!validation.IsValid)
                {
                    _repo.LogAudit(null, "station", "kiosk", "DOCUMENT_CONVERSION_FAILED", null, null, validation.ErrorCode);
                    WriteKioskError(res, 400, "CONVERSION_FAILED", conversionError ?? validation.ErrorMessage);
                    return true;
                }
                bool converted = !alreadyPdf && !filename.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase);
                if (converted)
                {
                    _repo.LogAudit(null, "station", "kiosk", "DOCUMENT_CONVERTED_TO_PDF", null, null,
                        validation.PageCount.ToString(CultureInfo.InvariantCulture) + " page(s)");
                }
                res.Headers["X-Page-Count"] = validation.PageCount.ToString(CultureInfo.InvariantCulture);
                res.Headers["X-Is-Converted"] = converted ? "true" : "false";
                res.Headers["Access-Control-Expose-Headers"] = "X-Page-Count, X-Is-Converted";
                WriteBytes(res, 200, "application/pdf", pdf);
                return true;
            }

            if (method == "POST" && path == "/api/customer/kiosk-unlock-pdf")
            {
                const long MaxUnlockBytes = 50L * 1024 * 1024;
                if (req.ContentLength64 > MaxUnlockBytes)
                {
                    WriteKioskError(res, 413, "FILE_TOO_LARGE", "The PDF must be smaller than 50 MB.");
                    return true;
                }
                bool exceededLimit;
                byte[] body = ReadBoundedRequestBytes(req.InputStream, MaxUnlockBytes, out exceededLimit);
                if (exceededLimit)
                {
                    WriteKioskError(res, 413, "FILE_TOO_LARGE", "The PDF must be smaller than 50 MB.");
                    return true;
                }
                var form = ParseMultipartForm(body, req.ContentType);
                if (form.FileBytes == null || form.FileBytes.Length == 0)
                {
                    WriteKioskError(res, 400, "FILE_REQUIRED", "Please attach a PDF file.");
                    return true;
                }
                var validation = PdfAndPrinterEngine.ValidatePdf(form.FileBytes);
                if (validation.IsValid)
                {
                    res.Headers["X-Page-Count"] = validation.PageCount.ToString(CultureInfo.InvariantCulture);
                    res.Headers["Access-Control-Expose-Headers"] = "X-Page-Count";
                    WriteBytes(res, 200, "application/pdf", form.FileBytes);
                    return true;
                }
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "is_locked", true },
                    { "message", "This PDF is password-protected or encrypted. Please export/print an unlocked copy and upload again." }
                });
                return true;
            }

            // 2. Sample or Order File Streaming (from PrintAway Private Vault, ScanDrop-style headers & download support)
            if ((method == "GET" || method == "HEAD") && (path == "/api/sample-pdf" || path.StartsWith("/api/files/") || path == "/api/vendor/orders/view-file"))
            {
                if (path == "/api/sample-pdf")
                {
                    byte[] sampleBytes = PdfAndPrinterEngine.GenerateSamplePdfBytes(4, "PrintAway Print ATM Document");
                    StreamFileResponse(req, res, method, sampleBytes, "PrintAway_Sample_Document.pdf", false);
                    return true;
                }

                string fileTarget = path.StartsWith("/api/files/")
                    ? path.Substring("/api/files/".Length)
                    : ExtractLocalFileSegmentFromUrl(req.QueryString["url"]);

                long oid;
                long ofid;
                string requestedName;
                if (!TryParseOrderFileSegment(fileTarget, out oid, out ofid, out requestedName))
                {
                    WriteError(res, 400, "INVALID_FILE_PATH", "Invalid order file reference.");
                    return true;
                }

                string dbFileName, fErr;
                byte[] fileBytes = ofid > 0
                    ? _repo.GetOrderFilePdfBytesByOrderFileId(oid, ofid, out dbFileName, out fErr)
                    : _repo.GetOrderPdfBytesForAdmin(oid, out dbFileName, out fErr);
                if (fileBytes == null || fileBytes.Length == 0)
                {
                    bool isPurged = !string.IsNullOrEmpty(fErr) && fErr.IndexOf("purged", StringComparison.OrdinalIgnoreCase) >= 0;
                    WriteError(res, isPurged ? 410 : 404, isPurged ? "FILE_EXPIRED" : "FILE_NOT_FOUND", fErr ?? "File not found on station vault.");
                    return true;
                }

                string finalName = !string.IsNullOrWhiteSpace(dbFileName) ? dbFileName : requestedName;
                if (string.IsNullOrWhiteSpace(finalName)) finalName = "PrintAway_Order_" + oid + ".pdf";
                bool forceDownload = string.Equals(req.QueryString["download"], "1", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(req.QueryString["download"], "true", StringComparison.OrdinalIgnoreCase);

                StreamFileResponse(req, res, method, fileBytes, finalName, forceDownload);
                return true;
            }

            // Read live PrintAway Shop Status & Pricing from SQLite
            var shopStatus = _repo.GetShopAndAvailabilityStatus();
            string shopSlug = (shopStatus != null && shopStatus.ContainsKey("shopId") && shopStatus["shopId"] != null)
                ? Convert.ToString(shopStatus["shopId"])
                : "local-station";
            string shopName = (shopStatus != null && shopStatus.ContainsKey("shopName") && shopStatus["shopName"] != null)
                ? Convert.ToString(shopStatus["shopName"])
                : "PrintAway Smart Xerox & Print ATM";
            string upiVpa = (shopStatus != null && shopStatus.ContainsKey("upiVpa") && shopStatus["upiVpa"] != null)
                ? Convert.ToString(shopStatus["upiVpa"])
                : "printaway@upi";

            double bwSimplex = 2.0, bwDuplex = 1.5, colSimplex = 10.0, colDuplex = 8.0;
            if (shopStatus != null && shopStatus.ContainsKey("pricing") && shopStatus["pricing"] is Dictionary<string, object>)
            {
                var pr = (Dictionary<string, object>)shopStatus["pricing"];
                bwSimplex = GetDouble(pr, "simplexPerSideInr", 2.0);
                bwDuplex = GetDouble(pr, "duplexPerSideInr", 1.5);
                colSimplex = GetDouble(pr, "colorSimplexPerSideInr", 10.0);
                colDuplex = GetDouble(pr, "colorDuplexPerSideInr", 8.0);
            }

            var catalogProducts = new List<Dictionary<string, object>>
            {
                new Dictionary<string, object> { { "id", 9001 }, { "name", "Classmate Pulse Spiral Notebook (A4, 300 Pages)" }, { "price", "160.00" }, { "sales_price", "160.00" }, { "selling_price", "160.00" }, { "mrp", "190.00" }, { "discount", "16" }, { "product_type", "product" }, { "category_name", "Stationery & Supplies" }, { "category", 10 }, { "unit", "piece" }, { "track_stock", true }, { "stock_cached", 45 }, { "available_stock", 45 }, { "stock", 45 }, { "description", "Single line ruled 300 pages premium paper notebook with twin-wire spiral binding." } },
                new Dictionary<string, object> { { "id", 9002 }, { "name", "Reynolds 045 Fine Carbure Ball Pen (Pack of 5)" }, { "price", "50.00" }, { "sales_price", "50.00" }, { "selling_price", "50.00" }, { "mrp", "60.00" }, { "discount", "17" }, { "product_type", "product" }, { "category_name", "Stationery & Supplies" }, { "category", 10 }, { "unit", "pack" }, { "track_stock", true }, { "stock_cached", 100 }, { "available_stock", 100 }, { "stock", 100 }, { "description", "Classic fine carbure ballpoint pens with ultra-smooth 0.7mm tip." } },
                new Dictionary<string, object> { { "id", 9005 }, { "name", "Instant Passport Photos (8 to 36 Copies)" }, { "price", "50.00" }, { "sales_price", "50.00" }, { "selling_price", "50.00" }, { "mrp", "80.00" }, { "discount", "38" }, { "product_type", "print" }, { "is_customize", true }, { "category_name", "Custom Prints & Gifts" }, { "category", 20 }, { "unit", "sheet" }, { "available_stock", 999 }, { "stock", 999 }, { "description", "Biometric passport photos with background removal and 4x6 / A4 sheet tiling." } },
                new Dictionary<string, object> { { "id", 9006 }, { "name", "CR80 Smart PVC ID Card (300 DPI Glossy)" }, { "price", "40.00" }, { "sales_price", "40.00" }, { "selling_price", "40.00" }, { "mrp", "60.00" }, { "discount", "33" }, { "product_type", "print" }, { "is_customize", true }, { "category_name", "Custom Prints & Gifts" }, { "category", 20 }, { "unit", "card" }, { "available_stock", 999 }, { "stock", 999 }, { "description", "Waterproof CR80 smart PVC card print for Aadhaar, PAN, Voter ID, Driving Licence." } },
                new Dictionary<string, object> { { "id", 9008 }, { "name", "Aadhaar / PAN Citizen Service Assistance" }, { "price", "50.00" }, { "sales_price", "50.00" }, { "selling_price", "50.00" }, { "mrp", "50.00" }, { "discount", "0" }, { "product_type", "service" }, { "category_name", "Citizen Services & Queue" }, { "category", 30 }, { "unit", "service" }, { "govt_fee", "50.00" }, { "service_charge", "0.00" }, { "estimated_duration_minutes", 15 }, { "allow_pre_booking", true }, { "description", "Fast-track citizen portal service assistance and queue token." } },
                new Dictionary<string, object> { { "id", 9011 }, { "name", "A4 High-Speed Xerox & Document Print (B&W / Color)" }, { "price", "2.00" }, { "sales_price", "2.00" }, { "selling_price", "2.00" }, { "mrp", "3.00" }, { "discount", "33" }, { "product_type", "print" }, { "is_customize", false }, { "category_name", "Document & Paper Prints" }, { "category", 40 }, { "unit", "page" }, { "description", "Laser-grade crisp text and vibrant graphic reproduction on 75 GSM paper." } }
            };

            // 3. Customer Kiosk Store Config & Pricing Matrix (GET /customer/kiosk-pricing/<slug>/ or /api/customer/kiosk/store/<slug>/)
            if (method == "GET" && (path.StartsWith("/api/customer/kiosk-pricing") || path.StartsWith("/api/customer/kiosk/store/")))
            {
                string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (segs.Length == 6 && segs[5] == "catalog")
                {
                    WriteJson(res, 200, new Dictionary<string, object>
                    {
                        { "results", catalogProducts },
                        { "products", catalogProducts }
                    });
                    return true;
                }

                string requestedSlug = segs.Length >= 4 ? segs[segs.Length - 1] : shopSlug;
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "status", "success" },
                    { "id", 777 },
                    { "business_name", shopName },
                    { "slug", requestedSlug },
                    { "upi_id", upiVpa },
                    { "is_open", true },
                    { "kiosk_enabled", true },
                    { "kiosk_payment_mode", "cash" },
                    { "kiosk_auto_print", true },
                    { "store", new Dictionary<string, object>
                        {
                            { "id", 777 },
                            { "name", shopName },
                            { "storetag", requestedSlug },
                            { "handle", requestedSlug },
                            { "profile_image", BuildShopProfileImageUrl(req, true) },
                            { "banner_image", null },
                            { "mobile", "9876543210" },
                            { "upi_id", upiVpa },
                            { "account_holder", shopName },
                            { "is_online", true },
                            { "store_mode", "ecommerce" },
                            { "is_ecommerce_mode", true },
                            { "pg_enabled", false },
                            { "private_catalog", false },
                            { "kiosk_enabled", true },
                            { "is_queue_enabled", true },
                            { "queue_enabled", true },
                            { "convenience_fee_enabled", false },
                            { "convenience_fee_amount", 0 },
                            { "allow_counter_payment", true },
                            { "allow_online_payment", false },
                            { "is_xerox", true },
                            { "plan_capabilities", new Dictionary<string, object>
                                {
                                    { "tier", "pro" },
                                    { "orders_limit", null },
                                    { "orders_soft_grace_limit", null },
                                    { "max_printers", null },
                                    { "max_pdf_size_mb", 250 },
                                    { "max_doc_size_mb", 50 },
                                    { "max_img_size_mb", 50 },
                                    { "allowed_file_types", new[] { "pdf", "docx", "doc", "pptx", "ppt", "xlsx", "xls", "jpg", "jpeg", "png", "webp" } },
                                    { "poll_interval_ms", 4000 },
                                    { "quick_flow_only", false },
                                    { "allow_file_level_mode", true },
                                    { "allow_other_products", true },
                                    { "allow_studios", true },
                                    { "allow_addons", true },
                                    { "allow_office_convert", true },
                                    { "allow_convenience_fee", false },
                                    { "allow_auto_mode", true },
                                    { "allow_tray_separator", true },
                                    { "allow_customer_kiosk_mode", true },
                                    { "allow_split_qr_standees", true }
                                }
                            },
                            { "is_gst_registered", false },
                            { "has_gstin", false },
                            { "gstin", "" }
                        }
                    },
                    { "kiosk_product", new Dictionary<string, object> { { "id", 101 }, { "name", "Document Printing & Photocopy" }, { "product_type", "printing" }, { "hsn", "49011010" }, { "gst_rate", 18 }, { "unit", "page" }, { "is_kiosk_only", true } } },
                    { "kiosk_products", new Dictionary<string, object>
                        {
                            { "bw", new Dictionary<string, object> { { "id", 101 }, { "name", "Black & White Document Print" }, { "product_type", "printing" }, { "hsn", "49011010" }, { "gst_rate", 18 }, { "unit", "page" }, { "is_kiosk_only", true } } },
                            { "color", new Dictionary<string, object> { { "id", 102 }, { "name", "Color Document Print" }, { "product_type", "printing" }, { "hsn", "49011020" }, { "gst_rate", 18 }, { "unit", "page" }, { "is_kiosk_only", true } } }
                        }
                    },
                    { "pricing_matrix", new Dictionary<string, object>
                        {
                            { "bw", new Dictionary<string, object>
                                {
                                    { "single", new object[]
                                        {
                                            new Dictionary<string, object> { { "id", 1 }, { "min_pages", 1 }, { "max_pages", 20 }, { "price_per_page", bwSimplex } },
                                            new Dictionary<string, object> { { "id", 2 }, { "min_pages", 21 }, { "max_pages", 999999 }, { "price_per_page", Math.Max(1.0, bwSimplex - 0.5) } }
                                        }
                                    },
                                    { "both", new object[]
                                        {
                                            new Dictionary<string, object> { { "id", 3 }, { "min_pages", 1 }, { "max_pages", 20 }, { "price_per_page", bwDuplex } },
                                            new Dictionary<string, object> { { "id", 4 }, { "min_pages", 21 }, { "max_pages", 999999 }, { "price_per_page", Math.Max(0.8, bwDuplex - 0.3) } }
                                        }
                                    }
                                }
                            },
                            { "color", new Dictionary<string, object>
                                {
                                    { "single", new object[]
                                        {
                                            new Dictionary<string, object> { { "id", 5 }, { "min_pages", 1 }, { "max_pages", 20 }, { "price_per_page", colSimplex } },
                                            new Dictionary<string, object> { { "id", 6 }, { "min_pages", 21 }, { "max_pages", 999999 }, { "price_per_page", Math.Max(5.0, colSimplex - 2.0) } }
                                        }
                                    },
                                    { "both", new object[]
                                        {
                                            new Dictionary<string, object> { { "id", 7 }, { "min_pages", 1 }, { "max_pages", 20 }, { "price_per_page", colDuplex } },
                                            new Dictionary<string, object> { { "id", 8 }, { "min_pages", 21 }, { "max_pages", 999999 }, { "price_per_page", Math.Max(4.0, colDuplex - 1.5) } }
                                        }
                                    }
                                }
                            }
                        }
                    },
                    { "hardware_constraints", new Dictionary<string, object>
                        {
                            { "supported_paper_sizes", new[] { "A4", "Legal", "Letter", "A3" } },
                            { "max_file_size_mb", 50 },
                            { "allowed_file_types", new[] { "pdf", "doc", "docx", "jpg", "jpeg", "png", "webp" } },
                            { "supports_duplex", true },
                            { "supports_color", true }
                        }
                    },
                    { "addons", new object[]
                        {
                            new Dictionary<string, object> { { "id", 1 }, { "name", "Corner Staple (Free)" }, { "price_per_unit", 0 }, { "description", "Single metal corner staple" } },
                            new Dictionary<string, object> { { "id", 2 }, { "name", "Spiral Binding" }, { "price_per_unit", 25 }, { "description", "Plastic spiral binding with PVC sheet" } },
                            new Dictionary<string, object> { { "id", 3 }, { "name", "Lamination (A4)" }, { "price_per_unit", 20 }, { "description", "Thermal waterproof pouch lamination" } }
                        }
                    },
                    { "passport", new Dictionary<string, object>
                        {
                            { "is_enabled", true },
                            { "product_id", 104 },
                            { "name", "Passport Size Studio Photos (Set of 8, 16, 32, 64)" },
                            { "image", "/assets/default-kiosk-store-CZQf1-2k.png" },
                            { "default_paper", "4x6" },
                            { "variants", new object[]
                                {
                                    new Dictionary<string, object> { { "id", 1 }, { "size", "Set of 8 Photos" }, { "name", "Set of 8 Photos" }, { "price", 50 }, { "is_active", true } },
                                    new Dictionary<string, object> { { "id", 2 }, { "size", "Set of 16 Photos" }, { "name", "Set of 16 Photos" }, { "price", 80 }, { "is_active", true } },
                                    new Dictionary<string, object> { { "id", 3 }, { "size", "Set of 32 Photos" }, { "name", "Set of 32 Photos" }, { "price", 120 }, { "is_active", true } }
                                }
                            }
                        }
                    }
                });
                return true;
            }

            if (method == "GET" && path == "/api/customer/list-products")
            {
                WriteJson(res, 200, catalogProducts);
                return true;
            }

            // 4. Customer Kiosk Order Creation (Unlimited Multi-Document + ScanDrop pre-uploaded tokens + client_request_id idempotency)
            if (method == "POST" && (path == "/api/bridge/push-kiosk-order" || path == "/api/customer/kiosk-order" || path == "/api/customer/kiosk-store-order" || (path.StartsWith("/api/customer/kiosk/store/") && path.EndsWith("/order"))))
            {
                string customerName = "Walk-in Kiosk Customer";
                string customerPhone = "9876543210";
                int defaultPages = 4;
                int defaultCopies = 1;
                string defaultColor = "bw";
                string defaultSides = "double";
                string defaultPaper = "A4";
                string paymentMode = "counter_direct";
                string fallbackFileName = "Kiosk_Print_Document.pdf";
                string uploadedFileToken = null;
                string uploadedFilesJson = null;
                string clientRequestId = req.Headers["X-Idempotency-Key"];
                string defaultPageRange = "all";
                MultipartFormResult mp = null;
                Dictionary<string, object> jsonBody = null;

                string ct = req.ContentType ?? "";
                if (ct.IndexOf("multipart/form-data", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    byte[] rawBytes;
                    using (var ms = new MemoryStream())
                    {
                        req.InputStream.CopyTo(ms);
                        rawBytes = ms.ToArray();
                    }
                    mp = ParseMultipartForm(rawBytes, ct);
                    if (mp != null)
                    {
                        if (!string.IsNullOrWhiteSpace(mp.FileName)) fallbackFileName = mp.FileName;
                        string val;
                        if (mp.Fields.TryGetValue("uploaded_files", out val) && !string.IsNullOrWhiteSpace(val)) uploadedFilesJson = val.Trim();
                        if (mp.Fields.TryGetValue("uploaded_file_token", out val) && !string.IsNullOrWhiteSpace(val)) uploadedFileToken = val.Trim();
                        else if (mp.Fields.TryGetValue("file_token", out val) && !string.IsNullOrWhiteSpace(val)) uploadedFileToken = val.Trim();
                        if (mp.Fields.TryGetValue("uploaded_file_name", out val) && !string.IsNullOrWhiteSpace(val)) fallbackFileName = val.Trim();
                        else if (mp.Fields.TryGetValue("file_name", out val) && !string.IsNullOrWhiteSpace(val)) fallbackFileName = val.Trim();
                        if (mp.Fields.TryGetValue("client_request_id", out val) && !string.IsNullOrWhiteSpace(val)) clientRequestId = val.Trim();

                        if (mp.Fields.TryGetValue("customer_name", out val) && !string.IsNullOrWhiteSpace(val)) customerName = val;
                        if ((mp.Fields.TryGetValue("customer_phone", out val) || mp.Fields.TryGetValue("customer_mobile", out val)) && !string.IsNullOrWhiteSpace(val)) customerPhone = val;
                        if (mp.Fields.TryGetValue("color_mode", out val) && !string.IsNullOrWhiteSpace(val)) defaultColor = val;
                        if (mp.Fields.TryGetValue("sides", out val) && !string.IsNullOrWhiteSpace(val)) defaultSides = val;
                        if (mp.Fields.TryGetValue("paper_size", out val) && !string.IsNullOrWhiteSpace(val)) defaultPaper = val;
                        if ((mp.Fields.TryGetValue("payment_mode", out val) || mp.Fields.TryGetValue("payment_method", out val)) && !string.IsNullOrWhiteSpace(val)) paymentMode = val;
                        int pVal;
                        if (mp.Fields.TryGetValue("copies", out val) && int.TryParse(val, out pVal)) defaultCopies = Math.Max(1, pVal);
                        if (mp.Fields.TryGetValue("total_pages", out val) && int.TryParse(val, out pVal)) defaultPages = Math.Max(1, pVal);

                        string printJobJson;
                        if (mp.Fields.TryGetValue("print_job", out printJobJson) && !string.IsNullOrWhiteSpace(printJobJson))
                        {
                            try
                            {
                                var pj = _json.Deserialize<Dictionary<string, object>>(printJobJson);
                                if (pj != null)
                                {
                                    defaultColor = GetString(pj, "color_mode", defaultColor);
                                    defaultSides = GetString(pj, "print_type", GetString(pj, "sided", defaultSides));
                                    customerName = GetString(pj, "customer_name", customerName);
                                    customerPhone = GetString(pj, "customer_mobile", customerPhone);
                                    defaultPaper = GetString(pj, "page_size", defaultPaper);
                                    defaultCopies = Math.Max(1, GetInt(pj, "number_of_copies", defaultCopies));
                                    defaultPages = Math.Max(1, GetInt(pj, "total_pages", defaultPages));
                                    paymentMode = GetString(pj, "payment_method", paymentMode);
                                    if (string.IsNullOrWhiteSpace(clientRequestId))
                                        clientRequestId = GetString(pj, "client_request_id", clientRequestId);
                                }
                            }
                            catch { }
                        }
                    }
                }
                else
                {
                    jsonBody = ReadJsonBody(req);
                    customerName = GetString(jsonBody, "customer_name", customerName);
                    customerPhone = GetString(jsonBody, "customer_phone", GetString(jsonBody, "customer_mobile", customerPhone));
                    defaultPages = Math.Max(1, GetInt(jsonBody, "total_pages", 4));
                    defaultCopies = Math.Max(1, GetInt(jsonBody, "copies", 1));
                    defaultColor = GetString(jsonBody, "color_mode", "bw");
                    defaultSides = GetString(jsonBody, "sides", "double");
                    defaultPaper = GetString(jsonBody, "paper_size", "A4");
                    paymentMode = GetString(jsonBody, "payment_mode", GetString(jsonBody, "payment_method", "online"));
                    fallbackFileName = GetString(jsonBody, "file_name", GetString(jsonBody, "uploaded_file_name", fallbackFileName));
                    uploadedFileToken = GetString(jsonBody, "uploaded_file_token", GetString(jsonBody, "file_token", uploadedFileToken));
                    if (string.IsNullOrWhiteSpace(clientRequestId))
                        clientRequestId = GetString(jsonBody, "client_request_id", clientRequestId);
                }

                // Collect unlimited 1..N submitted documents from chunked tokens or direct multipart parts
                var submittedDocs = new List<KioskSubmittedDoc>();
                if (!string.IsNullOrWhiteSpace(uploadedFilesJson))
                {
                    try
                    {
                        var arr = _json.Deserialize<object[]>(uploadedFilesJson);
                        if (arr != null)
                        {
                            for (int i = 0; i < arr.Length; i++)
                            {
                                var item = arr[i] as Dictionary<string, object>;
                                if (item == null) continue;
                                int idx = GetInt(item, "index", i);
                                string tok = GetString(item, "fileToken", GetString(item, "file_token", ""));
                                string fnm = GetString(item, "fileName", GetString(item, "file_name", fallbackFileName));
                                if (!string.IsNullOrWhiteSpace(tok))
                                {
                                    submittedDocs.Add(new KioskSubmittedDoc { Index = idx, FileToken = tok.Trim(), FileName = fnm });
                                }
                            }
                        }
                    }
                    catch { }
                }
                else if (jsonBody != null && jsonBody.ContainsKey("uploaded_files") && jsonBody["uploaded_files"] is System.Collections.IList)
                {
                    var list = (System.Collections.IList)jsonBody["uploaded_files"];
                    for (int i = 0; i < list.Count; i++)
                    {
                        var item = list[i] as Dictionary<string, object>;
                        if (item == null) continue;
                        int idx = GetInt(item, "index", i);
                        string tok = GetString(item, "fileToken", GetString(item, "file_token", ""));
                        string fnm = GetString(item, "fileName", GetString(item, "file_name", fallbackFileName));
                        if (!string.IsNullOrWhiteSpace(tok))
                        {
                            submittedDocs.Add(new KioskSubmittedDoc
                            {
                                Index = idx,
                                FileToken = tok.Trim(),
                                FileName = fnm,
                                Copies = Math.Max(1, GetInt(item, "copies", GetInt(item, "number_of_copies", defaultCopies))),
                                ColorMode = GetString(item, "color_mode", defaultColor),
                                Sides = GetString(item, "sided", GetString(item, "sides", defaultSides)),
                                PaperSize = GetString(item, "page_size", GetString(item, "paper_size", defaultPaper)),
                                PageRange = GetString(item, "page_numbers", defaultPageRange),
                                Instructions = GetString(item, "instructions", "")
                            });
                        }
                    }
                }
                else if (mp != null && mp.Files.Count > 0)
                {
                    for (int i = 0; i < mp.Files.Count; i++)
                    {
                        var part = mp.Files[i];
                        if (part.Bytes == null || part.Bytes.Length == 0) continue;
                        int idx = ExtractFileIndexFromFieldName(part.FieldName, i);
                        submittedDocs.Add(new KioskSubmittedDoc
                        {
                            Index = idx,
                            RawBytes = part.Bytes,
                            FileName = !string.IsNullOrWhiteSpace(part.FileName) ? part.FileName : fallbackFileName
                        });
                    }
                }
                else if (!string.IsNullOrWhiteSpace(uploadedFileToken))
                {
                    submittedDocs.Add(new KioskSubmittedDoc
                    {
                        Index = 0,
                        FileToken = uploadedFileToken.Trim(),
                        FileName = fallbackFileName
                    });
                }

                // Populate per-file settings from multipart fields (files[i].*) with order defaults as fallback
                foreach (var doc in submittedDocs)
                {
                    string prefix = "files[" + doc.Index + "].";
                    if (string.IsNullOrWhiteSpace(doc.ColorMode)) doc.ColorMode = defaultColor;
                    if (string.IsNullOrWhiteSpace(doc.Sides)) doc.Sides = defaultSides;
                    if (string.IsNullOrWhiteSpace(doc.PaperSize)) doc.PaperSize = defaultPaper;
                    if (string.IsNullOrWhiteSpace(doc.PageRange)) doc.PageRange = defaultPageRange;
                    if (doc.Copies <= 0) doc.Copies = defaultCopies;

                    if (mp != null && mp.Fields != null)
                    {
                        string fv;
                        int iv;
                        if (mp.Fields.TryGetValue(prefix + "number_of_copies", out fv) && int.TryParse(fv, out iv)) doc.Copies = Math.Max(1, iv);
                        if (mp.Fields.TryGetValue(prefix + "color_mode", out fv) && !string.IsNullOrWhiteSpace(fv)) doc.ColorMode = fv.Trim();
                        if (mp.Fields.TryGetValue(prefix + "sided", out fv) && !string.IsNullOrWhiteSpace(fv)) doc.Sides = fv.Trim();
                        if (mp.Fields.TryGetValue(prefix + "page_size", out fv) && !string.IsNullOrWhiteSpace(fv)) doc.PaperSize = fv.Trim();
                        if (mp.Fields.TryGetValue(prefix + "page_numbers", out fv) && !string.IsNullOrWhiteSpace(fv)) doc.PageRange = fv.Trim();
                        if (mp.Fields.TryGetValue(prefix + "instructions", out fv) && !string.IsNullOrWhiteSpace(fv)) doc.Instructions = fv.Trim();
                    }
                }

                object reqLock = string.IsNullOrWhiteSpace(clientRequestId)
                    ? new object()
                    : _kioskOrderLocks.GetOrAdd(clientRequestId.Trim(), _ => new object());

                lock (reqLock)
                {
                    // Idempotency check: if a previous attempt created this order, return it immediately with zero duplicates
                    if (!string.IsNullOrWhiteSpace(clientRequestId))
                    {
                        long existingId = _repo.FindOrderIdByClientRequestId(clientRequestId);
                        if (existingId > 0)
                        {
                            var existingPayload = BuildKioskOrderResponse(existingId, paymentMode);
                            if (existingPayload != null)
                            {
                                existingPayload["deduplicated"] = true;
                                WriteJson(res, 200, existingPayload);
                                return true;
                            }
                        }
                    }

                    bool isCounterCash = string.IsNullOrWhiteSpace(paymentMode)
                        || string.Equals(paymentMode, "counter_direct", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "counter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "cash", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "pay_at_counter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "cash_at_counter", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "counter_cash", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "pay_later", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(paymentMode, "offline", StringComparison.OrdinalIgnoreCase);
                    if (!isCounterCash)
                    {
                        WriteKioskError(res, 400, "PAYMENT_UNAVAILABLE", "Online payment is unavailable for kiosk orders. Please select payment at the counter.");
                        return true;
                    }

                    if (submittedDocs.Count == 0)
                    {
                        WriteKioskError(res, 400, "FILE_REQUIRED", "Please attach a document to print.");
                        return true;
                    }

                    var priceRule = _repo.GetActivePriceRule();
                    double bwSimplexRate = priceRule != null ? Convert.ToDouble(priceRule["simplex_per_side_inr"], CultureInfo.InvariantCulture) : 2.0;
                    double bwDuplexRate = priceRule != null ? Convert.ToDouble(priceRule["duplex_per_side_inr"], CultureInfo.InvariantCulture) : 1.5;
                    double minOrderCharge = priceRule != null ? Convert.ToDouble(priceRule["min_order_charge_inr"], CultureInfo.InvariantCulture) : 2.0;
                    double taxPercent = priceRule != null ? Convert.ToDouble(priceRule["tax_percent"], CultureInfo.InvariantCulture) : 0.0;
                    double colSimplexRate = (priceRule != null && priceRule.ContainsKey("color_simplex_per_side_inr") && priceRule["color_simplex_per_side_inr"] != null)
                        ? Convert.ToDouble(priceRule["color_simplex_per_side_inr"], CultureInfo.InvariantCulture) : 10.0;
                    double colDuplexRate = (priceRule != null && priceRule.ContainsKey("color_duplex_per_side_inr") && priceRule["color_duplex_per_side_inr"] != null)
                        ? Convert.ToDouble(priceRule["color_duplex_per_side_inr"], CultureInfo.InvariantCulture) : 8.0;

                    var attachedRows = new List<Dictionary<string, object>>();
                    double sumBaseInr = 0.0;
                    double sumTaxInr = 0.0;
                    double singleDocTotalInr = 0.0;
                    int combinedPrintedSides = 0;
                    int combinedPhysicalSheets = 0;
                    int totalImpressions = 0;
                    string firstFileToken = null;
                    int firstCopies = 1;
                    string firstDuplex = "OneSided";
                    string firstRange = "all";
                    string firstColor = "bw";
                    string firstPaper = "A4";

                    for (int di = 0; di < submittedDocs.Count; di++)
                    {
                        var doc = submittedDocs[di];
                        long fId;
                        string fToken;
                        string storedName;
                        int actualPages;

                        if (!string.IsNullOrWhiteSpace(doc.FileToken))
                        {
                            var existingFile = _repo.GetFileByToken(doc.FileToken);
                            if (existingFile == null)
                            {
                                WriteKioskError(res, 400, "FILE_NOT_FOUND", "Uploaded document session expired or not found. Please retry.");
                                return true;
                            }
                            fId = Convert.ToInt64(existingFile["id"], CultureInfo.InvariantCulture);
                            fToken = doc.FileToken;
                            storedName = !string.IsNullOrWhiteSpace(doc.FileName)
                                ? doc.FileName
                                : Convert.ToString(existingFile["original_filename_redacted"] ?? fallbackFileName);
                            actualPages = existingFile.ContainsKey("page_count") && existingFile["page_count"] != null
                                ? Convert.ToInt32(existingFile["page_count"], CultureInfo.InvariantCulture)
                                : defaultPages;
                        }
                        else
                        {
                            if (doc.RawBytes == null || doc.RawBytes.Length == 0)
                            {
                                WriteKioskError(res, 400, "FILE_REQUIRED", "One of the attached documents is empty.");
                                return true;
                            }
                            string errCode, errMsg;
                            var savedFile = _repo.SaveValidatedPdf(doc.FileName, doc.RawBytes, out errCode, out errMsg);
                            if (savedFile == null)
                            {
                                WriteKioskError(res, errCode == "SHOP_UNAVAILABLE" ? 503 : 400, errCode, errMsg);
                                return true;
                            }
                            fId = Convert.ToInt64(savedFile["fileId"], CultureInfo.InvariantCulture);
                            fToken = Convert.ToString(savedFile["fileToken"]);
                            storedName = Convert.ToString(savedFile["displayName"] ?? doc.FileName);
                            actualPages = Convert.ToInt32(savedFile["pageCount"], CultureInfo.InvariantCulture);
                        }

                        string dColor = string.Equals(doc.ColorMode, "color", StringComparison.OrdinalIgnoreCase) || string.Equals(doc.ColorMode, "colour", StringComparison.OrdinalIgnoreCase) ? "color" : "bw";
                        string dDuplex = (doc.Sides == "double" || doc.Sides == "both" || doc.Sides == "TwoSidedLongEdge") ? "TwoSidedLongEdge" : "OneSided";
                        string calcErr;
                        var qCalc = PdfAndPrinterEngine.CalculateQuote(
                            actualPages, doc.PageRange, doc.Copies, dDuplex,
                            bwSimplexRate, bwDuplexRate, minOrderCharge, taxPercent,
                            out calcErr, dColor, colSimplexRate, colDuplexRate,
                            doc.PaperSize, "auto", 1, true, 50);

                        if (qCalc == null)
                        {
                            WriteKioskError(res, 400, "INVALID_PRINT_OPTIONS", calcErr ?? "Invalid print configuration.");
                            return true;
                        }

                        if (di == 0)
                        {
                            firstFileToken = fToken;
                            firstCopies = doc.Copies;
                            firstDuplex = dDuplex;
                            firstRange = doc.PageRange;
                            firstColor = dColor;
                            firstPaper = doc.PaperSize;
                            singleDocTotalInr = qCalc.TotalAmountInr;
                        }

                        sumBaseInr += qCalc.BaseChargeInr;
                        sumTaxInr += qCalc.TaxAmountInr;
                        combinedPrintedSides += qCalc.TotalPrintedSides;
                        combinedPhysicalSheets += qCalc.TotalPhysicalSheets;
                        totalImpressions += Math.Max(1, qCalc.SelectedPageCount) * doc.Copies;

                        attachedRows.Add(new Dictionary<string, object>
                        {
                            { "fileIndex", di },
                            { "fileId", fId },
                            { "fileToken", fToken },
                            { "originalFilename", storedName },
                            { "pageCount", actualPages },
                            { "copies", doc.Copies },
                            { "colorMode", dColor },
                            { "duplexMode", dDuplex },
                            { "paperSize", doc.PaperSize },
                            { "pageRange", qCalc.NormalizedPageRange ?? doc.PageRange ?? "all" },
                            { "printedSides", qCalc.TotalPrintedSides },
                            { "physicalSheets", qCalc.TotalPhysicalSheets },
                            { "subtotalInr", Math.Round(qCalc.BaseChargeInr + qCalc.TaxAmountInr, 2) },
                            { "instructions", doc.Instructions ?? "" }
                        });
                    }

                    double combinedTotalInr = submittedDocs.Count == 1
                        ? singleDocTotalInr
                        : Math.Round(Math.Max(minOrderCharge, sumBaseInr) + sumTaxInr, 2);

                    string qErr;
                    var quote = _repo.CreateServerQuote(firstFileToken, firstCopies, firstDuplex, firstRange, out qErr, firstColor, firstPaper, "auto", 1, true);
                    string oErr = null;
                    var createdOrder = quote != null
                        ? _repo.CreateOrderAndPaymentIntent(Convert.ToString(quote["quoteToken"]), customerName, customerPhone, true, out oErr, null, "cash", clientRequestId)
                        : null;
                    if (createdOrder == null)
                    {
                        WriteKioskError(res, 400, "ORDER_FAILED", quote == null ? qErr : oErr);
                        return true;
                    }

                    long orderId = Convert.ToInt64(createdOrder["orderId"], CultureInfo.InvariantCulture);
                    _repo.AttachOrderFilesAndUpdateTotals(orderId, attachedRows, combinedTotalInr, combinedPrintedSides, combinedPhysicalSheets);

                    var payload = BuildKioskOrderResponse(orderId, paymentMode, totalImpressions);
                    WriteJson(res, 201, payload);
                    return true;
                }
            }

            // 4b. Customer Kiosk Order Idempotency Lookup (MUST run before numeric /kiosk-order/<id> parser!)
            if (method == "GET" && (path == "/api/customer/kiosk-order/lookup" || path == "/api/customer/kiosk-store-order/lookup"))
            {
                string requestId = (req.QueryString["request_id"] ?? req.QueryString["client_request_id"] ?? "").Trim();
                long existingOrderId = _repo.FindOrderIdByClientRequestId(requestId);
                if (existingOrderId <= 0)
                {
                    WriteJson(res, 200, new Dictionary<string, object> { { "state", "not_found" } });
                    return true;
                }
                var foundPayload = BuildKioskOrderResponse(existingOrderId);
                if (foundPayload == null)
                {
                    WriteJson(res, 200, new Dictionary<string, object> { { "state", "not_found" } });
                    return true;
                }
                foundPayload["state"] = "found";
                WriteJson(res, 200, foundPayload);
                return true;
            }

            // 5. Customer Kiosk Order Live Status, Notify-Paid & Telemetry Polling (/customer/kiosk-order/<id>/ or /api/customer/kiosk/order/<id>/status)
            if (path.StartsWith("/api/customer/kiosk-order/") || path.StartsWith("/api/customer/kiosk/order/"))
            {
                string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                long oid = 0;
                for (int i = 0; i < segs.Length; i++)
                {
                    if (long.TryParse(segs[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out oid)) break;
                }

                if (method == "POST" && path.EndsWith("/notify-paid"))
                {
                    WriteError(res, 400, "PAYMENT_UNVERIFIED", "Payment must be confirmed by the shop or verified by the payment provider.");
                    return true;
                }

                if (method == "POST" && path.EndsWith("/tracking-beat"))
                {
                    WriteJson(res, 200, new Dictionary<string, object> { { "status", "ok" } });
                    return true;
                }

                var ord = BuildOrderFromPrintAwayRow(oid);
                if (ord == null)
                {
                    WriteError(res, 404, "ORDER_NOT_FOUND", "Order not found.");
                    return true;
                }
                bool isPaid = ord.ContainsKey("is_paid") && Convert.ToBoolean(ord["is_paid"], CultureInfo.InvariantCulture);
                string ordSt = ord != null && ord.ContainsKey("status") ? Convert.ToString(ord["status"]) : "accepted";
                bool isCancelled = ordSt == "cancelled_by_vendor" || ordSt == "cancelled" || ordSt == "rejected";
                bool isCompleted = ordSt == "completed" || ordSt == "delivered";

                int totPages = 4;
                int totFiles = 1;
                string curFileName = "PrintAway_Document.pdf";
                if (ord != null && ord.ContainsKey("telemetry") && ord["telemetry"] is Dictionary<string, object>)
                {
                    var t = (Dictionary<string, object>)ord["telemetry"];
                    totPages = GetInt(t, "total_pages", 4);
                    totFiles = Math.Max(1, GetInt(t, "total_files", 1));
                    curFileName = GetString(t, "current_file_name", curFileName);
                }

                string trackedOrderStatus = isCancelled
                    ? "cancelled_by_vendor"
                    : (isCompleted ? "completed" : (isPaid ? "printing" : "pending_at_counter"));
                string telemStage = isCancelled
                    ? "cancelled"
                    : (isCompleted ? "completed" : (isPaid ? "printing" : "queued"));
                int printedPages = isCancelled ? 0 : (isCompleted ? totPages : (isPaid ? Math.Max(1, totPages / 2) : 0));
                int percent = isCancelled ? 0 : (isCompleted ? 100 : (isPaid ? 50 : 0));

                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "status", "success" },
                    { "id", oid },
                    { "order_id", oid },
                    { "order_number", ord != null && ord.ContainsKey("order_id") ? ord["order_id"] : ("PA-" + oid) },
                    { "token_number", "#" + (100 + (oid % 9000)) },
                    { "counter_pin", (100 + (oid % 9000)).ToString(CultureInfo.InvariantCulture) },
                    { "order_status", trackedOrderStatus },
                    { "is_paid", isPaid },
                    { "payment_status", isPaid ? "paid" : "pending" },
                    { "payment_mode", "Counter" },
                    { "customer_marked_paid", false },
                    { "total_amount", ord != null && ord.ContainsKey("total_amount") ? ord["total_amount"] : "6.00" },
                    { "telemetry", new Dictionary<string, object>
                        {
                            { "status", telemStage },
                            { "stage", telemStage },
                            { "pages_printed", printedPages },
                            { "printed_pages", printedPages },
                            { "total_pages", totPages },
                            { "percent", percent },
                            { "current_file_index", 1 },
                            { "total_files", totFiles },
                            { "current_file_name", curFileName },
                            { "printer_name", "PrintAway C# Spooler (" + shopName + ")" }
                        }
                    }
                });
                return true;
            }

            if (method == "GET" && path.StartsWith("/api/customer/order-invoice/"))
            {
                string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                long invOid = 0;
                for (int i = 0; i < segs.Length; i++)
                {
                    if (long.TryParse(segs[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out invOid)) break;
                }
                var ord = BuildOrderFromPrintAwayRow(invOid);
                if (ord == null)
                {
                    WriteError(res, 404, "ORDER_NOT_FOUND", "Invoice not found.");
                    return true;
                }
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "status", "success" },
                    { "order_id", invOid },
                    { "order_number", ord["order_id"] },
                    { "shop_name", shopName },
                    { "customer_name", ord["customer_name"] },
                    { "customer_mobile", ord["customer_mobile"] },
                    { "total_amount", ord["total_amount"] },
                    { "payment_status", ord["payment_status"] },
                    { "created_at", ord["created_at"] },
                    { "items", ord["items"] }
                });
                return true;
            }

            // 6. Desktop Cockpit Orders List, Fingerprint, Detail & Actions (Backed by PrintAway SQLite!)
            if (method == "GET" && (path == "/api/vendor/orders" || path == "/api/vendor/online-orders"))
            {
                var list = BuildAllOrdersFromSqlite();
                WriteJson(res, 200, list);
                return true;
            }

            if (method == "GET" && path == "/api/vendor/orders/fingerprint")
            {
                var list = BuildAllOrdersFromSqlite();
                long latestId = list.Count > 0 ? Convert.ToInt64(list[0]["id"], CultureInfo.InvariantCulture) : 0;
                string latestUpd = list.Count > 0 ? Convert.ToString(list[0]["updated_at"]) : "";
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "count", list.Count },
                    { "latest_id", latestId },
                    { "fingerprint", list.Count + "_" + latestId + "_" + latestUpd }
                });
                return true;
            }

            if (path.StartsWith("/api/vendor/orders/") || path.StartsWith("/api/vendor/online-orders/") || path.StartsWith("/api/vendor/kiosk-order/"))
            {
                string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                long oid;
                if (segs.Length >= 4 && long.TryParse(segs[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out oid))
                {
                    string action = segs.Length >= 5 ? segs[4].ToLowerInvariant() : "";
                    var sysAdmin = new Dictionary<string, object> { { "user_id", 1L }, { "username", "desktop-cockpit" }, { "role", "owner" } };

                    if (string.IsNullOrEmpty(action))
                    {
                        if (method == "PUT" || method == "PATCH")
                        {
                            var body = ReadJsonBody(req);
                            string targetSt = GetString(body, "status", "");
                            if (targetSt == "accepted" || targetSt == "confirmed")
                            {
                                AutoApproveAndDispatchPaidOrder(oid, "CASH approved from Desktop Cockpit");
                            }
                            else if (targetSt == "completed" || targetSt == "ready_to_shipment" || targetSt == "delivered")
                            {
                                string rErr;
                                _repo.AdminForceCompleteOrder(oid, sysAdmin, out rErr);
                            }
                        }
                        var ord = BuildOrderFromPrintAwayRow(oid);
                        if (ord == null) { WriteError(res, 404, "NOT_FOUND", "Order not found"); return true; }
                        WriteJson(res, 200, ord);
                        return true;
                    }

                    if (action == "approve" || action == "confirm" || action == "accept" || action == "claim" || action == "confirm-payment")
                    {
                        AutoApproveAndDispatchPaidOrder(oid, "CASH Approved & Paid at Counter via Desktop Cockpit");
                        WriteJson(res, 200, BuildOrderFromPrintAwayRow(oid) ?? new Dictionary<string, object> { { "ok", true } });
                        return true;
                    }
                    if (action == "complete" || action == "ready" || action == "mark-printed" || action == "force-complete")
                    {
                        string rErr;
                        _repo.AdminForceCompleteOrder(oid, sysAdmin, out rErr);
                        WriteJson(res, 200, BuildOrderFromPrintAwayRow(oid) ?? new Dictionary<string, object> { { "ok", true } });
                        return true;
                    }
                    if (action == "cancel" || action == "cancel-by-vendor" || action == "reject")
                    {
                        string cErr;
                        _repo.AdminCancelBeforePrint(oid, sysAdmin, "Cancelled from Desktop Cockpit", out cErr);
                        WriteJson(res, 200, BuildOrderFromPrintAwayRow(oid) ?? new Dictionary<string, object> { { "ok", true } });
                        return true;
                    }
                    if (action == "request-payment")
                    {
                        WriteJson(res, 200, new Dictionary<string, object> { { "ok", true }, { "status", "payment_requested" }, { "order_id", oid } });
                        return true;
                    }
                    if (action == "assign-delivery-boy")
                    {
                        WriteJson(res, 200, BuildOrderFromPrintAwayRow(oid) ?? new Dictionary<string, object> { { "ok", true } });
                        return true;
                    }
                    if (action == "telemetry" || action == "mark-seen")
                    {
                        WriteJson(res, 200, new Dictionary<string, object> { { "ok", true } });
                        return true;
                    }
                }
            }

            if (path.StartsWith("/api/vendor/order-item-status/"))
            {
                string[] segs = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                long itemId = 0;
                if (segs.Length >= 4) long.TryParse(segs[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out itemId);
                long mappedOid = itemId >= 10 ? (itemId / 10) : itemId;
                var sysAdmin = new Dictionary<string, object> { { "user_id", 1L }, { "username", "desktop-cockpit" }, { "role", "owner" } };
                var body = (method == "POST" || method == "PUT" || method == "PATCH") ? ReadJsonBody(req) : new Dictionary<string, object>();
                string targetSt = GetString(body, "status", "accepted");
                if (mappedOid > 0)
                {
                    if (targetSt == "accepted" || targetSt == "confirmed")
                        AutoApproveAndDispatchPaidOrder(mappedOid, "CASH item accepted from Desktop Cockpit");
                    else if (targetSt == "delivered" || targetSt == "completed")
                    {
                        string rErr;
                        _repo.AdminForceCompleteOrder(mappedOid, sysAdmin, out rErr);
                    }
                    else if (targetSt == "cancelled" || targetSt == "rejected")
                    {
                        string cErr;
                        _repo.AdminCancelBeforePrint(mappedOid, sysAdmin, "Cancelled from Desktop Cockpit", out cErr);
                    }
                }
                WriteJson(res, 200, new Dictionary<string, object> { { "ok", true }, { "id", itemId }, { "status", targetSt } });
                return true;
            }

            if (path.StartsWith("/api/vendor/order-item-tracking/"))
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "ok", true }, { "status", "accepted" }, { "events", new object[0] } });
                return true;
            }

            // 7. Hardware Spooler Bridge (/api/bridge/printers, /api/bridge/print-silent, /api/bridge/spooler-queue)
            if (method == "GET" && path == "/api/bridge/printers")
            {
                var winQueues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                var printerList = new List<Dictionary<string, object>>();
                foreach (var q in winQueues)
                {
                    printerList.Add(new Dictionary<string, object>
                    {
                        { "name", q.QueueName },
                        { "displayName", q.QueueName + (q.WorkOffline ? " (Offline)" : "") },
                        { "isDefault", q.IsDefault },
                        { "status", q.PrinterStatusCode },
                        { "workOffline", q.WorkOffline },
                        { "paperSizes", new[] { "A4", "Letter", "Legal", "A3", "4x6" } }
                    });
                }
                if (printerList.Count == 0)
                {
                    printerList.Add(new Dictionary<string, object>
                    {
                        { "name", PrintAwayRepository.VerifiedXeroxQueueName },
                        { "displayName", PrintAwayRepository.VerifiedXeroxQueueName },
                        { "isDefault", true },
                        { "status", 0 },
                        { "workOffline", false },
                        { "paperSizes", new[] { "A4", "Letter", "Legal" } }
                    });
                }
                WriteJson(res, 200, printerList);
                return true;
            }

            if (method == "POST" && path == "/api/bridge/print-silent")
            {
                var body = ReadJsonBody(req);
                long oid = GetLong(body, "orderId", 0);
                string targetPrinter = GetString(body, "deviceName", GetString(body, "printer", ""));
                int copies = Math.Max(1, GetInt(body, "copies", 1));
                bool isColor = GetBool(body, "color", false);
                string duplexMode = GetString(body, "duplexMode", "simplex");
                string paDuplex = (duplexMode == "longEdge" || duplexMode == "duplexlong") ? "TwoSidedLongEdge"
                    : (duplexMode == "shortEdge" || duplexMode == "duplexshort") ? "TwoSidedShortEdge" : "OneSided";
                string pageSize = GetString(body, "pageSize", "A4");

                if (string.IsNullOrWhiteSpace(targetPrinter))
                {
                    targetPrinter = (shopStatus != null && shopStatus.ContainsKey("activeQueueName") && !string.IsNullOrWhiteSpace(Convert.ToString(shopStatus["activeQueueName"])))
                        ? Convert.ToString(shopStatus["activeQueueName"])
                        : PrintAwayRepository.VerifiedXeroxQueueName;
                }

                byte[] pdfBytes = null;
                string fn, fErr;
                string rawFileUrl = GetString(body, "url", GetString(body, "fileUrl", GetString(body, "pdfUrl", "")));
                long reqFileId = GetLong(body, "fileId", 0);
                string urlSeg = ExtractLocalFileSegmentFromUrl(rawFileUrl);
                long urlOid, urlOfId;
                string urlFn;
                if (!string.IsNullOrEmpty(urlSeg) && TryParseOrderFileSegment(urlSeg, out urlOid, out urlOfId, out urlFn) && urlOfId > 0)
                {
                    pdfBytes = _repo.GetOrderFilePdfBytesByOrderFileId(urlOid, urlOfId, out fn, out fErr);
                    if (oid <= 0) oid = urlOid;
                }
                if ((pdfBytes == null || pdfBytes.Length == 0) && oid > 0 && reqFileId > 0)
                {
                    pdfBytes = _repo.GetOrderFilePdfBytesByOrderFileId(oid, reqFileId, out fn, out fErr);
                }
                if ((pdfBytes == null || pdfBytes.Length == 0) && oid > 0)
                {
                    pdfBytes = _repo.GetOrderPdfBytesForAdmin(oid, out fn, out fErr);
                }
                if (oid > 0)
                {
                    // Also ensure the order is approved/marked in SQLite
                    AutoApproveAndDispatchPaidOrder(oid, "Silent Print from Desktop Cockpit", targetPrinter);
                }
                if (pdfBytes == null || pdfBytes.Length == 0)
                {
                    pdfBytes = PdfAndPrinterEngine.GenerateSamplePdfBytes(1, "PrintAway Direct Spool Job");
                }

                bool simulate = string.Equals(_repo.GetDispatchMode(), "simulation", StringComparison.OrdinalIgnoreCase);
                int docPages = 1;
                var ordInfo = oid > 0 ? BuildOrderFromPrintAwayRow(oid) : null;
                if (ordInfo != null && ordInfo.ContainsKey("telemetry") && ordInfo["telemetry"] is Dictionary<string, object>)
                {
                    var tel = (Dictionary<string, object>)ordInfo["telemetry"];
                    docPages = Math.Max(1, GetInt(tel, "total_pages", 1));
                }
                var pagesList = new List<int>();
                for (int p = 1; p <= docPages; p++) pagesList.Add(p);

                var disp = PdfAndPrinterEngine.DispatchPrintJob(
                    targetPrinter,
                    oid > 0 ? ("PA-" + oid) : "DIRECT-SPOOL",
                    pdfBytes,
                    pagesList,
                    copies,
                    paDuplex,
                    simulate,
                    isColor ? "color" : "bw",
                    pageSize,
                    "auto",
                    1,
                    true);

                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "success", disp.Dispatched },
                    { "engine", "printaway-native-csharp" },
                    { "targetQueue", disp.TargetQueueName ?? targetPrinter },
                    { "windowsSpoolerJobId", disp.WindowsSpoolerJobId },
                    { "simulatedMode", disp.SimulatedMode },
                    { "errorMessage", disp.ErrorMessage }
                });
                return true;
            }

            if (method == "GET" && path == "/api/bridge/spooler-queue")
            {
                var winQueues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                var printersList = new List<string>();
                foreach (var q in winQueues) printersList.Add(q.QueueName);
                if (printersList.Count == 0) printersList.Add(PrintAwayRepository.VerifiedXeroxQueueName);

                var jobs = PdfAndPrinterEngine.GetActiveSpoolerJobs();
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "success", true },
                    { "jobs", jobs },
                    { "printers", printersList }
                });
                return true;
            }

            if (method == "POST" && path == "/api/bridge/spooler-cancel")
            {
                var body = ReadJsonBody(req);
                int jid = GetInt(body, "jobId", 0);
                bool ok = jid > 0 && PdfAndPrinterEngine.CancelSpoolerJob(jid);
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "success", ok },
                    { "jobId", jid }
                });
                return true;
            }

            // 8. Desktop Cockpit Notifications, Subscription, Staff, Store, Company Profile & Queue
            if (path.StartsWith("/api/vendor/notifications/feed"))
            {
                var list = BuildAllOrdersFromSqlite();
                var notifs = new List<Dictionary<string, object>>();
                foreach (var o in list)
                {
                    notifs.Add(new Dictionary<string, object>
                    {
                        { "id", o["id"] },
                        { "type", "order" },
                        { "category", "orders" },
                        { "title", "Print Order #" + o["order_id"] },
                        { "message", o["customer_name"] + " • ₹" + o["total_amount"] },
                        { "created_at", o["created_at"] },
                        { "order_id", o["id"] },
                        { "is_read", Convert.ToString(o["status"]) == "completed" },
                        { "deep_link", new Dictionary<string, object> { { "web_route", "/orders/" + o["id"] } } }
                    });
                }
                WriteJson(res, 200, notifs);
                return true;
            }

            if (path == "/api/vendor/subscription-status" || path.StartsWith("/api/vendor/subscription"))
            {
                var proCaps = new Dictionary<string, object>
                {
                    { "tier", "pro" },
                    { "stored_tier", "pro" },
                    { "billing_cycle", "yearly" },
                    { "orders_limit", null },
                    { "orders_soft_grace_limit", null },
                    { "max_printers", null },
                    { "max_pdf_size_mb", 250 },
                    { "max_doc_size_mb", 50 },
                    { "max_img_size_mb", 50 },
                    { "allowed_file_types", new[] { "pdf", "docx", "doc", "pptx", "ppt", "xlsx", "xls", "jpg", "jpeg", "png", "webp", "txt", "rtf", "odt", "csv" } },
                    { "poll_interval_ms", 4000 },
                    { "quick_flow_only", false },
                    { "allow_file_level_mode", true },
                    { "allow_other_products", true },
                    { "allow_studios", true },
                    { "allow_addons", true },
                    { "allow_office_convert", true },
                    { "allow_convenience_fee", true },
                    { "allow_auto_mode", true },
                    { "allow_tray_separator", true },
                    { "allow_product_printer_routing", true },
                    { "allow_customer_kiosk_mode", true },
                    { "allow_queue_mode", true },
                    { "allow_split_qr_standees", true }
                };
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "subscription_status", "active" },
                    { "days_remaining", 1500 },
                    { "trial_days", 7 },
                    { "is_premium", true },
                    { "is_suspended", false },
                    { "desktop_access_enabled", true },
                    { "is_xerox", true },
                    { "xerox_plan", new Dictionary<string, object>
                        {
                            { "tier", "pro" },
                            { "stored_tier", "pro" },
                            { "orders_used_this_month", 1 },
                            { "orders_limit", null },
                            { "orders_hard_limit", null },
                            { "max_printers", null },
                            { "poll_interval_ms", 4000 },
                            { "capabilities", proCaps }
                        }
                    },
                    { "pricing", new Dictionary<string, object> { { "is_xerox", true } } }
                });
                return true;
            }

            if (path == "/api/vendor/staff/me")
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "is_owner", true }, { "capabilities", new[] { "*" } }, { "staff", null } });
                return true;
            }
            if (path == "/api/vendor/staff/config")
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "staff_login_enabled", false }, { "business_code", shopSlug.ToUpperInvariant() } });
                return true;
            }
            if (path == "/api/vendor/vendor-stores")
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "hide_addons", false }, { "convenience_fee_enabled", false }, { "convenience_fee_amount", 0 }, { "private_catalog", false } });
                return true;
            }
            if (path.StartsWith("/api/vendor/company-profile"))
            {
                if (method == "PATCH" || method == "PUT" || method == "POST")
                {
                    string ct = req.ContentType ?? "";
                    if (ct.IndexOf("multipart/form-data", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string imgErr;
                        if (!HandleShopProfileImageUploadRequest(req, res, out imgErr))
                        {
                            WriteError(res, 400, "INVALID_PROFILE_IMAGE", imgErr ?? "Could not upload profile image.");
                            return true;
                        }
                    }
                    else
                    {
                        var body = ReadJsonBody(req);
                        string newName = GetString(body, "company_name", GetString(body, "name", null));
                        string newUpi = GetString(body, "upi_id", null);
                        if (!string.IsNullOrWhiteSpace(newName))
                        {
                            _repo.UpdateShopAndPrinterControls(null, null, null, null, "desktop-cockpit", shopName: newName.Trim());
                        }
                        if (newUpi != null)
                        {
                            _repo.Db.ExecuteNonQuery("UPDATE shops SET upi_vpa = @u WHERE id = 1;",
                                new Dictionary<string, object> { { "u", string.IsNullOrWhiteSpace(newUpi) ? (object)DBNull.Value : newUpi.Trim() } });
                        }
                        if (body.ContainsKey("profile_image") && string.IsNullOrWhiteSpace(Convert.ToString(body["profile_image"])))
                        {
                            _repo.ClearShopProfileImage();
                        }
                    }
                    // Reload status after update
                    shopStatus = _repo.GetShopAndAvailabilityStatus();
                    shopName = (shopStatus != null && shopStatus.ContainsKey("shopName") && shopStatus["shopName"] != null)
                        ? Convert.ToString(shopStatus["shopName"]) : shopName;
                    upiVpa = (shopStatus != null && shopStatus.ContainsKey("upiVpa") && shopStatus["upiVpa"] != null)
                        ? Convert.ToString(shopStatus["upiVpa"]) : upiVpa;
                }

                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "id", 1 },
                    { "company_name", shopName },
                    { "name", shopName },
                    { "business_type", "xerox" },
                    { "phone", "9876543210" },
                    { "upi_id", upiVpa },
                    { "profile_image", BuildShopProfileImageUrl(req, false) },
                    { "address_line_1", "PrintAway Station (" + shopSlug + ")" },
                    { "city", "India" },
                    { "state", "India" },
                    { "pincode", "500001" },
                    { "private_catalog", false }
                });
                return true;
            }
            if (path == "/api/vendor/queue/settings" || path == "/api/vendor/xerox-settings")
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "is_queue_enabled", true }, { "show_traditional_orders", true }, { "auto_assign_tokens", true } });
                return true;
            }
            if (path == "/api/vendor/queue/desks")
            {
                WriteJson(res, 200, new object[] { new Dictionary<string, object> { { "id", 1 }, { "name", "Counter #1 (" + shopName + ")" }, { "is_active", true }, { "is_on_break", false } } });
                return true;
            }
            if (path == "/api/vendor/queue/bills")
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "summary", new Dictionary<string, object> { { "pending_count", 0 }, { "total_amount", 0 } } }, { "results", new object[0] } });
                return true;
            }
            if (path == "/api/vendor/deliveryboys" || path == "/api/vendor/shifts" || path == "/api/vendor/quick-note")
            {
                WriteJson(res, 200, new object[0]);
                return true;
            }
            if (path == "/api/vendor/deliverymode")
            {
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "delivery_mode", "on_shop_order" },
                    { "kiosk_enabled", true },
                    { "status", "ok" }
                });
                return true;
            }
            if (path == "/api/vendor/kiosk-hardware-capabilities")
            {
                var winQueues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                var qNames = new List<string>();
                foreach (var q in winQueues) qNames.Add(q.QueueName);
                WriteJson(res, 200, new Dictionary<string, object>
                {
                    { "ok", true },
                    { "supported_paper_sizes", new[] { "A4", "Legal", "Letter", "A3", "4x6" } },
                    { "supports_duplex", true },
                    { "supports_color", true },
                    { "printers", qNames.ToArray() }
                });
                return true;
            }
            if (path.StartsWith("/api/vendor/products"))
            {
                WriteJson(res, 200, new Dictionary<string, object> { { "count", catalogProducts.Count }, { "results", catalogProducts } });
                return true;
            }

            // Default JSON catch-all for any other /vendor/* route
            WriteJson(res, 200, new Dictionary<string, object> { { "count", 0 }, { "results", new object[0] }, { "status", "ok" } });
            return true;
        }

        private List<Dictionary<string, object>> BuildAllOrdersFromSqlite()
        {
            var result = new List<Dictionary<string, object>>();
            try
            {
                var rows = _repo.Db.Query(@"
                    SELECT o.id, o.order_code, o.customer_name, o.customer_phone, o.state, o.pickup_code, o.created_at_utc, o.updated_at_utc,
                           q.copies, q.duplex_mode, q.color_mode, q.paper_size, q.page_range_spec, q.selected_pages, q.printed_sides, q.physical_sheets, q.total_amount_inr,
                           f.original_filename_redacted AS original_filename, f.page_count,
                           p.status AS payment_status
                    FROM orders o
                    LEFT JOIN quotes q ON q.id = o.quote_id
                    LEFT JOIN files f ON f.id = q.file_id
                    LEFT JOIN payments p ON p.order_id = o.id
                    ORDER BY o.id DESC
                    LIMIT 100;");

                foreach (var r in rows)
                {
                    result.Add(MapSqliteRowToOrder(r));
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Bridge] BuildAllOrdersFromSqlite error: " + ex.Message);
            }
            return result;
        }

        private Dictionary<string, object> BuildOrderFromPrintAwayRow(long orderId)
        {
            try
            {
                var r = _repo.Db.QuerySingle(@"
                    SELECT o.id, o.order_code, o.customer_name, o.customer_phone, o.state, o.pickup_code, o.created_at_utc, o.updated_at_utc,
                           q.copies, q.duplex_mode, q.color_mode, q.paper_size, q.page_range_spec, q.selected_pages, q.printed_sides, q.physical_sheets, q.total_amount_inr,
                           f.original_filename_redacted AS original_filename, f.page_count,
                           p.status AS payment_status
                    FROM orders o
                    LEFT JOIN quotes q ON q.id = o.quote_id
                    LEFT JOIN files f ON f.id = q.file_id
                    LEFT JOIN payments p ON p.order_id = o.id
                    WHERE o.id = @oid
                    LIMIT 1;", new Dictionary<string, object> { { "oid", orderId } });
                if (r != null) return MapSqliteRowToOrder(r);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Bridge] BuildOrderFromPrintAwayRow error: " + ex.Message);
            }
            return null;
        }

        private Dictionary<string, object> MapSqliteRowToOrder(Dictionary<string, object> r)
        {
            long id = Convert.ToInt64(r["id"], CultureInfo.InvariantCulture);
            int tokenNum = (int)(100 + (id % 9000));
            string rawCode = Convert.ToString(r["order_code"]) ?? ("PA-" + id);
            string orderIdDisplay = rawCode + "-" + tokenNum.ToString("0000", CultureInfo.InvariantCulture);
            string paState = Convert.ToString(r["state"]) ?? "queued";
            string paySt = Convert.ToString(r["payment_status"]) ?? "success";
            bool isPaid = (paySt == "verified" || paySt == "captured" || paySt == "success" || paySt == "paid");

            string orderStatus = "accepted";
            string telemStage = "printing";
            string telemMsg = "Auto-Printing on PrintAway Station";
            if (paState == "awaiting_payment" || paState == "paid_awaiting_approval")
            {
                orderStatus = isPaid ? "accepted" : "not_accepted";
                telemStage = "queued";
                telemMsg = isPaid ? "Queued for Auto-Print" : "Awaiting Counter Cash Confirmation";
            }
            else if (paState == "ready_for_pickup" || paState == "collected")
            {
                orderStatus = "completed";
                telemStage = "completed";
                telemMsg = "Printed & Ready on Tray!";
            }
            else if (paState == "cancelled" || paState == "rejected_refund_pending" || paState == "refunded")
            {
                orderStatus = "cancelled_by_vendor";
                telemStage = "cancelled";
                telemMsg = "Order Cancelled";
            }

            string custName = Convert.ToString(r["customer_name"]);
            if (string.IsNullOrWhiteSpace(custName)) custName = "Walk-In Token #" + tokenNum;
            string custPhone = Convert.ToString(r["customer_phone"]) ?? "9876543210";
            string fileName = Convert.ToString(r["original_filename"]);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = "PrintAway_Order_" + id + ".pdf";

            int pageCount = r["page_count"] != null && r["page_count"] != DBNull.Value ? Convert.ToInt32(r["page_count"], CultureInfo.InvariantCulture) : 1;
            int copies = r["copies"] != null && r["copies"] != DBNull.Value ? Convert.ToInt32(r["copies"], CultureInfo.InvariantCulture) : 1;
            string colorMode = Convert.ToString(r["color_mode"]) ?? "bw";
            string duplexMode = Convert.ToString(r["duplex_mode"]) ?? "OneSided";
            bool isDuplex = duplexMode.IndexOf("TwoSided", StringComparison.OrdinalIgnoreCase) >= 0;
            string paperSize = Convert.ToString(r["paper_size"]) ?? "A4";
            double totalAmt = r["total_amount_inr"] != null && r["total_amount_inr"] != DBNull.Value ? Convert.ToDouble(r["total_amount_inr"], CultureInfo.InvariantCulture) : (pageCount * copies * 2.0);
            string totalStr = totalAmt.ToString("0.00", CultureInfo.InvariantCulture);

            var orderFiles = _repo.GetOrderFiles(id);
            var filesList = new List<Dictionary<string, object>>();
            int totalPagesSum = 0;
            int totalImpressionsSum = 0;
            if (orderFiles != null && orderFiles.Count > 0)
            {
                for (int fi = 0; fi < orderFiles.Count; fi++)
                {
                    var ofRow = orderFiles[fi];
                    long ofId = Convert.ToInt64(ofRow["id"], CultureInfo.InvariantCulture);
                    string ofName = Convert.ToString(ofRow["original_filename"] ?? fileName);
                    int ofPages = Convert.ToInt32(ofRow["page_count"], CultureInfo.InvariantCulture);
                    int ofCopies = Convert.ToInt32(ofRow["copies"], CultureInfo.InvariantCulture);
                    string ofColor = Convert.ToString(ofRow["color_mode"] ?? colorMode);
                    string ofDuplex = Convert.ToString(ofRow["duplex_mode"] ?? duplexMode);
                    bool ofIsDuplex = ofDuplex.IndexOf("TwoSided", StringComparison.OrdinalIgnoreCase) >= 0;
                    string ofPaper = Convert.ToString(ofRow["paper_size"] ?? paperSize);
                    string ofRange = Convert.ToString(ofRow["page_range_spec"] ?? "all");
                    string ofInstr = Convert.ToString(ofRow.ContainsKey("instructions") && ofRow["instructions"] != null ? ofRow["instructions"] : "");
                    string ofUrl = "/files/" + id + "/f" + ofId + "/" + Uri.EscapeDataString(ofName);

                    totalPagesSum += ofPages;
                    totalImpressionsSum += (ofPages * ofCopies);

                    filesList.Add(new Dictionary<string, object>
                    {
                        { "id", ofId },
                        { "file", ofUrl },
                        { "file_url", ofUrl },
                        { "file_name", ofName },
                        { "page_count", ofPages },
                        { "total_pages", ofPages },
                        { "number_of_copies", ofCopies },
                        { "color_mode", ofColor },
                        { "sided", ofIsDuplex ? "both" : "single" },
                        { "page_size", ofPaper },
                        { "page_numbers", ofRange },
                        { "instructions", ofInstr },
                        { "orientation", "portrait" }
                    });
                }
            }
            else
            {
                // Relative path without /api prefix so cockpit bundles prepending /api resolve cleanly to /api/files/{id}/{name}
                string fileUrl = "/files/" + id + "/" + Uri.EscapeDataString(fileName);
                totalPagesSum = pageCount;
                totalImpressionsSum = pageCount * copies;
                filesList.Add(new Dictionary<string, object>
                {
                    { "id", id * 1000 + 1 },
                    { "file", fileUrl },
                    { "file_url", fileUrl },
                    { "file_name", fileName },
                    { "page_count", pageCount },
                    { "total_pages", pageCount },
                    { "number_of_copies", copies },
                    { "color_mode", colorMode },
                    { "sided", isDuplex ? "both" : "single" },
                    { "page_size", paperSize },
                    { "orientation", "portrait" }
                });
            }

            string productSummary = filesList.Count > 1
                ? (filesList.Count + " Documents (" + totalPagesSum + "p total)")
                : (paperSize + " " + colorMode.ToUpperInvariant() + " " + (isDuplex ? "Double-Sided" : "Single-Sided") + " Print (" + pageCount + "p × " + copies + ")");
            string primaryFileName = filesList.Count > 0 ? Convert.ToString(filesList[0]["file_name"]) : fileName;

            return new Dictionary<string, object>
            {
                { "id", id },
                { "order_id", orderIdDisplay },
                { "order_number", orderIdDisplay },
                { "token_number", tokenNum },
                { "kiosk_token", tokenNum },
                { "order_type", "kiosk" },
                { "source", "kiosk" },
                { "is_kiosk_order", true },
                { "delivery_type", "on_shop_order" },
                { "status", orderStatus },
                { "pa_state", paState },
                { "is_paid", isPaid },
                { "payment_status", isPaid ? "paid" : "pending" },
                { "payment_mode", isPaid ? "online" : "cash" },
                { "collection_method", isPaid ? "online" : "cash" },
                { "customer_name", custName },
                { "customer_mobile", custPhone },
                { "customer_phone", custPhone },
                { "instruction", "Kiosk Print ATM [Token: " + tokenNum + "] (Universal Station)" },
                { "total_amount", totalStr },
                { "item_total", totalStr },
                { "subtotal", totalStr },
                { "convenience_fee", "0.00" },
                { "created_at", Convert.ToString(r["created_at_utc"]) ?? PrintAwayRepository.UtcNowIso() },
                { "updated_at", Convert.ToString(r["updated_at_utc"]) ?? PrintAwayRepository.UtcNowIso() },
                { "user_details", new Dictionary<string, object> { { "first_name", custName }, { "last_name", "" }, { "mobile", custPhone } } },
                { "items", new object[]
                    {
                        new Dictionary<string, object>
                        {
                            { "id", id * 10 + 1 },
                            { "status", orderStatus == "completed" ? "delivered" : "accepted" },
                            { "quantity", 1 },
                            { "price", totalStr },
                            { "sales_price", totalStr },
                            { "total_price", totalStr },
                            { "product_name", productSummary },
                            { "product_details", new Dictionary<string, object>
                                {
                                    { "id", 501 },
                                    { "name", filesList.Count > 1 ? (filesList.Count + " Documents Batch Print") : (paperSize + " " + colorMode.ToUpperInvariant() + " " + (isDuplex ? "Double-Sided" : "Single-Sided") + " Print") },
                                    { "product_type", "print" }
                                }
                            },
                            { "print_job", new Dictionary<string, object>
                                {
                                    { "id", id * 100 + 1 },
                                    { "total_amount", totalStr },
                                    { "number_of_copies", copies },
                                    { "color_mode", colorMode },
                                    { "sided", isDuplex ? "both" : "single" },
                                    { "page_size", paperSize },
                                    { "total_pages", totalPagesSum },
                                    { "files", filesList.ToArray() },
                                    { "add_ons_details", new object[0] }
                                }
                            }
                        }
                    }
                },
                { "telemetry", new Dictionary<string, object>
                    {
                        { "stage", telemStage },
                        { "status", telemStage },
                        { "message", telemMsg },
                        { "printed_pages", orderStatus == "completed" ? totalImpressionsSum : 1 },
                        { "pages_printed", orderStatus == "completed" ? totalImpressionsSum : 1 },
                        { "total_pages", totalImpressionsSum },
                        { "total_files", filesList.Count },
                        { "current_file_name", primaryFileName }
                    }
                }
            };
        }

        private static string ExtractLocalFileSegmentFromUrl(string rawUrl)
        {
            if (string.IsNullOrWhiteSpace(rawUrl)) return "";
            try
            {
                string pathOnly = rawUrl;
                Uri parsed;
                if (Uri.TryCreate(rawUrl, UriKind.Absolute, out parsed))
                {
                    // Allow local loopback or station tunnel proxies only (prevent SSRF)
                    if (!parsed.IsLoopback && !string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase))
                    {
                        return "";
                    }
                    pathOnly = parsed.AbsolutePath;
                }
                else
                {
                    int q = pathOnly.IndexOf('?');
                    if (q >= 0) pathOnly = pathOnly.Substring(0, q);
                }

                while (pathOnly.StartsWith("/api/api/", StringComparison.OrdinalIgnoreCase))
                    pathOnly = pathOnly.Substring(4);
                if (pathOnly.StartsWith("/api/files/", StringComparison.OrdinalIgnoreCase))
                    return pathOnly.Substring("/api/files/".Length);
                if (pathOnly.StartsWith("/files/", StringComparison.OrdinalIgnoreCase))
                    return pathOnly.Substring("/files/".Length);
            }
            catch { }
            return "";
        }

        private static bool TryParseOrderFileSegment(string fileSeg, out long orderId, out string fileName)
        {
            long ignoredOfId;
            return TryParseOrderFileSegment(fileSeg, out orderId, out ignoredOfId, out fileName);
        }

        private static bool TryParseOrderFileSegment(string fileSeg, out long orderId, out long orderFileId, out string fileName)
        {
            orderId = 0;
            orderFileId = 0;
            fileName = "";
            if (string.IsNullOrWhiteSpace(fileSeg)) return false;

            string trimmed = fileSeg.Trim().TrimStart('/');
            int sepIdx = trimmed.IndexOfAny(new[] { '/', '_' });
            if (sepIdx > 0)
            {
                string idPart = trimmed.Substring(0, sepIdx);
                if (long.TryParse(idPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out orderId) && orderId > 0)
                {
                    string rest = trimmed.Substring(sepIdx + 1);
                    if (rest.StartsWith("f", StringComparison.OrdinalIgnoreCase))
                    {
                        int subSep = rest.IndexOf('/');
                        string ofIdPart = subSep > 1 ? rest.Substring(1, subSep - 1) : rest.Substring(1);
                        long parsedOfId;
                        if (long.TryParse(ofIdPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedOfId) && parsedOfId > 0)
                        {
                            orderFileId = parsedOfId;
                            fileName = subSep > 1 ? Uri.UnescapeDataString(rest.Substring(subSep + 1)) : "";
                            return true;
                        }
                    }
                    fileName = Uri.UnescapeDataString(rest);
                    return true;
                }
            }
            else if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out orderId) && orderId > 0)
            {
                return true;
            }
            return false;
        }

        private static string SniffDownloadMimeType(byte[] data, string fileName)
        {
            if (data != null && data.Length >= 4 && data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46)
                return "application/pdf";
            string ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
            if (ext == ".png") return "image/png";
            if (ext == ".jpg" || ext == ".jpeg") return "image/jpeg";
            if (ext == ".webp") return "image/webp";
            if (ext == ".gif") return "image/gif";
            if (ext == ".svg") return "image/svg+xml";
            if (ext == ".txt" || ext == ".csv") return "text/plain; charset=utf-8";
            return "application/pdf";
        }

        private void StreamFileResponse(HttpListenerRequest req, HttpListenerResponse res, string method, byte[] bytes, string rawFileName, bool forceDownload)
        {
            string safeName = Path.GetFileName((rawFileName ?? "document.pdf").Replace("\r", "").Replace("\n", "").Replace("\"", ""));
            if (string.IsNullOrWhiteSpace(safeName)) safeName = "document.pdf";

            string mime = SniffDownloadMimeType(bytes, safeName);
            string dispType = forceDownload ? "attachment" : "inline";
            res.Headers["Content-Disposition"] = dispType + "; filename=\"" + safeName + "\"; filename*=UTF-8''" + Uri.EscapeDataString(safeName);
            res.Headers["X-File-Name"] = safeName;
            res.Headers["X-File-Size"] = bytes.Length.ToString(CultureInfo.InvariantCulture);
            res.Headers["Accept-Ranges"] = "bytes";
            res.Headers["Access-Control-Expose-Headers"] = "Content-Disposition, Content-Length, X-File-Name, X-File-Size";

            if (method == "HEAD")
            {
                res.StatusCode = 200;
                res.ContentType = mime;
                res.ContentLength64 = bytes.Length;
                res.OutputStream.Close();
                return;
            }

            WriteBytes(res, 200, mime, bytes);
        }

        private Dictionary<string, object> AuthenticateAdminRequest(HttpListenerRequest req, bool requireCsrf)
        {
            string token = req.Headers["X-Admin-Session"] ?? "";
            if (string.IsNullOrEmpty(token))
            {
                string cookieHeader = req.Headers["Cookie"] ?? "";
                foreach (string part in cookieHeader.Split(';'))
                {
                    string trimmed = part.Trim();
                    if (trimmed.StartsWith("pa_admin_session=", StringComparison.Ordinal))
                    {
                        token = trimmed.Substring("pa_admin_session=".Length);
                        break;
                    }
                }
            }
            string csrf = req.Headers["X-CSRF-Token"] ?? "";
            return _repo.ValidateAdminSession(token, csrf, requireCsrf);
        }

        private void ServeStaticHtml(HttpListenerResponse res, string fileName)
        {
            string fullPath = Path.Combine(_webRoot, fileName);
            if (!File.Exists(fullPath))
            {
                fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web", fileName);
            }
            if (!File.Exists(fullPath))
            {
                fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, fileName);
            }

            if (File.Exists(fullPath))
            {
                byte[] bytes = File.ReadAllBytes(fullPath);
                WriteBytes(res, 200, "text/html; charset=utf-8", bytes);
                return;
            }

            // Graceful fallback: Redirect browser to cloud-hosted frontend on Netlify
            try
            {
                var status = _repo.GetShopAndAvailabilityStatus();
                string shopId = (status != null && status.ContainsKey("shopId") && status["shopId"] != null)
                    ? Convert.ToString(status["shopId"])
                    : "";
                if (!PrintAway.Config.StationConfig.IsUsableSlug(shopId)) throw new InvalidOperationException("Station not onboarded");
                string liveTunnel = _repo.GetLiveTunnelUrl();
                string targetPath = (fileName == "admin.html") ? "/admin" : "";
                string targetUrl = string.IsNullOrEmpty(liveTunnel)
                    ? string.Format(CultureInfo.InvariantCulture, "{0}{1}?shop={2}", PrintAway.Config.StationConfig.ActiveStorefrontUrl, targetPath, shopId)
                    : string.Format(CultureInfo.InvariantCulture, "{0}{1}?shop={2}&station={3}", PrintAway.Config.StationConfig.ActiveStorefrontUrl, targetPath, shopId, Uri.EscapeDataString(liveTunnel));

                res.StatusCode = 302;
                res.Headers["Location"] = targetUrl;
                string redirectHtml = string.Format(CultureInfo.InvariantCulture,
                    "<!DOCTYPE html><html><head><meta charset='utf-8'><title>Redirecting to PrintAway...</title>" +
                    "<meta http-equiv='refresh' content='0;url={0}'></head>" +
                    "<body style='font-family:Segoe UI,sans-serif;text-align:center;padding:50px;background:#f8fafc;color:#1e293b;'>" +
                    "<h2>PrintAway Station is Online</h2>" +
                    "<p>Redirecting to <a href='{0}' style='color:#2563eb;font-weight:bold;'>PrintAway Cloud Portal</a>...</p>" +
                    "<script>window.location.href='{0}';</script></body></html>",
                    targetUrl);
                byte[] redirectBytes = Encoding.UTF8.GetBytes(redirectHtml);
                WriteBytes(res, 302, "text/html; charset=utf-8", redirectBytes);
                return;
            }
            catch
            {
                string safeHtml = "<!DOCTYPE html><html><head><meta charset='utf-8'><title>PrintAway Station</title></head>" +
                    "<body style='font-family:Segoe UI,sans-serif;text-align:center;padding:50px;background:#f8fafc;'>" +
                    "<h2>PrintAway Hardware Station</h2>" +
                    "<p>Local API server is active on port 8080.</p>" +
                    "<p>Finish the setup wizard in the PrintAway Station window to get your customer link.</p>" +
                    "</body></html>";
                byte[] safeBytes = Encoding.UTF8.GetBytes(safeHtml);
                WriteBytes(res, 200, "text/html; charset=utf-8", safeBytes);
            }
        }

        private void ServeStaticAsset(HttpListenerResponse res, string urlPath)
        {
            string cleanPath = urlPath.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            string fullPath = Path.Combine(_webRoot, cleanPath);
            if (!File.Exists(fullPath))
            {
                fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "web", cleanPath);
            }
            if (!File.Exists(fullPath))
            {
                fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, cleanPath);
            }

            if (!File.Exists(fullPath))
            {
                WriteError(res, 404, "ASSET_NOT_FOUND", "Asset not found: " + urlPath);
                return;
            }

            string ext = Path.GetExtension(fullPath).ToLowerInvariant();
            string mime = "application/octet-stream";
            if (ext == ".svg") mime = "image/svg+xml";
            else if (ext == ".png") mime = "image/png";
            else if (ext == ".jpg" || ext == ".jpeg") mime = "image/jpeg";
            else if (ext == ".webp") mime = "image/webp";
            else if (ext == ".css") mime = "text/css; charset=utf-8";
            else if (ext == ".js" || ext == ".mjs") mime = "application/javascript; charset=utf-8";
            else if (ext == ".json") mime = "application/json; charset=utf-8";
            else if (ext == ".wasm") mime = "application/wasm";
            else if (ext == ".mp3") mime = "audio/mpeg";
            else if (ext == ".wav") mime = "audio/wav";
            else if (ext == ".ico") mime = "image/x-icon";
            else if (ext == ".woff2") mime = "font/woff2";
            else if (ext == ".woff") mime = "font/woff";
            else if (ext == ".ttf") mime = "font/ttf";
            else if (ext == ".otf") mime = "font/otf";
            else if (ext == ".pdf") mime = "application/pdf";

            byte[] bytes = File.ReadAllBytes(fullPath);
            WriteBytes(res, 200, mime, bytes);
        }

        private string BuildShopProfileImageUrl(HttpListenerRequest req, bool absoluteForCrossOrigin)
        {
            string ver = _repo.GetShopProfileImageVersion();
            if (string.IsNullOrWhiteSpace(ver)) return null;

            string relUrl = "/api/shop/profile-image?v=" + Uri.EscapeDataString(ver);
            if (!absoluteForCrossOrigin || req == null) return relUrl;

            try
            {
                string host = req.Headers["X-Forwarded-Host"] ?? req.Headers["Host"] ?? (req.Url != null ? req.Url.Authority : "");
                if (!string.IsNullOrWhiteSpace(host))
                {
                    string h = host.Trim();
                    bool isLoopbackHost = h.StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase)
                        || h.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
                        || h.StartsWith("[::1]", StringComparison.OrdinalIgnoreCase);
                    if (!isLoopbackHost)
                    {
                        return "https://" + h + relUrl;
                    }
                }
            }
            catch { }
            return relUrl;
        }

        private bool HandleShopProfileImageUploadRequest(HttpListenerRequest req, HttpListenerResponse res, out string errorMsg)
        {
            errorMsg = null;
            const long MaxProfileBytes = 6L * 1024 * 1024;
            if (req.ContentLength64 > MaxProfileBytes)
            {
                errorMsg = "Profile image exceeds 5 MB limit.";
                return false;
            }
            bool exceeded;
            byte[] body = ReadBoundedRequestBytes(req.InputStream, MaxProfileBytes, out exceeded);
            if (exceeded || body == null)
            {
                errorMsg = "Profile image payload exceeds limit.";
                return false;
            }
            var mp = ParseMultipartForm(body, req.ContentType ?? "");
            if (mp != null && mp.Files.Count > 0)
            {
                MultipartFilePart picked = mp.Files[0];
                foreach (var f in mp.Files)
                {
                    if (string.Equals(f.FieldName, "profile_image", StringComparison.OrdinalIgnoreCase))
                    {
                        picked = f;
                        break;
                    }
                }
                return _repo.SaveShopProfileImage(picked.FileName, picked.Bytes, out errorMsg) != null;
            }
            if (mp != null && mp.Fields != null && mp.Fields.ContainsKey("profile_image") && string.IsNullOrWhiteSpace(mp.Fields["profile_image"]))
            {
                _repo.ClearShopProfileImage();
                return true;
            }
            errorMsg = "No profile_image file provided.";
            return false;
        }

        private static byte[] ReadBoundedRequestBytes(Stream input, long maxBytes, out bool exceededLimit)
        {
            exceededLimit = false;
            using (var ms = new MemoryStream())
            {
                byte[] buf = new byte[65536];
                int read;
                while ((read = input.Read(buf, 0, buf.Length)) > 0)
                {
                    if (ms.Length + read > maxBytes)
                    {
                        exceededLimit = true;
                        return null;
                    }
                    ms.Write(buf, 0, read);
                }
                return ms.ToArray();
            }
        }

        private static string ReadRawBody(HttpListenerRequest req)
        {
            using (var sr = new StreamReader(req.InputStream, Encoding.UTF8))
            {
                return sr.ReadToEnd();
            }
        }

        private sealed class KioskSubmittedDoc
        {
            public int Index;
            public string FileToken;
            public byte[] RawBytes;
            public string FileName;
            public int Copies;
            public string ColorMode;
            public string Sides;
            public string PaperSize;
            public string PageRange;
            public string Instructions;
        }

        private static int ExtractFileIndexFromFieldName(string fieldName, int fallbackIndex)
        {
            if (string.IsNullOrWhiteSpace(fieldName)) return fallbackIndex;
            int lb = fieldName.IndexOf('[');
            int rb = lb >= 0 ? fieldName.IndexOf(']', lb + 1) : -1;
            if (lb >= 0 && rb > lb + 1)
            {
                int parsed;
                if (int.TryParse(fieldName.Substring(lb + 1, rb - lb - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) && parsed >= 0)
                    return parsed;
            }
            return fallbackIndex;
        }

        public sealed class MultipartFilePart
        {
            public string FieldName;
            public string FileName;
            public byte[] Bytes;
        }

        public sealed class MultipartFormResult
        {
            public Dictionary<string, string> Fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<MultipartFilePart> Files = new List<MultipartFilePart>();
            public byte[] FileBytes;
            public string FileName;
            public int FileCount;
        }

        public static MultipartFormResult ParseMultipartForm(byte[] body, string contentType)
        {
            var result = new MultipartFormResult();
            if (body == null || body.Length == 0 || string.IsNullOrEmpty(contentType)) return result;
            int bIdx = contentType.IndexOf("boundary=", StringComparison.OrdinalIgnoreCase);
            if (bIdx < 0) return result;
            string rawBoundary = contentType.Substring(bIdx + 9).Trim();
            int semi = rawBoundary.IndexOf(';');
            if (semi >= 0) rawBoundary = rawBoundary.Substring(0, semi).Trim();
            rawBoundary = rawBoundary.Trim('"');
            if (string.IsNullOrEmpty(rawBoundary)) return result;

            byte[] boundaryBytes = Encoding.ASCII.GetBytes("--" + rawBoundary);
            byte[] headerSep = new byte[] { 13, 10, 13, 10 };

            int pos = IndexOfBytes(body, boundaryBytes, 0);
            while (pos >= 0)
            {
                pos += boundaryBytes.Length;
                if (pos + 1 < body.Length && body[pos] == 45 && body[pos + 1] == 45) break;
                if (pos + 1 < body.Length && body[pos] == 13 && body[pos + 1] == 10) pos += 2;

                int next = IndexOfBytes(body, boundaryBytes, pos);
                if (next < 0) break;

                int partEnd = next;
                if (partEnd >= 2 && body[partEnd - 2] == 13 && body[partEnd - 1] == 10) partEnd -= 2;

                int hdrEnd = IndexOfBytes(body, headerSep, pos);
                if (hdrEnd > pos && hdrEnd < partEnd)
                {
                    string hdrText = Encoding.UTF8.GetString(body, pos, hdrEnd - pos);
                    int dataStart = hdrEnd + 4;
                    int dataLen = partEnd - dataStart;

                    string fieldName = null;
                    int nmIdx = hdrText.IndexOf("name=\"", StringComparison.OrdinalIgnoreCase);
                    if (nmIdx >= 0)
                    {
                        nmIdx += 6;
                        int nmEnd = hdrText.IndexOf('"', nmIdx);
                        if (nmEnd > nmIdx) fieldName = hdrText.Substring(nmIdx, nmEnd - nmIdx);
                    }

                    int fnIdx = hdrText.IndexOf("filename=\"", StringComparison.OrdinalIgnoreCase);
                    if (fnIdx >= 0)
                    {
                        fnIdx += 10;
                        int fnEnd = hdrText.IndexOf('"', fnIdx);
                        string partFileName = fnEnd > fnIdx
                            ? Path.GetFileName(hdrText.Substring(fnIdx, fnEnd - fnIdx))
                            : "document.pdf";
                        byte[] partBytes = null;
                        if (dataLen > 0)
                        {
                            partBytes = new byte[dataLen];
                            Buffer.BlockCopy(body, dataStart, partBytes, 0, dataLen);
                        }
                        if (partBytes != null && partBytes.Length > 0)
                        {
                            result.Files.Add(new MultipartFilePart
                            {
                                FieldName = fieldName ?? "",
                                FileName = partFileName,
                                Bytes = partBytes
                            });
                            result.FileCount = result.Files.Count;
                            if (result.FileBytes == null)
                            {
                                result.FileName = partFileName;
                                result.FileBytes = partBytes;
                            }
                        }
                    }
                    else if (!string.IsNullOrEmpty(fieldName) && dataLen >= 0)
                    {
                        result.Fields[fieldName] = Encoding.UTF8.GetString(body, dataStart, dataLen);
                    }
                }
                pos = next;
            }
            return result;
        }

        private static byte[] ExtractMultipartSingleFile(byte[] body, string contentType, out string fileName)
        {
            var parsed = ParseMultipartForm(body, contentType);
            fileName = parsed.FileName;
            return parsed.FileBytes;
        }

        private static int IndexOfBytes(byte[] haystack, byte[] needle, int startIndex)
        {
            if (haystack == null || needle == null || needle.Length == 0 || startIndex < 0) return -1;
            int max = haystack.Length - needle.Length;
            for (int i = startIndex; i <= max; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (haystack[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return i;
            }
            return -1;
        }

        private Dictionary<string, object> ReadJsonBody(HttpListenerRequest req)
        {
            string raw = ReadRawBody(req);
            if (string.IsNullOrWhiteSpace(raw)) return new Dictionary<string, object>();
            return _json.Deserialize<Dictionary<string, object>>(raw) ?? new Dictionary<string, object>();
        }

        private void WriteBytes(HttpListenerResponse res, int statusCode, string contentType, byte[] bytes)
        {
            try
            {
                res.StatusCode = statusCode;
                res.ContentType = contentType;
                res.ContentLength64 = bytes.Length;
                res.OutputStream.Write(bytes, 0, bytes.Length);
                res.OutputStream.Close();
            }
            catch
            {
                try { res.Abort(); } catch { }
            }
        }

        private void WriteJson(HttpListenerResponse res, int statusCode, object payload)
        {
            try
            {
                string json = _json.Serialize(payload);
                byte[] bytes = new UTF8Encoding(false).GetBytes(json);
                WriteBytes(res, statusCode, "application/json; charset=utf-8", bytes);
            }
            catch
            {
                try { res.Abort(); } catch { }
            }
        }

        private void WriteError(HttpListenerResponse res, int statusCode, string errorCode, string message)
        {
            try
            {
                WriteJson(res, statusCode, new Dictionary<string, object>
                {
                    { "error", true },
                    { "errorCode", errorCode },
                    { "message", message }
                });
            }
            catch
            {
                try { res.Abort(); } catch { }
            }
        }

        private void WriteKioskError(HttpListenerResponse res, int statusCode, string errorCode, string message)
        {
            try
            {
                WriteJson(res, statusCode, new Dictionary<string, object>
                {
                    { "error", message },
                    { "errorCode", errorCode },
                    { "message", message }
                });
            }
            catch
            {
                try { res.Abort(); } catch { }
            }
        }

        private Dictionary<string, object> BuildKioskOrderResponse(long orderId, string paymentModeOverride = null, int? impressionsOverride = null)
        {
            var desktopOrd = BuildOrderFromPrintAwayRow(orderId);
            if (desktopOrd == null) return null;

            int tokenNumber = (int)(100 + (orderId % 9000));
            string orderNumber = Convert.ToString(desktopOrd["order_id"] ?? ("PA-" + orderId));
            string totalAmount = Convert.ToString(desktopOrd["total_amount"] ?? "0.00");
            string payMode = !string.IsNullOrWhiteSpace(paymentModeOverride)
                ? paymentModeOverride
                : (string.Equals(Convert.ToString(desktopOrd["payment_mode"]), "cash", StringComparison.OrdinalIgnoreCase) ? "pay_at_counter" : "online");

            int impressions = impressionsOverride ?? 1;
            if (!impressionsOverride.HasValue && desktopOrd.ContainsKey("telemetry") && desktopOrd["telemetry"] is Dictionary<string, object>)
            {
                impressions = Math.Max(1, GetInt((Dictionary<string, object>)desktopOrd["telemetry"], "total_pages", 1));
            }

            return new Dictionary<string, object>
            {
                { "status", "success" },
                { "order_id", orderId },
                { "id", orderId },
                { "order_number", orderNumber },
                { "token_number", tokenNumber },
                { "counter_pin", tokenNumber.ToString(CultureInfo.InvariantCulture) },
                { "counter_otp", tokenNumber.ToString(CultureInfo.InvariantCulture) },
                { "kiosk_token", "pa-kiosk-token-" + orderId },
                { "payment_method", payMode },
                { "payment_required", false },
                { "total_amount", totalAmount },
                { "total_impressions", impressions },
                { "order", desktopOrd }
            };
        }

        private static string GetString(Dictionary<string, object> dict, string key, string defaultVal)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
                return Convert.ToString(val, CultureInfo.InvariantCulture);
            return defaultVal;
        }

        private static int GetInt(Dictionary<string, object> dict, string key, int defaultVal)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                int parsed;
                if (int.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
            }
            return defaultVal;
        }

        private static long GetLong(Dictionary<string, object> dict, string key, long defaultVal)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                long parsed;
                if (long.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
            }
            return defaultVal;
        }

        private static double GetDouble(Dictionary<string, object> dict, string key, double defaultVal)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                double parsed;
                if (double.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    return parsed;
            }
            return defaultVal;
        }

        private static bool GetBool(Dictionary<string, object> dict, string key, bool defaultVal)
        {
            object val;
            if (dict != null && dict.TryGetValue(key, out val) && val != null)
            {
                if (val is bool) return (bool)val;
                bool parsed;
                if (bool.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), out parsed))
                    return parsed;
            }
            return defaultVal;
        }

        private void AppendTunnelSnapshotFields(Dictionary<string, object> payload)
        {
            if (payload == null || _tunnel == null) return;
            try
            {
                var snap = _tunnel.GetStatusSnapshot();
                payload["tunnelOnline"] = snap.IsOnline;
                payload["tunnelState"] = snap.StateName;
                payload["tunnelDisplayStatus"] = snap.DisplayStatus;
                payload["tunnelMode"] = snap.Mode;
                payload["tunnelProvider"] = snap.ModeLabel;
                payload["tunnelRetryCount"] = snap.RetryCount;
                payload["tunnelNextRetryUtc"] = snap.NextRetryUtc.HasValue
                    ? snap.NextRetryUtc.Value.ToString("o", CultureInfo.InvariantCulture)
                    : null;
                payload["tunnelLastFailure"] = snap.LastFailureReason;
            }
            catch { }
        }

        public void Dispose()
        {
            _running = false;
            try { _listener.Stop(); } catch { }
            try { _listener.Close(); } catch { }
        }
    }
}
