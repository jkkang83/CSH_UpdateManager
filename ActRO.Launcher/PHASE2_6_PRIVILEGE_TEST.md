# Phase 2.6 – Launcher 권한 분리 (TEST)
기준 소스: c81e5a743e8f2fa6807624640195bad8c2df06a2 (Phase 2.5).
기존 Central Manager / Patch Maker 및 상태·배포 JSON schema 변경 없음.

## 구조 및 제약
- 일반 권한 Launcher: 중앙 SMB 보고 5초, 배포 감지 10초, 요청 서명/수신 ZIP SHA-256 확인, 로컬 수신 캐시 및 처리 이력.
- 관리자 Helper: 동일 EXE의 별도 --local-worker 프로세스. 최초 명시적인 '관리자 작업 준비' UAC 승인 후 이번 실행 세션 동안만 유지. 검사 상태 확인/정상 종료/ZIP 검증/Backup/Apply/Rollback/Recover/Run 담당. SMB 접근 안 함. 새 작업마다 UAC 없음. 재시작 후에는 다시 준비 및 옵션 활성화 필요. 서비스/예약 작업/UAC OFF 없음.
- 자동 Update/Run의 기존 두 체크박스, 서명된 중앙 AllowAutoRun, 기존 요청 ID/이력, 30초 정상 종료 및 TEST_ 제한 유지. 관리자 연결이 끊기면 자동 옵션 해제, 새 작업 금지. 통신 중단으로 결과 불명 시 CheckRequired/RunCheckRequired. 강제 종료 없음.
- 로컬 pipe 연결은 프로세스 ID와 세션 확인, pipe ACL, 제한된 명령 목록, 고정 TEST 경로, 승인 인증서 및 요청 재검증을 적용. 보호된 설치 경로만 사용하고 일반 사용자가 EXE/DLL/인증서/백업을 수정할 수 있는 경로는 차단.
- 운영 원본 Release 및 다른 검사 폴더는 변경하지 않는다. 고객 현장 배포 승인 전 실제 설비 제어/검사 테스트 금지. TEST 복사본 전용.
- 일반 권한 읽기 및 상태 보고만 필요하면 Helper 미준비 상태에서도 가능. 일반 계정의 SMB 접근 자체가 불가하면 별도 인증/권한 수정 필요. 다른 관리자 계정으로 UAC 승격한 경우 검사 프로그램 설정/프로필이 달라질 수 있으므로 같은 로그인 관리자 계정의 UAC 승인 환경을 우선 검증.

## 1. 빌드
- Visual Studio에서 ActRO.Launcher.sln 열기 → Release / x64 또는 Any CPU → Rebuild.
- Launcher 프로젝트 실제 출력 폴더의 ActRO_UpdateManager.exe 및 .config, 승인 TrustedSigner.cer 준비. 별도 Helper EXE는 필요하지 않음.
- VS를 관리자 권한으로 실행하여 UI F5 시작하면 의도적으로 차단. 일반 Explorer 실행으로 검증.
- 기존 Launcher 실행 종료, 검사 프로그램 종료/설비 분리 확인. 기존 데이터나 배포 이력은 임의 삭제하지 말 것. 새로운 TEST 공유/신규 배포 ID 사용 권장.

## 2. 보호된 시험 폴더 준비 (PC당 최초 1회)
기존 D:\git 등 일반 계정에서 쓰기 가능한 폴더로부터 관리자 Helper를 기동하지 않음.
관리자 PowerShell (64비트)에서 제공 PS1 내용을 검토 후 실행. 아래 경로는 예시이며 실제 파일 위치 변경:
```powershell
cd D:\git\CSH_UpdateManager
.\ActRO.Launcher\Tools\Install-Phase26Pilot.ps1 `
  -LauncherBuild 'D:\git\CSH_UpdateManager\ActRO.Launcher\bin\Release' `
  -TestRelease 'D:\CSH_Test\TEST_Release_26121601' `
  -TrustedSigner 'D:\CSH_Test\TrustedSigner.cer'
