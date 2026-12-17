# KrioPC

**KrioPC**, okul bilgisayarları, bilişim laboratuvarları ve akıllı tahtalar için geliştirilmiş; Windows'un yerleşik **Unified Write Filter (UWF)** çekirdek motorunu yöneten, hızlı ve sistemi yormayan bir sistem koruma uygulamasıdır.

Bilgisayar kapatılıp yeniden açıldığında, koruma altındaki sürücülerde yapılan tüm değişiklikler sıfırlanır ve sistem ilk kurulum durumuna geri döner.

## Temel Özellikler

* **Sürücü Bazlı Koruma:** Koruma altına alınacak sürücüleri (`C:`, `D:` vb.) ayrı ayrı seçebilme.
* **Hızlı ve Hafif Yapı:** Microsoft imzalı çekirdek yazma filtresi (UWF) sayesinde sıfır ek yük ve mavi ekran (BSOD) riski olmadan kararlı çalışma.
* **Anında Geri Dönüş:** Yeniden başlatma sonrasında dosya silme veya kopyalama beklemeden saniyeler içinde temiz başlangıç.
* **İstisna Yönetimi:** Koruma aktifken bile değişikliklerin kalıcı olması istenen klasör ve dosyaları hariç tutabilme.
* **Yönetici Parolası Koruması:** PBKDF2-SHA256 ile güvenli parola saklama; yetkisiz kişilerin korumayı devre dışı bırakmasını engelleme.
* **Önbellek (Overlay) İzleme:** RAM veya disk tabanlı yazma katmanının doluluk oranını anlık takip etme.
* **Tek Tıkla Özellik Kurulumu:** Desteklenen Windows sürümlerinde UWF özelliğini doğrudan uygulama üzerinden etkinleştirebilme.

## Sistem Gereksinimleri

* **İşletim Sistemi:** Windows 10 veya Windows 11 **Education**, **Pro Education**, **Enterprise** ya da **IoT Enterprise**
* **Çalışma Zamanı:** .NET 10.0 (Windows Desktop Runtime)
* **Yetki:** Yönetici (Administrator) hakları

## Proje Yapısı

```text
KrioPC/
├── docs/
│   └── MIMARI.md           # Teknik mimari ve güvenlik dokümantasyonu
├── src/
│   ├── KrioPC.Core/        # UWF motoru, parola güvenliği ve ayar yönetimi
│   └── KrioPC.App/         # Modern WPF masaüstü yönetim arayüzü
├── KrioPC.sln              # .NET çözüm dosyası
└── README.md
```

## Derleme ve Çalıştırma

```powershell
dotnet build KrioPC.sln
```

> **Not:** UWF işlemleri çekirdek seviyesinde değişiklik yaptığı için uygulama yönetici yetkisiyle çalışır. UWF etkinleştirme veya dondurma/çözme değişiklikleri bilgisayar yeniden başlatıldığında geçerli olur.
