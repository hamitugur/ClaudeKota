// ClaudeKota — Claude kullanım kotasını macOS menü çubuğunda gösterir.
// Sadece https://claude.ai ile konuşur. Sohbet açmaz, token harcamaz.
// Giriş, uygulamanın kendi WebKit penceresinde bir kez yapılır ve hatırlanır
// (her hesabın oturumu ayrı, macOS'un WebKit veri deposunda tutulur).

import Cocoa
import WebKit
import ServiceManagement

let refreshSeconds: TimeInterval = 300   // 5 dakikada bir

// MARK: - Biçimlendirme

let isoFrac: ISO8601DateFormatter = {
    let f = ISO8601DateFormatter(); f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]; return f
}()
let iso = ISO8601DateFormatter()
let timeFmt: DateFormatter = {
    let f = DateFormatter(); f.locale = Locale(identifier: "tr_TR"); f.dateFormat = "HH:mm"; return f
}()
let dayFmt: DateFormatter = {
    let f = DateFormatter(); f.locale = Locale(identifier: "tr_TR"); f.dateFormat = "EEE HH:mm"; return f
}()

func parseLimit(_ v: Any?) -> (Double?, Date?) {
    guard let o = v as? [String: Any] else { return (nil, nil) }
    let p = (o["utilization"] as? NSNumber)?.doubleValue
    var reset: Date?
    if let r = o["resets_at"] as? String { reset = isoFrac.date(from: r) ?? iso.date(from: r) }
    return (p, reset)
}

func num(_ p: Double?) -> String { p.map { "\(Int($0.rounded()))" } ?? "–" }
func pct(_ p: Double?) -> String { p.map { "\(Int($0.rounded()))%" } ?? "–" }
func dot(_ p: Double) -> String { p >= 90 ? "🔴" : (p >= 70 ? "🟠" : "🟢") }
func resetText(_ d: Date?) -> String {
    guard let d else { return "" }
    let f = Calendar.current.isDateInToday(d) ? timeFmt : dayFmt
    return " — sıfırlanma \(f.string(from: d))"
}

struct Usage {
    var session: Double?, sessionReset: Date?
    var week: Double?, weekReset: Date?
    var updated: Date
}

enum Mode { case idle, refreshing, login }

// Menü çubuğunda görünen adlar (içerideki A/B etiketleri girişleri korumak için aynı kalır)
let displayNames = ["A": "M", "B": "H"]

// MARK: - Bir hesap = kendi oturumu olan bir WebKit penceresi

final class Account: NSObject, WKNavigationDelegate, WKUIDelegate, NSWindowDelegate {
    let label: String
    let window: NSWindow
    let webView: WKWebView
    var mode: Mode = .idle
    var token = 0
    var orgId: String?
    var usage: Usage?
    var error: String?
    var shortError = ""
    var loginTimer: Timer?
    var onChange: (() -> Void)?
    var name: String { displayNames[label] ?? label }

