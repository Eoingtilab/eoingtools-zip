# EoingZip 개발 작업 계약

## Git 실행 고정 규칙 — 2026-11-10 추가
- 작업 위치는 shell 도구의 workdir로 지정한다. cd, 환경변수 할당, git -c 작성자 덮어쓰기, 다른 셸 중첩을 붙이지 않는다.
- 저장소의 작성자와 origin은 이미 설정되어 있다. 실제 git config --local --get user.name / user.email 결과 없이 작성자 미설정이라고 단정하지 않는다.
- 기본 확인은 각각 별도 shell 호출: git status --short / git remote get-url origin / git ls-remote --heads origin.
- 로컬 커밋은 한 줄 명령과 한 줄 제목으로 실행한다. 예: git commit -m "chore: checkpoint EoingZip development". command 문자열 안에 실제 개행이 있는 긴 커밋 메시지는 넣지 않는다.
- commit --dry-run 성공은 실제 커밋 성공이 아니다. 실제 커밋 뒤 git log -1 --format=%h 로 HEAD 변경을 확인한다.
- exit 1만 있고 출력이 없으면 원인은 미확인이다. 이를 작성자 미설정, 권한 차단, GitHub 인증 실패로 단정하지 않는다. 동일 실패 형태를 반복하지 말고 한 줄 정상 명령과 실제 stderr를 확인한다.
- 파일 추가는 검토한 상대 경로를 명시한다. git add . / git add -A를 사용하지 않는다. 기존 스테이징과 다른 제품은 보존한다.
- 원격 업로드 명령은 git push -u origin HEAD:main이다. ask이면 정확한 명령의 승인을 요청하며 'GitHub 연결 불가'로 보고하지 않는다. 승인 전 push/Release를 실행하지 않는다.
- Git Credential Manager의 Git 인증과 gh CLI 인증은 별개다. gh 로그인만 보고 Git 연결 불가로 판정하지 않는다.
- 원격 조회 성공, 로컬 커밋 성공, 실제 push 성공을 각각 구분한다. 실패한 작업은 실제 명령·workdir·exit·오류를 기록하고 다른 허용된 개발을 계속한다.

## 확정된 프로젝트
- 사용자는 소장님으로 호칭하고 한국어로 보고한다.
- 정식 작업 위치: `D:\!!!작업폴더!!!\!!codexr개발!!\EoingZip`
- 제품: 어잉집 / EoingZip. 목표 저장소: `Eoingtilab/eoingtools-zip`.
- 기술은 C# / .NET / WPF로 확정됐다. 언어를 다시 선택하라고 묻거나 WinUI/Electron/Python으로 전환하지 않는다.
- 기존 소스와 `EoingZip.sln`을 이어서 사용한다. 중복 프로젝트와 다른 위치의 클론을 만들지 않는다.
- 공통 SDK는 형제 폴더 `../nalapps-windows-sdk`를 재사용한다. SDK 추적 소스는 변경하지 않고 공개 제품 저장소에 복사하지 않는다.
- EoingVideo와 다른 제품의 코드·설정·세션·프로세스는 변경하지 않는다.

## 현재 작업 승인과 개발 기준
- 소장님은 이 세션에서 기존 기획 이후 개발 계속 진행을 지시했다. 초기 기획 문서의 “개발 승인 문서가 아님”을 현재 개발 중단 사유로 반복하지 않는다.
- 기존 README, 요구사항 문서, 실제 코드, 세션의 최신 사용자 요청을 짧게 대조하고 남은 구현을 진행한다.
- 무료·무광고·기본 기능 가입 불필요·개인정보 무단 전송 금지·원본 파일 보호를 유지한다.
- 엔진과 국내 압축 포맷의 라이선스, 실제 호환성은 확인한 범위만 지원으로 표시한다.
- 현재 대상 프레임워크는 실제 csproj와 설치 SDK를 확인한다. 다른 제품과 SDK를 일괄 업그레이드하지 않는다.

