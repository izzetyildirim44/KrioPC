; KrioPC v0.5 Çoklu Dil (Avrupa Dilleri) Kurulum Sihirbazı (Inno Setup 6)
; Derlemek için: powershell -ExecutionPolicy Bypass -File .\scripts\build-installer.ps1

#define MyAppName "KrioPC"
#define MyAppVersion "0.7.0"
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
ShowLanguageDialog=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayName={#MyAppName} ({#MyAppVersion})

[Languages]
Name: "turkish"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "german"; MessagesFile: "compiler:Languages\German.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"
Name: "italian"; MessagesFile: "compiler:Languages\Italian.isl"
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "czech"; MessagesFile: "compiler:Languages\Czech.isl"
Name: "hungarian"; MessagesFile: "compiler:Languages\Hungarian.isl"
Name: "swedish"; MessagesFile: "compiler:Languages\Swedish.isl"
Name: "bulgarian"; MessagesFile: "compiler:Languages\Bulgarian.isl"
Name: "danish"; MessagesFile: "compiler:Languages\Danish.isl"
Name: "finnish"; MessagesFile: "compiler:Languages\Finnish.isl"
Name: "norwegian"; MessagesFile: "compiler:Languages\Norwegian.isl"
Name: "slovak"; MessagesFile: "compiler:Languages\Slovak.isl"
Name: "slovenian"; MessagesFile: "compiler:Languages\Slovenian.isl"
Name: "catalan"; MessagesFile: "compiler:Languages\Catalan.isl"

[CustomMessages]
; Varsayılan (İngilizce - diğer Avrupa dilleri için güvenli yedek)
TaskDesktop=Create desktop shortcut
TaskAutoStart=Start automatically in System Tray at Windows startup
TaskInstallAgent=Install Classroom LAN Agent and Firewall rules
TaskInstallSmartShield=Install Smart Shield boot restore task (Windows Home / Pro)
TaskGroupShortcuts=Shortcuts:
TaskGroupAuto=Startup & Network:
LaunchNow=Launch KrioPC now

; Türkçe
turkish.TaskDesktop=Masaüstüne kısayol oluştur
turkish.TaskAutoStart=Bilgisayar açılışında sistem tepsisinde otomatik başlat
turkish.TaskInstallAgent=Yerel ağ sınıf ajanını ve güvenlik duvarı kurallarını kur (Öğretmen Konsolu)
turkish.TaskInstallSmartShield=Windows Home / Pro açılış geri yükleme görevini kur (Akıllı Kalkan)
turkish.TaskGroupShortcuts=Kısayollar:
turkish.TaskGroupAuto=Otomatik Başlatma ve Ağ:
turkish.LaunchNow=KrioPC uygulamasını şimdi başlat

; Almanca
german.TaskDesktop=Desktop-Verknüpfung erstellen
german.TaskAutoStart=Beim Windows-Start automatisch im Infobereich starten
german.TaskInstallAgent=Klassenraum-LAN-Agent und Firewall-Regeln installieren
german.TaskInstallSmartShield=Smart Shield Start-Wiederherstellung installieren (Windows Home / Pro)
german.TaskGroupShortcuts=Verknüpfungen:
german.TaskGroupAuto=Autostart & Netzwerk:
german.LaunchNow=KrioPC jetzt starten

; Fransızca
french.TaskDesktop=Créer un raccourci sur le Bureau
french.TaskAutoStart=Démarrer automatiquement dans la barre système au démarrage
french.TaskInstallAgent=Installer l'agent LAN de classe et les règles du pare-feu
french.TaskInstallSmartShield=Installer la restauration au démarrage Smart Shield (Windows Home / Pro)
french.TaskGroupShortcuts=Raccourcis :
french.TaskGroupAuto=Démarrage et réseau :
french.LaunchNow=Lancer KrioPC maintenant

; İspanyolca
spanish.TaskDesktop=Crear acceso directo en el Escritorio
spanish.TaskAutoStart=Iniciar automáticamente en la bandeja del sistema al arrancar
spanish.TaskInstallAgent=Instalar agente LAN de aula y reglas de firewall
spanish.TaskInstallSmartShield=Instalar restauración de inicio Smart Shield (Windows Home / Pro)
spanish.TaskGroupShortcuts=Accesos directos:
spanish.TaskGroupAuto=Inicio y red:
spanish.LaunchNow=Iniciar KrioPC ahora

; İtalyanca
italian.TaskDesktop=Crea collegamento sul Desktop
italian.TaskAutoStart=Avvia automaticamente nell'area di notifica all'avvio di Windows
italian.TaskInstallAgent=Installa agente LAN di classe e regole firewall
italian.TaskInstallSmartShield=Installa ripristino all'avvio Smart Shield (Windows Home / Pro)
italian.TaskGroupShortcuts=Collegamenti:
italian.TaskGroupAuto=Avvio e rete:
italian.LaunchNow=Avvia KrioPC ora

; Rusça
russian.TaskDesktop=Создать ярлык на рабочем столе
russian.TaskAutoStart=Автоматически запускать в системном трее при старте Windows
russian.TaskInstallAgent=Установить сетевой агент класса и правила брандмауэра
russian.TaskInstallSmartShield=Установить службу восстановления при загрузке (Windows Home / Pro)
russian.TaskGroupShortcuts=Ярлыки:
russian.TaskGroupAuto=Автозапуск и сеть:
russian.LaunchNow=Запустить KrioPC сейчас

; Lehçe
polish.TaskDesktop=Utwórz skrót na Pulpicie
polish.TaskAutoStart=Uruchamiaj automatycznie w zasobniku przy starcie Windows
polish.TaskInstallAgent=Zainstaluj agenta LAN pracowni i reguły zapory
polish.TaskInstallSmartShield=Zainstaluj zadanie przywracania Smart Shield (Windows Home / Pro)
polish.TaskGroupShortcuts=Skróty:
polish.TaskGroupAuto=Autostart i sieć:
polish.LaunchNow=Uruchom KrioPC teraz

[Tasks]
Name: "desktopicon"; Description: "{cm:TaskDesktop}"; GroupDescription: "{cm:TaskGroupShortcuts}"
Name: "autostart"; Description: "{cm:TaskAutoStart}"; GroupDescription: "{cm:TaskGroupAuto}"
Name: "installagent"; Description: "{cm:TaskInstallAgent}"; GroupDescription: "{cm:TaskGroupAuto}"
Name: "installsmartshield"; Description: "{cm:TaskInstallSmartShield}"; GroupDescription: "{cm:TaskGroupAuto}"

[Files]
Source: "..\out\publish\KrioPC.App.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\out\publish\KrioPC.Service.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{#MyAppName} Uninstall"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "KrioPC"; ValueData: """{app}\{#MyAppExeName}"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--install-agent"; Flags: runhidden waituntilterminated; Tasks: installagent
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--install"; Flags: runhidden waituntilterminated; Tasks: installsmartshield
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchNow}"; Flags: nowait postinstall skipifsilent shellexec

[UninstallRun]
Filename: "{app}\KrioPC.Service.exe"; Parameters: "--uninstall-all"; Flags: runhidden waituntilterminated; RunOnceId: "KrioPC_CleanTasks"
