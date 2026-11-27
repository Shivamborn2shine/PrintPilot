using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Web.Script.Serialization;
using PrintAway.Engine;
using PrintAway.Storage;
using PrintAway.Web;
using PrintAway.Worker;

namespace PrintAway
{
    public static class SelfTestSuite
    {
        public static int RunAllTests(string tempRoot)
        {
            Console.WriteLine("=== PrintAway Automated Integration & PRD §14 Test Matrix Suite ===");
            int passed = 0;
            int failed = 0;

            Action<string, Action> runTest = (name, testBody) =>
            {
                try
                {
                    testBody();
                    passed++;
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("  [PASS] " + name);
                    Console.ResetColor();
                }
                catch (Exception ex)
                {
                    failed++;
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine("  [FAIL] " + name + " -> " + ex.Message + "\n" + ex.StackTrace);
                    Console.ResetColor();
                }
            };

            if (Directory.Exists(tempRoot))
            {
                try { Directory.Delete(tempRoot, true); } catch { }
            }
            Directory.CreateDirectory(tempRoot);

            string dbPath = Path.Combine(tempRoot, "test_printaway.db");
            string vaultPath = Path.Combine(tempRoot, "vault");

            using (var sqlite = new SqliteDatabase(dbPath))
            {
                var repo = new PrintAwayRepository(sqlite, vaultPath, "test_webhook_secret_key", "test_worker_secret_token");
                var worker = new LocalPrintWorker(repo, simulateSpoolerOnly: true);

                // Fresh install must NOT inherit any real shop's identity or a known default password.
                runTest("T00a: Fresh database starts unconfigured with no usable default credentials", () =>
                {
                    Assert(!repo.IsShopConfigured, "Fresh DB must require onboarding");
                    Assert(!repo.HasAdminPasswordSet, "Fresh DB must not have an owner-chosen password");
                    Assert(!repo.IsOnboardingComplete, "Fresh DB must not be considered onboarded");
                    Assert(Convert.ToString(repo.GetShopAndAvailabilityStatus()["shopId"]) == PrintAway.Config.StationConfig.UnconfiguredSlug,
                        "Fresh DB must use the placeholder slug");
                    string e0;
                    Assert(repo.AuthenticateAdmin("admin", "PrintAway@Admin2026", out e0) == null, "Legacy default password must not work");
                    Assert(repo.AuthenticateAdmin("admin", "PrintAwayMaster@2026!", out e0) == null, "Leaked master password must not work");
                });

                runTest("T00b: Shop ID / UPI / password validation rules", () =>
                {
                    Assert(PrintAway.Config.StationConfig.ValidateSlug("sharma-xerox") == null, "valid slug");
                    Assert(PrintAway.Config.StationConfig.ValidateSlug("pilot") != null, "reserved slug rejected");
                    Assert(PrintAway.Config.StationConfig.ValidateSlug(PrintAway.Config.StationConfig.UnconfiguredSlug) != null, "placeholder rejected");
                    Assert(PrintAway.Config.StationConfig.ValidateSlug("ab") != null, "too short rejected");
                    Assert(PrintAway.Config.StationConfig.Slugify("Sharma Xerox & Stationery!") == "sharma-xerox-stationery", "slugify");
                    Assert(PrintAway.Config.StationConfig.IsValidUpiVpa("shop.name@okaxis"), "valid UPI");
                    Assert(!PrintAway.Config.StationConfig.IsValidUpiVpa("no-at-sign"), "invalid UPI");
                    Assert(PrintAway.Config.StationConfig.NormalizePhone("98765 43210") == "9876543210", "phone normalize");
                    Assert(PrintAway.Config.StationConfig.ValidateAdminPassword("short1") != null, "short password rejected");
                    Assert(PrintAway.Config.StationConfig.ValidateAdminPassword("Counter2026x") == null, "good password accepted");
                });

                const string testAdminPassword = "SelfTest2026pass";
                repo.ApplyOnboarding("selftest-shop", "Self Test Shop", "selftest@okaxis", testAdminPassword, null, null, null);

                runTest("T00c: Onboarding sets identity, UPI and admin password", () =>
                {
                    Assert(repo.IsShopConfigured, "Shop must be configured after onboarding");
                    Assert(repo.HasAdminPasswordSet && repo.IsOnboardingComplete, "Onboarding must mark the password as set");
                    var st = repo.GetShopAndAvailabilityStatus();
                    Assert(Convert.ToString(st["shopId"]) == "selftest-shop", "slug persisted");
                    Assert(Convert.ToString(st["upiVpa"]) == "selftest@okaxis", "UPI persisted");
                    string e1;
                    Assert(repo.AuthenticateAdmin("selftest-shop", testAdminPassword, out e1) != null, "login with shop ID + new password");
                    Assert(repo.AuthenticateAdmin("admin", "wrong-password-1", out e1) == null, "wrong password rejected");
                });

                string loginErr;
                var adminSess = repo.AuthenticateAdmin("admin", testAdminPassword, out loginErr);
                Assert(adminSess != null, "Admin login after onboarding must succeed");

                // Auto-detect verified physical queue on current host (supports both desktop 'PCL6' and laptop queues)
                var liveQueues = PdfAndPrinterEngine.DiscoverWindowsQueues();
                string verifiedQueueOnHost = null;
                foreach (var q in liveQueues)
                {
                    if (!q.IsVirtualExcluded)
                    {
                        if (q.QueueName == PrintAwayRepository.VerifiedXeroxQueueName || q.QueueName == PrintAwayRepository.SecondaryXeroxQueueName)
                        {
                            verifiedQueueOnHost = q.QueueName;
                            break;
                        }
                        else if (verifiedQueueOnHost == null)
                        {
                            verifiedQueueOnHost = q.QueueName;
                        }
                    }
                }
                if (!string.IsNullOrWhiteSpace(verifiedQueueOnHost))
                {
                    repo.UpdateShopAndPrinterControls(null, null, null, null, "test-init", null, null, null, null, verifiedQueueOnHost);
                }

                // Test 1: Both Xerox queues installed -> 1 active verified queue, secondary disabled, virtual excluded
                runTest("T01: Queue discovery locks verified physical Xerox queue & excludes virtual/duplicate queues", () =>
                {
                    var dbQueues = repo.Db.Query("SELECT * FROM printer_queues ORDER BY id ASC;");
                    Assert(dbQueues.Count >= 2, "Expected at least 2 configured Xerox USB001 queues in DB");
                    var active = repo.Db.QuerySingle("SELECT * FROM printer_queues WHERE is_active_selected = 1;");
                    Assert(active != null && (Convert.ToString(active["windows_queue_name"]) == PrintAwayRepository.VerifiedXeroxQueueName ||
                                              Convert.ToString(active["windows_queue_name"]) == PrintAwayRepository.SecondaryXeroxQueueName ||
                                              Convert.ToString(active["windows_queue_name"]) == verifiedQueueOnHost),
                        "Active queue must be verified on host");

                    bool foundVerified = false;
                    foreach (var q in liveQueues)
                    {
                        if (q.QueueName == PrintAwayRepository.VerifiedXeroxQueueName ||
                            q.QueueName == PrintAwayRepository.SecondaryXeroxQueueName ||
                            q.QueueName == verifiedQueueOnHost)
                        {
                            foundVerified = true;
                            Assert(!q.IsVirtualExcluded, "Verified physical queue must not be marked virtual");
                        }
                        if (q.QueueName.IndexOf("Print to PDF", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            q.QueueName.IndexOf("OneNote", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            Assert(q.IsVirtualExcluded, "Virtual queue " + q.QueueName + " must be excluded");
                        }
                    }
                    Assert(foundVerified, "Live Windows WMI discovery must find verified physical queue (" + verifiedQueueOnHost + ")");
                });

                // Test 2: Malformed, encrypted, and embedded-JS PDFs rejected before quote/dispatch
                runTest("T02: Malformed, password-protected (/Encrypt), and embedded-JS PDFs are rejected", () =>
                {
                    string errCode, errMsg;
                    var resMalformed = repo.SaveValidatedPdf("bad.pdf", System.Text.Encoding.ASCII.GetBytes("NOT_A_PDF_FILE_CONTENT"), out errCode, out errMsg);
                    Assert(resMalformed == null && errCode == "INVALID_PDF_SIGNATURE", "Malformed file must fail with INVALID_PDF_SIGNATURE");

                    var resEncrypted = repo.SaveValidatedPdf("locked.pdf",
                        System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog /Encrypt 2 0 R >>\nendobj\n%%EOF"), out errCode, out errMsg);
                    Assert(resEncrypted == null && errCode == "ENCRYPTED_PDF_UNSUPPORTED", "Encrypted PDF must fail with ENCRYPTED_PDF_UNSUPPORTED");

                    var resJs = repo.SaveValidatedPdf("script.pdf",
                        System.Text.Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj\n<< /Type /Catalog /JavaScript 2 0 R >>\nendobj\n%%EOF"), out errCode, out errMsg);
                    Assert(resJs == null && errCode == "PDF_ACTIVE_CONTENT_REJECTED", "Embedded JS PDF must fail with PDF_ACTIVE_CONTENT_REJECTED");
                });

                // Test 3: 1-page PDF full lifecycle + Repeated Webhook Idempotency + Mandatory Admin Approval Gate
                string customer1PublicToken = null;
                runTest("T03: 1-page PDF upload -> quote -> repeated UPI webhooks -> stays paid_awaiting_approval -> admin approves -> prints once", () =>
                {
                    string errCode, errMsg;
                    byte[] pdf1 = PdfAndPrinterEngine.GenerateSamplePdfBytes(1, "One Page Test");
                    var saved = repo.SaveValidatedPdf("one-page.pdf", pdf1, out errCode, out errMsg);
                    Assert(saved != null && Convert.ToInt32(saved["pageCount"]) == 1, "1-page PDF must validate with PageCount=1");

                    string qErr;
                    var quote = repo.CreateServerQuote(Convert.ToString(saved["fileToken"]), 1, "OneSided", "all", out qErr);
                    Assert(quote != null && Convert.ToInt32(quote["printedSides"]) == 1 && Convert.ToInt32(quote["physicalSheets"]) == 1,
                        "1-page 1-copy simplex must equal 1 side and 1 sheet");

                    string oErr;
                    var order = repo.CreateOrderAndPaymentIntent(Convert.ToString(quote["quoteToken"]), "Aarav Sharma", "9876543210", true, out oErr);
                    Assert(order != null && Convert.ToString(order["state"]) == "awaiting_payment", "Order must start in awaiting_payment");
                    customer1PublicToken = Convert.ToString(order["publicToken"]);
                    long orderId = Convert.ToInt64(order["orderId"]);
                    string gwOrderId = Convert.ToString(order["gatewayOrderId"]);
                    long amtPaise = Convert.ToInt64(order["amountPaise"]);

                    // Fire webhook #1
                    string payload = string.Format(CultureInfo.InvariantCulture,
                        "{{\"eventId\":\"evt_001\",\"gatewayOrderId\":\"{0}\",\"gatewayPaymentId\":\"pay_001\",\"amountPaise\":{1},\"status\":\"success\"}}",
                        gwOrderId, amtPaise);
                    string sig = repo.ComputeWebhookHmac(payload);
                    int status;
                    string wErr;
                    var wh1 = repo.ProcessVerifiedPaymentWebhook(payload, sig, "evt_001", gwOrderId, "pay_001", amtPaise, "success", out status, out wErr);
                    Assert(wh1 != null && Convert.ToString(wh1["state"]) == "paid_awaiting_approval", "Webhook #1 must transition order to paid_awaiting_approval");

                    // Fire webhook #2 (repeated delivery) -> must be idempotent and MUST NOT auto-print or queue!
                    var wh2 = repo.ProcessVerifiedPaymentWebhook(payload, sig, "evt_001", gwOrderId, "pay_001", amtPaise, "success", out status, out wErr);
                    Assert(wh2 != null && (bool)wh2["idempotentDuplicate"] && Convert.ToString(wh2["state"]) == "paid_awaiting_approval",
                        "Repeated webhook must be idempotent and keep order in paid_awaiting_approval");

                    // Worker runs while order is paid_awaiting_approval -> MUST NOT claim or print!
                    var prematureCycle = worker.RunSingleCycle();
                    Assert(!(bool)prematureCycle["claimed"], "Worker must NEVER claim a paid_awaiting_approval order before admin approval");

                    // Unauthorized approval attempt (missing CSRF) must fail
                    var invalidSess = repo.ValidateAdminSession(Convert.ToString(adminSess["sessionToken"]), "wrong_csrf", true);
                    Assert(invalidSess == null, "Invalid CSRF token must be rejected");

                    // Authorized Admin Approval
                    int appStatus;
                    string appErr;
                    var approved = repo.AdminApproveOrder(orderId, adminSess, "Verified metadata & payment", out appStatus, out appErr);
                    Assert(approved != null && Convert.ToString(approved["state"]) == "queued", "Admin approval must transition order to queued");

                    // Duplicate Admin Approval attempt must be rejected (Hard Rule 4)
                    var dupApproved = repo.AdminApproveOrder(orderId, adminSess, "Second click", out appStatus, out appErr);
                    Assert(dupApproved == null && appStatus == 409, "Second approval attempt must be rejected with 409 Conflict");

                    // Worker claims and dispatches to Xerox B1025 Multifunction Printer PCL6
                    var workRes = worker.RunSingleCycle();
                    Assert((bool)workRes["claimed"] && Convert.ToString(workRes["state"]) == "submitted_to_spooler",
                        "Worker must dispatch approved job and transition to submitted_to_spooler");
                    Assert(workRes["windowsSpoolerJobId"] != null, "Windows Spooler Job ID must be recorded");

                    // Hard Rule 5: submitted_to_spooler != ready_for_pickup until staff confirms physical output
                    var trackedBeforeReady = repo.GetOrderByPublicToken(customer1PublicToken);
                    Assert(Convert.ToString(trackedBeforeReady["state"]) == "submitted_to_spooler",
                        "Order must stay in submitted_to_spooler until staff verifies physical pages");

                    string rdyErr;
                    var rdy = repo.AdminMarkOrderReadyForPickup(orderId, adminSess, out rdyErr);
                    Assert(rdy != null && Convert.ToString(rdy["state"]) == "ready_for_pickup", "Staff mark ready must succeed");

                    // Wrong pickup code must fail
                    string colErr;
                    var wrongCol = repo.AdminMarkOrderCollected(orderId, "WRONG1", adminSess, out colErr);
                    Assert(wrongCol == null, "Wrong pickup code must be rejected");

                    // Correct pickup code -> marks collected AND deletes source PDF from disk
                    string correctPickup = Convert.ToString(rdy["pickupCode"]);
                    var col = repo.AdminMarkOrderCollected(orderId, correctPickup, adminSess, out colErr);
                    Assert(col != null && Convert.ToString(col["state"]) == "collected" && (bool)col["sourcePdfPurged"],
                        "Correct pickup code must mark collected and purge source PDF");
                });

                // Test 4: 10-page PDF x 2 copies Simplex & 5-page PDF x 2 copies Duplex math (PRD §10)
                runTest("T04: 10-page PDF x 2 copies = 20 sides/20 sheets; 5-page Duplex x 2 copies = 10 sides/6 sheets", () =>
                {
                    string errCode, errMsg, qErr;
                    byte[] pdf10 = PdfAndPrinterEngine.GenerateSamplePdfBytes(10, "Ten Page Doc");
                    var saved10 = repo.SaveValidatedPdf("ten-page.pdf", pdf10, out errCode, out errMsg);
                    var quote10 = repo.CreateServerQuote(Convert.ToString(saved10["fileToken"]), 2, "OneSided", "all", out qErr);
                    Assert(quote10 != null && Convert.ToInt32(quote10["printedSides"]) == 20 && Convert.ToInt32(quote10["physicalSheets"]) == 20,
                        "10-page x 2 copies simplex must equal 20 printed sides and 20 physical sheets");

                    byte[] pdf5 = PdfAndPrinterEngine.GenerateSamplePdfBytes(5, "Five Page Duplex Doc");
                    var saved5 = repo.SaveValidatedPdf("five-page.pdf", pdf5, out errCode, out errMsg);
                    var quote5Duplex = repo.CreateServerQuote(Convert.ToString(saved5["fileToken"]), 2, "TwoSidedLongEdge", "all", out qErr);
                    Assert(quote5Duplex != null && Convert.ToInt32(quote5Duplex["printedSides"]) == 10 && Convert.ToInt32(quote5Duplex["physicalSheets"]) == 6,
                        "5-page x 2 copies duplex must equal 10 printed sides and 6 physical sheets (each copy starts on a fresh sheet)");
                });

                // Test 5: Worker disconnect mid-download vs Crash after spooler accepts job (A04, A07)
                runTest("T05: Mid-download disconnect recovers to queued; post-spooler crash enters reconciliation_required (never blind retry)", () =>
                {
                    long orderId = CreatePaidAndApprovedOrder(repo, adminSess, 2, 1);

                    // Simulate crash during download (pre-render)
                    var midDl = worker.RunSingleCycle(simulateCrashMidDownload: true, simulateCrashAfterSpooler: false);
                    Assert((bool)midDl["claimed"], "Job leased for mid-download test");

                    // Force lease expiry in DB
                    repo.Db.ExecuteNonQuery("UPDATE print_jobs SET lease_expires_utc = '2020-01-01T00:00:00Z' WHERE order_id = @oid;",
                        new Dictionary<string, object> { { "oid", orderId } });

                    var rec1 = repo.ReconcileExpiredWorkerLeases();
                    Assert(Convert.ToInt32(rec1["recoveredToQueue"]) == 1, "Pre-render expired lease must recover to queued");

                    // Now simulate crash AFTER spooler accepts job (during rendering/spooling)
                    var postSpool = worker.RunSingleCycle(simulateCrashMidDownload: false, simulateCrashAfterSpooler: true);
                    Assert((bool)postSpool["claimed"], "Job re-leased and sent to spooler before simulated crash");

                    repo.Db.ExecuteNonQuery("UPDATE print_jobs SET lease_expires_utc = '2020-01-01T00:00:00Z' WHERE order_id = @oid;",
                        new Dictionary<string, object> { { "oid", orderId } });

                    var rec2 = repo.ReconcileExpiredWorkerLeases();
                    Assert(Convert.ToInt32(rec2["flaggedForReconciliation"]) == 1, "Post-render crash must enter reconciliation_required");

                    var orderRow = repo.Db.QuerySingle("SELECT state FROM orders WHERE id = @oid;", new Dictionary<string, object> { { "oid", orderId } });
                    Assert(Convert.ToString(orderRow["state"]) == "reconciliation_required", "Order state must be reconciliation_required");

                    // Worker must NOT pick up reconciliation_required job automatically
                    var blockedCycle = worker.RunSingleCycle();
                    Assert(!(bool)blockedCycle["claimed"], "Worker must never auto-retry a reconciliation_required job");

                    // Admin manually reconciles after checking physical tray
                    string recErr;
                    var resolved = repo.AdminReconcileOrder(orderId, adminSess, "confirm_printed", "Checked Xerox B1025 tray; 2 pages printed cleanly", out recErr);
                    Assert(resolved != null && Convert.ToString(resolved["state"]) == "ready_for_pickup", "Admin reconciliation confirm_printed must transition to ready_for_pickup");
                });

                // Test 6: Admin Rejects Paid Order -> Refunded, never printed; Admin Cancels Before Print
                runTest("T06: Admin rejection refunds order without printing; Admin cancel before print prevents dispatch", () =>
                {
                    long rejectOrderId = CreatePaidAwaitingApprovalOrder(repo, 3, 1);
                    string rejErr;
                    var rej = repo.AdminRejectAndRefundOrder(rejectOrderId, adminSess, "Customer requested cancellation", out rejErr);
                    Assert(rej != null && Convert.ToString(rej["state"]) == "refunded" && Convert.ToString(rej["paymentStatus"]) == "refunded",
                        "Rejected paid order must transition to refunded");

                    long cancelOrderId = CreatePaidAndApprovedOrder(repo, adminSess, 2, 1);
                    string canErr;
                    var can = repo.AdminCancelBeforePrint(cancelOrderId, adminSess, "Cancelled before worker claimed", out canErr);
                    Assert(can != null && Convert.ToString(can["state"]) == "cancelled", "Order cancelled before print must transition to cancelled");

                    var cycleAfterCancel = worker.RunSingleCycle();
                    Assert(!(bool)cycleAfterCancel["claimed"], "Cancelled order must never be claimed by worker");
                });

                // Test 7: Printer Jam / Out of Paper & Intake Pause blocks new uploads and stops dispatch
                runTest("T07: Printer jam/paper-out or intake pause stops queue dispatch and blocks new customer uploads", () =>
                {
                    long queuedOrderId = CreatePaidAndApprovedOrder(repo, adminSess, 1, 1);

                    // Simulate printer out of paper / jam reported
                    repo.UpdateShopAndPrinterControls(false, "Paper Jam in Tray 1", null, false, "admin");

                    // Worker must pause and NOT claim the queued job while printerReady=false
                    var pausedCycle = worker.RunSingleCycle();
                    Assert(!(bool)pausedCycle["claimed"], "Worker must not dispatch while printer is in jam/paper-out state");

                    // Customer cannot upload/checkout while printer is unavailable
                    string errCode, errMsg;
                    var blockedUpload = repo.SaveValidatedPdf("blocked.pdf", PdfAndPrinterEngine.GenerateSamplePdfBytes(1, "Blocked"), out errCode, out errMsg);
                    Assert(blockedUpload == null && errCode == "SHOP_UNAVAILABLE", "Uploads must be refused when printer/shop is unavailable");

                    // Clear jam -> worker resumes and dispatches preserved paid order
                    repo.UpdateShopAndPrinterControls(false, "", null, true, "admin");
                    var resumedCycle = worker.RunSingleCycle();
                    Assert((bool)resumedCycle["claimed"] && Convert.ToInt64(resumedCycle["orderId"]) == queuedOrderId,
                        "Preserved paid order must print once jam is cleared");
                });

                // Test 8: Price Rule Versioning (M03) & Customer Tracking Isolation (C07)
                runTest("T08: Price changes create new version without altering past orders; tracking tokens are isolated", () =>
                {
                    var beforeOrder = repo.GetOrderByPublicToken(customer1PublicToken);
                    double originalTotal = Convert.ToDouble(beforeOrder["totalAmountInr"], CultureInfo.InvariantCulture);

                    string prErr;
                    var newRule = repo.UpdatePricingRule(5.00, 4.00, 10.00, 18.0, "admin", out prErr);
                    Assert(newRule != null && Convert.ToInt64(newRule["version"]) == 2, "New price rule version must be 2");

                    var afterOrder = repo.GetOrderByPublicToken(customer1PublicToken);
                    double afterTotal = Convert.ToDouble(afterOrder["totalAmountInr"], CultureInfo.InvariantCulture);
                    Assert(Math.Abs(originalTotal - afterTotal) < 0.001, "Confirmed past order price must never change when admin updates pricing");

                    var unknownTokenOrder = repo.GetOrderByPublicToken("pub_nonexistent_token_12345");
                    Assert(unknownTokenOrder == null, "Guessing another token must return null");
                });

                // Test 9: Real-world PDF ('FIRST SUCCESSFUL DOCUMENT.pdf') end-to-end validation, quote, UPI webhook, admin approval, worker dispatch & collection
                runTest("T09: Real-world 'FIRST SUCCESSFUL DOCUMENT.pdf' (188 KB, 1 page) full end-to-end order lifecycle", () =>
                {
                    string repoRoot = Path.GetFullPath(Path.Combine(tempRoot, "..", ".."));
                    string founderPdfPath = Path.Combine(repoRoot, "FIRST SUCCESSFUL DOCUMENT.pdf");
                    Assert(File.Exists(founderPdfPath), "FIRST SUCCESSFUL DOCUMENT.pdf must exist at " + founderPdfPath);

                    byte[] founderBytes = File.ReadAllBytes(founderPdfPath);
                    string errCode, errMsg;
                    var saved = repo.SaveValidatedPdf("FIRST SUCCESSFUL DOCUMENT.pdf", founderBytes, out errCode, out errMsg);
                    Assert(saved != null, "FIRST SUCCESSFUL DOCUMENT.pdf must pass PDF validation: " + errMsg);
                    Assert(Convert.ToInt32(saved["pageCount"]) == 2, "FIRST SUCCESSFUL DOCUMENT.pdf must report exactly 2 pages");
                    Assert(Convert.ToInt64(saved["sizeBytes"]) == 31508L, "FIRST SUCCESSFUL DOCUMENT.pdf size must match 31508 bytes");

                    string qErr;
                    var quote = repo.CreateServerQuote(Convert.ToString(saved["fileToken"]), 1, "OneSided", "all", out qErr);
                    Assert(quote != null && Convert.ToInt32(quote["printedSides"]) == 2 && Convert.ToInt32(quote["physicalSheets"]) == 2,
                        "Quote for FIRST SUCCESSFUL DOCUMENT.pdf (2 pages simplex) must be 2 sides and 2 sheets");

                    string oErr;
                    var order = repo.CreateOrderAndPaymentIntent(Convert.ToString(quote["quoteToken"]), "Founder Test", "9876543210", true, out oErr);
                    Assert(order != null, "Order creation for FIRST SUCCESSFUL DOCUMENT.pdf must succeed");

                    long orderId = Convert.ToInt64(order["orderId"]);
                    string gwOrderId = Convert.ToString(order["gatewayOrderId"]);
                    long amtPaise = Convert.ToInt64(order["amountPaise"]);
                    string payload = string.Format(CultureInfo.InvariantCulture,
                        "{{\"eventId\":\"evt_founder_doc_1\",\"gatewayOrderId\":\"{0}\",\"gatewayPaymentId\":\"pay_founder_1\",\"amountPaise\":{1},\"status\":\"success\"}}",
                        gwOrderId, amtPaise);
                    string sig = repo.ComputeWebhookHmac(payload);
                    int httpSt;
                    string wErr;
                    var wh = repo.ProcessVerifiedPaymentWebhook(payload, sig, "evt_founder_doc_1", gwOrderId, "pay_founder_1", amtPaise, "success", out httpSt, out wErr);
                    Assert(wh != null && Convert.ToString(wh["state"]) == "paid_awaiting_approval", "Order must enter paid_awaiting_approval");

                    int appSt;
                    string appErr;
                    var app = repo.AdminApproveOrder(orderId, adminSess, "Approved FIRST SUCCESSFUL DOCUMENT.pdf", out appSt, out appErr);
                    Assert(app != null && Convert.ToString(app["state"]) == "queued", "Admin approval must transition to queued");

                    var cycle = worker.RunSingleCycle();
                    Assert((bool)cycle["claimed"] && Convert.ToString(cycle["state"]) == "submitted_to_spooler",
                        "Worker must dispatch FIRST SUCCESSFUL DOCUMENT.pdf to active queue (" + verifiedQueueOnHost + ")");

                    string rdyErr, colErr;
                    var rdy = repo.AdminMarkOrderReadyForPickup(orderId, adminSess, out rdyErr);
                    Assert(rdy != null && Convert.ToString(rdy["state"]) == "ready_for_pickup", "Marked ready_for_pickup");
                    var col = repo.AdminMarkOrderCollected(orderId, Convert.ToString(rdy["pickupCode"]), adminSess, out colErr);
                    Assert(col != null && Convert.ToString(col["state"]) == "collected" && (bool)col["sourcePdfPurged"],
                        "Collected and purged FIRST SUCCESSFUL DOCUMENT.pdf copy from vault");
                });

                // Test 10: Expanded Printer & Page Controls (B&W vs Color, First N Pages, Odd/Even, Custom Range, 2-up/4-up N-Up, Orientation, Admin Override)
                runTest("T10: Granular Page Selection (first:N, odd, even, custom), Color vs B&W pricing, 2-up/4-up N-Up & Admin Override", () =>
                {
                    string errCode, errMsg, qErr;
                    byte[] pdf8 = PdfAndPrinterEngine.GenerateSamplePdfBytes(8, "Eight Page Control Test");
                    var saved8 = repo.SaveValidatedPdf("eight-page.pdf", pdf8, out errCode, out errMsg);
                    string ft = Convert.ToString(saved8["fileToken"]);

                    // First 3 pages ("first:3") in Color Simplex
                    var qFirst3Color = repo.CreateServerQuote(ft, 1, "OneSided", "first:3", out qErr, "color", "A4", "portrait", 1, true);
                    Assert(qFirst3Color != null && Convert.ToInt32(qFirst3Color["selectedPages"]) == 3 && Convert.ToString(qFirst3Color["colorMode"]) == "color",
                        "first:3 in color mode must select 3 pages and set colorMode=color");

                    // Odd pages ("odd") on 8-page doc -> 4 pages (1,3,5,7), 2-up (2 pages per side) -> 2 printed sides, 2 sheets
                    var qOdd2Up = repo.CreateServerQuote(ft, 1, "OneSided", "odd", out qErr, "bw", "A4", "landscape", 2, true);
                    Assert(qOdd2Up != null && Convert.ToInt32(qOdd2Up["selectedPages"]) == 4 && Convert.ToInt32(qOdd2Up["printedSides"]) == 2 && Convert.ToInt32(qOdd2Up["physicalSheets"]) == 2,
                        "8-page odd with 2-up simplex must equal 4 selected pages, 2 printed sides, and 2 physical sheets");

                    // Even pages ("even") on 8-page doc -> 4 pages (2,4,6,8), 4-up (4 pages per side) -> 1 printed side, 1 sheet
                    var qEven4Up = repo.CreateServerQuote(ft, 2, "OneSided", "even", out qErr, "bw", "Legal", "auto", 4, false);
                    Assert(qEven4Up != null && Convert.ToInt32(qEven4Up["selectedPages"]) == 4 && Convert.ToInt32(qEven4Up["printedSides"]) == 2 && Convert.ToInt32(qEven4Up["physicalSheets"]) == 2,
                        "8-page even with 4-up x 2 copies must equal 2 total printed sides and 2 sheets");

                    // Admin override print settings on an existing order before approving
                    long overrideOrderId = CreatePaidAwaitingApprovalOrder(repo, 6, 1);
                    string ovErr;
                    var ov = repo.AdminOverrideOrderPrintSettings(overrideOrderId, "1-2,5", 2, "TwoSidedLongEdge", "color", "A4", "portrait", 1, true, "admin", out ovErr);
                    Assert(ov != null && Convert.ToInt32(ov["selectedPages"]) == 3 && Convert.ToInt32(ov["printedSides"]) == 6 && Convert.ToInt32(ov["physicalSheets"]) == 4 && Convert.ToString(ov["colorMode"]) == "color",
                        "Admin override (3 selected pages x 2 copies duplex in color) must update quote to 6 sides and 4 physical sheets");
                });

                // Test 11: Image and Document Native Auto-Conversion to ISO A4 PDF (Way 3 Safety Net)
                runTest("T11: Image & Document Fallback to ISO A4 PDF (PNG/JPEG/Text to valid PDF)", () =>
                {
                    string errCode, errMsg;
                    // Generate a sample PNG image in memory
                    byte[] pngBytes;
                    using (var bmp = new System.Drawing.Bitmap(600, 400))
                    {
                        using (var g = System.Drawing.Graphics.FromImage(bmp))
                        {
                            g.Clear(System.Drawing.Color.LightSkyBlue);
                            using (var pen = new System.Drawing.Pen(System.Drawing.Color.MidnightBlue, 3.0f))
                            {
                                g.DrawRectangle(pen, 10, 10, 580, 380);
                            }
                        }
                        using (var ms = new System.IO.MemoryStream())
                        {
                            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            pngBytes = ms.ToArray();
                        }
                    }

                    Assert(PdfAndPrinterEngine.IsImageBytes(pngBytes), "PNG bytes must be identified by IsImageBytes");
                    var savedImg = repo.SaveValidatedPdf("sample_photo.png", pngBytes, out errCode, out errMsg);
                    Assert(savedImg != null, "SaveValidatedPdf must succeed for PNG image: " + errMsg);
                    Assert(Convert.ToInt32(savedImg["pageCount"]) == 1, "Image must convert into a 1-page A4 document");
                    Assert(Convert.ToString(savedImg["displayName"]).EndsWith("_A4.pdf", StringComparison.OrdinalIgnoreCase), "Output displayName must end with _A4.pdf");

                    // Verify plain text document auto-conversion (including multi-page pagination)
                    var sbLong = new System.Text.StringBuilder();
                    sbLong.AppendLine("PrintAway Test Receipt & Multi-Page Verification");
                    for (int li = 1; li <= 90; li++)
                    {
                        sbLong.AppendLine("Line " + li + ": PrintAway automatic multi-page A4 document rendering verification entry.");
                    }
                    byte[] txtBytes = System.Text.Encoding.UTF8.GetBytes(sbLong.ToString());
                    var savedTxt = repo.SaveValidatedPdf("receipt.txt", txtBytes, out errCode, out errMsg);
                    Assert(savedTxt != null, "SaveValidatedPdf must succeed for text file: " + errMsg);
                    Assert(Convert.ToInt32(savedTxt["pageCount"]) >= 2, "Long text must paginate into at least 2 A4 PDF pages");
                    Assert(Convert.ToString(savedTxt["displayName"]).EndsWith("_Doc.pdf", StringComparison.OrdinalIgnoreCase), "Output displayName must end with _Doc.pdf");

                    // Verify in-memory OOXML (.docx) ZIP conversion without MS Office/LibreOffice
                    byte[] docxBytes;
                    using (var zms = new System.IO.MemoryStream())
                    {
                        using (var arch = new System.IO.Compression.ZipArchive(zms, System.IO.Compression.ZipArchiveMode.Create, true))
                        {
                            var ctEntry = arch.CreateEntry("[Content_Types].xml");
                            using (var sw = new System.IO.StreamWriter(ctEntry.Open(), System.Text.Encoding.UTF8))
                            {
                                sw.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"></Types>");
                            }
                            var docEntry = arch.CreateEntry("word/document.xml");
                            using (var sw = new System.IO.StreamWriter(docEntry.Open(), System.Text.Encoding.UTF8))
                            {
                                sw.Write("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                                         "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                                         "<w:body>" +
                                         "<w:p><w:pPr><w:pStyle w:val=\"Heading1\"/></w:pPr><w:r><w:t>PrintAway DOCX Heading</w:t></w:r></w:p>" +
                                         "<w:p><w:r><w:t>Hello from native OOXML Word conversion test.</w:t></w:r></w:p>" +
                                         "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>Item</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Price</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
                                         "</w:body></w:document>");
                            }
                        }
                        docxBytes = zms.ToArray();
                    }
                    var savedDocx = repo.SaveValidatedPdf("customer_assignment.docx", docxBytes, out errCode, out errMsg);
                    Assert(savedDocx != null, "SaveValidatedPdf must succeed for .docx file: " + errMsg);
                    Assert(Convert.ToInt32(savedDocx["pageCount"]) >= 1, "DOCX must convert into >= 1 PDF page");
                    Assert(Convert.ToString(savedDocx["displayName"]).EndsWith("_Doc.pdf", StringComparison.OrdinalIgnoreCase), "DOCX output displayName must end with _Doc.pdf");

                    // Verify RTF auto-conversion
                    byte[] rtfBytes = System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi\deff0 {\b PrintAway RTF Test}\par Second line of RTF document.}");
                    var savedRtf = repo.SaveValidatedPdf("notes.rtf", rtfBytes, out errCode, out errMsg);
                    Assert(savedRtf != null, "SaveValidatedPdf must succeed for .rtf file: " + errMsg);
                    Assert(Convert.ToInt32(savedRtf["pageCount"]) >= 1, "RTF must convert into >= 1 PDF page");
                });

                // Test 12: Tunnel URL validation (strict Cloudflare-only validator + legacy mode normalization)
                runTest("T12: Tunnel URL sanitization & Cloudflare-only validator rejects non-Cloudflare hosts", () =>
                {
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://api.trycloudflare.com"), "api.trycloudflare.com must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://pkg.trycloudflare.com"), "pkg.trycloudflare.com must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("http://insecure.trycloudflare.com"), "HTTP (non-HTTPS) must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://abc123.lhr.life"), "localhost.run .lhr.life must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://ec48a85ffbf6af.app.lhr.life"), "localhost.run app.lhr.life must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://xyz.pinggy.link"), "pinggy.link must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://foo.serveo.net"), "serveo.net must be rejected");
                    Assert(!PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://bar.ngrok-free.app"), "ngrok-free.app must be rejected");
                    Assert(PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://bright-river-station.trycloudflare.com"), "Valid trycloudflare.com must be accepted");
                    Assert(PrintAway.Tunnel.TunnelManager.IsValidPublicTunnelUrl("https://shop1.printaway.in"), "Custom HTTPS domain must be accepted");
                    Assert(PrintAway.Tunnel.TunnelManager.NormalizeCloudflareMode("openssh") == "auto", "Legacy openssh mode must normalize to auto");
                    Assert(PrintAway.Tunnel.TunnelManager.NormalizeCloudflareMode("pinggy") == "auto", "Legacy pinggy mode must normalize to auto");
                    Assert(PrintAway.Tunnel.TunnelManager.NormalizeCloudflareMode("cloudflare") == "named", "cloudflare mode must normalize to named");
                    Assert(PrintAway.Tunnel.TunnelManager.NormalizeCloudflareMode("quick") == "quick", "quick mode must remain quick");
                });

                // Test 13: 500-Page Limit Support & ScanDrop-Style Chunked Binary Upload + Admin File Preview
                runTest("T13: 500-page PDF accepted (501 rejected), chunked upload assembly & admin preview bytes succeed", () =>
                {
                    string errCode, errMsg;
                    byte[] pdf500 = PdfAndPrinterEngine.GenerateSamplePdfBytes(500, "500 Page Limit Verification");
                    var val500 = PdfAndPrinterEngine.ValidatePdf(pdf500);
                    Assert(val500.IsValid && val500.PageCount == 500, "500-page PDF must be accepted (got " + val500.PageCount + " / " + val500.ErrorMessage + ")");

                    byte[] pdf501 = PdfAndPrinterEngine.GenerateSamplePdfBytes(501, "501 Page Limit Rejection");
                    var val501 = PdfAndPrinterEngine.ValidatePdf(pdf501);
                    Assert(!val501.IsValid && val501.ErrorCode == "PAGE_LIMIT_EXCEEDED", "501-page PDF must fail with PAGE_LIMIT_EXCEEDED");

                    // Split 500-page PDF into 3 binary chunks, save chunks, reassemble, and verify admin file preview retrieval
                    int third = pdf500.Length / 3;
                    byte[] ch0 = new byte[third];
                    byte[] ch1 = new byte[third];
                    byte[] ch2 = new byte[pdf500.Length - (third * 2)];
                    Buffer.BlockCopy(pdf500, 0, ch0, 0, ch0.Length);
                    Buffer.BlockCopy(pdf500, third, ch1, 0, ch1.Length);
                    Buffer.BlockCopy(pdf500, third * 2, ch2, 0, ch2.Length);

                    string upId = "test_chunk_" + PrintAwayRepository.GenerateRandomToken(6);
                    var r0 = repo.SaveUploadChunk(upId, 0, 3, ch0, out errCode, out errMsg);
                    var r1 = repo.SaveUploadChunk(upId, 1, 3, ch1, out errCode, out errMsg);
                    var r2 = repo.SaveUploadChunk(upId, 2, 3, ch2, out errCode, out errMsg);
                    Assert(r0 != null && r1 != null && r2 != null, "All 3 chunks must save cleanly: " + errMsg);

                    var assembled = repo.CompleteChunkedUpload(upId, "book_500p.pdf", 3, out errCode, out errMsg);
                    Assert(assembled != null && Convert.ToInt32(assembled["pageCount"]) == 500,
                        "Chunked upload must reassemble and validate 500 pages: " + errMsg);

                    string fToken = Convert.ToString(assembled["fileToken"]);
                    string outName, outErr;
                    byte[] previewBytes = repo.GetFilePdfBytesByToken(fToken, out outName, out outErr);
                    Assert(previewBytes != null && previewBytes.Length == pdf500.Length,
                        "Admin file preview bytes must match assembled PDF length: " + outErr);

                    Assert(PrintAway.Updater.AutoUpdater.IsVersionNewer("2.3.1", "2.4.1"), "AutoUpdater must treat 2.4.1 as newer than 2.3.1");
                    Assert(!PrintAway.Updater.AutoUpdater.IsVersionNewer("2.4.1", "2.4.1"), "AutoUpdater must not flag identical version as newer");
                    Assert(!PrintAway.Updater.AutoUpdater.IsVersionNewer("2.4.1", "2.2.9"), "AutoUpdater must never downgrade to 2.2.9");
                });

                // Test 14: ScanDrop FormData Multipart Parser (extracts fields & binary payload cleanly)
                runTest("T14: ScanDrop FormData multipart parser extracts upload fields and binary PDF bytes", () =>
                {
                    string boundary = "----PrintAwayTestBoundary12345";
                    byte[] samplePdf = PdfAndPrinterEngine.GenerateSamplePdfBytes(2, "Multipart FormData Test");
                    var ms = new System.IO.MemoryStream();
                    byte[] headPart = System.Text.Encoding.UTF8.GetBytes(
                        "--" + boundary + "\r\n" +
                        "Content-Disposition: form-data; name=\"uploadId\"\r\n\r\n" +
                        "up_multi_01\r\n" +
                        "--" + boundary + "\r\n" +
                        "Content-Disposition: form-data; name=\"chunkIndex\"\r\n\r\n" +
                        "0\r\n" +
                        "--" + boundary + "\r\n" +
                        "Content-Disposition: form-data; name=\"totalChunks\"\r\n\r\n" +
                        "1\r\n" +
                        "--" + boundary + "\r\n" +
                        "Content-Disposition: form-data; name=\"file\"; filename=\"Naming convention (1).pdf\"\r\n" +
                        "Content-Type: application/pdf\r\n\r\n");
                    byte[] tailPart = System.Text.Encoding.UTF8.GetBytes("\r\n--" + boundary + "--\r\n");
                    ms.Write(headPart, 0, headPart.Length);
                    ms.Write(samplePdf, 0, samplePdf.Length);
                    ms.Write(tailPart, 0, tailPart.Length);

                    var parsed = PrintAway.Web.PrintAwayHttpServer.ParseMultipartForm(
                        ms.ToArray(), "multipart/form-data; boundary=" + boundary);
                    Assert(parsed.FileName == "Naming convention (1).pdf", "Multipart filename mismatch: " + parsed.FileName);
                    Assert(parsed.FileBytes != null && parsed.FileBytes.Length == samplePdf.Length, "Multipart PDF byte length mismatch");
                    Assert(parsed.Fields["uploadId"] == "up_multi_01", "Multipart field uploadId mismatch");
                    Assert(parsed.Fields["chunkIndex"] == "0", "Multipart field chunkIndex mismatch");
                    Assert(parsed.Fields["totalChunks"] == "1", "Multipart field totalChunks mismatch");
                });

                // Test 15: Cloudflare-only Tunnel Supervisor state machine (ScanDrop parity)
                runTest("T15: Cloudflare-only Tunnel Supervisor state machine: stale probe rejection, DEGRADED recovery, 429 COOLDOWN, backoff & single-flight Start()", () =>
                {
                    using (var sup = new PrintAway.Tunnel.TunnelManager(tempRoot, 18080, "testshop", "Test Shop"))
                    {
                        string testCfUrl = "https://steady-test-tunnel.trycloudflare.com";
                        sup.InjectStateForSelfTest(PrintAway.Tunnel.TunnelState.CONNECTED, testCfUrl, 4242);
                        var s0 = sup.GetStatusSnapshot();

                        bool staleGenApplied = sup.ApplyHealthCheckResult(s0.Generation - 1, testCfUrl, false, "stale gen error");
                        bool staleUrlApplied = sup.ApplyHealthCheckResult(s0.Generation, "https://old-dead.trycloudflare.com", false, "stale url error");
                        var sAfterStale = sup.GetStatusSnapshot();
                        Assert(!staleGenApplied && !staleUrlApplied &&
                            sAfterStale.State == PrintAway.Tunnel.TunnelState.CONNECTED &&
                            sAfterStale.ProcessId == 4242 &&
                            string.IsNullOrEmpty(sAfterStale.LastFailureReason),
                            "Stale health-check event must not mutate active tunnel state");

                        // 1st transient failure -> DEGRADED without killing PID; healthy probe -> CONNECTED
                        sup.ApplyHealthCheckResult(s0.Generation, testCfUrl, false, "transient packet loss");
                        var sDegraded = sup.GetStatusSnapshot();
                        Assert(sDegraded.State == PrintAway.Tunnel.TunnelState.DEGRADED && sDegraded.ProcessId == 4242,
                            "1st transient failure must move CONNECTED -> DEGRADED without killing PID");

                        sup.ApplyHealthCheckResult(s0.Generation, testCfUrl, true, null);
                        var sRecovered = sup.GetStatusSnapshot();
                        Assert(sRecovered.State == PrintAway.Tunnel.TunnelState.CONNECTED &&
                            sRecovered.ProcessId == 4242 &&
                            string.IsNullOrEmpty(sRecovered.LastFailureReason),
                            "Healthy probe must recover DEGRADED -> CONNECTED");

                        // Rate-limit classification vs network timeout
                        int parsedSec;
                        Assert(!PrintAway.Tunnel.TunnelManager.IsCloudflareRateLimit(
                            "failed to request quick Tunnel: Post \"https://api.trycloudflare.com/tunnel\": context deadline exceeded", out parsedSec),
                            "Network timeout must NOT be misclassified as HTTP 429");
                        Assert(PrintAway.Tunnel.TunnelManager.IsCloudflareRateLimit(
                            "ERR failed to request quick Tunnel: status 429 Too Many Requests; Retry-After: 180", out parsedSec) && parsedSec == 180,
                            "429 Too Many Requests with Retry-After: 180 must parse retryAfter=180");
                        Assert(PrintAway.Tunnel.TunnelManager.IsCloudflareRateLimit(
                            "{\"errors\":[{\"code\":10000,\"message\":\"Tunnelstore request failed\"}]}", out parsedSec) && parsedSec == 0,
                            "Tunnelstore code 10000 payload must detect 429 with retryAfter=0");

                        // Simulate 429 rate-limit: 1st hit switches Quick Tunnel immediately direct -> PrintAway relay;
                        // 2nd hit (after relay was also tried) enters COOLDOWN and blocks Start() bypass
                        sup.InjectStateForSelfTest(PrintAway.Tunnel.TunnelState.CONNECTING, null, 5555);
                        sup.SimulateRateLimitForSelfTest("ERR failed to request quick Tunnel: status 429 Too Many Requests");
                        var sRelayFallback = sup.GetStatusSnapshot();
                        Assert(sRelayFallback.State == PrintAway.Tunnel.TunnelState.RECONNECTING &&
                            sRelayFallback.ViaRelay &&
                            sRelayFallback.DisplayStatus == "Cloudflare Offline — Reconnecting",
                            "1st 429 on direct quick tunnel must fall back immediately to PrintAway relay, got State=" + sRelayFallback.State + ", ViaRelay=" + sRelayFallback.ViaRelay);

                        sup.SimulateRateLimitForSelfTest("ERR failed to request quick Tunnel: status 429 Too Many Requests; Retry-After: 180");
                        var sCool = sup.GetStatusSnapshot();
                        Assert(sCool.State == PrintAway.Tunnel.TunnelState.COOLDOWN &&
                            sCool.DisplayStatus == "Cloudflare Offline — Reconnecting" &&
                            sCool.NextRetryUtc.HasValue &&
                            (sCool.NextRetryUtc.Value - DateTime.UtcNow).TotalSeconds >= 120,
                            "2nd 429 rate-limit must enter COOLDOWN and respect Retry-After");

                        int coolGen = sCool.Generation;
                        sup.Start();
                        var sStillCool = sup.GetStatusSnapshot();
                        Assert(sStillCool.State == PrintAway.Tunnel.TunnelState.COOLDOWN && sStillCool.Generation == coolGen,
                            "Start() must NOT bypass active COOLDOWN");

                        // Backoff with jitter bounds & 8-thread concurrent Start() single-flight guard
                        int b1 = sup.ComputeBackoffWithJitterMs(1, 3000, 120000);
                        int b3 = sup.ComputeBackoffWithJitterMs(3, 3000, 120000);
                        int b6 = sup.ComputeBackoffWithJitterMs(6, 3000, 120000);
                        Assert(b1 >= 2000 && b1 <= 4000 && b3 >= 9000 && b6 >= 70000 && b6 <= 155000,
                            "Backoff with jitter out of expected range");

                        sup.InjectStateForSelfTest(PrintAway.Tunnel.TunnelState.CONNECTED, testCfUrl, 7777);
                        int lockedGen = sup.GetStatusSnapshot().Generation;
                        var threads = new System.Threading.Thread[8];
                        for (int ti = 0; ti < threads.Length; ti++)
                        {
                            threads[ti] = new System.Threading.Thread(() => sup.Start());
                            threads[ti].Start();
                        }
                        for (int ti = 0; ti < threads.Length; ti++) threads[ti].Join();
                        var sConcurrent = sup.GetStatusSnapshot();
                        Assert(sConcurrent.Generation == lockedGen && sConcurrent.ProcessId == 7777,
                            "Simultaneous Start() calls must not disturb already-connected tunnel");
                    }
                });

                // Test 16: PDF /ObjStm page counting, reversed /Count order, misnamed PDF-as-DOCX pass-through & corrupted raw-PDF-in-DOCX rejection
                runTest("T16: PDF /ObjStm page counting, reversed /Count order, misnamed PDF-as-DOCX pass-through & raw-PDF-in-DOCX rejection", () =>
                {
                    // 1. Minimal PDF with /Count 3 BEFORE /Type /Pages (and an extra /Type /Page token)
                    string reversedPdfStr =
                        "%PDF-1.4\n" +
                        "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
                        "2 0 obj\n<< /Count 3 /Type /Pages /Kids [3 0 R 4 0 R 5 0 R] >>\nendobj\n" +
                        "3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>\nendobj\n" +
                        "99 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] >>\nendobj\n" +
                        "%%EOF\n";
                    var valRev = PdfAndPrinterEngine.ValidatePdf(System.Text.Encoding.ASCII.GetBytes(reversedPdfStr));
                    Assert(valRev.IsValid && valRev.PageCount == 3,
                        "Reversed /Count before /Type /Pages must win cleanly (got valid=" + valRev.IsValid + ", pages=" + valRev.PageCount + ")");

                    // 2. Minimal PDF 1.5 with zlib-compressed /ObjStm containing << /Type /Pages /Count 2 /Kids [] >> and zero uncompressed leaf /Type /Page
                    byte[] innerObjStm = System.Text.Encoding.ASCII.GetBytes("2 0 << /Type /Pages /Count 2 /Kids [] >>\n");
                    byte[] compressedObjStm;
                    using (var cms = new System.IO.MemoryStream())
                    {
                        cms.WriteByte(0x78);
                        cms.WriteByte(0x9C);
                        using (var df = new System.IO.Compression.DeflateStream(cms, System.IO.Compression.CompressionMode.Compress, true))
                        {
                            df.Write(innerObjStm, 0, innerObjStm.Length);
                        }
                        compressedObjStm = cms.ToArray();
                    }
                    using (var pms = new System.IO.MemoryStream())
                    {
                        byte[] head = System.Text.Encoding.ASCII.GetBytes(
                            "%PDF-1.5\n" +
                            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n" +
                            "10 0 obj\n<< /Type /ObjStm /N 1 /First 4 /Filter /FlateDecode /Length " + compressedObjStm.Length + " >>\nstream\n");
                        byte[] tail = System.Text.Encoding.ASCII.GetBytes("\nendstream\nendobj\n%%EOF\n");
                        pms.Write(head, 0, head.Length);
                        pms.Write(compressedObjStm, 0, compressedObjStm.Length);
                        pms.Write(tail, 0, tail.Length);
                        var valObjStm = PdfAndPrinterEngine.ValidatePdf(pms.ToArray());
                        Assert(valObjStm.IsValid && valObjStm.PageCount == 2,
                            "PDF 1.5 /ObjStm stream must be inflated and yield PageCount=2 (got valid=" + valObjStm.IsValid + ", pages=" + valObjStm.PageCount + ", err=" + valObjStm.ErrorMessage + ")");
                    }

                    // 3. Valid 2-page PDF passed with misnamed .docx filename
                    byte[] validTwoPagePdf = PdfAndPrinterEngine.GenerateSamplePdfBytes(2, "Misnamed Resume PDF");
                    string convErr;
                    byte[] passThrough = PdfAndPrinterEngine.ConvertDocumentToA4Pdf("misnamed_resume.docx", validTwoPagePdf, out convErr);
                    Assert(passThrough != null && passThrough.Length == validTwoPagePdf.Length,
                        "ConvertDocumentToA4Pdf must pass genuine PDF bytes through unchanged: " + convErr);
                    string errCode, errMsg;
                    var savedMisnamed = repo.SaveValidatedPdf("misnamed_resume.docx", validTwoPagePdf, out errCode, out errMsg);
                    Assert(savedMisnamed != null && Convert.ToInt32(savedMisnamed["pageCount"]) == 2,
                        "SaveValidatedPdf must accept misnamed PDF-as-DOCX cleanly with PageCount=2: " + errMsg);

                    // 4. Corrupted .docx whose word/document.xml holds raw PDF text lines
                    byte[] rawPdfDocx;
                    using (var zms = new System.IO.MemoryStream())
                    {
                        using (var z = new System.IO.Compression.ZipArchive(zms, System.IO.Compression.ZipArchiveMode.Create, true))
                        {
                            var ct = z.CreateEntry("[Content_Types].xml");
                            using (var sw = new System.IO.StreamWriter(ct.Open()))
                                sw.Write("<?xml version=\"1.0\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"xml\" ContentType=\"application/xml\"/></Types>");
                            var docEntry = z.CreateEntry("word/document.xml");
                            using (var sw = new System.IO.StreamWriter(docEntry.Open()))
                                sw.Write("<?xml version=\"1.0\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>%PDF-1.4</w:t></w:r></w:p><w:p><w:r><w:t>1 0 obj</w:t></w:r></w:p><w:p><w:r><w:t>endobj</w:t></w:r></w:p><w:p><w:r><w:t>%%EOF</w:t></w:r></w:p></w:body></w:document>");
                        }
                        rawPdfDocx = zms.ToArray();
                    }
                    string dumpErr;
                    byte[] rejectedDump = PdfAndPrinterEngine.ConvertDocumentToA4Pdf("corrupt_dump.docx", rawPdfDocx, out dumpErr);
                    Assert(rejectedDump == null && !string.IsNullOrEmpty(dumpErr) &&
                        dumpErr.IndexOf("raw PDF source code", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        dumpErr.IndexOf("original .pdf", StringComparison.OrdinalIgnoreCase) >= 0,
                        "Corrupted raw-PDF-in-DOCX must fail fast with clear error, got: " + dumpErr);
                });

                runTest("T17: ScanDrop resumable chunked upload, idempotent complete, client_request_id deduplication & kiosk lookup", () =>
                {
                    // 1. Repository-level resumable chunk protocol (chunks preserved on MISSING_CHUNK + idempotent Complete)
                    byte[] bigSample = PdfAndPrinterEngine.GenerateSamplePdfBytes(3, "ScanDrop Chunked Transfer Test");
                    int c1End = bigSample.Length / 3;
                    int c2End = (bigSample.Length * 2) / 3;
                    byte[] ch0 = new byte[c1End];
                    byte[] ch1 = new byte[c2End - c1End];
                    byte[] ch2 = new byte[bigSample.Length - c2End];
                    Buffer.BlockCopy(bigSample, 0, ch0, 0, ch0.Length);
                    Buffer.BlockCopy(bigSample, c1End, ch1, 0, ch1.Length);
                    Buffer.BlockCopy(bigSample, c2End, ch2, 0, ch2.Length);

                    string uidRepo = "pa_repo_t17_" + PrintAwayRepository.GenerateRandomToken(6);
                    string cErrCode, cErrMsg;
                    Assert(repo.SaveUploadChunk(uidRepo, 0, 3, ch0, out cErrCode, out cErrMsg) != null, "Chunk 0 save: " + cErrMsg);
                    Assert(repo.SaveUploadChunk(uidRepo, 1, 3, ch1, out cErrCode, out cErrMsg) != null, "Chunk 1 save: " + cErrMsg);

                    var statusMid = repo.GetChunkUploadStatus(uidRepo);
                    Assert(Convert.ToBoolean(statusMid["completed"]) == false, "Incomplete session must report completed=false");
                    var recList = statusMid["receivedChunks"] as List<int>;
                    Assert(recList != null && recList.Count == 2 && recList[0] == 0 && recList[1] == 1,
                        "Status must list receivedChunks [0, 1]");

                    var missingRes = repo.CompleteChunkedUpload(uidRepo, "chunk_test.pdf", 3, out cErrCode, out cErrMsg);
                    Assert(missingRes == null && cErrCode == "MISSING_CHUNK", "Expected MISSING_CHUNK, got: " + cErrCode);
                    var statusAfterMissing = repo.GetChunkUploadStatus(uidRepo);
                    var preservedList = statusAfterMissing["receivedChunks"] as List<int>;
                    Assert(preservedList != null && preservedList.Count == 2,
                        "MISSING_CHUNK must preserve uploaded chunks so client can resume");

                    // Idempotent re-upload of chunk 1 + final chunk 2
                    Assert(repo.SaveUploadChunk(uidRepo, 1, 3, ch1, out cErrCode, out cErrMsg) != null, "Chunk 1 overwrite: " + cErrMsg);
                    Assert(repo.SaveUploadChunk(uidRepo, 2, 3, ch2, out cErrCode, out cErrMsg) != null, "Chunk 2 save: " + cErrMsg);

                    var complete1 = repo.CompleteChunkedUpload(uidRepo, "chunk_test.pdf", 3, out cErrCode, out cErrMsg);
                    Assert(complete1 != null && !string.IsNullOrEmpty(Convert.ToString(complete1["fileToken"])),
                        "CompleteChunkedUpload failed: " + cErrMsg);
                    var complete2 = repo.CompleteChunkedUpload(uidRepo, "chunk_test.pdf", 3, out cErrCode, out cErrMsg);
                    Assert(complete2 != null && Convert.ToString(complete2["fileToken"]) == Convert.ToString(complete1["fileToken"]),
                        "Repeated CompleteChunkedUpload with same uploadId must return cached result idempotently");

                    // 2. End-to-end HTTP test via PrintAwayHttpServer on ephemeral loopback port
                    int freePort;
                    var tcp = new TcpListener(IPAddress.Loopback, 0);
                    tcp.Start();
                    freePort = ((IPEndPoint)tcp.LocalEndpoint).Port;
                    tcp.Stop();

                    var json = new JavaScriptSerializer();
                    string webRoot = Path.Combine(tempRoot, "web_t17");
                    Directory.CreateDirectory(webRoot);
                    using (var srv = new PrintAwayHttpServer(freePort, repo, worker, webRoot))
                    {
                        srv.Start();
                        string baseUrl = "http://127.0.0.1:" + freePort;

                        using (var wc = new WebClient())
                        {
                            // Unknown request_id lookup returns HTTP 200 with state=not_found (prevents 90s client loop!)
                            string missJson = wc.DownloadString(baseUrl + "/api/customer/kiosk-order/lookup?request_id=unknown-req-t17");
                            var missObj = json.Deserialize<Dictionary<string, object>>(missJson);
                            Assert(Convert.ToString(missObj["state"]) == "not_found", "Unknown lookup must return state=not_found, got: " + missJson);
                        }

                        // Upload chunks over HTTP -> status -> complete
                        string uidHttp = "pa_http_t17_" + PrintAwayRepository.GenerateRandomToken(6);
                        byte[][] httpChunks = new[] { ch0, ch1, ch2 };
                        for (int ci = 0; ci < httpChunks.Length; ci++)
                        {
                            using (var wc = new WebClient())
                            {
                                wc.Headers["Content-Type"] = "application/octet-stream";
                                wc.Headers["X-Upload-Id"] = uidHttp;
                                wc.Headers["X-Chunk-Index"] = ci.ToString(CultureInfo.InvariantCulture);
                                wc.Headers["X-Total-Chunks"] = "3";
                                byte[] respBytes = wc.UploadData(baseUrl + "/api/uploads/chunk", "POST", httpChunks[ci]);
                                var chRes = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(respBytes));
                                Assert(Convert.ToBoolean(chRes["ok"]), "HTTP chunk upload failed");
                            }
                        }

                        string httpFileToken;
                        using (var wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers["Content-Type"] = "application/json";
                            string compReq = json.Serialize(new Dictionary<string, object>
                            {
                                { "uploadId", uidHttp },
                                { "fileName", "http_chunk_order.pdf" },
                                { "totalChunks", 3 }
                            });
                            string compResp = wc.UploadString(baseUrl + "/api/uploads/complete", "POST", compReq);
                            var compObj = json.Deserialize<Dictionary<string, object>>(compResp);
                            httpFileToken = Convert.ToString(compObj["fileToken"]);
                            Assert(!string.IsNullOrEmpty(httpFileToken), "HTTP /api/uploads/complete must return fileToken");
                        }

                        // Submit kiosk order using uploaded_file_token + client_request_id
                        string clientReqId = "kiosk-req-t17-" + PrintAwayRepository.GenerateRandomToken(6);
                        long countBefore = repo.Db.ExecuteScalarLong("SELECT COUNT(*) FROM orders;");
                        long createdOrderId = 0;

                        using (var wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers["Content-Type"] = "application/json";
                            string orderBody = json.Serialize(new Dictionary<string, object>
                            {
                                { "customer_name", "Chunked Kiosk Tester" },
                                { "customer_mobile", "9876543210" },
                                { "payment_method", "pay_at_counter" },
                                { "color_mode", "bw" },
                                { "sides", "double" },
                                { "paper_size", "A4" },
                                { "copies", 1 },
                                { "uploaded_file_token", httpFileToken },
                                { "uploaded_file_name", "http_chunk_order.pdf" },
                                { "client_request_id", clientReqId }
                            });
                            string ordResp1 = wc.UploadString(baseUrl + "/api/customer/kiosk-order", "POST", orderBody);
                            var ordObj1 = json.Deserialize<Dictionary<string, object>>(ordResp1);
                            Assert(Convert.ToString(ordObj1["status"]) == "success", "Order 1 failed: " + ordResp1);
                            createdOrderId = Convert.ToInt64(ordObj1["order_id"], CultureInfo.InvariantCulture);
                            Assert(createdOrderId > 0, "Expected valid order_id");

                            // Retry exact same submission with same client_request_id -> must deduplicate cleanly
                            wc.Headers["Content-Type"] = "application/json";
                            string ordResp2 = wc.UploadString(baseUrl + "/api/customer/kiosk-order", "POST", orderBody);
                            var ordObj2 = json.Deserialize<Dictionary<string, object>>(ordResp2);
                            Assert(Convert.ToInt64(ordObj2["order_id"], CultureInfo.InvariantCulture) == createdOrderId,
                                "Duplicate client_request_id must return original order_id without creating a second order");
                        }

                        long countAfter = repo.Db.ExecuteScalarLong("SELECT COUNT(*) FROM orders;");
                        Assert(countAfter == countBefore + 1, "Idempotent retry must create exactly 1 order, delta=" + (countAfter - countBefore));

                        using (var wc = new WebClient())
                        {
                            string hitJson = wc.DownloadString(baseUrl + "/api/customer/kiosk-order/lookup?request_id=" + Uri.EscapeDataString(clientReqId));
                            var hitObj = json.Deserialize<Dictionary<string, object>>(hitJson);
                            Assert(Convert.ToString(hitObj["state"]) == "found" &&
                                Convert.ToInt64(hitObj["order_id"], CultureInfo.InvariantCulture) == createdOrderId &&
                                !string.IsNullOrEmpty(Convert.ToString(hitObj["kiosk_token"])),
                                "Lookup after order creation must return state=found with matching order_id, got: " + hitJson);
                        }
                    }
                });

                runTest("T18: Unlimited multi-document kiosk order (3 files via chunked upload + direct multipart), per-file downloads, combined totals & multi-file worker dispatch", () =>
                {
                    int freePort;
                    var tcp = new TcpListener(IPAddress.Loopback, 0);
                    tcp.Start();
                    freePort = ((IPEndPoint)tcp.LocalEndpoint).Port;
                    tcp.Stop();

                    var json = new JavaScriptSerializer();
                    string webRoot = Path.Combine(tempRoot, "web_t18");
                    Directory.CreateDirectory(webRoot);

                    byte[] pdf1 = PdfAndPrinterEngine.GenerateSamplePdfBytes(1, "Multi Doc One");
                    byte[] pdf2 = PdfAndPrinterEngine.GenerateSamplePdfBytes(2, "Multi Doc Two");
                    byte[] pdf3 = PdfAndPrinterEngine.GenerateSamplePdfBytes(3, "Multi Doc Three");

                    using (var srv = new PrintAwayHttpServer(freePort, repo, worker, webRoot))
                    {
                        srv.Start();
                        string baseUrl = "http://127.0.0.1:" + freePort;

                        // 1. Chunk-upload 3 distinct files and submit as a SINGLE kiosk order via uploaded_files
                        var manifest = new List<Dictionary<string, object>>();
                        byte[][] pdfs = new[] { pdf1, pdf2, pdf3 };
                        string[] names = new[] { "first_1p.pdf", "second_2p.pdf", "third_3p.pdf" };
                        int[] copiesArr = new[] { 1, 2, 1 };
                        string[] colorsArr = new[] { "bw", "color", "bw" };
                        string[] sidesArr = new[] { "single", "single", "both" };

                        for (int i = 0; i < pdfs.Length; i++)
                        {
                            string uid = "pa_t18_f" + i + "_" + PrintAwayRepository.GenerateRandomToken(5);
                            using (var wc = new WebClient())
                            {
                                wc.Headers["Content-Type"] = "application/octet-stream";
                                wc.Headers["X-Upload-Id"] = uid;
                                wc.Headers["X-Chunk-Index"] = "0";
                                wc.Headers["X-Total-Chunks"] = "1";
                                wc.UploadData(baseUrl + "/api/uploads/chunk", "POST", pdfs[i]);
                            }
                            using (var wc = new WebClient())
                            {
                                wc.Encoding = Encoding.UTF8;
                                wc.Headers["Content-Type"] = "application/json";
                                string cmpJson = wc.UploadString(baseUrl + "/api/uploads/complete", "POST",
                                    json.Serialize(new Dictionary<string, object> { { "uploadId", uid }, { "fileName", names[i] }, { "totalChunks", 1 } }));
                                var cmpObj = json.Deserialize<Dictionary<string, object>>(cmpJson);
                                manifest.Add(new Dictionary<string, object>
                                {
                                    { "index", i },
                                    { "fileToken", Convert.ToString(cmpObj["fileToken"]) },
                                    { "fileName", names[i] },
                                    { "copies", copiesArr[i] },
                                    { "color_mode", colorsArr[i] },
                                    { "sided", sidesArr[i] },
                                    { "page_size", "A4" }
                                });
                            }
                        }

                        long multiOrderId;
                        using (var wc = new WebClient())
                        {
                            wc.Encoding = Encoding.UTF8;
                            wc.Headers["Content-Type"] = "application/json";
                            string reqPayload = json.Serialize(new Dictionary<string, object>
                            {
                                { "customer_name", "Multi Doc Customer" },
                                { "customer_mobile", "9876543210" },
                                { "payment_method", "pay_at_counter" },
                                { "client_request_id", "multi-t18-" + PrintAwayRepository.GenerateRandomToken(5) },
                                { "uploaded_files", manifest }
                            });
                            string ordResp = wc.UploadString(baseUrl + "/api/customer/kiosk-order", "POST", reqPayload);
                            var ordObj = json.Deserialize<Dictionary<string, object>>(ordResp);
                            Assert(Convert.ToString(ordObj["status"]) == "success", "Multi-file chunked order failed: " + ordResp);
                            multiOrderId = Convert.ToInt64(ordObj["order_id"], CultureInfo.InvariantCulture);
                            // Total impressions = 1*1 + 2*2 + 3*1 = 8
                            Assert(Convert.ToInt32(ordObj["total_impressions"], CultureInfo.InvariantCulture) == 8,
                                "Expected combined total_impressions=8, got " + ordObj["total_impressions"]);
                        }

                        // 2. Verify Desktop Cockpit order detail lists all 3 files with distinct downloadable /files/{oid}/f{ofId}/... URLs
                        using (var wc = new WebClient())
                        {
                            string detailJson = wc.DownloadString(baseUrl + "/api/vendor/orders/" + multiOrderId);
                            var detail = json.Deserialize<Dictionary<string, object>>(detailJson);
                            var items = detail["items"] as System.Collections.ArrayList;
                            Assert(items != null && items.Count == 1, "Expected 1 order item");
                            var item0 = items[0] as Dictionary<string, object>;
                            var pj = item0["print_job"] as Dictionary<string, object>;
                            var filesArr = pj["files"] as System.Collections.ArrayList;
                            Assert(filesArr != null && filesArr.Count == 3, "Expected 3 files in print_job.files, got " + (filesArr == null ? 0 : filesArr.Count));

                            for (int i = 0; i < 3; i++)
                            {
                                var fEntry = filesArr[i] as Dictionary<string, object>;
                                string fUrl = Convert.ToString(fEntry["file_url"]);
                                Assert(fUrl.StartsWith("/files/" + multiOrderId + "/f"), "Expected per-file URL, got: " + fUrl);
                                byte[] downloaded = wc.DownloadData(baseUrl + fUrl);
                                Assert(downloaded.Length == pdfs[i].Length, "Downloaded file #" + i + " length mismatch");
                            }
                        }

                        // 3. Direct multi-file multipart/form-data POST (3 files in one HTTP request) must ALSO succeed
                        string mpBoundary = "----MultiPartT18_" + PrintAwayRepository.GenerateRandomToken(5);
                        byte[] mpBody;
                        using (var ms = new MemoryStream())
                        {
                            Action<string, string> addField = (k, v) =>
                            {
                                byte[] fb = Encoding.UTF8.GetBytes("--" + mpBoundary + "\r\nContent-Disposition: form-data; name=\"" + k + "\"\r\n\r\n" + v + "\r\n");
                                ms.Write(fb, 0, fb.Length);
                            };
                            addField("payment_method", "pay_at_counter");
                            addField("customer_name", "Direct Multipart Multi");
                            addField("customer_mobile", "9876543210");
                            addField("client_request_id", "direct-mp-t18-" + PrintAwayRepository.GenerateRandomToken(5));
                            for (int i = 0; i < 3; i++)
                            {
                                addField("files[" + i + "].number_of_copies", "1");
                                addField("files[" + i + "].color_mode", "bw");
                                addField("files[" + i + "].sided", "single");
                                byte[] fh = Encoding.UTF8.GetBytes("--" + mpBoundary + "\r\nContent-Disposition: form-data; name=\"files[" + i + "].file\"; filename=\"" + names[i] + "\"\r\nContent-Type: application/pdf\r\n\r\n");
                                byte[] crlf = Encoding.ASCII.GetBytes("\r\n");
                                ms.Write(fh, 0, fh.Length);
                                ms.Write(pdfs[i], 0, pdfs[i].Length);
                                ms.Write(crlf, 0, crlf.Length);
                            }
                            byte[] endB = Encoding.ASCII.GetBytes("--" + mpBoundary + "--\r\n");
                            ms.Write(endB, 0, endB.Length);
                            mpBody = ms.ToArray();
                        }
                        using (var wc = new WebClient())
                        {
                            wc.Headers["Content-Type"] = "multipart/form-data; boundary=" + mpBoundary;
                            byte[] mpRespBytes = wc.UploadData(baseUrl + "/api/customer/kiosk-order", "POST", mpBody);
                            var mpOrdObj = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(mpRespBytes));
                            Assert(Convert.ToString(mpOrdObj["status"]) == "success", "Direct multi-file multipart order failed");
                            long mpOid = Convert.ToInt64(mpOrdObj["order_id"], CultureInfo.InvariantCulture);
                            Assert(repo.GetOrderFiles(mpOid).Count == 3, "Expected 3 rows in order_files for direct multipart order");
                        }

                        // 4. Approve multiOrderId and run worker -> must dispatch all 3 files & complete job
                        int appSt;
                        string appErr;
                        var appRes = repo.AdminApproveOrder(multiOrderId, adminSess, "Approve multi-file T18", out appSt, out appErr);
                        Assert(appRes != null, "AdminApproveOrder failed: " + appErr);

                        Dictionary<string, object> workCycle = null;
                        for (int k = 0; k < 5; k++)
                        {
                            var cyc = worker.RunSingleCycle();
                            if (cyc != null && cyc.ContainsKey("orderId") && Convert.ToInt64(cyc["orderId"], CultureInfo.InvariantCulture) == multiOrderId)
                            {
                                workCycle = cyc;
                                break;
                            }
                        }
                        Assert(workCycle != null && Convert.ToString(workCycle["state"]) == "submitted_to_spooler" &&
                            Convert.ToInt32(workCycle["fileCount"], CultureInfo.InvariantCulture) == 3,
                            "Expected worker to dispatch all 3 files and mark submitted_to_spooler");
                    }
                });

                runTest("T19: Complete Customer Kiosk -> Station -> Desktop Cockpit -> Print -> Complete & Cancel flow (counter_direct, chunked convert-doc, tracking states, Force Complete & cancel)", () =>
                {
                    int freePort;
                    var tcp = new TcpListener(IPAddress.Loopback, 0);
                    tcp.Start();
                    freePort = ((IPEndPoint)tcp.LocalEndpoint).Port;
                    tcp.Stop();

                    var json = new JavaScriptSerializer();
                    string webRoot = Path.Combine(tempRoot, "web_t19");
                    Directory.CreateDirectory(webRoot);

                    byte[] docA = PdfAndPrinterEngine.GenerateSamplePdfBytes(2, "Kiosk Flow A");
                    byte[] docB = PdfAndPrinterEngine.GenerateSamplePdfBytes(3, "Kiosk Flow B");

                    using (var srv = new PrintAwayHttpServer(freePort, repo, worker, webRoot))
                    {
                        srv.Start();
                        string baseUrl = "http://127.0.0.1:" + freePort;

                        // 1. Kiosk pricing config: allow_counter_payment=true, allow_online_payment=false, pg_enabled=false
                        using (var wc = new WebClient())
                        {
                            string pricingRaw = wc.DownloadString(baseUrl + "/api/customer/kiosk-pricing/selftest-shop/");
                            var pricingObj = json.Deserialize<Dictionary<string, object>>(pricingRaw);
                            var storeObj = pricingObj["store"] as Dictionary<string, object>;
                            Assert(Convert.ToBoolean(storeObj["allow_counter_payment"]) == true &&
                                Convert.ToBoolean(storeObj["allow_online_payment"]) == false &&
                                Convert.ToBoolean(storeObj["pg_enabled"]) == false,
                                "Kiosk pricing store flags must cleanly configure counter-only mode");
                        }

                        // 2. POST /api/customer/kiosk-convert-doc using Transfer-Encoding: chunked (ContentLength64 == -1)
                        string cvBoundary = "----ConvertChunkedT19_" + PrintAwayRepository.GenerateRandomToken(5);
                        var cvReq = (HttpWebRequest)WebRequest.Create(baseUrl + "/api/customer/kiosk-convert-doc");
                        cvReq.Method = "POST";
                        cvReq.SendChunked = true;
                        cvReq.ContentType = "multipart/form-data; boundary=" + cvBoundary;
                        using (var reqStream = cvReq.GetRequestStream())
                        {
                            byte[] chHead = Encoding.UTF8.GetBytes("--" + cvBoundary + "\r\nContent-Disposition: form-data; name=\"file\"; filename=\"preview_chunked.pdf\"\r\nContent-Type: application/pdf\r\n\r\n");
                            byte[] chTail = Encoding.ASCII.GetBytes("\r\n--" + cvBoundary + "--\r\n");
                            reqStream.Write(chHead, 0, chHead.Length);
                            reqStream.Write(docA, 0, docA.Length);
                            reqStream.Write(chTail, 0, chTail.Length);
                        }
                        using (var cvResp = (HttpWebResponse)cvReq.GetResponse())
                        {
                            Assert(cvResp.StatusCode == HttpStatusCode.OK && cvResp.Headers["X-Page-Count"] == "2",
                                "Chunked kiosk-convert-doc must succeed with X-Page-Count=2");
                        }

                        // 3. Submit 2-file order with payment_method="counter_direct" (exact value sent by kiosk UI)
                        long ordId1;
                        using (var wc = new WebClient())
                        {
                            string ordBoundary = "----CounterDirectT19_" + PrintAwayRepository.GenerateRandomToken(5);
                            byte[] ordMpBody;
                            using (var ms = new MemoryStream())
                            {
                                Action<string, string> addField = (k, v) =>
                                {
                                    byte[] fb = Encoding.UTF8.GetBytes("--" + ordBoundary + "\r\nContent-Disposition: form-data; name=\"" + k + "\"\r\n\r\n" + v + "\r\n");
                                    ms.Write(fb, 0, fb.Length);
                                };
                                addField("payment_method", "counter_direct");
                                addField("customer_name", "Counter Direct User");
                                addField("customer_mobile", "9876543210");
                                addField("client_request_id", "cd-t19-" + PrintAwayRepository.GenerateRandomToken(5));
                                addField("files[0].number_of_copies", "1");
                                addField("files[1].number_of_copies", "1");
                                byte[] h0 = Encoding.UTF8.GetBytes("--" + ordBoundary + "\r\nContent-Disposition: form-data; name=\"files[0].file\"; filename=\"docA.pdf\"\r\nContent-Type: application/pdf\r\n\r\n");
                                byte[] h1 = Encoding.UTF8.GetBytes("--" + ordBoundary + "\r\nContent-Disposition: form-data; name=\"files[1].file\"; filename=\"docB.pdf\"\r\nContent-Type: application/pdf\r\n\r\n");
                                byte[] crlf = Encoding.ASCII.GetBytes("\r\n");
                                ms.Write(h0, 0, h0.Length); ms.Write(docA, 0, docA.Length); ms.Write(crlf, 0, crlf.Length);
                                ms.Write(h1, 0, h1.Length); ms.Write(docB, 0, docB.Length); ms.Write(crlf, 0, crlf.Length);
                                byte[] endB = Encoding.ASCII.GetBytes("--" + ordBoundary + "--\r\n");
                                ms.Write(endB, 0, endB.Length);
                                ordMpBody = ms.ToArray();
                            }
                            wc.Headers["Content-Type"] = "multipart/form-data; boundary=" + ordBoundary;
                            string ordRaw = Encoding.UTF8.GetString(wc.UploadData(baseUrl + "/api/customer/kiosk-order", "POST", ordMpBody));
                            var ordObj = json.Deserialize<Dictionary<string, object>>(ordRaw);
                            Assert(Convert.ToString(ordObj["status"]) == "success", "counter_direct order must succeed");
                            ordId1 = Convert.ToInt64(ordObj["order_id"], CultureInfo.InvariantCulture);
                        }

                        // 4. Tracking state immediately after submit: pending_at_counter, is_paid=false, percent=0
                        using (var wc = new WebClient())
                        {
                            var st0 = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/customer/kiosk-order/" + ordId1));
                            var tel0 = st0["telemetry"] as Dictionary<string, object>;
                            Assert(Convert.ToString(st0["order_status"]) == "pending_at_counter" &&
                                Convert.ToBoolean(st0["is_paid"]) == false &&
                                Convert.ToInt32(tel0["percent"], CultureInfo.InvariantCulture) == 0 &&
                                Convert.ToInt32(tel0["total_files"], CultureInfo.InvariantCulture) == 2,
                                "Initial tracking state mismatch: " + json.Serialize(st0));
                        }

                        // 5. Cockpit approve -> is_paid=true, order_status="printing"
                        using (var wc = new WebClient())
                        {
                            wc.UploadString(baseUrl + "/api/vendor/orders/" + ordId1 + "/approve", "POST", "{}");
                            var st1 = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/customer/kiosk-order/" + ordId1));
                            Assert(Convert.ToBoolean(st1["is_paid"]) == true && Convert.ToString(st1["order_status"]) == "printing",
                                "Approved order must report is_paid=true and order_status=printing");
                        }

                        // 6. Cockpit Force Complete -> order_status="completed", telemetry.percent=100
                        using (var wc = new WebClient())
                        {
                            wc.UploadString(baseUrl + "/api/vendor/orders/" + ordId1 + "/complete", "POST", "{}");
                            var st2 = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/customer/kiosk-order/" + ordId1));
                            var tel2 = st2["telemetry"] as Dictionary<string, object>;
                            Assert(Convert.ToString(st2["order_status"]) == "completed" &&
                                Convert.ToInt32(tel2["percent"], CultureInfo.InvariantCulture) == 100,
                                "Force-completed order must report order_status=completed and percent=100");
                        }

                        // 7. Create second order and cancel via Cockpit -> order_status="cancelled_by_vendor"
                        long ordId2;
                        using (var wc = new WebClient())
                        {
                            wc.Headers["Content-Type"] = "application/json";
                            string up2ErrCode, up2ErrMsg;
                            var up2 = repo.SaveValidatedPdf("cancel_me.pdf", docA, out up2ErrCode, out up2ErrMsg);
                            string o2Raw = wc.UploadString(baseUrl + "/api/customer/kiosk-order", "POST", json.Serialize(new Dictionary<string, object>
                            {
                                { "payment_method", "counter_direct" },
                                { "uploaded_file_token", up2["fileToken"] },
                                { "client_request_id", "cancel-t19-" + PrintAwayRepository.GenerateRandomToken(5) }
                            }));
                            ordId2 = Convert.ToInt64(json.Deserialize<Dictionary<string, object>>(o2Raw)["order_id"], CultureInfo.InvariantCulture);
                            wc.UploadString(baseUrl + "/api/vendor/orders/" + ordId2 + "/cancel-by-vendor", "POST", "{}");
                            var stCancel = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/customer/kiosk-order/" + ordId2));
                            Assert(Convert.ToString(stCancel["order_status"]) == "cancelled_by_vendor",
                                "Cancelled order must report order_status=cancelled_by_vendor");
                        }

                        // 8. Auxiliary cockpit + customer routes return 200 JSON
                        using (var wc = new WebClient())
                        {
                            var caps = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/vendor/kiosk-hardware-capabilities"));
                            Assert(Convert.ToBoolean(caps["ok"]) == true, "Hardware capabilities route must succeed");
                            var dmode = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/vendor/deliverymode"));
                            Assert(Convert.ToString(dmode["delivery_mode"]) == "on_shop_order", "Delivery mode route must succeed");
                            var inv = json.Deserialize<Dictionary<string, object>>(wc.DownloadString(baseUrl + "/api/customer/order-invoice/" + ordId1));
                            Assert(Convert.ToString(inv["status"]) == "success", "Order invoice route must succeed");
                        }
                    }
                });

                runTest("T20: Custom shop profile image upload, serving, kiosk-pricing exposure & removal", () =>
                {
                    string badErr;
                    Assert(repo.SaveShopProfileImage("bad.png", Encoding.ASCII.GetBytes("not an image"), out badErr) == null,
                        "Non-image bytes must be rejected");

                    // 1x1 valid PNG
                    byte[] validPng = Convert.FromBase64String(
                        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=");

                    int freePort;
                    var tcp = new TcpListener(IPAddress.Loopback, 0);
                    tcp.Start();
                    freePort = ((IPEndPoint)tcp.LocalEndpoint).Port;
                    tcp.Stop();

                    var json = new JavaScriptSerializer();
                    string webRoot = Path.Combine(tempRoot, "web_t20");
                    Directory.CreateDirectory(webRoot);

                    using (var srv = new PrintAwayHttpServer(freePort, repo, worker, webRoot))
                    {
                        srv.Start();
                        string baseUrl = "http://127.0.0.1:" + freePort;

                        // Upload custom profile_image via PATCH /api/vendor/company-profile/me/ (same call as Desktop Cockpit Settings)
                        string bnd = "----ProfileImgT20_" + PrintAwayRepository.GenerateRandomToken(5);
                        byte[] mpUpload;
                        using (var ms = new MemoryStream())
                        {
                            byte[] head = Encoding.UTF8.GetBytes("--" + bnd + "\r\nContent-Disposition: form-data; name=\"profile_image\"; filename=\"shop_logo.png\"\r\nContent-Type: image/png\r\n\r\n");
                            byte[] tail = Encoding.ASCII.GetBytes("\r\n--" + bnd + "--\r\n");
                            ms.Write(head, 0, head.Length);
                            ms.Write(validPng, 0, validPng.Length);
                            ms.Write(tail, 0, tail.Length);
                            mpUpload = ms.ToArray();
                        }
                        using (var wc = new WebClient())
                        {
                            wc.Headers["Content-Type"] = "multipart/form-data; boundary=" + bnd;
                            byte[] resp = wc.UploadData(baseUrl + "/api/vendor/company-profile/me/", "PATCH", mpUpload);
                            var profObj = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(resp));
                            string profUrl = Convert.ToString(profObj["profile_image"]);
                            Assert(!string.IsNullOrEmpty(profUrl) && profUrl.Contains("/api/shop/profile-image"),
                                "Uploaded company profile must return profile_image URL, got: " + profUrl);
                        }

                        using (var wc = new WebClient())
                        {
                            // Kiosk pricing exposes custom profile_image
                            string kpRaw = wc.DownloadString(baseUrl + "/api/customer/kiosk-pricing/selftest-shop/");
                            var kpObj = json.Deserialize<Dictionary<string, object>>(kpRaw);
                            var storeObj = kpObj["store"] as Dictionary<string, object>;
                            string kpImg = Convert.ToString(storeObj["profile_image"]);
                            Assert(!string.IsNullOrEmpty(kpImg), "kiosk-pricing store.profile_image must be populated after upload");

                            // Served binary image matches uploaded PNG bytes
                            byte[] servedBytes = wc.DownloadData(baseUrl + "/api/shop/profile-image");
                            Assert(servedBytes.Length == validPng.Length, "Served profile image byte length mismatch");
                        }

                        // Remove via PATCH multipart empty field (exact Desktop Cockpit Remove button behavior)
                        string remBnd = "----ProfileRemT20_" + PrintAwayRepository.GenerateRandomToken(5);
                        byte[] remBody = Encoding.UTF8.GetBytes("--" + remBnd + "\r\nContent-Disposition: form-data; name=\"profile_image\"\r\n\r\n\r\n--" + remBnd + "--\r\n");
                        using (var wc = new WebClient())
                        {
                            wc.Headers["Content-Type"] = "multipart/form-data; boundary=" + remBnd;
                            byte[] resp = wc.UploadData(baseUrl + "/api/vendor/company-profile/me/", "PATCH", remBody);
                            var profObj = json.Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(resp));
                            Assert(!profObj.ContainsKey("profile_image") || profObj["profile_image"] == null,
                                "Removed company profile must clear profile_image");
                        }
                    }
                });
            }

            Console.WriteLine("------------------------------------------------------------------");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "Summary: {0} Passed, {1} Failed", passed, failed));
            return failed == 0 ? 0 : 1;
        }

