# KrioPC

**KrioPC**, okul bilgisayarları, bilişim laboratuvarları ve akıllı tahtalar için geliştirilmiş; **Windows 10 ve Windows 11'in tüm sürümlerinde** (Home, Pro, Education, Pro Education, Enterprise) çalışan, hızlı, sistemi yormayan ve **yerel ağ (LAN) üzerinden toplu yönetilebilen** hibrit bir sistem koruma uygulamasıdır.

## Nasıl Çalışır? (Hibrit Koruma Mimarisi)

KrioPC, kurulduğu bilgisayarın Windows sürümünü otomatik olarak algılar ve o sistem için en güçlü koruma motorunu seçer:

1. **UWF Tam Disk Koruması** *(Windows 10/11 Education, Pro Education, Enterprise, LTSC)*: Microsoft imzalı yerleşik *Unified Write Filter* çekirdek sürücüsünü yönetir. Seçilen sürücülerde (`C:`, `D:` vb.) yapılan tüm değişiklikler yeniden başlatma sonrasında saniyeler içinde sıfırlanır.
2. **Akıllı Kalkan Motoru** *(Windows 10/11 Home ve standart Pro)*: Hafif başlangıç servisi (`KrioPC.Service`) aracılığıyla sistem açılışında korunan klasörleri ve çalışma alanlarını temiz referans görüntüsüne (baseline) geri döndürür.

## Temel Özellikler (v0.3)

* **Sınıf Yönetimi (LAN Öğretmen Konsolu):** Öğretmen bilgisayarından yerel ağdaki tüm KrioPC istemcilerini UDP keşfi ile otomatik bulma, durumlarını canlı izleme ve topluca **Dondur / Çöz / Yeniden Başlat** komutları gönderme.
* **HMAC-SHA256 Ağ Güvenliği:** Tüm uzaktan komutlar ortak *Ağ Güvenlik Anahtarı* ve zaman damgası (`±120 sn` tekrarlama koruması) ile imzalanır; yetkisiz istekler reddedilir.
* **Sürücü ve Klasör Bazlı Koruma:** Koruma altına alınacak sürücüleri seçebilme ve istisna (hariç tutulan) klasörleri belirleyebilme.
* **Sistem Tepsisi ve Kısayol Tuşu:** Pencere kapatıldığında arka planda sistem tepsisinde çalışır; durum rengine göre (yeşil/kırmızı/turuncu) simge günceller ve her ekrandan **`Ctrl+Alt+Shift+K`** ile parola korumalı olarak açılır.
* **Yönetici Parolası Koruması:** `PBKDF2-SHA256` (100.000 yineleme) ile güvenli parola saklama.
* **Tek Dosya Yayınlama:** `scripts/publish.ps1` betiği ile okul bilgisayarlarına kolay dağıtım için tek `.exe` çıktısı üretme.

## Proje Yapısı

```text
KrioPC/
├── docs/
│   └── MIMARI.md               # Teknik mimari ve güvenlik dokümantasyonu
├── scripts/
│   └── publish.ps1             # Tek dosya (.exe) yayınlama betiği
├── src/
│   ├── KrioPC.Core/            # Hibrit motorlar, LAN protokolü, parola güvenliği
│   ├── KrioPC.Service/         # Home/Pro açılış geri yükleme ve LAN ajanı servisi
│   └── KrioPC.App/             # Modern WPF arayüzü, tepsi simgesi ve öğretmen konsolu
├── tests/
│   └── KrioPC.Core.Tests/      # xUnit birim ve uçtan uca ağ testleri (21 test)
├── KrioPC.sln                  # .NET 10.0 çözüm dosyası
└── README.md
```

## Derleme, Test ve Yayınlama

```powershell
# Çözümü derle
dotnet build KrioPC.sln --configuration Release

# Tüm testleri çalıştır
dotnet test KrioPC.sln --configuration Release

# Bağımsız (self-contained) tek dosya .exe üret (.NET kurulumu gerektirmez)
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1

# .NET 10 kurulu bilgisayarlar için hafif tek dosya .exe üret
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1 -FrameworkDependent
```

## Laboratuvar Kurulum Komutları (Yönetici PowerShell)

```powershell
# Home / Pro bilgisayarlarda açılış geri yükleme görevini kur:
.\KrioPC.Service.exe --install

# Tüm sınıf bilgisayarlarında yerel ağ ajanını ve güvenlik duvarı kurallarını kur:
.\KrioPC.Service.exe --install-agent
```
