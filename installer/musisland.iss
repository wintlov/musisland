; Установщик musisland (Inno Setup 6). Собирается скриптом build.ps1:
;   ISCC.exe /DAppVersion=1.0.0 installer\musisland.iss
; Ставится в профиль пользователя — права администратора не нужны.

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif

[Setup]
; AppId не менять: по нему установщик узнаёт уже установленную версию (обновление поверх).
AppId={{7E85B1E3-D824-4D11-86CE-E610BDCD2530}
AppName=ORBIT
AppVersion={#AppVersion}
AppVerName=ORBIT {#AppVersion}
AppPublisher=ORBIT
DefaultDirName={localappdata}\Programs\musisland
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=ORBIT-setup-{#AppVersion}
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
Name: "ukrainian"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.Autostart=Запускать вместе с Windows
ukrainian.Autostart=Запускати разом із Windows
english.Autostart=Start with Windows
ukrainian.DeleteData=Видалити також ваші дані ORBIT?%n%nНалаштування, статистика, полиця, зашифрована історія буфера обміну та ключ AirBridge (папка %APPDATA%\musisland).%n%n«Ні» — залишити їх для майбутнього встановлення.
russian.DeleteData=Удалить также ваши данные ORBIT?%n%nНастройки, статистика, полка, зашифрованная история буфера обмена и ключ AirBridge (папка %APPDATA%\musisland).%n%n«Нет» — оставить их для будущей установки.
english.DeleteData=Also delete your ORBIT data?%n%nSettings, stats, shelf, the encrypted clipboard history and the AirBridge key (folder %APPDATA%\musisland).%n%n"No" keeps them for a future install.

[Tasks]
Name: "autostart"; Description: "{cm:Autostart}"; Flags: unchecked
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\publish\musisland.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\publish\LICENSE.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "README.txt"; DestDir: "{app}"; Flags: ignoreversion

[InstallDelete]
; До 2.2 програма звалася musisland — старі ярлики замінюємо новими
Type: files; Name: "{autoprograms}\musisland.lnk"
Type: files; Name: "{autodesktop}\musisland.lnk"; Tasks: desktopicon

[Icons]
Name: "{autoprograms}\ORBIT"; Filename: "{app}\musisland.exe"
Name: "{autodesktop}\ORBIT"; Filename: "{app}\musisland.exe"; Tasks: desktopicon

[Registry]
; То же значение, что ставит галочка «Автозапуск» в самом приложении — они не конфликтуют.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "musisland"; \
  ValueData: """{app}\musisland.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
; Обычная установка — галочка «Запустить ORBIT» в конце.
Filename: "{app}\musisland.exe"; Parameters: "--setup"; Description: "{cm:LaunchProgram,ORBIT}"; Flags: nowait postinstall skipifsilent
; Тихая установка (автообновление) — сразу запускаем новую версию.
Filename: "{app}\musisland.exe"; Flags: nowait; Check: WizardSilent

[UninstallDelete]
; Данные в %APPDATA%\musisland удаляются только с согласия человека (см. [Code]): при переустановке они пригодятся.
Type: dirifempty; Name: "{app}"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep <> usPostUninstall then exit;
  // Автозапуск мог включить и сам виджет (та же запись) — убираем в любом случае, иначе останется ссылка на удалённый exe
  RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'musisland');
  if UninstallSilent then exit;
  if MsgBox(CustomMessage('DeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
    DelTree(ExpandConstant('{userappdata}\musisland'), True, True, True);
end;