```
결과: `C:\Program Files\ActRO_CSH_UpdatePilot\Launcher\ActRO_UpdateManager.exe` 및
`C:\Program Files\ActRO_CSH_UpdatePilot\Targets\TEST_Phase26\CSH030Ex.exe`.
기존 경로는 복사만 하고 원본 삭제/ACL 변경 없음. 새 루트에만 관리자/SYSTEM 쓰기, 일반 사용자 읽기/실행 ACL 적용.
이미 루트가 있으면 스크립트 중단. 기존 보호 Pilot의 상태/복구 마커/이력 확인 및 승인된 별도 보관 후 신규 설치. 오류가 발생해 일부 생성되면 해당 경로를 검토 후 수동 정리(원본과 혼동 금지).
실제 Program Files 위치는 Windows 설정에 따름. 실행 정책이 막으면 현장 정책에 따라 검토한 로컬 PS1 허용 여부를 관리자와 확인.

## 3. 검증 순서
1. 일반 Explorer에서 Launcher 실행 (관리자 실행 금지). 기존 일반 계정의 UNC 설정 확인. 예: `\\192.168.77.10\ActRO_Update_Status`. 일반 계정에서 SMB 파일 생성/수정 가능해야 함.
2. TEST_Phase26의 EXE 선택. Helper 미준비에서도 중앙 보고 OK 및 Manager Online 확인. 관리자 실행으로 UI를 시작하면 거부되는지 확인.
3. '관리자 작업 준비' 클릭 → 승인 창 및 UAC 1회 → 준비 완료. UAC 취소 시 작업 비활성 및 보고 유지 확인.
4. Run 클릭: 검사 프로그램이 같은 로그인 데스크톱에서 실행되며 관리자 권한인지 작업 관리자에서 확인. 종료 후 Ready 확인. 실설비 연결 없이 수행.
5. 기존 중앙 Manager 사용, 두 PC 모두 이전 버전/동일 해시의 TEST 복사본으로 준비. 하나는 검사 실행 상태, 다른 하나는 Ready. 두 Launcher에서 자동 Update 체크; 하나만 Auto Run 체크. 서명된 신규 배포 ID/AllowAutoRun 옵션 전송.
6. 중앙 보고 계속 갱신되는지, 정상 종료 → Backup → Update → Completed → 선택된 PC만 Started 확인. 목표 버전 및 해시, 로그, Backup 경로 확인. 추가 UAC 팝업 없어야 함.
7. 수동 Update(로컬 ZIP만), Rollback 및 복구 기존 시험 절차 반복. 다른 경로 프로세스, 정상 종료 시간 초과, 서명 불일치, 잘못된 대상, Auto Run 미허용 시 실행 차단 확인.
8. Helper 종료/Launcher 재시작/대상 변경/승인 취소 시 Auto Update/Run 해제 및 새 작업 차단 확인. 연결 중단 중 실제 파일 상태 및 복구 필요 여부 수동 확인. 동일 배포 ID 자동 재적용 금지.
9. 관리자 권한 작업 도중 5초 보고 및 Manager Online 유지 확인. 상태/로그를 기록해 연구소 2대 검증 후 현장 적용 여부 판단.

## 제한
이 패치는 .NET Framework 4.8 Windows 전용. Windows 실빌드, UAC/ACL/IPC, 실제 장비 테스트는 수행하지 못했으며 위 항목을 연구소에서 검증해야 한다. 보호 폴더 내 작업으로 인해 기존 TEST 경로를 그대로 쓰는 대신 새 복사본을 지정해야 한다. Calculator 등의 임의 프로세스/임의 파일 명령은 지원하지 않는다. 재부팅 이후 무인 자동 승격, 서비스 상시 실행, 설비 인터록 자동 판정은 이번 범위 아님.
