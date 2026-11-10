; 어잉집 (EoingZip) 설치 프로그램 스크립트
; Inno Setup으로 컴파일하세요: https://jrsoftware.org/isinfo.php

[Setup]
AppName=어잉집 (EoingZip)
AppVersion=0.1.0
AppPublisher=어잉티연구소
AppPublisherURL=https://github.com/Eoingtilab/eoingtools-zip
DefaultDirName={localappdata}\Programs\EoingTools\EoingZip
DefaultGroupName=어잉툴즈\어잉집
AllowNoIcons=yes
OutputDir=deploy\output
OutputBaseFilename=EoingZipSetup
Compression=lzma
SolidCompression=yes
PrivilegesRequired=lowest
SourceDir=..

[Languages]
Name: "korean"; MessagesFile: "compiler:Languages\Korean.isl"

[Tasks]
; 탐색기 연동은 기본으로 켜 둔다.
; Inno Setup의 Tasks 섹션은 'checked' 플래그를 지원하지 않으므로,
; Registries는 항상 기록해 기본 상태에서 메뉴가 등록되도록 하고,
; 사용자가 'notcontextmenu'를 선택하면 [Run]에서 등록을 되돌린다.
Name: "notcontextmenu"; Description: "탐색기 우클릭 메뉴에 어잉집을 등록하지 않음"; GroupDescription: "탐색기 연동:"; Flags: unchecked
Name: "desktopicon"; Description: "바탕화면에 바로가기 만들기"; GroupDescription: "추가 아이콘:"; Flags: unchecked

[Files]
; 어잉집 실행 파일 및 런타임 파일 (publish 폴더 전체)
Source: "publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; 7-Zip 엔진 (deploy\준비7z.ps1로 publish 폴더에 복사해야 함)
Source: "publish\7z.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\7z.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\engine-manifest.json"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "publish\licenses\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; ------------------------------------------------------------------
; 탐색기 우클릭 메뉴 (사용자별 HKCU, 어잉집 소유 키만 정리한다)
; Registries는 항상 기록해 기본 상태에서 메뉴가 등록되도록 한다.
; 사용자가 Task를 끊은 경우 [Run]의 등록 스크립트가 키를 제거한다.
; ------------------------------------------------------------------
; 파일: 압축파일 열기 / 해제
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: ""; ValueData: "어잉집으로 열기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\EoingZip.exe,0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집으로 열기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" ""%1"""; Flags: uninsdeletekey

; 폴더: 새 압축 만들기
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: ""; ValueData: "어잉집으로 압축하기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\EoingZip.exe,0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집으로 압축하기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" ""%1"""; Flags: uninsdeletekey

[Icons]
Name: "{group}\어잉집"; Filename: "{app}\EoingZip.exe"
Name: "{group}\제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\어잉집"; Filename: "{app}\EoingZip.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EoingZip.exe"; Description: "어잉집 실행"; Flags: nowait postinstall skipifsilent
; Task를 끊은 경우에만 탐색기 등록을 되돌린다. 기본 상태에서는 등록이 유지된다.
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\*\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\Directory\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
