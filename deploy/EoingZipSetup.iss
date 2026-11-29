; 어잉집 (EoingZip) 설치 프로그램 스크립트
; Inno Setup으로 컴파일하세요: https://jrsoftware.org/isinfo.php
;
; 이 스크립트는 특수문자가 없는 임시 폴더에서 컴파일된다.
; 프로젝트 폴더 이름에 명령줄에서 특별한 문자(!, %)가 들어 있어 상대 경로를 쓰면 실패한다.
; 빌드 스크립트가 필요한 파일을 임시 폴더에 복사한 뒤 그 안에서 컴파일한다.

[Setup]
AppName=어잉집 (EoingZip)
AppVersion=0.2.0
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
; ignoreversion 을 쓰지 않는다. 어셈블리처럼 버전 정보가 없는 파일은
; ignoreversion 이 있으면 대상 파일이 이미 있으면 건너뛰어 구버전이 남는다.
; 그 결과 예전 설치본이 남아 시작 시점에 오류가 나게 된다.
Source: "publish\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs

; 7-Zip 엔진 (deploy\준비7z.ps1로 publish 폴더에 복사해야 함)
Source: "publish\7z.exe"; DestDir: "{app}"
Source: "publish\7z.dll"; DestDir: "{app}"
Source: "publish\engine-manifest.json"; DestDir: "{app}"
Source: "publish\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"
Source: "publish\licenses\*"; DestDir: "{app}\licenses"; Flags: recursesubdirs createallsubdirs

; Windows 11 기본 컨텍스트 메뉴. 레거시 쉘 동사만으로는 기본 메뉴에 나타나지 않는다.
; sparse identity 패키지(서명된 MSIX)를 등록해 패키지 식별자를 부여한다.
; (Microsoft 문서: integrate-packaged-app-with-file-explorer, grant-identity-to-nonpackaged-apps)
Source: "deploy\Package.appxmanifest"; DestDir: "{app}"; DestName: "AppxManifest.xml"
Source: "output\EoingZipIdentity.msix"; DestDir: "{app}"; DestName: "EoingZipIdentity.msix"; Flags: skipifsourcedoesntexist
Source: "output\identity-package.json"; DestDir: "{app}"; Flags: skipifsourcedoesntexist
Source: "deploy\logo-44.png"; DestDir: "{app}"
Source: "deploy\logo-71.png"; DestDir: "{app}"
Source: "deploy\logo-150.png"; DestDir: "{app}"
Source: "deploy\logo-310.png"; DestDir: "{app}"

[Registry]
; ------------------------------------------------------------------
; 설치 경로 (쉘 확장이 실행 파일을 찾을 때 사용)
; ------------------------------------------------------------------
Root: HKCU; Subkey: "Software\EoingTools\EoingZip"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey

; ------------------------------------------------------------------
; 기본 프로그램 연결 (ProgID + Capabilities + OpenWithProgids, HKCU 전용)
; ------------------------------------------------------------------
Root: HKCU; Subkey: "Software\Classes\EoingZip.Archive"; ValueType: string; ValueName: ""; ValueData: "어잉집 압축파일"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\EoingZip.Archive\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\EoingZip.exe,0"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\EoingZip.Archive\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" ""%1"""; Flags: uninsdeletekey

Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "어잉집 (EoingZip)"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "간편하고 빠르고 광고 없는 무료 압축 유틸리티"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".zip"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".7z"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rar"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".tar"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".gz"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bz2"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\EoingTools\EoingZip\Capabilities\FileAssociations"; ValueType: string; ValueName: ".xz"; ValueData: "EoingZip.Archive"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "EoingZip"; ValueData: "Software\EoingTools\EoingZip\Capabilities"; Flags: uninsdeletevalue

Root: HKCU; Subkey: "Software\Classes\.zip\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.7z\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.rar\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.tar\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.gz\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.bz2\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Classes\.xz\OpenWithProgids"; ValueType: none; ValueName: "EoingZip.Archive"; Flags: uninsdeletevalue

; ------------------------------------------------------------------
; 탐색기 우클릭 메뉴 (사용자별 HKCU, 반디집 스타일 하위 메뉴)
; ------------------------------------------------------------------
; 파일: 풀기/열기/압축 하위 메뉴
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: "SubCommands"; ValueData: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\EoingZip.exe,0"; Flags: uninsdeletekey

Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\01_here"; ValueType: string; ValueName: "MUIVerb"; ValueData: "여기에 풀기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\01_here\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --extract-here ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\02_smart"; ValueType: string; ValueName: "MUIVerb"; ValueData: "알아서 풀기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\02_smart\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --extract-smart ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\03_folder"; ValueType: string; ValueName: "MUIVerb"; ValueData: "파일명 폴더에 풀기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\03_folder\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --extract-folder ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\04_open"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집으로 열기"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\04_open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\05_zip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "여기에 ZIP으로 압축"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\05_zip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --compress-zip ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\06_7z"; ValueType: string; ValueName: "MUIVerb"; ValueData: "여기에 7z로 압축"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\*\shell\EoingZip\shell\06_7z\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --compress-7z ""%1"""; Flags: uninsdeletekey