    init(label: String) {
        self.label = label
        let cfg = WKWebViewConfiguration()
        if #available(macOS 14.0, *) {
            let key = "store-\(label)"
            let id: UUID
            if let s = UserDefaults.standard.string(forKey: key), let u = UUID(uuidString: s) {
                id = u
            } else {
                id = UUID()
                UserDefaults.standard.set(id.uuidString, forKey: key)
            }
            cfg.websiteDataStore = WKWebsiteDataStore(forIdentifier: id)   // kalıcı, hesaba özel
        } else {
            cfg.websiteDataStore = .default()
        }
        cfg.applicationNameForUserAgent = "Version/18.0 Safari/605.1.15"
        webView = WKWebView(frame: NSRect(x: 0, y: 0, width: 480, height: 720), configuration: cfg)
        window = NSWindow(contentRect: NSRect(x: 0, y: 0, width: 480, height: 720),
                          styleMask: [.titled, .closable, .resizable], backing: .buffered, defer: false)
        super.init()
        window.title = "ClaudeKota — Hesap \(name)"
        window.isReleasedWhenClosed = false
        window.contentView = webView
        window.delegate = self
        webView.navigationDelegate = self
        webView.uiDelegate = self
        hideWindow()
    }

    var visible: Bool { window.alphaValue > 0 }

    func hideWindow() {
        window.alphaValue = 0
        window.ignoresMouseEvents = true
        window.setFrameOrigin(NSPoint(x: -30000, y: -30000))
        window.orderFrontRegardless()
    }

    func showWindow() {
        window.alphaValue = 1
        window.ignoresMouseEvents = false
        window.center()
        NSApp.activate(ignoringOtherApps: true)
        window.makeKeyAndOrderFront(nil)
    }

    // MARK: Periyodik yenileme (arka planda)

    func refresh() {
        guard mode == .idle else { return }
        mode = .refreshing
        token += 1
        let t = token
        webView.load(URLRequest(url: URL(string: "https://claude.ai/api/organizations")!))
        DispatchQueue.main.asyncAfter(deadline: .now() + 45) { [weak self] in
            guard let self, self.token == t, self.mode == .refreshing else { return }
            self.mode = .idle
            self.setError("Cloudflare doğrulaması bitmedi — menüden 'giriş yap / doğrula'yı seçin", short: "cf")
        }
    }

    func webView(_ webView: WKWebView, didFinish navigation: WKNavigation!) {
        guard mode == .refreshing else { return }
        let js = "(() => { try { JSON.parse(document.body.innerText); return true } catch (e) { return false } })()"
        webView.evaluateJavaScript(js) { [weak self] r, _ in
            guard let self, self.mode == .refreshing, (r as? Bool) == true else { return }  // hâlâ ara sayfa
            self.fetchAll()
        }
    }

    // MARK: Giriş / doğrulama penceresi

    @objc func openLogin() { startLogin(URL(string: "https://claude.ai/login")!) }

    @objc func openClipboardLink() {
        guard let s = NSPasteboard.general.string(forType: .string)?.trimmingCharacters(in: .whitespacesAndNewlines),
              let u = URL(string: s), let h = u.host, h == "claude.ai" || h.hasSuffix(".claude.ai") else {
            NSSound.beep(); return
        }
        startLogin(u)
    }

    func startLogin(_ url: URL) {
        token += 1
        mode = .login
        showWindow()
        webView.load(URLRequest(url: url))
        loginTimer?.invalidate()
        // Giriş tamamlandı mı diye 3 sn'de bir sessizce kontrol et
        loginTimer = Timer.scheduledTimer(withTimeInterval: 3, repeats: true) { [weak self] _ in
            guard let self, self.mode == .login, !self.webView.isLoading,
                  self.webView.url?.host == "claude.ai" else { return }
            self.fetchAll()
        }
    }

    func windowWillClose(_ notification: Notification) {
        if mode == .login { mode = .idle }
        loginTimer?.invalidate(); loginTimer = nil
        DispatchQueue.main.async { [weak self] in self?.hideWindow(); self?.refresh() }
    }

    // Google ile giriş gibi açılır pencereleri aynı pencerede aç
    func webView(_ webView: WKWebView, createWebViewWith configuration: WKWebViewConfiguration,
                 for navigationAction: WKNavigationAction, windowFeatures: WKWindowFeatures) -> WKWebView? {
        webView.load(navigationAction.request)
        return nil
    }

    // MARK: API

    func api(_ path: String, _ done: @escaping (Int, Any?, Bool) -> Void) {
        let js = """
        const r = await fetch(p, { credentials: 'include', headers: { 'Accept': 'application/json' } });
        return JSON.stringify({ s: r.status, b: await r.text() });
        """
        webView.callAsyncJavaScript(js, arguments: ["p": path], in: nil, in: .page) { res in
            var code = 0
            var json: Any?
            var html = false
            if case .success(let v) = res, let str = v as? String,
               let d = str.data(using: .utf8),
               let o = (try? JSONSerialization.jsonObject(with: d)) as? [String: Any] {
                code = (o["s"] as? NSNumber)?.intValue ?? 0
                let body = (o["b"] as? String) ?? ""
                html = body.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix("<")
                if let b = body.data(using: .utf8) { json = try? JSONSerialization.jsonObject(with: b) }
            }
            done(code, json, html)
        }
    }

    func fetchAll() {
        if let org = orgId { fetchUsage(org); return }
        api("/api/organizations") { [weak self] code, json, html in
            guard let self else { return }
            guard let orgs = json as? [[String: Any]], !orgs.isEmpty else { self.fail(code, html); return }
            let o = orgs.first { ($0["capabilities"] as? [String])?.contains("chat") == true } ?? orgs[0]
            guard let id = o["uuid"] as? String else { self.fail(code, html); return }
            self.orgId = id
            self.fetchUsage(id)
        }
    }

    func fetchUsage(_ org: String) {
        api("/api/organizations/\(org)/usage") { [weak self] code, json, html in
            guard let self else { return }
            guard let d = json as? [String: Any], d["five_hour"] != nil || d["seven_day"] != nil else {
                self.fail(code, html); return
            }
            let s = parseLimit(d["five_hour"]), w = parseLimit(d["seven_day"])
            self.usage = Usage(session: s.0, sessionReset: s.1, week: w.0, weekReset: w.1, updated: Date())
            self.succeeded()
        }
    }

    func succeeded() {
        token += 1
        mode = .idle
        loginTimer?.invalidate(); loginTimer = nil
        error = nil; shortError = ""
        if visible { hideWindow() }
        onChange?()
    }

    func fail(_ code: Int, _ html: Bool) {
        orgId = nil
        if mode == .login { return }   // kullanıcı hâlâ giriş yapıyor; sessizce bekle
        token += 1
        mode = .idle
        if html && code == 403 {
            setError("Cloudflare engeli — menüden 'giriş yap / doğrula'yı seçin", short: "cf")
        } else if code == 401 || code == 403 {
            setError("Giriş gerekli — menüden 'giriş yap / doğrula'yı seçin", short: "giriş")
        } else if code == 0 {
            setError("Bağlantı hatası", short: "ağ")
        } else {
            setError("Beklenmeyen yanıt (HTTP \(code))", short: "\(code)")
        }
    }

    func setError(_ e: String, short: String) { error = e; shortError = short; onChange?() }
}

