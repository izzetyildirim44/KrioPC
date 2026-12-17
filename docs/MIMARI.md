# KrioPC Teknik Mimari (v0.3)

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
* **`Network` (`NetworkProtocol`, `NetworkSecurity`, `LanAgentServer`, `LanConsoleClient`):**
  * **TCP `47470`:** `POST /api/command` uç noktası üzerinden imzalı komut iletişimi (`status`, `enable`, `disable`, `restart`, `protect-drive`, `unprotect-drive`).
  * **UDP `47471`:** `KRIOPC_DISCOVER_V1` yayını ile yerel ağdaki KrioPC ajanlarının otomatik keşfi.
  * **Güvenlik:** Her istek `X-Krio-Timestamp` ve `X-Krio-Signature` (`HMAC-SHA256(anahtar, timestamp + ":" + gövde)`) başlıklarını taşır; sabit zamanlı karşılaştırma ve `±120` saniye zaman penceresi uygulanır.
* **`PasswordHasher`:** Rastgele 16 bayt tuz (salt) ile `PBKDF2-SHA256` (100.000 yineleme) özetleme ve sabit zamanlı (`FixedTimeEquals`) doğrulama sağlar.
* **`SettingsService`:** Yapılandırmayı `C:\ProgramData\KrioPC\settings.json` konumunda saklar.

### `KrioPC.Service`
* **Açılış Geri Yükleme (`--install` / `--restore`):** Home ve Pro bilgisayarlarda açılışta `SYSTEM` yetkisiyle korunan alanları sıfırlar.
* **Yerel Ağ Ajanı (`--install-agent` / `--agent`):** Sınıf bilgisayarlarında arka planda `LanAgentServer` çalıştırır ve gerekli TCP/UDP güvenlik duvarı kurallarını otomatik ekler.

### `KrioPC.App`
* Modern koyu temalı WPF yönetim arayüzü.
* **Sınıf Yönetimi (LAN) Sekmesi:** Öğretmen bilgisayarından tek tıkla sınıf tarama, manuel IP ekleme ve toplu Dondur/Çöz/Yeniden Başlat işlemleri.
* **`TrayIconService` ve `GlobalHotkeyService`:** Durum renkli sistem tepsisi simgesi ve sistem genelinde `Ctrl+Alt+Shift+K` kısayol dinleyicisi.

### `KrioPC.Core.Tests`
* `PasswordHasher`, `WindowsEditionDetector`, `UwfOutputParser`, `SmartShieldEngine`, `NetworkSecurity` ve canlı yerel döngü (`127.0.0.1`) `LanAgentServer`/`LanConsoleClient` uçtan uca testlerini içeren 21 testlik xUnit paketi.

## 3. Sürüm Geçmişi

* **v0.1:** UWF çekirdek motoru, temel WPF arayüzü ve parola güvenliği.
* **v0.2:** Hibrit motor (Windows 10/11 Home–Enterprise tam uyum), `KrioPC.Service`, sistem tepsisi, `Ctrl+Alt+Shift+K` kısayolu, birim testleri ve tek dosya yayınlama betiği.
* **v0.3 (Mevcut):** HMAC-SHA256 güvenli yerel ağ (LAN) protokolü, UDP otomatik keşif, `KrioPC.Service --agent` modu ve WPF Sınıf Yönetimi (Öğretmen Konsolu) sekmesi.
