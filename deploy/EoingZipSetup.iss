; 어잉집 (EoingZip) 설치 프로그램 스크립트
; Inno Setup으로 컴파일하세요: https://jrsoftware.org/isinfo.php
;
; 이 스크립트는 특수문자가 없는 임시 폴더에서 컴파일된다.
; 프로젝트 폴더 이름에 명령줄에서 특별한 문자(!, %)가 들어 있어 상대 경로를 쓰면 실패한다.
; 빌드 스크립트가 필요한 파일을 임시 폴더에 복사한 뒤 그 안에서 컴파일한다.

[Setup]
AppName=어잉집 (EoingZip)
AppVersion=0.1.0
AppPublisher=어잉티연구소
AppPublisherURL=https://github.com/Eoingtilab/eoingtools-zip
DefaultDirName={localappdata}\Programs\EoingTools\EoingZip
DefaultGroupName=어잉툴즈\어잉집
AllowNoIcons=yes
; The build script copies the sources to a folder without special characters and
; compiles the installer there. The script itself sits in the deploy folder, so
; the source root is one level up.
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

; Windows 11 기본 컨텍스트 메뉴용 COM 서버와 패키지 매니페스트
Source: "publish\EoingZipShellExt.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\Package.appxmanifest"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\logo.png"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\logo-44.png"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\logo-71.png"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\logo-150.png"; DestDir: "{app}"; Flags: ignoreversion
Source: "deploy\logo-310.png"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; ------------------------------------------------------------------
; 설치 경로 (쉘 확장이 실행 파일을 찾을 때 사용)
; ------------------------------------------------------------------
Root: HKCU; Subkey: "Software\EoingTools\EoingZip"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey

; ------------------------------------------------------------------
; 탐색기 우클릭 메뉴 (사용자별 HKCU, 어잉집 소유 키만 정리한다)
; Registries는 항상 기록해 기본 상태에서 메뉴가 등록되도록 한다.
; 사용자가 'notcontextmenu'를 선택하면 [Run]에서 등록을 되돌린다.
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
; Windows 11 기본 컨텍스트 메뉴에 노출하기 위해 sparse 패키지를 등록한다.
; (레거시 쉘 동사만으로는 Windows 11 기본 메뉴에 나타나지 않는다)
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -Command ""Add-AppxPackage -Register -Path '{app}\Package.appxmanifest' -ErrorAction SilentlyContinue"""; Flags: runhidden waituntilterminated; Tasks: notcontextmenu
; Task를 끊은 경우에만 탐색기 등록을 되돌린다. 기본 상태에서는 등록이 유지된다.
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\*\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\Directory\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
