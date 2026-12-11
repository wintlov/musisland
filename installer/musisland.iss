; Установщик musisland (Inno Setup 6). Собирается скриптом build.ps1:
;   ISCC.exe /DAppVersion=1.0.0 installer\musisland.iss
; Ставится в профиль пользователя — права администратора не нужны.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
; AppId не менять: по нему установщик узнаёт уже установленную версию (обновление поверх).
AppId={{7E85B1E3-D824-4D11-86CE-E610BDCD2530}
AppName=musisland
AppVersion={#AppVersion}
AppVerName=musisland {#AppVersion}
AppPublisher=musisland
DefaultDirName={localappdata}\Programs\musisland
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=musisland-setup-{#AppVersion}
SetupIconFile=..\icon.ico
UninstallDisplayIcon={app}\musisland.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Запущенный виджет установщик закрывает сам (Restart Manager), а не отменяет установку:
; с AppMutex тихая установка (автообновление) при работающем виджете молча завершалась с кодом 1.
CloseApplications=force
RestartApplications=no

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.Autostart=Запускать вместе с Windows
ukrainian.Autostart=Запускати разом із Windows
english.Autostart=Start with Windows

[Tasks]
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\musisland.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\musisland"; Filename: "{app}\musisland.exe"
Name: "{autodesktop}\musisland"; Filename: "{app}\musisland.exe"; Tasks: desktopicon

[Registry]
; То же значение, что ставит галочка «Автозапуск» в самом приложении — они не конфликтуют.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "musisland"; \
  ValueData: """{app}\musisland.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
; Обычная установка — галочка «Запустить musisland» в конце.
Filename: "{app}\musisland.exe"; Parameters: "--setup"; Description: "{cm:LaunchProgram,musisland}"; Flags: nowait postinstall skipifsilent
; Тихая установка (автообновление) — сразу запускаем новую версию.
Filename: "{app}\musisland.exe"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
; Настройки и статистику в %APPDATA%\musisland не трогаем: при переустановке они пригодятся.
Type: dirifempty; Name: "{app}"