// MARK: - Menü çubuğu

final class AppDelegate: NSObject, NSApplicationDelegate {
    let status = NSStatusBar.system.statusItem(withLength: NSStatusItem.variableLength)
    var accounts: [Account] = []
    var timer: Timer?

    func applicationDidFinishLaunching(_ notification: Notification) {
        addAccount("A")
        if UserDefaults.standard.bool(forKey: "hasB") { addAccount("B") }
        render()
        refresh()
        timer = Timer.scheduledTimer(withTimeInterval: refreshSeconds, repeats: true) { [weak self] _ in
            self?.refresh()
        }
    }

    func addAccount(_ label: String) {
        let a = Account(label: label)
        a.onChange = { [weak self] in self?.render() }
        accounts.append(a)
    }

    @objc func refresh() { accounts.forEach { $0.refresh() } }

    @objc func addSecond() {
        guard accounts.count == 1 else { return }
        UserDefaults.standard.set(true, forKey: "hasB")
        addAccount("B")
        render()
        accounts[1].openLogin()
    }

    @objc func removeSecond() {
        guard accounts.count == 2 else { return }
        UserDefaults.standard.set(false, forKey: "hasB")
        accounts[1].window.orderOut(nil)
        accounts.removeLast()
        render()
    }

    func render() {
        let multi = accounts.count > 1
        var parts: [String] = []
        var worst = 0.0
        var anyUsage = false
        for a in accounts {
            if let u = a.usage, a.error == nil {
                anyUsage = true
                worst = max(worst, u.session ?? 0, u.week ?? 0)
                parts.append(multi ? "\(a.name) \(num(u.session))/\(num(u.week))"
                                   : "\(pct(u.session)) · \(pct(u.week))")
            } else if a.error != nil {
                parts.append(multi ? "\(a.name) ⚠︎" : "⚠︎ \(a.shortError)")
            } else {
                parts.append(multi ? "\(a.name) ◌" : "◌ …")
            }
        }
        status.button?.title = (anyUsage ? dot(worst) + " " : "") + parts.joined(separator: " · ")
        status.menu = buildMenu()
    }

