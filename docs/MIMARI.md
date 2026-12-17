# KrioPC Teknik Mimari (v0.4)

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
* **`UsbStorageService`:** `HKLM\SYSTEM\CurrentControlSet\Services\USBSTOR` (`Start`: `4` kilitli / `3` açık) üzerinden yalnızca USB depolama aygıtlarını kısıtlar; HID (klavye/fare) aygıtlarına dokunmaz.
* **`MaintenanceService`:** Tek seferlik çözme (`--auto-refreeze`) ve haftalık bakım takvimi (`--maintenance-start` / `--maintenance-end`) görevlerini yönetir.
* **`Network` (`NetworkProtocol`, `NetworkSecurity`, `LanAgentServer`, `LanConsoleClient`):**
  * **TCP `47470`:** `POST /api/command` uç noktası (`status`, `enable`, `disable`, `restart`, `protect-drive`, `unprotect-drive`, `usb-lock`, `usb-unlock`).
  * **UDP `47471`:** `KRIOPC_DISCOVER_V1` yayını ile yerel ağdaki KrioPC ajanlarının otomatik keşfi.
  * **Güvenlik:** `HMAC-SHA256` + `±120 sn` zaman penceresi doğrulaması.
* **`PasswordHasher` ve `SettingsService`:** `PBKDF2-SHA256` (100.000 yineleme) parola koruması ve `C:\ProgramData\KrioPC\settings.json` ayar saklama.

### `KrioPC.Service`
* `--install` / `--restore`: Home ve Pro açılış geri yükleme.
* `--install-agent` / `--agent`: Yerel ağ ajanı ve güvenlik duvarı kuralları.
* `--auto-refreeze`: Tek seferlik çözme sonrası korumayı yeniden açma.
* `--maintenance-start` / `--maintenance-end`: Zamanlı bakım başlatma ve bitirme.
* `--uninstall-all`: Kaldırma sırasında tüm zamanlanmış görevleri ve güvenlik duvarı kurallarını temizleme.

### `KrioPC.App` ve Kurulum Sihirbazı (`installer/KrioPC.iss`)
* 5 sekmeli modern WPF arayüzü: *Korunacak Sürücüler*, *Hariç Tutulan Klasörler*, *Önbellek (Overlay) Ayarları*, *Sınıf Yönetimi (LAN)*, *Bakım ve USB Kilidi*.
* `TrayIconService` (durum renkli sistem tepsisi) ve `GlobalHotkeyService` (`Ctrl+Alt+Shift+K`).
* Inno Setup 6 tabanlı Türkçe kurulum sihirbazı (`installer/KrioPC.iss`).

## 3. Sürüm Geçmişi

* **v0.1:** UWF çekirdek motoru, temel WPF arayüzü ve parola güvenliği.
* **v0.2:** Hibrit motor (Windows 10/11 Home–Enterprise tam uyum), `KrioPC.Service`, sistem tepsisi, `Ctrl+Alt+Shift+K` kısayolu, birim testleri ve tek dosya yayınlama.
* **v0.3:** HMAC-SHA256 güvenli yerel ağ (LAN) protokolü, UDP keşif, `KrioPC.Service --agent` modu ve WPF Sınıf Yönetimi sekmesi.
* **v0.4 (Mevcut):** Tek Seferlik Çözme, Zamanlı Bakım Takvimi, Yerel ve Toplu USB Bellek Kilidi ve Türkçe Inno Setup Kurulum Sihirbazı.