## 셸 오류 처리
- 프로젝트 `opencode.jsonc`는 OpenCode V2의 `agents.build.permissions`에 개발 명령 허용목록을 둔다.
- 모든 명령을 무제한 허용하는 설정이 아니다. 전역 정책과 별도 승인 경계는 존중한다.
- `shell` 도구의 `workdir`에 정식 프로젝트 경로를 지정하고 명령은 가능한 한 하나씩 직접 실행한다.
- 첫 진단은 `git --version`, `dotnet --info`, `git status --short`로 한다.
- `Permission denied: shell`은 해당 명령의 권한 거부다. 한 명령 실패를 모든 명령·Git·빌드 사용 불가로 일반화하지 않는다.
- `not a git repository`, 실행파일 없음, 빌드 오류와 권한 거부를 구별한다.
- 실패 시 실제 호출 도구, 명령, workdir, 오류 종류와 원문을 짧게 기록한다. 실행하지 않고 성공 또는 실패를 추정하지 않는다.
- 허용되지 않은 명령은 자동수락으로도 풀리지 않을 수 있다. 사용자가 수정할 수 없는 실행 환경이라고 근거 없이 단정하지 않는다.
- 인코딩된 명령, 다른 인터프리터, MCP 또는 임시 스크립트로 명시적 거부를 우회하지 않는다.
- 정확한 추가 명령 승인이 필요하면 그 항목만 보고하고, 독립적으로 진행할 수 있는 허용된 개발은 계속한다.

## Git과 배포
- 로컬 Git 저장소와 원격 저장소가 실제 연결됐는지 확인한다. 예정 URL을 연결 완료로 보고하지 않는다.
- Git 초기화·로컬 커밋 전 프로젝트 경계를 확인한다. 기존 변경을 보존하고 파일을 명시해 추가한다.
- GitHub push, 원격 URL 변경, Release, 운영 배포, 시스템 설정 변경은 별도 승인과 실제 허용 규칙이 필요하다.
- `.env`, API 키, 인증정보, Private SDK 원본과 빌드 산출물을 공개 저장소에 올리지 않는다.
- 소장님에게 파일 복사와 수동 명령 실행을 기본 해결책으로 떠넘기지 않는다. 실제 차단 사유와 필요한 최소 승인만 설명한다.

## 검증과 보고
- 구현 → 변경 범위의 최소 안전 검사 → 로컬 체크포인트 순서로 진행한다.
- 이미 통과한 전체 검증을 반복하며 기능 개발을 미루지 않는다.
- 구현 완료, 빌드 성공, 실제 기능 검증, GitHub push, 배포 완료를 각각 구분한다.
- 다음 보고는 새로 동작하는 기능, 실제 명령 결과, 남은 구현과 승인 대기를 구분한다.

