// ClaudeKota (Windows) — Claude kullanım kotasını sistem tepsisinde gösterir.
// Sadece https://claude.ai ile konuşur. Sohbet açmaz, token harcamaz.
// Giriş, uygulamanın kendi WebView2 penceresinde bir kez yapılır ve hatırlanır
// (her hesabın oturumu %LOCALAPPDATA%\ClaudeKota\WebView2-<hesap> klasöründe ayrı tutulur).
//
// Test modu: ClaudeKota.exe --selftest <klasör>
//   Uygulamayı açar, durumu log.txt'ye yazar, ekran görüntüleri alır ve kapanır.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace ClaudeKota;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        string? selftest = args.Length >= 2 && args[0] == "--selftest" ? args[1] : null;
        using var mutex = new Mutex(true, "ClaudeKota-tek-ornek", out bool first);
        if (!first && selftest == null) return 0;   // zaten çalışıyor

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var app = new KotaApp(selftest);
        Application.Run(app);
        return app.ExitCode;
    }
}

// ───────────────────────── Yardımcılar ─────────────────────────

static class Fmt
{
    static readonly CultureInfo Tr = new("tr-TR");
    public static readonly Color Green = Color.FromArgb(46, 158, 91);
    public static readonly Color Orange = Color.FromArgb(224, 138, 30);
    public static readonly Color Red = Color.FromArgb(214, 69, 69);
    public static readonly Color Gray = Color.FromArgb(122, 122, 122);

    public static string Pct(double? p) => p is double v ? $"{Math.Round(v):0}%" : "–";
    public static string Num(double? p) => p is double v ? $"{Math.Round(v):0}" : "–";
    public static Color Level(double p) => p >= 90 ? Red : p >= 70 ? Orange : Green;

    public static string When(DateTime? d)
    {
        if (d is not DateTime t) return "";
        return t.Date == DateTime.Today ? t.ToString("HH:mm", Tr) : t.ToString("ddd HH:mm", Tr);
    }

    public static string Reset(DateTime? d) => d == null ? "" : " — sıfırlanma " + When(d);
    public static string Time(DateTime d) => d.ToString("HH:mm", Tr);
}

static class Icons
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);

    public static Bitmap MakeBitmap(string text, Color bg)
    {
        const int size = 32;
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);
        using (var path = RoundedRect(new RectangleF(0.5f, 0.5f, size - 1, size - 1), 7))
        using (var brush = new SolidBrush(bg))
            g.FillPath(brush, path);
        float fontSize = text.Length >= 3 ? 14f : text.Length == 2 ? 19f : 22f;
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, Brushes.White, new RectangleF(0, 1, size, size), sf);
        return bmp;
    }

    public static Icon Make(string text, Color bg)
    {
        using var bmp = MakeBitmap(text, bg);
        IntPtr h = bmp.GetHicon();
        try { using var tmp = Icon.FromHandle(h); return (Icon)tmp.Clone(); }
        finally { DestroyIcon(h); }
    }

    static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

sealed class Settings
{
    public bool HasB { get; set; }

    static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClaudeKota", "settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch { return new Settings(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch { /* ayar kaydedilemezse sessizce geç */ }
    }
}

static class Startup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "ClaudeKota";

    public static bool IsEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Name) is string;
    }

    public static void Set(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(Name, $"\"{Environment.ProcessPath}\"");
        else k.DeleteValue(Name, false);
    }
}

// ───────────────────────── Hesap ─────────────────────────

enum Mode { Idle, Refreshing, Login }

sealed class Usage
{
    public double? Session, Week;
    public DateTime? SessionReset, WeekReset;
    public DateTime Updated;
}

sealed class Account : IDisposable
{
    public readonly string Label;
    public string Name => Label switch { "A" => "M", "B" => "H", _ => Label };   // görünen ad

    readonly Form form;
    readonly WebView2 web;
    readonly System.Windows.Forms.Timer loginTimer = new() { Interval = 3000 };
    readonly Action<string> log;

    public Mode Mode = Mode.Idle;
    public Usage? Usage;
    public string? Error;
    public string ShortError = "";
    public bool WebReady;
    public string? LastApi;
    int token;
    string? orgId;
    bool busy;
    bool pendingLogin;

    public event Action? Changed;