    func info(_ text: String, bold: Bool = false) -> NSMenuItem {
        let i = NSMenuItem(title: text, action: nil, keyEquivalent: "")
        i.isEnabled = false
        if bold {
            i.attributedTitle = NSAttributedString(string: text,
                attributes: [.font: NSFont.boldSystemFont(ofSize: NSFont.systemFontSize)])
        }
        return i
    }

    func action(_ title: String, _ sel: Selector, _ target: AnyObject, _ key: String = "") -> NSMenuItem {
        let i = NSMenuItem(title: title, action: sel, keyEquivalent: key)
        i.target = target
        return i
    }

    func buildMenu() -> NSMenu {
        let m = NSMenu()
        let multi = accounts.count > 1
        for a in accounts {
            let p = multi ? "Hesap \(a.name): " : ""
            if multi { m.addItem(info("Hesap \(a.name)", bold: true)) }
            if let e = a.error { m.addItem(info("⚠︎ " + e)) }
            if let u = a.usage {
                m.addItem(info("Oturum (5 saat): \(pct(u.session))\(resetText(u.sessionReset))"))
                m.addItem(info("Haftalık (7 gün): \(pct(u.week))\(resetText(u.weekReset))"))
                m.addItem(info("Güncellendi: \(timeFmt.string(from: u.updated))"))
            } else if a.error == nil {
                m.addItem(info("Yükleniyor…"))
            }
            m.addItem(action(p + "Giriş yap / doğrula", #selector(Account.openLogin), a))
            m.addItem(action(p + "Panodaki giriş bağlantısını aç", #selector(Account.openClipboardLink), a))
            m.addItem(.separator())
        }
        m.addItem(action("Şimdi yenile", #selector(refresh), self, "r"))
        m.addItem(action("Kullanım sayfasını aç", #selector(openUsagePage), self))
        if multi {
            m.addItem(action("İkinci hesabı kaldır", #selector(removeSecond), self))
        } else {
            m.addItem(action("İkinci hesap ekle", #selector(addSecond), self))
        }
        m.addItem(.separator())
        if #available(macOS 13.0, *) {
            let l = action("Girişte başlat", #selector(toggleLogin), self)
            l.state = SMAppService.mainApp.status == .enabled ? .on : .off
            m.addItem(l)
        }
        m.addItem(action("Çıkış", #selector(quit), self, "q"))
        return m
    }

    @objc func openUsagePage() { NSWorkspace.shared.open(URL(string: "https://claude.ai/settings/usage")!) }
    @objc func quit() { NSApp.terminate(nil) }

    @objc func toggleLogin() {
        guard #available(macOS 13.0, *) else { return }
        let svc = SMAppService.mainApp
        do {
            if svc.status == .enabled { try svc.unregister() } else { try svc.register() }
        } catch {
            let a = NSAlert()
            a.messageText = "Girişte başlat ayarlanamadı"
            a.informativeText = "\(error.localizedDescription)\n\nSistem Ayarları > Genel > Giriş Öğeleri'nden ClaudeKota'yı elle ekleyebilirsiniz."
            NSApp.activate(ignoringOtherApps: true)
            a.runModal()
        }
        if svc.status == .requiresApproval { SMAppService.openSystemSettingsLoginItems() }
        render()
    }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.accessory)   // Dock simgesi yok, sadece menü çubuğu
app.run()
