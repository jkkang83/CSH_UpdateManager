# Phase 2.6.2 — One-Click Setup (TEST)

## 목적
현장 PC 42대에서 PowerShell 명령을 PC별로 실행할 필요 없이, 기존 일반 권한 Launcher의 버튼에서 최초 Helper 설치/등록 및 세션 준비를 진행한다.

- 기존 로컬 TEST_ Release 경로 유지 (검사 프로그램 이동/복사 없음).
- 중앙 보고 및 배포 감지는 일반 권한 UI가 담당.
- 버튼 클릭 후 설치 확인 및 UAC 1회 승인으로 최초 설치와 세션 준비를 연결하도록 구성. 후속 세션도 버튼 + UAC 1회, 설치 생략.
- Helper는 Program Files 보호 경로에서만 실행. 서명 검증, 기존 Auto Update, Auto Run, 정상 종료, Rollback/복구 흐름 유지.
- 관리자 승인 시 선택한 TEST 폴더와 백업 경로의 소유권/DACL을 보호(일반 사용자 RX, 관리자/SYSTEM 쓰기).
- 기존 Phase 2.6.1 등록 경로 및 백업과 호환되는 백업 위치 사용: <TEST 폴더>_ActRO261_Backups.
- Phase 2.5의 이전 sibling 백업은 자동 Rollback 목록에 넣지 않는다. 기존 파일은 삭제하지 않는다.
- 실사용 Release(이름이 TEST_로 시작하지 않는 폴더), 링크, 네트워크 경로, 비 NTFS 디스크는 지원하지 않는다.
- 사용자 승인 없는 관리자 권한 상승, Windows 보안 정책 변경, 서비스/예약 작업 설치는 하지 않는다.

## Git Bash 적용 방법 (Phase 2.6.1 소스 기준)
```bash
cd /d/git/CSH_UpdateManager
git status
git -c core.whitespace=cr-at-eol apply --ignore-space-change --check ~/Downloads/CSH_UpdateManager_Phase2_6_2_OneClickSetup.patch
```
오류가 없을 때만 다음 적용:
```bash
git -c core.whitespace=cr-at-eol apply --ignore-space-change ~/Downloads/CSH_UpdateManager_Phase2_6_2_OneClickSetup.patch
git status
```

## 연구소 첫 테스트
1. Visual Studio Launcher 프로젝트 Rebuild (Release 권장).
2. 실제 빌드 폴더에 ActRO_UpdateManager.exe, ActRO_UpdateManager.exe.config 및 기존 공개 TrustedSigner.cer 배치. 인증서 개인키는 복사하지 않는다.
3. 검사 프로그램과 기존 Launcher 모두 종료. 기존 TEST 폴더 전체를 별도로 백업한 후 진행.
4. 빌드 폴더에서 ActRO_UpdateManager.exe를 **일반 권한으로** 실행. Visual Studio 관리자 모드나 관리자 PowerShell에서 실행하지 않는다.
5. 기존 검사 프로그램 경로 확인 (예: D:\git\csh030ex_4line\Source\bin\TEST_Release_26121601\CSH030Ex.exe).
6. 중앙 보고 OK 확인. 기존 일반 사용자 설정은 LocalAppData에 유지된다.
7. 설치 / 관리자 준비 버튼 클릭 → 경로/ACL 변경 확인 → UAC 승인.
8. 별도 PowerShell 실행 없이 설치, 등록, Helper 연결이 완료되고 Run/Update/Auto Update/Auto Run 버튼이 활성화되는지 확인. 중앙 보고 OK 유지.
9. 검증 완료 후 동일 빌드 폴더와 공개 인증서를 현장 PC별 로컬 폴더에 복사. 4~8 동일 적용. 처음부터 42대 일괄 테스트하지 않고 2대 → 6대 → 42대 확대.

## 설치 경로 및 실패 처리
- 보호 Helper: C:\Program Files\ActRO_CSH_UpdatePilot_262\Launcher\ActRO_UpdateManager.exe
- 일반 UI는 기존 복사/빌드 폴더에서 계속 실행한다. 위 보호 폴더로 이동할 필요가 없다.
- 기존 등록 대상과 동일한 빌드/인증서면 설치 생략. 명시적으로 버튼을 눌러 승인한 경우에만 빌드 갱신 또는 대상 재등록을 수행.
- 기존 등록과 다른 인증서는 자동 변경하지 않는다.
- 보호된 TEST 디렉터리에서 일반 권한 개발 빌드/파일 덮어쓰기는 불가. 원본 개발 Release와 완전히 구분한다.
- 설치 전에 TEST 소유자/DACL 기록을 Program Files의 OriginalAcl_*.txt에 저장. 파일 데이터 백업은 아니다. 대상 경로 재등록 후에도 이전 폴더 권한은 자동 복구하지 않는다.
- SetupPending.txt 또는 불완전한 보호 설치가 남으면 실행/재설치를 차단한다. 로그를 전달하고 관리자가 기존 ACL 기록/데이터 백업을 확인하여 복구한다. 무조건 폴더 삭제 또는 ACL 완화 금지.
- UAC 거부 시 권한 작업 미준비. 중앙 보고는 일반 권한으로 계속 가능.
- 첫 설치 시 검사 프로그램이 실행 중이면 정상 종료 후 재시도. 강제 종료하지 않는다.
- 배포 감지 실패는 공개 인증서 위치/공유 폴더 접근/이전 요청 서명 등을 따로 확인한다.

## 시험 항목
| 항목 | 기대 결과 |
|---|---|
| 최초 설치 | 버튼에서 UAC 한 번, 보호 Helper 설치/등록/준비 |
| 동일 대상 재실행 | 버튼 UAC 한 번, 중복 설치 없음 |
| 일반 권한 SMB | 중앙 보고 OK 및 Manager Online 유지 |
| 수동 Run | 기존 TEST 경로에서 검사 SW 실행 |
| Auto Update | 중앙 서명과 ZIP 검증 후 정상 종료/설치 |
| Auto Run | 해당 옵션을 켠 PC만 성공 후 재실행 |
| Rollback | 이번 버전의 보호 백업에서 복원 |
| UAC 취소 / 미등록 경로 / 서명 오류 | 로컬 관리자 작업 차단 |
| 앱 종료 | Helper 세션 종료 (작업 중에는 정상 완료/복구 우선) |
| 경로 재등록 | 명시적 동의/승인 후 새 TEST 경로 등록, 기존 데이터 보존 |

검증 범위: Phase 2.6.1 기준 git patch 적용 확인 및 소스 점검. Windows/.NET Framework 4.8 Rebuild, 실제 UAC/ACL/IPC 및 검사 SW 테스트는 아직 수행하지 않았다.