    public Account(string label, Action<string> log)
    {
        Label = label;
        this.log = s => log($"[{Name}] {s}");
        form = new Form
        {
            Text = $"ClaudeKota — Hesap {Name}",
            ClientSize = new Size(480, 720),
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
        };
        web = new WebView2 { Dock = DockStyle.Fill };
        form.Controls.Add(web);
        form.FormClosing += (_, e) =>
        {
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;               // pencereyi yok etme, gizle
            loginTimer.Stop();
            if (Mode == Mode.Login) Mode = Mode.Idle;
            HideWindow();
            Refresh();
        };
        loginTimer.Tick += async (_, _) =>
        {
            if (Mode == Mode.Login && WebReady && web.Source?.Host == "claude.ai") await FetchAll();
        };
        HideWindow();
        form.Show();
        _ = InitAsync();
    }

    public bool Visible => form.Opacity > 0;

    void HideWindow()
    {
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.Location = new Point(-32000, -32000);
    }

    void ShowWindow()
    {
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        form.Location = new Point(wa.Left + (wa.Width - form.Width) / 2, wa.Top + Math.Max(0, (wa.Height - form.Height) / 2));
        form.ShowInTaskbar = true;
        form.Opacity = 1;
        form.Activate();
    }

    async Task InitAsync()
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                      "ClaudeKota", "WebView2-" + Label);
            var opts = new CoreWebView2EnvironmentOptions(
                "--disable-features=CalculateNativeWinOcclusion --disable-background-timer-throttling --disable-renderer-backgrounding");
            var env = await CoreWebView2Environment.CreateAsync(null, dir, opts);
            await web.EnsureCoreWebView2Async(env);
            var core = web.CoreWebView2;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, e) => { e.Handled = true; core.Navigate(e.Uri); };   // Google açılır penceresi vb.
            WebReady = true;
            log($"WebView2 hazır (sürüm {env.BrowserVersionString})");
            if (pendingLogin) OpenLogin(); else Refresh();
        }
        catch (Exception ex)
        {
            log("WebView2 başlatılamadı: " + ex.Message);
            SetError("WebView2 başlatılamadı — Microsoft Edge WebView2 Runtime kurulu olmalı", "wv2");
        }
    }

    // ── Periyodik yenileme (arka planda) ──

    public void Refresh()
    {
        if (!WebReady || Mode != Mode.Idle) return;
        Mode = Mode.Refreshing;
        int t = ++token;
        web.CoreWebView2.Navigate("https://claude.ai/api/organizations");
        CloudflareTimeout(t);
    }

    async void CloudflareTimeout(int t)
    {
        await Task.Delay(45_000);
        if (token != t || Mode != Mode.Refreshing) return;
        Mode = Mode.Idle;
        log("45 sn içinde JSON sayfasına ulaşılamadı (Cloudflare?)");
        SetError("Cloudflare doğrulaması bitmedi — menüden 'giriş yap / doğrula'yı seçin", "cf");
    }

    async void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        log($"sayfa yüklendi: {web.Source} (başarılı={e.IsSuccess}, hata={e.WebErrorStatus})");
        if (Mode != Mode.Refreshing) return;
        string r = await web.ExecuteScriptAsync(
            "(() => { try { JSON.parse(document.body.innerText); return true } catch (e) { return false } })()");
        if (r == "true" && Mode == Mode.Refreshing) await FetchAll();
        else if (r != "true") log("sayfa JSON değil (Cloudflare ara sayfası olabilir), bekleniyor");
    }

    // ── Giriş / doğrulama penceresi ──

    public void OpenLogin()
    {
        if (!WebReady) { pendingLogin = true; return; }
        pendingLogin = false;
        StartLogin("https://claude.ai/login");
    }

    public void OpenClipboardLink()
    {
        string s = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u) ||
            !(u.Host == "claude.ai" || u.Host.EndsWith(".claude.ai", StringComparison.Ordinal)))
        {
            System.Media.SystemSounds.Beep.Play();
            return;
        }
        StartLogin(u.ToString());
    }

    void StartLogin(string url)
    {
        if (!WebReady) return;
        token++;
        Mode = Mode.Login;
        ShowWindow();
        web.CoreWebView2.Navigate(url);
        loginTimer.Start();
    }

    // ── API ──

    async Task<(int code, JsonElement? json, bool html)> Api(string path)
    {
        string expr =
            "(async () => { const r = await fetch(" + JsonSerializer.Serialize(path) +
            ", { credentials: 'include', headers: { 'Accept': 'application/json' } });" +
            " return JSON.stringify({ s: r.status, b: await r.text() }); })()";
        string param = JsonSerializer.Serialize(new { expression = expr, awaitPromise = true, returnByValue = true });
        try
        {
            string res = await web.CoreWebView2.CallDevToolsProtocolMethodAsync("Runtime.evaluate", param);
            using var outer = JsonDocument.Parse(res);
            string? value = outer.RootElement.GetProperty("result").GetProperty("value").GetString();
            using var inner = JsonDocument.Parse(value ?? "{}");
            int code = inner.RootElement.GetProperty("s").GetInt32();
            string body = inner.RootElement.GetProperty("b").GetString() ?? "";
            bool html = body.TrimStart().StartsWith("<", StringComparison.Ordinal);
            JsonElement? json = null;
            try { using var b = JsonDocument.Parse(body); json = b.RootElement.Clone(); } catch { }
            LastApi = $"{path} → HTTP {code}{(html ? " (HTML)" : "")}";
            return (code, json, html);
        }
        catch (Exception ex)
        {
            LastApi = $"{path} → istek başarısız: {ex.Message}";
            return (0, null, false);
        }
    }

    async Task FetchAll()
    {
        if (busy) return;
        busy = true;
        try
        {
            if (orgId == null)
            {
                var (code, json, html) = await Api("/api/organizations");
                if (Mode != Mode.Login) log(LastApi!);
                if (json is not { ValueKind: JsonValueKind.Array } orgs || orgs.GetArrayLength() == 0) { Fail(code, html); return; }
                JsonElement chosen = orgs[0];
                foreach (var o in orgs.EnumerateArray())
                {
                    if (o.TryGetProperty("capabilities", out var caps) && caps.ValueKind == JsonValueKind.Array &&
                        caps.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.String && c.GetString() == "chat"))
                    { chosen = o; break; }
                }
                if (!chosen.TryGetProperty("uuid", out var uuid) || uuid.GetString() is not string id) { Fail(code, html); return; }
                orgId = id;
            }

            var (c2, j2, h2) = await Api($"/api/organizations/{orgId}/usage");
            if (Mode != Mode.Login) log(LastApi!);
            if (j2 is not { ValueKind: JsonValueKind.Object } d ||
                !(d.TryGetProperty("five_hour", out _) || d.TryGetProperty("seven_day", out _)))
            { Fail(c2, h2); return; }

            var (sp, sr) = ParseLimit(d, "five_hour");
            var (wp, wr) = ParseLimit(d, "seven_day");
            Usage = new Usage { Session = sp, SessionReset = sr, Week = wp, WeekReset = wr, Updated = DateTime.Now };
            Succeeded();
        }
        finally { busy = false; }
    }

    static (double?, DateTime?) ParseLimit(JsonElement d, string key)
    {
        if (!d.TryGetProperty(key, out var o) || o.ValueKind != JsonValueKind.Object) return (null, null);
        double? p = o.TryGetProperty("utilization", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;
        DateTime? reset = null;
        if (o.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
            reset = dto.LocalDateTime;
        return (p, reset);
    }

    void Succeeded()
    {
        token++;
        Mode = Mode.Idle;
        loginTimer.Stop();
        Error = null;
        ShortError = "";
        if (Visible) HideWindow();
        log("kota güncellendi");
        Changed?.Invoke();
    }

    void Fail(int code, bool html)
    {
        orgId = null;
        if (Mode == Mode.Login) return;   // kullanıcı hâlâ giriş yapıyor; sessizce bekle
        token++;
        Mode = Mode.Idle;
        if (html && code == 403) SetError("Cloudflare engeli — menüden 'giriş yap / doğrula'yı seçin", "cf");
        else if (code is 401 or 403) SetError("Giriş gerekli — menüden 'giriş yap / doğrula'yı seçin", "giriş");
        else if (code == 0) SetError("Bağlantı hatası", "ağ");
        else SetError($"Beklenmeyen yanıt (HTTP {code})", code.ToString());
    }

    void SetError(string e, string shortError)
    {
        Error = e;
        ShortError = shortError;
        log("hata: " + e);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        loginTimer.Dispose();
        web.Dispose();
        form.Dispose();
    }
}

// ───────────────────────── Uygulama / tepsi ─────────────────────────

sealed class KotaApp : ApplicationContext
{
    readonly List<Account> accounts = new();
    readonly Dictionary<Account, NotifyIcon> icons = new();
    readonly ContextMenuStrip menu = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 300_000 };   // 5 dakikada bir
    readonly Settings settings;
    readonly string? selftestDir;
    readonly List<string> logLines = new();
    public int ExitCode;

    public KotaApp(string? selftestDir)
    {
        this.selftestDir = selftestDir;
        settings = selftestDir == null ? Settings.Load() : new Settings();
        menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
        AddAccount("A");
        if (settings.HasB) AddAccount("B");
        BuildMenu();
        Render();
        timer.Tick += (_, _) => RefreshAll();
        timer.Start();
        if (selftestDir != null) RunSelfTest();
    }

    void Log(string s)
    {
        string line = $"{DateTime.Now:HH:mm:ss} {s}";
        lock (logLines) logLines.Add(line);
        Debug.WriteLine(line);
    }

    void AddAccount(string label)
    {
        var a = new Account(label, Log);
        a.Changed += Render;
        accounts.Add(a);
        var ni = new NotifyIcon { ContextMenuStrip = menu, Visible = true };
        ni.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            // Sol tıkta da menüyü aç
            typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(ni, null);
        };
        icons[a] = ni;
    }

    void RefreshAll() { foreach (var a in accounts) a.Refresh(); }

    void AddSecond()
    {
        if (accounts.Count != 1) return;
        settings.HasB = true;
        settings.Save();
        AddAccount("B");
        Render();
        accounts[1].OpenLogin();
    }

    void RemoveSecond()
    {
        if (accounts.Count != 2) return;
        settings.HasB = false;
        settings.Save();
        var b = accounts[1];
        accounts.RemoveAt(1);
        icons[b].Visible = false;
        icons[b].Dispose();
        icons.Remove(b);
        b.Dispose();
        Render();
    }

    void Render()
    {
        foreach (var a in accounts)
        {
            var ni = icons[a];
            string text;
            Color bg;
            if (a.Usage is Usage u && a.Error == null)
            {
                text = Fmt.Num(u.Session);
                bg = Fmt.Level(Math.Max(u.Session ?? 0, u.Week ?? 0));
            }
            else if (a.Error != null) { text = "!"; bg = Fmt.Gray; }
            else { text = "…"; bg = Fmt.Gray; }

            var old = ni.Icon;
            ni.Icon = Icons.Make(text, bg);
            old?.Dispose();
            ni.Text = Tooltip(a);
        }
    }

    static string Tooltip(Account a)
    {
        string s = $"ClaudeKota — Hesap {a.Name}";
        if (a.Usage is Usage u && a.Error == null)
        {
            s += $"\nOturum (5 sa): {Fmt.Pct(u.Session)}" + (u.SessionReset != null ? $" · {Fmt.When(u.SessionReset)}" : "");
            s += $"\nHaftalık: {Fmt.Pct(u.Week)}" + (u.WeekReset != null ? $" · {Fmt.When(u.WeekReset)}" : "");
        }
        else if (a.Error != null) s += $"\n⚠ {a.ShortError}: menüden giriş yap / doğrula";
        else s += "\nYükleniyor…";
        return s.Length > 127 ? s[..127] : s;
    }

    void BuildMenu()
    {
        menu.Items.Clear();
        bool multi = accounts.Count > 1;
        foreach (var a in accounts)
        {
            string p = multi ? $"Hesap {a.Name}: " : "";
            if (multi) Info($"Hesap {a.Name}", bold: true);
            if (a.Error != null) Info("⚠ " + a.Error);
            if (a.Usage is Usage u)
            {
                Info($"Oturum (5 saat): {Fmt.Pct(u.Session)}{Fmt.Reset(u.SessionReset)}");
                Info($"Haftalık (7 gün): {Fmt.Pct(u.Week)}{Fmt.Reset(u.WeekReset)}");
                Info($"Güncellendi: {Fmt.Time(u.Updated)}");
            }
            else if (a.Error == null) Info("Yükleniyor…");
            Act(p + "Giriş yap / doğrula", a.OpenLogin);
            Act(p + "Panodaki giriş bağlantısını aç", a.OpenClipboardLink);
            menu.Items.Add(new ToolStripSeparator());
        }
        Act("Şimdi yenile", RefreshAll);
        Act("Kullanım sayfasını aç", () =>
            Process.Start(new ProcessStartInfo("https://claude.ai/settings/usage") { UseShellExecute = true }));
        if (multi) Act("İkinci hesabı kaldır", RemoveSecond);
        else Act("İkinci hesap ekle", AddSecond);
        menu.Items.Add(new ToolStripSeparator());
        var startup = new ToolStripMenuItem("Windows açılışında başlat") { Checked = Startup.IsEnabled() };
        startup.Click += (_, _) =>
        {
            try { Startup.Set(!Startup.IsEnabled()); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Açılışta başlat ayarlanamadı"); }
        };
        menu.Items.Add(startup);
        Act("Çıkış", Quit);
    }

    void Info(string text, bool bold = false)
    {
        var i = new ToolStripMenuItem(text) { Enabled = false };
        if (bold) i.Font = new Font(i.Font, FontStyle.Bold);
        menu.Items.Add(i);
    }

    void Act(string text, Action action)
    {
        var i = new ToolStripMenuItem(text);
        i.Click += (_, _) => action();
        menu.Items.Add(i);
    }

    void Quit()
    {
        timer.Stop();
        foreach (var ni in icons.Values) { ni.Visible = false; ni.Dispose(); }
        foreach (var a in accounts) a.Dispose();
        ExitThread();
    }

    // ───────────── Test modu ─────────────

    async void RunSelfTest()
    {
        string dir = selftestDir!;
        Directory.CreateDirectory(dir);
        Log($"Test başladı — Windows {Environment.OSVersion.Version}, .NET {Environment.Version}");
        try
        {
            foreach (var (t, c, n) in new[] {
                         ("…", Fmt.Gray, "yukleniyor"), ("45", Fmt.Level(45), "yesil"),
                         ("78", Fmt.Level(78), "turuncu"), ("100", Fmt.Level(100), "kirmizi"), ("!", Fmt.Gray, "hata") })
            {
                using var b = Icons.MakeBitmap(t, c);
                b.Save(Path.Combine(dir, $"simge-{n}.png"), ImageFormat.Png);
            }
            Log("simge örnekleri kaydedildi");

            AddAccount("B");   // iki hesap görünümünü de dene (ayar kaydedilmez)
            Render();

            await Task.Delay(40_000);
            foreach (var a in accounts)
                Log($"DURUM {a.Name}: webview={a.WebReady} mod={a.Mode} hata={a.Error ?? "-"} son_api={a.LastApi ?? "-"}");
            foreach (var ni in icons.Values) Log("TOOLTIP: " + ni.Text.Replace("\n", " | "));
            BuildMenu();
            foreach (ToolStripItem i in menu.Items) if (i is ToolStripMenuItem) Log("MENÜ: " + i.Text);
            Screenshot("1-masaustu.png");

            accounts[0].OpenLogin();
            await Task.Delay(20_000);
            Log($"Giriş penceresi açık mı: {accounts[0].Visible}");
            Screenshot("2-giris-penceresi.png");

            var wa = Screen.PrimaryScreen!.WorkingArea;
            menu.Show(new Point(wa.Right - 380, wa.Bottom - 20), ToolStripDropDownDirection.AboveLeft);
            await Task.Delay(1500);
            Screenshot("3-menu.png");
            menu.Close();
            Log("TEST TAMAMLANDI");
        }
        catch (Exception ex)
        {
            Log("TEST HATASI: " + ex);
            ExitCode = 1;
        }
        lock (logLines) File.WriteAllLines(Path.Combine(dir, "log.txt"), logLines);
        Quit();
    }

    void Screenshot(string name)
    {
        try
        {
            var bounds = Screen.PrimaryScreen!.Bounds;
            using var bmp = new Bitmap(bounds.Width, bounds.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            bmp.Save(Path.Combine(selftestDir!, name), ImageFormat.Png);
            Log("ekran görüntüsü: " + name);
        }
        catch (Exception ex) { Log($"ekran görüntüsü alınamadı ({name}): {ex.Message}"); }
    }
}