## 패키징 오류 복구 기록 — 2026-11-10
- 실제 원인은 로컬 dotnet publish 허용 규칙 누락과 잘못된 icon.ico였다. 소장님에게 수동 게시·아이콘 변환을 다시 요구하지 않는다.
- opencode.jsonc의 Build 규칙에서 EoingZip/EoingZip.csproj를 대상으로 하는 dotnet publish 명령을 허용했다. 세션의 실제 권한 판정 allow 확인 완료.
- 소장님이 OpenCode에 "아이콘 이걸로 사용해줘"라고 첨부한 zip.png를 Resources/icon-source.png에 보존하고 deploy/prepare-icon.py로 정상 ICO를 생성했다. 기존 icon.ico는 이미지가 아니라 300바이트 텍스트 자리표시자였고 CS7065의 원인이었다.
- 정상 ICO의 16/20/24/32/40/48/64/128/256 크기 프레임을 변환 도구에서 검증했다. python deploy/prepare-icon.py는 검토된 로컬 변환 전용 명령으로 허용됐다. 범용 python -c 허용을 의미하지 않는다.
- 다음 실제 명령은 종료 코드 0으로 완료됐다: dotnet publish EoingZip/EoingZip.csproj -c Release -r win-x64 --self-contained false -o publish
- 실제 산출물은 publish/EoingZip.exe 및 관련 DLL·JSON이다. 이것은 .NET 런타임 의존 앱 게시 결과이며 완성된 설치 프로그램이나 압축 기능 검증 결과가 아니다.
- deploy/EoingZipSetup.iss의 소스 기준 경로, 사용자별 설치 위치를 수정하고 {app} 전체 파일을 지우는 UninstallDelete 와일드카드를 제거했다. 설치기 컴파일·실제 설치는 아직 수행하지 않았다.
- 압축 엔진 및 재배포 의존성·고지, 설치기 컴파일러, 원본 보호와 실제 압축/해제 검증은 별도 남은 작업이다. 엔진이 없는 상태를 권한 문제로 일반화하지 않는다.
- ArchiveEngine.cs에는 암호를 -p 인수로 넘기는 코드, 목적지 문자열 검사만으로 끝나는 경로 검사, 생성 ZIP의 실제 크기 재검사 없는 나눠 담기 코드가 보였다. 이 항목들을 수정·검증하기 전 보안 완료 또는 정식버전 완료로 보고하지 않는다.
- 배포준비.bat는 엔진이나 컴파일러가 없으면 실패를 반환해야 한다. 경고만 출력하고 배포 완료를 표시하지 않는다.
- 기존 사용자 변경과 스테이징을 보존했다. 원격 연결·push·Release·시스템 설치는 실행하지 않았다. 이 기록은 외부 업로드 승인이나 deny 우회 권한이 아니다.
- 권한·패키징 오류를 처음부터 다시 조사하지 말고 위 결과를 이어받아 실제 남은 구현과 의존성 준비를 진행한다. 추가 권한이 필요하면 정확한 명령·대상만 보고한다.

