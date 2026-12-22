; Visual Lume (Lume Ecosystem) - Instalador Inno Setup 6
#define AppVer "1.7.0"

[Setup]
AppId={{9E7A2C1D-4F18-4D92-B810-VISUALUMESTATION}
AppName=Visual Lume
AppVersion={#AppVer}
AppPublisher=Lume Ecosystem
AppPublisherURL=https://github.com/Pegazuswarri0R/visual-lume
AppSupportURL=https://github.com/Pegazuswarri0R/visual-lume/issues
AppUpdatesURL=https://github.com/Pegazuswarri0R/visual-lume/releases
DefaultDirName={localappdata}\Programs\Visual Lume
DefaultGroupName=Visual Lume
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=Visual-Lume-{#AppVer}-Instalador-Full
SetupIconFile=..\Assets\brand\visualume.ico
UninstallDisplayIcon={app}\Assets\brand\visualume.ico
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
MinVersion=10.0.19041
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar atalho na área de trabalho"; Flags: unchecked
Name: "gamehibernate"; Description: "Modo Jogo Automático: hibernar e pausar automaticamente o app e suas funções ao executar algum jogo (retoma ao sair)"; GroupDescription: "Desempenho em Jogos (escolha opcional):"; Flags: exclusive
Name: "gameexit"; Description: "Modo Jogo Agressivo: encerrar completamente o Visual Lume ao executar algum jogo"; GroupDescription: "Desempenho em Jogos (escolha opcional):"; Flags: exclusive unchecked
Name: "gamedisabled"; Description: "Não pausar automaticamente durante jogos (manter todas as funções sempre ativas)"; GroupDescription: "Desempenho em Jogos (escolha opcional):"; Flags: exclusive unchecked

[Files]
Source: "..\publish-v1.7.0-full\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Visual Lume"; Filename: "{app}\VisuaLumeStation.exe"; IconFilename: "{app}\Assets\brand\visualume.ico"
Name: "{autodesktop}\Visual Lume"; Filename: "{app}\VisuaLumeStation.exe"; IconFilename: "{app}\Assets\brand\visualume.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\VisuaLumeStation.exe"; Description: "Iniciar Visual Lume agora"; Flags: nowait postinstall skipifsilent

[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  DirPath, PrefFile, JsonContent: string;
begin
  if CurStep = ssPostInstall then
  begin
    DirPath := ExpandConstant('{localappdata}\VisuaLumeStation');
    ForceDirectories(DirPath);
    PrefFile := DirPath + '\install-prefs.json';

    if WizardIsTaskSelected('gamehibernate') then
      JsonContent := '{"gameModeEnabled": true, "gameModeAction": "hibernate"}'
    else if WizardIsTaskSelected('gameexit') then
      JsonContent := '{"gameModeEnabled": true, "gameModeAction": "exit"}'
    else
      JsonContent := '{"gameModeEnabled": false, "gameModeAction": "hibernate"}';

    SaveStringToFile(PrefFile, JsonContent, False);
  end;
end;
