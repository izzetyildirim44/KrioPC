# KrioPC

**KrioPC**, okul bilgisayarları, bilişim laboratuvarları ve akıllı tahtalar için geliştirilmiş; **Windows 10 ve Windows 11'in tüm sürümlerinde** (Home, Pro, Education, Pro Education, Enterprise) çalışan, hızlı, sistemi yormayan ve **yerel ağ (LAN) üzerinden toplu yönetilebilen** hibrit bir sistem koruma uygulamasıdır.

## Nasıl Çalışır? (Hibrit Koruma Mimarisi)

KrioPC, kurulduğu bilgisayarın Windows sürümünü otomatik olarak algılar ve o sistem için en güçlü koruma motorunu seçer:

1. **UWF Tam Disk Koruması** *(Windows 10/11 Education, Pro Education, Enterprise, LTSC)*: Microsoft imzalı yerleşik *Unified Write Filter* çekirdek sürücüsünü yönetir. Seçilen sürücülerde (`C:`, `D:` vb.) yapılan tüm değişiklikler yeniden başlatma sonrasında saniyeler içinde sıfırlanır.
2. **Akıllı Kalkan Motoru** *(Windows 10/11 Home ve standart Pro)*: Hafif başlangıç servisi (`KrioPC.Service`) aracılığıyla sistem açılışında korunan klasörleri ve çalışma alanlarını temiz referans görüntüsüne (baseline) geri döndürür.

## Temel Özellikler (v0.7 — %100 Ücretsiz & Açık Kaynak)

* **MIT Açık Kaynak Lisansı:** Tüm okullar, öğretmenler ve eğitim kurumları için tamamen ücretsiz ve kısıtsızdır.
* **Otomatik GitHub Actions Yayın Hattı & SignPath Desteği:** Şeffaf bulut derleme (`.github/workflows/release.yml`) ve [SignPath Foundation](https://signpath.org) ücretsiz EV kod imzalama entegrasyonu.
* **Uygulama İçi Otomatik Güncelleme:** `https://evrakhane.com.tr/kriopc/version.json` üzerinden yeni sürümü denetler, indirir ve SHA-256 bütünlüğünü doğrulayarak kurulumu başlatır.
* **`evrakhane.com.tr` Tanıtım Sayfası ve Pencere Bileşeni:** `web/evrakhane-kriopc/` klasöründe 20 Avrupa dilli, açık tonlu web sayfası ve tek satırla siteye eklenebilen pencere (`embed-widget.js`) hazırdır.
* **20 Avrupa Dili Desteği (Canlı Dil Değiştirme):** Türkçe, İngilizce, Almanca, Fransızca, İspanyolca, İtalyanca, Portekizce, Felemenkçe, Lehçe, Rusça, Ukraynaca, Çekçe, Macarca, Rumence, İsveççe, Yunanca, Bulgarca, Danca, Fince ve Norveççe. İlk açılışta Windows dilini otomatik algılar; üst menüden yeniden başlatmadan anında değiştirilebilir.
* **Tek Seferlik Çözme:** Yeni program kurmak için sistemi tek seferliğine çözer; işiniz bitip yeniden başlattığınızda koruma kendiliğinden tekrar devreye girer.
* **Zamanlı Güncelleme ve Bakım Takvimi:** Belirlediğiniz gün ve saatte (örneğin her cuma `17:00 - 18:00`) bilgisayar otomatik çözülür, güncellemeleri alır ve süre bitiminde yeniden donar.
* **USB Bellek Kilidi (Yerel ve Toplu):** Sınav günlerinde veya güvenlik amaçlı olarak USB bellek erişimini tek tıkla kilitleyip açabilme (klavye ve fare etkilenmez).
* **Sınıf Yönetimi (LAN Öğretmen Konsolu):** Öğretmen bilgisayarından yerel ağdaki tüm KrioPC istemcilerini UDP keşfi ile otomatik bulma ve topluca **Dondur / Çöz / USB Kilitle / USB Aç / Yeniden Başlat** komutları gönderme.
* **HMAC-SHA256 Ağ Güvenliği:** Tüm uzaktan komutlar ortak *Ağ Güvenlik Anahtarı* ve zaman damgası (`±120 sn`) ile imzalanır.
* **Sistem Tepsisi ve Kısayol Tuşu:** Pencere kapatıldığında sistem tepsisinde çalışır; durum rengine göre simge günceller ve **`Ctrl+Alt+Shift+K`** ile parola doğrulamalı olarak açılır.
* **Çoklu Dil Kurulum Sihirbazı (`KrioPC_Kurulum_v0.7.0.exe`):** Inno Setup 6 ile 21 Avrupa dilinde "İleri → İleri → Kur" kurulum paketi.

## Proje Yapısı

```text
KrioPC/
├── docs/
│   └── MIMARI.md               # Teknik mimari ve güvenlik dokümantasyonu
├── installer/
│   └── KrioPC.iss              # Türkçe Inno Setup kurulum sihirbazı betiği
├── scripts/
│   ├── publish.ps1             # Tek dosya (.exe) yayınlama betiği
│   └── build-installer.ps1     # Kurulum sihirbazı (.exe) oluşturma betiği
├── src/
│   ├── KrioPC.Core/            # Hibrit motorlar, LAN protokolü, USB ve bakım servisleri
│   ├── KrioPC.Service/         # Açılış geri yükleme, bakım ve LAN ajanı servisi
│   └── KrioPC.App/             # Modern WPF arayüzü, tepsi simgesi ve öğretmen konsolu
├── tests/
│   └── KrioPC.Core.Tests/      # xUnit birim ve uçtan uca testler (25 test)
├── KrioPC.sln                  # .NET 10.0 çözüm dosyası
└── README.md
```

## Derleme, Test ve Kurulum Paketi Oluşturma

```powershell
# Çözümü derle
dotnet build KrioPC.sln --configuration Release

# Tüm testleri çalıştır
dotnet test KrioPC.sln --configuration Release

# Kurulum sihirbazını (KrioPC_Kurulum_v0.6.0.exe) oluştur:
# (Bilgisayarda Inno Setup 6 kurulu değilse önce: winget install JRSoftware.InnoSetup)
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

# Kod imzalama sertifikası (.pfx) ile dijital imzalı kurulum paketi üret:
powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1 -PfxPath ".\private-keys\cert.pfx" -PfxPassword "PAROLA"

# Yalnızca okul içi laboratuvarlar için yerel kod imzalama sertifikası oluştur:
powershell -ExecutionPolicy Bypass -File .\scripts\create-school-cert.ps1
```

## Lisans ve Kod İmzalama

* **Lisans:** [MIT License](LICENSE)
* **Code Signing Policy:** Free code signing provided by [SignPath.io](https://signpath.io), certificate by [SignPath Foundation](https://signpath.org).
