; Installatieprogramma voor Pally Bediening (Inno Setup 6), in het Nederlands en het Engels.
; Gemaakt door .github/workflows/build.yml: ISCC /DVersie=0.0.0.1 installer\PallyBediening.iss
; Installeert voor de huidige gebruiker in %LOCALAPPDATA%\Programs\Pally Bediening (geen beheerdersrechten nodig).
; Werken op het inlogscherm (de service) zet je later aan in het programma zelf; dan vraagt Windows één keer toestemming.
; De gekozen taal komt in taal.txt.

#ifndef Versie
  #define Versie "0.0.0.1"
#endif

[Setup]
AppId={{5C1E7A2B-9D44-4B8E-A3F0-2E6B91D7C4A8}
AppName=Pally Bediening
AppVersion={#Versie}
AppVerName=Pally Bediening {#Versie}
AppPublisher=Jaap Wortel
VersionInfoVersion={#Versie}
DefaultDirName={localappdata}\Programs\Pally Bediening
DefaultGroupName=Pally Bediening
DisableProgramGroupPage=yes
DisableWelcomePage=yes
DisableDirPage=yes
DisableReadyPage=yes
DisableReadyMemo=yes
; Jaaps wens (7 dec 2026): zo min mogelijk drukken. Geen vakjes, geen klaar-scherm: taal kiezen, Enter, en het programma start vanzelf.
DisableFinishedPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..
OutputBaseFilename=Pally Bediening {#Versie} installatie
SetupIconFile=..\icons\icon.ico
UninstallDisplayIcon={app}\PallyBediening.exe
UninstallDisplayName=Pally Bediening
ShowLanguageDialog=yes
LanguageDetectionMethod=none
UsePreviousLanguage=no
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Draait Pally Bediening nog, dan sluit het installatieprogramma het zonder extra vraag.
CloseApplications=force
RestartApplications=no

[Languages]
Name: "nl"; MessagesFile: "compiler:Languages\Dutch.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
nl.Handleiding=Handleiding
en.Handleiding=Manual

[InstallDelete]
Type: files; Name: "{app}\PallyBediening.exe"
Type: files; Name: "{app}\PallyBediening.exe.vorige"
Type: files; Name: "{app}\*.txt"
Type: filesandordirs; Name: "{group}"

[UninstallRun]
; De service en de opstarttaak weghalen, als die er zijn (vraagt dan om toestemming van Windows).
Filename: "{app}\PallyBediening.exe"; Parameters: "--verwijder-alles"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "VerwijderAlles"

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Files]
Source: "..\installatiemap\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Pally Bediening"; Filename: "{app}\PallyBediening.exe"
Name: "{group}\{cm:Handleiding}"; Filename: "{app}\{code:HandleidingNaam}"
Name: "{group}\{cm:UninstallProgram,Pally Bediening}"; Filename: "{uninstallexe}"
Name: "{userdesktop}\Pally Bediening"; Filename: "{app}\PallyBediening.exe"

[Run]
Filename: "{app}\PallyBediening.exe"; Flags: nowait skipifsilent; BeforeInstall: SchrijfTaal

[Code]
function HandleidingNaam(Param: String): String;
begin
  if ActiveLanguage = 'en' then Result := 'Manual-English.txt' else Result := 'Handleiding.txt';
end;

// De gekozen taal voor het programma, vóór het starten (en ook bij stil installeren).
procedure SchrijfTaal;
begin
  SaveStringToFile(ExpandConstant('{app}\taal.txt'), ActiveLanguage, False);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    SchrijfTaal;
end;