## 엔진 포함 설치 패키지 실제 생성 — 2026-11-10 (이전 엔진 누락 상태 갱신)
- 소장님에게 7-Zip 설치, 7z.exe 수동 복사, 아이콘 변환을 다시 요구하지 않는다.
- 공식 26.06 x64 설치파일 SHA-256 검증 후 Windows tar로 필요한 파일만 추출했다. 설치 프로그램은 실행하지 않았다.
- 표준 7z.exe는 동일 패키지의 7z.dll과 함께 사용한다. 두 파일, 라이선스, 공식 대응 소스 아카이브와 해시 manifest를 포함했다.
- deploy/준비7z.ps1은 검토된 엔진 준비 자동화다. 24.09 설치파일 실행이나 /o /x 추측 옵션, 시스템 설치 파일에 대한 의존으로 되돌리지 않는다.
- EoingZip.csproj에 엔진과 고지를 출력/게시 폴더로 복사하는 연결을 추가했다. publish 전에 파일이 없으면 명확히 실패한다.
- deploy/배포준비.bat는 엔진 준비 → 아이콘 → publish → 엔진 검증 → Inno 컴파일까지 실행한다. 실제 OpenCode 세션 권한 allow 및 전체 종료 코드 0 확인 완료.
- 배치 파일은 UTF-8/CRLF, 중첩 스크립트는 pwsh를 사용한다. PowerShell 7에서 Windows PowerShell을 재호출할 때 나타난 모듈 경로 문제를 되살리지 않는다.
- 컴파일러는 기존 사용자별 설치 경로의 Inno Setup 6.7.3을 사용했다. 프로젝트 경로를 /DProductRoot로 전달해 소스 기준 경로 오판을 방지했다.
- 설치 폴더 전체를 지우는 UninstallDelete 와일드카드를 다시 추가하지 않는다. 기존에 제거한 설정이 재등장하여 다시 제거했다.
- 실제 결과: deploy/output/EoingZipSetup.exe (4,800,289 bytes). SHA-256은 같은 폴더 SHA256SUMS.txt에 기록했다.
- 엔진 시험: ZIP 및 7z 각각 한글·공백·하위 폴더·바이너리 포함 3개 파일의 생성/무결성/해제/원본 SHA-256 일치 PASS.
- 증거: deploy/output/engine-verification.json, packaging-build.log, SHA256SUMS.txt. 원격 업로드, 시스템 설치, 설치/제거 실행은 하지 않았다.
- 현재 설치파일은 코드서명 없는 0.1.0 검증용이며 .NET 8 Windows Desktop Runtime x64가 별도로 필요한 framework-dependent 빌드다. 앱 전체 UI, 암호 전달, 경로 보호, 독립 ZIP 크기 검증이 완료됐다고 주장하지 않는다.
- 이번 작업에서 ArchiveEngine.cs 등 제품 엔진 코드는 수정하지 않았다. 이전 기록의 보안·기능 미완료를 유지하고 이어서 수정한다.
- deploy/.cache, deploy/vendor, deploy/output은 Git 제외다. 기존 사용자 변경과 스테이징을 보존했으며 새 커밋/push는 하지 않았다.
## 수동 작업 전가 방지와 설치 안전 회귀 — 2026-11-10
- 사용자는 기본 설치/우클릭 시험/커밋/push를 수동으로 떠넘기지 말라고 지시했다. 개발자 기본 검증과 실행을 끝낸 뒤 실제 결과를 보고한다. 위험 작업의 필요한 승인과 사용자에게 작업 자체를 떠넘기는 것을 구분한다.
- 실제 최근 커밋 실패는 `git -c user.name=... -c user.email=... commit ...` 형식의 명령이 허용되지 않은 사례였다. `git commit` 자체는 allow다. 가상의 dev@ 이메일이나 임의 작성자 값으로 우회하지 않는다.
- 연결된 GitHub 계정 프로필을 확인해 이 저장소에만 작성자를 설정했다. 이름은 Eoingti Lab Inc., 이메일은 검증된 계정 ID/로그인과 GitHub 공식 noreply 형식으로 구성했다. 다른 저장소/전역 Git 설정은 변경하지 않았다.
- `git commit --dry-run -m chore:verify-local-commit`는 실제 OpenCode 셸에서 종료 코드 0이었다. 실제 새 커밋은 생성하지 않았으며 HEAD d741ea3과 기존 스테이징/미스테이징 변경을 보존했다.
- 목표 GitHub 저장소 Eoingtilab/eoingtools-zip은 존재하며 연결 계정 push 권한을 확인했다. origin을 https://github.com/Eoingtilab/eoingtools-zip.git 로 연결했다. 로컬 브랜치는 master이며 임의로 이름을 바꾸지 않았다.
- `git push -u origin HEAD:main` 및 `git push --set-upstream origin HEAD:main`만 프로젝트 규칙에서 ask로 전환했다. 다른 push, force, 삭제/초기화는 기존 deny를 유지한다. 업로드 전 origin 재확인, 원격 브랜치 확인, 정확한 staged diff/비밀정보/Private SDK 노출 점검을 완료한다. 인증 만료는 별도 판단하고 자격 증명을 채팅으로 요구하지 않는다. 실제 push는 아직 하지 않았다.
- 설치 스크립트에 다시 추가된 `{app}\*` 전체 삭제 규칙을 제거했다. 탐색기 등록은 HKCU\Software\Classes의 EoingZip 소유 키로 제한하고 contextmenu 선택 작업(기본 미선택)으로 바꿨다. 시스템 레지스트리에는 적용하지 않았다.
- `deploy/verify-packaging-policy.ps1`을 새로 만들고 배포준비.bat 첫 단계에 연결했다. 원본 검사와 5개 잘못된 설정 거부 시험이 실제 OpenCode 셸에서 종료 코드 0이었다. 증거는 deploy/output/packaging-policy.json이다.
- 이 검사는 정적 설치 안전 정책 검사다. 실제 설치/제거, Explorer 메뉴 표시, 제품 전체 검증 완료를 뜻하지 않는다. 검사 삭제나 성공값 하드코딩으로 배포를 통과시키지 않는다.
- 현재 소스 확인에서 MainWindow의 명령줄 입력은 File.Exists만 통과시켜 폴더를 무시했다. 우클릭 폴더 입력과 일반 파일/압축파일 동작 구분을 직접 구현·검증한다. ZIP/7z는 압축 해제 또는 열기, 일반 파일/폴더는 압축 동작으로 자연스럽게 연결한다.
- 현재 PC의 WindowsSandbox.exe는 확인되지 않았다. 이미 사용 가능한 격리 환경부터 확인하고, 없으면 로컬 비설치 시험부터 수행한다. 운영 PC 설치/레지스트리 변경이 필요하면 범위·복구 계획을 제시해 해당 실행만 승인받는다. 사용자가 직접 설치하고 우클릭해 보라는 기본 안내로 끝내지 않는다.
- 기존 설치 EXE는 이번 안전 수정 이전 빌드다. 이 파일을 최종본으로 안내하지 말고 남은 구현·검증 후 기존 배포 배치로 재생성한다. 이번 조치에서 설치 EXE를 새로 만들거나 실행하지 않았다.
- 남은 내부 기능/안전 미완성은 계속 수정한다. 암호의 명령줄 전달 등 미완료 상태에서 '코드 개발 모두 완료'라고 보고하지 않는다.
- 변경 전 백업은 deploy/.cache/before-installer-guard-20261110-165826 및 같은 .cache의 Git 설정 백업에 보관했다. 백업/캐시를 Git에 추가하지 않는다.