; 폴더: 압축 하위 메뉴
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: "SubCommands"; ValueData: ""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip"; ValueType: string; ValueName: "Icon"; ValueData: "{app}\EoingZip.exe,0"; Flags: uninsdeletekey

Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\01_zip"; ValueType: string; ValueName: "MUIVerb"; ValueData: "여기에 ZIP으로 압축"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\01_zip\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --compress-zip ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\02_7z"; ValueType: string; ValueName: "MUIVerb"; ValueData: "여기에 7z로 압축"; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\02_7z\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" --compress-7z ""%1"""; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\03_open"; ValueType: string; ValueName: "MUIVerb"; ValueData: "어잉집으로 압축하기..."; Flags: uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\Directory\shell\EoingZip\shell\03_open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\EoingZip.exe"" ""%1"""; Flags: uninsdeletekey

[Icons]
Name: "{group}\어잉집"; Filename: "{app}\EoingZip.exe"
Name: "{group}\제거"; Filename: "{uninstallexe}"
Name: "{autodesktop}\어잉집"; Filename: "{app}\EoingZip.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\EoingZip.exe"; Description: "어잉집 실행"; Flags: nowait postinstall skipifsilent
Filename: "ms-settings:defaultapps"; Description: "기본 압축 프로그램으로 지정하기 (Windows 기본 앱 설정 열기)"; Flags: shellexec nowait postinstall skipifsilent
; Windows 11 기본 컨텍스트 메뉴용 sparse identity 패키지 등록.
; 서명 인증서가 대상 PC에서 신뢰되어야 등록된다.
; 신뢰되지 않으면 레거시 쉘 동사 등록(더보기 메뉴)이 그대로 동작한다.
; 등록 결과는 identity-register.log 에 남는다.
; Inno Setup 은 문자열 안의 { } 를 상수로 해석하므로 PowerShell 코드에는 중괄호를 쓰지 않는다.
; 등록은 기본 상태에서 항상 수행한다.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command ""$ErrorActionPreference='Stop'; Get-AppxPackage -Name 'EoingTools.EoingZip' | Remove-AppxPackage -ErrorAction SilentlyContinue; Add-AppxPackage -Path '{app}\EoingZipIdentity.msix' -ExternalLocation '{app}' -ErrorAction SilentlyContinue; $registered = Get-AppxPackage -Name 'EoingTools.EoingZip'; $line = 'REGISTERED=' + ($registered -ne $null); $line | Out-File -FilePath '{app}\identity-register.log' -Encoding utf8"""; Flags: runhidden waituntilterminated
; 사용자가 탐색기 연동을 끈 경우에만 등록을 되돌린다. 기본 상태에서는 등록이 유지된다.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command ""Get-AppxPackage -Name 'EoingTools.EoingZip' | Remove-AppxPackage -ErrorAction SilentlyContinue"""; Flags: runhidden waituntilterminated; Tasks: notcontextmenu
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\*\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Classes\Directory\shell\EoingZip /f"; Flags: runhidden; Tasks: notcontextmenu