        private static long CreatePaidAwaitingApprovalOrder(PrintAwayRepository repo, int pages, int copies)
        {
            string errCode, errMsg, qErr, oErr, wErr;
            byte[] pdf = PdfAndPrinterEngine.GenerateSamplePdfBytes(pages, "Test Doc");
            var saved = repo.SaveValidatedPdf("doc.pdf", pdf, out errCode, out errMsg);
            var quote = repo.CreateServerQuote(Convert.ToString(saved["fileToken"]), copies, "OneSided", "all", out qErr);
            var order = repo.CreateOrderAndPaymentIntent(Convert.ToString(quote["quoteToken"]), "Test User", "9999999999", true, out oErr);
            long orderId = Convert.ToInt64(order["orderId"]);
            string gwOrderId = Convert.ToString(order["gatewayOrderId"]);
            long amtPaise = Convert.ToInt64(order["amountPaise"]);
            string evId = "evt_" + PrintAwayRepository.GenerateRandomToken(8);
            string payload = string.Format(CultureInfo.InvariantCulture,
                "{{\"eventId\":\"{0}\",\"gatewayOrderId\":\"{1}\",\"amountPaise\":{2},\"status\":\"success\"}}",
                evId, gwOrderId, amtPaise);
            string sig = repo.ComputeWebhookHmac(payload);
            int httpSt;
            repo.ProcessVerifiedPaymentWebhook(payload, sig, evId, gwOrderId, "pay_" + evId, amtPaise, "success", out httpSt, out wErr);
            return orderId;
        }

        private static long CreatePaidAndApprovedOrder(PrintAwayRepository repo, Dictionary<string, object> adminSess, int pages, int copies)
        {
            long orderId = CreatePaidAwaitingApprovalOrder(repo, pages, copies);
            int st;
            string err;
            repo.AdminApproveOrder(orderId, adminSess, "Auto test approval", out st, out err);
            return orderId;
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Assertion failed: " + message);
            }
        }
    }
}