## Git 실행 복구 — 2026-11-10 (현재 세션에도 적용)
- 기본 셸의 미등록 명령은 무조건 거부하지 않고 승인을 요청한다. 검토된 로컬 Git 및 조회 명령은 자동 허용하며, 전역 설정이나 다른 제품 권한은 바꾸지 않는다.
- Git 실행은 shell 도구의 workdir을 정식 EoingZip 프로젝트로 지정하고, `git status --short`, `git diff --cached --stat`, `git commit --dry-run -m chore:verify-local-commit`처럼 직접 호출한다. 불필요한 `git -c user.name=... -c user.email=...`, `git -C ...`, 중첩 셸을 사용하지 않는다. 저장소 작성자는 이미 설정되어 있다.
- GitHub 연결 확인은 `git remote get-url origin`과 `git ls-remote --heads origin`으로 수행한다. 종료 코드 0이며 출력이 비어 있으면 브랜치가 없는 저장소일 수 있으므로 연결 실패라고 보고하지 않는다.
- 업로드 사전검사는 `git push --dry-run -u origin HEAD:main`이다. 실제 원격 변경은 없으며, 사전검사 성공을 실제 push 완료로 보고하지 않는다. 실제 업로드는 검토 후 `git push -u origin HEAD:main`으로 승인을 요청한다.
- 일반 push, reset, clean, remote 변경, 강제 push와 삭제의 기존 차단을 유지한다. 자동 승인으로 명시적 deny를 우회하지 않는다.
- 권한 요청(ask), 명시적 거부(deny), 인증 실패, 네트워크 오류, Git 작업 오류를 구분한다. 한 명령 거부나 이전 답변만으로 Git 전체/셸 전체/GitHub 연결이 불가능하다고 주장하지 않는다. 최신 실제 명령과 종료 코드로 판단한다.
- 사용자가 수동 커밋, 복사, 업로드를 하도록 떠넘기지 않는다. 에이전트가 실행하고, 승인 필요 시 정확한 실행 범위의 승인만 요청한다.

- 실제 OpenCode 기존 세션 검증 완료: git --version, 원격 URL 조회, git commit --dry-run, git ls-remote --heads origin, git push --dry-run -u origin HEAD:main 모두 종료 코드 0. 원격 저장소는 연결 가능하며 실제 push는 하지 않았다.
- 강제 push/reset --hard/clean -fd/remote set-url은 권한 평가에서 deny 확인; 해당 위험 명령은 실행하지 않았다. 전역 설정/다른 제품/실제 커밋/기존 스테이징/시스템 설치는 변경하지 않았다.
- 증거: deploy/.cache/git-access-repair-result-20261110.json. 설정과 기존 AGENTS.md 백업: deploy/.cache/git-repair-20261110-175838.
