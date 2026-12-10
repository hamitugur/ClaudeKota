# ClaudeKota

Claude kullanım kotasını (5 saatlik oturum ve haftalık limit) macOS menü çubuğunda gösteren küçük bir uygulama. Deneysel bir Windows sürümü de vardır ([aşağıda](#windows-deneysel)).

```
🟠 M 74/19 · H 4/62
```

- Her hesap için ilk sayı 5 saatlik oturum, ikinci sayı haftalık kullanım yüzdesidir.
- Renk en yüksek kullanıma göre değişir: 🟢 %70 altı, 🟠 %70–89, 🔴 %90 ve üstü.
- Tıklayınca sıfırlanma saatleri ve ayrıntılar görünür.

## Özellikler

- **Token harcamaz.** Sohbet açmaz; yalnızca claude.ai'deki *Ayarlar > Kullanım* sayfasının kullandığı veriyi 5 dakikada bir okur.
- **Sadece claude.ai ile konuşur.** Üçüncü taraf sunucu, analitik veya telemetri yoktur.
- **İki hesap desteği.** Her hesabın oturumu ayrı bir WebKit veri deposunda tutulur.
- **Girişte başlatma** seçeneği menüden açılıp kapatılabilir.
- Tek Swift dosyası, Xcode projesi gerekmez.

## macOS

### Gereksinimler

- macOS 13 veya üstü (iki ayrı hesap için macOS 14+)
- Xcode komut satırı araçları: `xcode-select --install`

### Kurulum

```bash
git clone <bu-deponun-adresi>
cd ClaudeKota
bash kur.sh
```

`kur.sh` uygulamayı derler, `~/Applications/ClaudeKota.app` olarak kurar ve açar. `sudo` gerekmez.

### İlk kullanım

1. Menü çubuğunda `⚠︎ giriş` görünür. Tıklayıp **Giriş yap / doğrula**'yı seçin.
2. **E-posta ile** giriş yapın. Google ile giriş, gömülü pencerelerde Google tarafından engellenir; Google hesabınızın e-posta adresiyle e-posta girişi aynı hesaba girer.
3. E-postaya bağlantı gelirse tıklamayın. Sağ tıklayıp **Bağlantıyı Kopyala** deyin ve menüden **Panodaki giriş bağlantısını aç**'ı seçin.
4. Giriş tamamlanınca pencere kendiliğinden kapanır ve kota görünür.

İkinci hesap için menüden **İkinci hesap ekle**'yi seçip aynı adımları izleyin.

## Sorun giderme

| Gösterge | Anlamı | Çözüm |
|---|---|---|
| `⚠︎ giriş` | Oturum yok veya süresi dolmuş | Menüden **Giriş yap / doğrula** |
| `⚠︎ cf` | Cloudflare doğrulaması bitmedi | Menüden **Giriş yap / doğrula**, pencerede doğrulamayı tamamlayın |
| `⚠︎ ağ` | claude.ai'ye ulaşılamadı | İnternet bağlantısını kontrol edin |
| Giriş penceresi boş kalıyor | Hesabın oturum verisi bozulmuş | Uygulamadan çıkın, `defaults delete local.claudekota store-B` (ilk hesap için `store-A`), sonra uygulamayı yeniden açın |

Görünen hesap adları kodun başındaki `displayNames` sözlüğünden değiştirilebilir.

## Windows (deneysel)

> ⚠️ **Bu sürüm gerçek bir Windows bilgisayarda ve gerçek bir hesapla test edilmedi.** Yalnızca GitHub Actions'taki otomatik testten geçti: derleniyor, açılıyor, claude.ai'ye bağlanıyor, giriş penceresini ve menüyü doğru gösteriyor. Giriş yapıp kotanın gelmesi denenmedi. Sorun yaşarsanız lütfen bir issue açın.

Kaynak kod `windows/` klasöründedir (C#, WinForms + WebView2).

Windows'ta görev çubuğuna yazı konamadığı için her hesap sistem tepsisinde renkli küçük bir simge olarak görünür. Simgenin içindeki sayı 5 saatlik oturum yüzdesidir, rengi oturum ve haftalık kullanımdan yüksek olanına göre değişir. Simgenin üzerine gelince ayrıntılar, tıklayınca menü açılır.

### Hazır exe

Depodaki **Actions** sekmesinde son başarılı "Windows derleme ve test" çalışmasını açın ve **ClaudeKota-windows** dosyasını indirin. İçindeki `ClaudeKota.exe` kurulum gerektirmez; istediğiniz bir klasöre koyup çalıştırın. (İndirmek için GitHub hesabıyla giriş yapmış olmak gerekir.)

### Kaynaktan derleme

Gereksinimler: [.NET 8 SDK](https://dotnet.microsoft.com/download) ve Microsoft Edge WebView2 Runtime (Windows 10/11'de genellikle kuruludur).

```powershell
cd windows
powershell -ExecutionPolicy Bypass -File kur.ps1
```

### İlk kullanım

macOS ile aynıdır: tepsi simgesine tıklayın → **Giriş yap / doğrula** → e-posta ile giriş. Menüdeki **Windows açılışında başlat** seçeneğiyle oturum açılışında otomatik başlar.

Windows 11 yeni tepsi simgelerini `^` okunun altına gizler. Görünür kalması için simgeyi görev çubuğuna sürükleyin veya *Ayarlar > Kişiselleştirme > Görev çubuğu > Diğer sistem tepsisi simgeleri*'nden ClaudeKota'yı açın.

Giriş penceresi boş kalırsa uygulamadan çıkıp `%LOCALAPPDATA%\ClaudeKota\WebView2-B` (ilk hesap için `WebView2-A`) klasörünü silin.

### Otomatik test

`windows/` klasöründe her değişiklikte GitHub Actions, uygulamayı bir Windows makinesinde derler, test modunda (`ClaudeKota.exe --selftest <klasör>`) çalıştırır ve log ile ekran görüntülerini `windows-test` dalına yazar.

## Not

Uygulama, claude.ai web arayüzünün kullandığı belgelenmemiş bir uç noktayı okur. Anthropic'in resmî bir ürünü değildir ve claude.ai tarafındaki değişikliklerle çalışmayı bırakabilir.
