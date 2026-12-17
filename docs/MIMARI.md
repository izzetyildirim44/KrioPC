# KrioPC Teknik Mimari

## 1. Genel Bakış

KrioPC, okul ve laboratuvar bilgisayarlarını zararlı yazılımlara, istenmeyen değişikliklere ve sistem bozulmalarına karşı korumak amacıyla iki katmanlı bir mimariyle tasarlanmıştır:

1. **Çekirdek Koruma Katmanı (Windows UWF):** Microsoft tarafından imzalanan ve işletim sisteminin en alt katmanında çalışan *Unified Write Filter (UWF)* sürücüsü, korunan sürücülere yapılan tüm yazma işlemlerini yakalar ve geçici bir katmana (RAM veya Disk Overlay) yönlendirir. Bilgisayar yeniden başlatıldığında bu katman temizlenir.
2. **Yönetim ve Güvenlik Katmanı (KrioPC):** UWF'nin karmaşık komut satırı yönetimini (`uwfmgr.exe`) son kullanıcı ve BT yöneticileri için güvenli, anlaşılır ve parola korumalı bir arayüze dönüştürür.

## 2. Modüller

### `KrioPC.Core`
İş mantığı ve işletim sistemi entegrasyonunu içerir:
* **`IProtectionEngine` / `UwfProtectionEngine`:** UWF durumunu sorgulama, filtreyi etkinleştirme/devre dışı bırakma, sürücü koruma/korumayı kaldırma, istisna ekleme/silme ve overlay kullanımını okuma işlemlerini yürütür.
* **`WindowsFeatureService`:** `Client-UnifiedWriteFilter` Windows özelliğinin kurulu olup olmadığını denetler ve gerekirse DISM aracılığıyla etkinleştirir.
* **`PasswordHasher`:** Yönetici parolasını rastgele tuz (salt) kullanarak `PBKDF2-SHA256` (100.000 iterasyon) ile özetler. Parola hiçbir zaman düz metin olarak saklanmaz.
* **`SettingsService`:** Uygulama ayarlarını `C:\ProgramData\KrioPC\settings.json` konumunda saklar.

### `KrioPC.App`
Modern WPF arayüzünü içerir:
* İlk kurulumda yönetici parolası belirleme ekranı.
* Girişte parola doğrulama penceresi.
* Sistem durumu özeti (Aktif / Pasif / Bekleyen Yeniden Başlatma).
* Sürücü listesi ve tek tıkla koruma açma/kapatma.
* Hariç tutulan klasör/dosya yönetimi.
* RAM/Disk önbellek (overlay) doluluk göstergesi.

## 3. Çalışma Döngüsü

1. **Kurulum:** `Client-UnifiedWriteFilter` özelliği etkinleştirilir ve bilgisayar bir kez yeniden başlatılır.
2. **Dondurma (Koruma Aktif):** Yönetici korunacak sürücüleri (örneğin `C:`) seçer, gerekirse istisna klasörlerini ekler ve korumayı etkinleştirir. Yeniden başlatma sonrası koruma devreye girer.
3. **Çözme (Bakım / Güncelleme):** Yeni program kurulumu veya Windows güncellemesi için yönetici parolasıyla giriş yapılır, koruma devre dışı bırakılır ve bilgisayar yeniden başlatılır. İşlem bitince tekrar dondurulur.

## 4. Yol Haritası

* **Sürüm 0.1 (Mevcut):** Yerel UWF yönetimi, sürücü seçimi, istisna yönetimi, parola koruması ve modern WPF arayüzü.
* **Sürüm 0.2:** Sistem tepsisi (System Tray) ikonu, kısayol tuşu (`Ctrl+Alt+Shift+K`) ile hızlı yönetici penceresi ve bakım/güncelleme zamanlayıcısı.
* **Sürüm 0.3:** Yerel ağ (LAN) üzerinden öğretmen bilgisayarından tüm laboratuvar bilgisayarlarını topluca dondurma/çözme konsolu.
