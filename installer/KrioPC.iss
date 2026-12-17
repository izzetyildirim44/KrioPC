; KrioPC v0.4 Türkçe Kurulum Sihirbazı (Inno Setup 6)
; Derlemek için: powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

#define MyAppName "KrioPC"
#define MyAppVersion "0.4.0"
#define MyAppPublisher "İzzet Yıldırım"
#define MyAppURL "https://github.com/izzetyildirim44/KrioPC"
#define MyAppExeName "KrioPC.App.exe"

[Setup]
AppId={{8C3D1A7F-4E9B-4A2C-9F1E-5B6D7E8F9A01}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
OutputDir=..\out\installer
OutputBaseFilename=KrioPC_Kurulum_v{#MyAppVersion}
SetupIconFile=..\src\KrioPC.App\Assets\kriopc.ico
WizardImageFile=wizard-banner.bmp
WizardSmallImageFile=wizard-small.bmp
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#MyAppName} Sistem Koruma ({#MyAppVersion})

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"

[Tasks]
Name: "desktopicon"; Description: "Masaüstüne kısayol oluştur"; GroupDescription: "Kısayollar:"
Name: "autostart"; Description: "Bilgisayar açılışında sistem tepsisinde otomatik başlat"; GroupDescription: "Otomatik Başlatma ve Ağ:"
Name: "installagent"; Description: "Yerel ağ sınıf ajanını ve güvenlik duvarı kurallarını kur (Öğretmen Konsolu)"; GroupDescription: "Otomatik Başlatma ve Ağ:"
Name: "installsmartshield"; Description: "Windows Home / Pro açılış geri yükleme görevini kur (Akıllı Kalkan)"; GroupDescription: "Otomatik Başlatma ve Ağ:"

[Files]
Source: "..\out\publish\KrioPC.App.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\publish\KrioPC.Service.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{#MyAppName} Kaldır"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Bilgisayar açılışında sistem tepsisinde sessiz başlatma
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KrioPC"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
; Seçili görevleri kur
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--install-agent"; Flags: runhidden waituntilterminated; Tasks: installagent
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--install"; Flags: runhidden waituntilterminated; Tasks: installsmartshield
; Kurulum sonunda KrioPC'yi açma seçeneği
Filename: "{app}\{#MyAppExeName}"; Description: "{#MyAppName} uygulamasını şimdi başlat"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Kaldırırken tüm zamanlanmış görevleri ve güvenlik duvarı kurallarını temizle
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--uninstall-all"; Flags: runhidden waituntilterminated; RunOnceId: "KrioPC_CleanTasks"
