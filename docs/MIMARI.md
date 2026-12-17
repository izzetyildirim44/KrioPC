# KrioPC Teknik Mimari (v0.2)

## 1. Genel Bakış

KrioPC, Windows 10 ve Windows 11'in tüm sürümlerinde güvenle çalışacak biçimde **hibrit** olarak tasarlanmıştır. `ProtectionEngineFactory`, bilgisayarın sürümünü `WindowsEditionDetector` üzerinden okur ve uygun motoru otomatik seçer:

| Windows 10 / 11 Sürümü | Seçilen Motor | Koruma Yöntemi |
| :--- | :--- | :--- |
| Education, Pro Education, Enterprise, LTSC, IoT | `UwfProtectionEngine` | Çekirdek seviyesi sektör yazma yönlendirme (RAM / Disk Overlay) |
| Home, Standart Pro | `SmartShieldEngine` + `KrioPC.Service` | Temiz referans görüntüsü (baseline) ve açılışta `SYSTEM` yetkili geri yükleme |

## 2. Modüller

### `KrioPC.Core`
* **`WindowsEditionDetector`:** Kayıt defteri üzerinden Windows 10/11 sürümünü ve UWF uyumluluğunu belirler.
* **`UwfProtectionEngine` ve `UwfOutputParser`:** `uwfmgr.exe` ve `dism.exe` işlemlerini yürütür; İngilizce ve Türkçe komut çıktılarını ayrıştırır.
* **`SmartShieldEngine`:** Korunan klasörlerin SHA-256 anahtarlı temiz referans kopyasını alır ve istisna yollarına dokunmadan fark tabanlı hızlı eşitleme yapar.
* **`PasswordHasher`:** Rastgele 16 bayt tuz (salt) ile `PBKDF2-SHA256` (100.000 yineleme) özetleme ve sabit zamanlı (`FixedTimeEquals`) doğrulama sağlar.
* **`SettingsService`:** Yapılandırmayı `C:\ProgramData\KrioPC\settings.json` konumunda saklar.

### `KrioPC.Service`
* Home ve Pro bilgisayarlarda `schtasks` aracılığıyla `ONSTART` + `SYSTEM` görevi olarak kurulur (`--install` / `--uninstall` / `--restore`).
* Gün içinde arka planda RAM tüketmez; yalnızca bilgisayar açılışında çalışıp korunan alanları sıfırlar ve işlemi `C:\ProgramData\KrioPC\service.log` dosyasına kaydeder.

### `KrioPC.App`
* Modern koyu temalı WPF yönetim arayüzü.
* **`TrayIconService`:** Koruma durumuna göre dinamik renkli (yeşil, kırmızı, turuncu) sistem tepsisi simgesi ve bağlam menüsü.
* **`GlobalHotkeyService`:** Win32 `RegisterHotKey` ile sistem genelinde `Ctrl+Alt+Shift+K` kısayol dinleyicisi.

### `KrioPC.Core.Tests`
* `PasswordHasher`, `WindowsEditionDetector`, `UwfOutputParser` ve `SmartShieldEngine` bileşenlerini doğrulayan xUnit test paketi.

## 3. Yol Haritası

* **v0.1:** UWF çekirdek motoru, temel WPF arayüzü ve parola güvenliği.
* **v0.2 (Mevcut):** Hibrit motor (Windows 10/11 Home–Enterprise tam uyum), `KrioPC.Service`, sistem tepsisi, `Ctrl+Alt+Shift+K` kısayolu, birim testleri ve tek dosya yayınlama betiği.
* **v0.3 (Planlanan):** Yerel ağ (LAN) üzerinden öğretmen bilgisayarından sınıf bilgisayarlarını topluca dondurma, çözme ve yeniden başlatma konsolu.
