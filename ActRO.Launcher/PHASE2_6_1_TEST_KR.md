# Phase 2.6.1 — 기존 TEST Release 경로 유지

## 변경 범위
- 일반 권한 Launcher가 SMB 공유 폴더의 보고/배포 요청을 처리한다.
- 관리자 Helper는 기존 TEST_ 검사 프로그램 경로를 관리자 등록 후 같은 위치에서 Run/Update/Rollback/Recover 처리한다.
- Launcher 실행 파일은 Program Files의 보호된 설치본을 사용한다. 검사 SW는 옮기지 않는다.
- 초기 관리자 작업 준비 UAC 1회 / Launcher 세션. Auto Update 및 Auto Run은 이전과 동일한 체크박스 방식. 서명/해시 및 정상 종료 확인 유지.
- 실사용 Release(접두사 TEST_ 없음), 네트워크 드라이브, 링크, 미등록 경로는 허용하지 않는다.
- 지정 TEST 폴더의 ACL과 소유권을 변경하므로 원본 Release가 아닌 독립된 시험 복사본인지 먼저 확인한다. 일반 사용자는 읽기/실행만 가능하며 관리자/시스템만 쓰기 가능하다.
- 백업은 같은 디스크의 <TEST 경로>_ActRO261_Backups 아래에 생성한다. 과거 Phase 2.5/2.6 백업은 원위치에 보존하되 자동 Rollback 목록에 포함하지 않는다. 기존 복구 마커가 있으면 먼저 이전 버전에서 복구한다.

## 적용 (Git Bash)
기존 Phase 2.6 패치 적용 상태에서 실행. 미커밋 변경을 임의로 삭제하지 않는다.

```bash
cd /d/git/CSH_UpdateManager
git status
git -c core.whitespace=cr-at-eol apply --ignore-space-change --check ~/Downloads/CSH_UpdateManager_Phase2_6_1_ExistingRelease.patch
```
오류가 없을 때만:
```bash
git -c core.whitespace=cr-at-eol apply --ignore-space-change ~/Downloads/CSH_UpdateManager_Phase2_6_1_ExistingRelease.patch
git status
```

## 최초 로컬 설치
1. Visual Studio에서 Launcher 프로젝트 Release / Any CPU Rebuild. 실제 출력 파일 위치 확인.
2. 기존 TEST Release 및 Launcher 종료. 해당 TEST 디렉터리를 별도로 백업. 중요한 검사 데이터를 보관하고 다른 프로세스가 해당 경로에 쓰지 않는 상태에서만 진행.
3. 64비트 Windows PowerShell을 **관리자 권한**으로 열고 실행. 서명 인증서는 기존에 사용하던 공개 TrustedSigner.cer 경로를 지정한다. 예시는 Release 빌드 폴더에 인증서가 있는 경우이다. 없으면 실제 CER 경로로 교체한다.

```powershell
cd D:\git\CSH_UpdateManager
Set-ExecutionPolicy -Scope Process RemoteSigned
.\ActRO.Launcher\Tools\Install-Phase261Pilot.ps1 `
  -LauncherBuild "D:\git\CSH_UpdateManager\ActRO.Launcher\bin\Release" `
  -TestRelease "D:\git\csh030ex_4line\Source\bin\TEST_Release_26121601" `
  -TrustedSigner "D:\git\CSH_UpdateManager\ActRO.Launcher\bin\Release\TrustedSigner.cer"
```

실제 경로에 맞춰 수정. 설치 경로와 대상/ACL 변경 정보를 확인하고 APPLY 입력.
설치는 신규 보호 폴더 및 백업 폴더를 생성하고 기존 TEST ACL을 변경한다. 설치 도중 실패하면 재시도하기 전에 원인을 점검한다. 기존 설치/백업을 삭제하지 않는다.
OriginalTestDacl.txt는 변경 전 DACL 기록(파일 데이터나 소유권 전체 백업 아님).
설치된 TEST 디렉터리에서 기존 개발 빌드/덮어쓰기는 일반 권한으로 불가하다. 실제 개발 소스/Release 폴더는 별도 유지한다.

4. 관리자 PowerShell을 닫고 일반 탐색기로 다음 실행 파일을 실행한다.
```text
C:\Program Files\ActRO_CSH_UpdatePilot_261\Launcher\ActRO_UpdateManager.exe
```
5. 중앙 연결 경로(기존 UNC), PC 이름, 기존 TEST 실행 파일 경로 확인. 이전 일반 권한 사용자의 설정은 LocalAppData에 유지된다.
6. 중앙 보고 OK 확인 후 관리자 작업 준비 → UAC 승인. Run/Update 활성화 확인. 다른 경로나 UAC를 거부한 경우 로컬 작업을 허용하지 않는 것이 정상.

## 연구소 2대 테스트
| 순서 | 조건 | 기대 결과 |
|---|---|---|
| 1 | 두 대 일반 Launcher, 기존 공유 폴더 | 중앙 보고 OK / Manager Online |
| 2 | 관리자 작업 준비 | UAC 후 Run, Update 활성화 |
| 3 | 기존 TEST에서 수동 Run/정상 종료 | 정확한 해당 프로그램만 실행/종료 |
| 4 | 두 대 기존 버전, Auto Update ON, 한 대만 Auto Run ON | 서명된 배포 감지 |
| 5 | 한 대 검사 SW 실행 중 | 정상 종료 확인 후 Update, 강제 종료 없음 |
| 6 | 두 대 패치 적용 | 목표 SW Version 및 Completed |
| 7 | Auto Run 선택 PC | 업데이트 성공한 PC만 검사 SW 재실행 |
| 8 | 새 백업이 생긴 후 Rollback | 원래 버전 복귀 |
| 9 | Launcher 재시작 | 중앙 보고 OK, 자동 옵션 초기화 / 준비 재승인 |
| 10 | 서명 불일치/미등록 경로/ACL 변경 | 자동 실행 및 업데이트 거부 |

실행 상태만으로 검사 정상 여부를 확정할 수 없으므로 현장 동작은 별도 확인한다.
Windows 실행 및 VS Rebuild는 현장 검증이 필요하다. 본 패치의 적용 확인과 소스 점검만 완료되었다.
