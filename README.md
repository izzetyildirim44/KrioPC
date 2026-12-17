# KrioPC

**KrioPC**, okul bilgisayarları, bilişim laboratuvarları ve akıllı tahtalar için geliştirilmiş; **Windows 10 ve Windows 11'in tüm sürümlerinde** (Home, Pro, Education, Pro Education, Enterprise) çalışan, hızlı ve sistemi yormayan hibrit bir sistem koruma uygulamasıdır.

## Nasıl Çalışır? (Hibrit Koruma Mimarisi)

KrioPC, kurulduğu bilgisayarın Windows sürümünü otomatik olarak algılar ve o sistem için en güçlü koruma motorunu seçer:

1. **UWF Tam Disk Koruması** *(Windows 10/11 Education, Pro Education, Enterprise, LTSC)*: Microsoft imzalı yerleşik *Unified Write Filter* çekirdek sürücüsünü yönetir. Seçilen sürücülerde (`C:`, `D:` vb.) yapılan tüm değişiklikler yeniden başlatma sonrasında saniyeler içinde sıfırlanır.
2. **Akıllı Kalkan Motoru** *(Windows 10/11 Home ve standart Pro)*: Hafif başlangıç servisi (`KrioPC.Service`) aracılığıyla sistem açılışında korunan klasörleri ve çalışma alanlarını temiz referans görüntüsüne (baseline) geri döndürür.

## Temel Özellikler

* **Sürücü ve Klasör Bazlı Koruma:** Koruma altına alınacak sürücüleri seçebilme ve istisna (hariç tutulan) klasörleri belirleyebilme.
* **Sistem Tepsisi ve Kısayol Tuşu:** Pencere kapatıldığında arka planda sistem tepsisinde (System Tray) çalışır; durum rengine göre (yeşil/kırmızı/turuncu) simge günceller ve her ekrandan **`Ctrl+Alt+Shift+K`** ile parola korumalı olarak açılır.
* **Yönetici Parolası Koruması:** `PBKDF2-SHA256` (100.000 yineleme) ile güvenli parola saklama.
* **Önbellek (Overlay) İzleme:** RAM veya disk tabanlı yazma katmanının kullanım oranını anlık takip etme.
* **Tek Dosya Yayınlama:** `scripts/publish.ps1` betiği ile okul bilgisayarlarına kolay dağıtım için tek `.exe` çıktısı üretme.

## Proje Yapısı

```text
KrioPC/
├── docs/
│   └── MIMARI.md               # Teknik mimari ve güvenlik dokümantasyonu
├── scripts/
│   └── publish.ps1             # Tek dosya (.exe) yayınlama betiği
├── src/
│   ├── KrioPC.Core/            # Hibrit koruma motorları, parola güvenliği ve ayarlar
│   ├── KrioPC.Service/         # Home/Pro açılış geri yükleme servisi
│   └── KrioPC.App/             # Modern WPF arayüzü, sistem tepsisi ve kısayol
├── tests/
│   └── KrioPC.Core.Tests/      # xUnit birim testleri
├── KrioPC.sln                  # .NET 10.0 çözüm dosyası
└── README.md
```

## Derleme, Test ve Yayınlama

```powershell
# Çözümü derle
dotnet build KrioPC.sln --configuration Release

# Birim testlerini çalıştır
dotnet test KrioPC.sln --configuration Release

# Bağımsız (self-contained) tek dosya .exe üret (.NET kurulumu gerektirmez)
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1

# .NET 10 kurulu bilgisayarlar için hafif tek dosya .exe üret
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1 -FrameworkDependent
```

### Home / Pro Bilgisayarlarda Başlangıç Görevini Kurma

```powershell
# Yönetici PowerShell üzerinden:
.\KrioPC.Service.exe --install
```
