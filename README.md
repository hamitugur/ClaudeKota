# ClaudeKota

Claude kullanım kotasını (5 saatlik oturum ve haftalık limit) macOS menü çubuğunda gösteren küçük, bağımlılıksız bir uygulama.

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
- Tek Swift dosyası (~400 satır), Xcode projesi gerekmez.

## Gereksinimler

- macOS 13 veya üstü (iki ayrı hesap için macOS 14+)
- Xcode komut satırı araçları: `xcode-select --install`

## Kurulum

```bash
git clone <bu-deponun-adresi>
cd ClaudeKota
bash kur.sh
```

`kur.sh` uygulamayı derler, `~/Applications/ClaudeKota.app` olarak kurar ve açar. `sudo` gerekmez.

## İlk kullanım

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

## Not

Uygulama, claude.ai web arayüzünün kullandığı belgelenmemiş bir uç noktayı okur. Anthropic'in resmî bir ürünü değildir ve claude.ai tarafındaki değişikliklerle çalışmayı bırakabilir.
